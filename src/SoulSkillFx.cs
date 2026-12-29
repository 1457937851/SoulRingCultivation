using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace DouluoDalu
{
    // 武魂专属技能表现：释放动作（Animator Trigger）+ 技能特效（原版 vfx prefab）+ 专属效果
    public class SoulSkillProfile
    {
        public string SoulId;
        public string[] Anim;      // 按技能槽轮换的释放动作（Animator Trigger 名）
        public string CastVfx;     // 施法时在玩家周围播放的特效
        public string HitVfx;      // 命中/落点特效
        public string SigEffect;   // 1 号槽（招牌技能）覆盖的效果类型：line/nova/dash/chain/burst 等
        public float DmgMul = 1f;
        public float RadiusMul = 1f;

        public string AnimFor(int slot)
        {
            if (Anim == null || Anim.Length == 0) return "unarmed_attack0";
            int i = Mathf.Abs(slot) % Anim.Length;
            return Anim[i];
        }
    }

    public static class SoulSkillFx
    {
        private static Dictionary<string, SoulSkillProfile> s_map;

        private static Dictionary<string, SoulSkillProfile> Map
        {
            get
            {
                if (s_map == null) s_map = Build();
                return s_map;
            }
        }

        public static SoulSkillProfile Of(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return Fallback("");
            SoulSkillProfile p;
            if (Map.TryGetValue(soulId, out p)) return p;
            return Fallback(soulId);
        }

        // ============================================================================================
        // M2 表现表桥（data/skill_presentation.csv）
        // 这里是切片 B2 「程序化特效」的唯一取数口：vfx_preset / vfx_color / vfx_scale 都在行里。
        // 本切片只提供字典与查询辅助，不在这里分发预设（Tier 1 特效留给 B2）。
        // ============================================================================================

        /// <summary>skill_id（已归一化为 `W01_A01` 口径） → 表现行。</summary>
        public static IReadOnlyDictionary<string, SkillPresentationRowV2> PresentationBySkillId
        {
            get { return SkillPresentationRuntime.Rows; }
        }

        /// <summary>按 `skill_id` 取表现行；新旧两种 id 口径（`W01_A01` / `W01_active_1`）都能命中。</summary>
        public static bool TryGetPresentation(string skillId, out SkillPresentationRowV2 row)
        {
            return SkillPresentationRuntime.TryGet(skillId, out row);
        }

        /// <summary>
        /// 把 `vfx_color`（`#RRGGBB`，容忍省略 `#`，大小写不敏感）解成不透明 <see cref="Color"/>；
        /// 空值 / 长度不对 / 非十六进制一律返回 <paramref name="fallback"/>，绝不把「写错颜色」变成黑屏特效。
        /// </summary>
        public static Color ParseHexColor(string vfxColor, Color fallback)
        {
            if (string.IsNullOrEmpty(vfxColor)) return fallback;
            string hex = vfxColor.Trim();
            if (hex.Length > 0 && hex[0] == '#') hex = hex.Substring(1);
            if (hex.Length != 6) return fallback;

            int r, g, b;
            if (!int.TryParse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)
                || !int.TryParse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)
                || !int.TryParse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
            {
                return fallback;
            }
            return new Color(r / 255f, g / 255f, b / 255f, 1f);
        }

        private static SoulSkillProfile Fallback(string soulId)
        {
            var p = new SoulSkillProfile();
            p.SoulId = soulId;
            p.Anim = new string[] { "unarmed_attack0", "unarmed_attack1", "unarmed_kick" };
            p.CastVfx = "fx_crit";
            p.HitVfx = "vfx_HitSparks";
            p.SigEffect = "";
            return p;
        }

        private static void Add(Dictionary<string, SoulSkillProfile> m, string id, string a0, string a1, string a2,
            string cast, string hit, string sig, float dmgMul, float radiusMul)
        {
            var p = new SoulSkillProfile();
            p.SoulId = id;
            p.Anim = new string[] { a0, a1, a2 };
            p.CastVfx = cast;
            p.HitVfx = hit;
            p.SigEffect = sig;
            p.DmgMul = dmgMul;
            p.RadiusMul = radiusMul;
            m[id] = p;
        }

        private static Dictionary<string, SoulSkillProfile> Build()
        {
            var m = new Dictionary<string, SoulSkillProfile>();
            // ---- 器武魂 ----
            Add(m, "W01", "swing_longsword0", "swing_longsword1", "swing_longsword2", "fx_crit", "vfx_HitSparks", "line", 1.05f, 1f);
            Add(m, "W02", "swing_axe0", "swing_axe1", "swing_axe2", "fx_crit", "vfx_HitSparks", "aoe", 1.1f, 1.1f);
            Add(m, "W03", "swing_hammer", "swing_sledge", "swing_hammer", "fx_dynamite_explosion", "vfx_sledge_hit", "nova", 1.15f, 1f);
            Add(m, "W04", "spear_poke", "spear_throw", "spear_poke", "fx_crit", "vfx_HitSparks", "line", 1.0f, 0.9f);
            Add(m, "W05", "atgeir_attack0", "atgeir_attack1", "atgeir_attack2", "fx_crit", "vfx_HitSparks", "nova", 1.05f, 1.1f);
            Add(m, "W06", "knife_stab0", "knife_stab1", "knife_stab2", "fx_backstab", "vfx_HitSparks", "dash", 1.0f, 1f);
            Add(m, "W07", "bow_fire", "bow_fire", "bow_fire", "vfx_bow_fire", "vfx_arrowhit", "line", 1.0f, 0.9f);
            Add(m, "W08", "crossbow_fire", "crossbow_fire", "reload_crossbow_done", "vfx_crossbow_blood_fire", "vfx_ProjectileHit", "line", 1.15f, 0.9f);
            Add(m, "W10", "staff_fireball0", "staff_thunder", "staff_frostorb", "fx_charred_firestaff_chargeup", "fx_fireball_staff_explosion", "burst", 1.1f, 1f);
            Add(m, "W11", "swing_hammer", "swing_hoe", "swing_hammer", "fx_StaffShield_Hit", "vfx_HitSparks", "shield", 0.9f, 1f);
            Add(m, "W12", "swing_hammer", "swing_sledge", "swing_hammer", "vfx_StaffShield", "vfx_HitSparks", "shield", 0.9f, 1f);
            Add(m, "W13", "dodge", "jump", "dodge", "fx_backstab", "vfx_HitSparks", "mobility", 0.9f, 1f);
            Add(m, "W15", "swing_pickaxe", "swing_pickaxe", "swing_pickaxe", "fx_crit", "vfx_RockHit", "nova", 1.1f, 1.1f);
            Add(m, "W16", "swing_hammer", "swing_hoe", "swing_hammer", "fx_Adrenaline1", "vfx_HitSparks", "support", 0.9f, 1f);
            Add(m, "W17", "swing_hoe", "swing_hoe", "swing_hoe", "vfx_HealthUpgrade", "vfx_HitSparks", "support", 0.9f, 1f);
            Add(m, "W18", "sword_secondary", "swing_hammer", "sword_secondary", "vfx_StaffShield", "vfx_HitSparks", "shield", 0.95f, 1f);
            Add(m, "W19", "greatsword0", "greatsword1", "greatsword2", "fx_crit", "vfx_HitSparks", "line", 1.25f, 1.1f);
            Add(m, "W20", "battleaxe_attack0", "battleaxe_attack1", "battleaxe_attack2", "fx_dynamite_explosion", "vfx_HitSparks", "nova", 1.25f, 1.15f);
            Add(m, "W21", "swing_sledge", "swing_sledge", "swing_hammer", "fx_dynamite_explosion", "vfx_sledge_hit", "nova", 1.3f, 1.15f);

            // ---- 兽武魂 ----
            Add(m, "B01", "unarmed_attack0", "unarmed_attack1", "unarmed_attack0", "fx_fenring_frost", "vfx_wolf_hit", "dash", 1.0f, 1f);
            Add(m, "B02", "unarmed_attack1", "unarmed_attack0", "unarmed_kick", "fx_crit", "vfx_bjorn_hit", "burst", 1.15f, 1.1f);
            Add(m, "B03", "unarmed_attack0", "unarmed_kick", "unarmed_attack0", "fx_crit", "vfx_boar_hit", "dash", 1.1f, 1f);
            Add(m, "B04", "unarmed_kick", "emote_cheer", "unarmed_kick", "vfx_HealthUpgrade", "vfx_deer_hit", "support", 0.9f, 1f);
            Add(m, "B05", "staff_fireball0", "emote_roar", "staff_fireball1", "fx_charred_firestaff_chargeup", "fx_fireball_staff_explosion", "line", 1.2f, 1.1f);
            Add(m, "B06", "spear_poke", "emote_challenge", "spear_poke", "vfx_serpent_attack_trigger", "vfx_serpent_attack_trigger", "nova", 1.1f, 1.1f);
            Add(m, "B07", "unarmed_attack1", "unarmed_kick", "unarmed_attack1", "fx_crit", "vfx_moose_hit", "dash", 1.15f, 1.05f);
            Add(m, "B08", "unarmed_attack1", "swing_sledge", "unarmed_kick", "fx_dynamite_explosion", "vfx_troll_attack_hit", "burst", 1.2f, 1.15f);
            Add(m, "B09", "unarmed_attack0", "knife_stab0", "unarmed_attack0", "fx_crit", "vfx_greydwarf_hit", "damage", 1f, 1f);
            Add(m, "B10", "knife_stab0", "staff_summon", "knife_stab1", "fx_summon_skeleton", "vfx_skeleton_hit", "chain", 1.05f, 1f);
            Add(m, "B11", "unarmed_attack1", "swing_sledge", "unarmed_attack1", "fx_crit", "vfx_stonegolem_attack_hit", "nova", 1.2f, 1.1f);
            Add(m, "B12", "knife_stab0", "knife_stab1", "knife_stab2", "fx_TickBloodHit", "fx_TickBloodHit", "chain", 1f, 1f);
            Add(m, "B13", "unarmed_attack0", "dodge", "unarmed_attack0", "fx_fenring_frost", "vfx_bat_hit", "dash", 1f, 1f);
            Add(m, "B14", "staff_frostorb", "staff_summon", "staff_frostorb", "fx_fenring_frost", "vfx_wraith_hit", "line", 1.1f, 1f);
            Add(m, "B15", "unarmed_attack0", "staff_fireball0", "unarmed_attack0", "fx_blobLava_explosion", "vfx_blob_hit", "nova", 1.1f, 1.15f);
            Add(m, "B16", "knife_stab0", "knife_stab1", "knife_stab2", "fx_fenring_frost", "vfx_seeker_melee_hit", "chain", 1.05f, 1f);
            Add(m, "B17", "swing_sledge", "unarmed_attack1", "swing_sledge", "fx_fenring_icenova", "vfx_frosttroll_hit", "nova", 1.25f, 1.15f);
            Add(m, "B18", "unarmed_attack0", "emote_roar", "unarmed_attack1", "fx_fenring_frost", "vfx_fenring_hurt", "dash", 1.15f, 1.05f);
            Add(m, "B19", "unarmed_attack1", "unarmed_kick", "unarmed_attack1", "fx_fenring_frost", "vfx_lox_hit", "dash", 1.2f, 1.1f);
            Add(m, "B20", "staff_fireball0", "emote_roar", "staff_fireball1", "fx_blobLava_explosion", "fx_blobLava_explosion", "nova", 1.2f, 1.15f);
            Add(m, "B21", "knife_stab0", "knife_stab1", "knife_stab0", "fx_TickBloodHit", "fx_TickBloodHit", "chain", 1f, 1f);
            Add(m, "B22", "swing_axe0", "crossbow_fire", "swing_axe1", "fx_Dverger_hit", "fx_Dverger_hit", "aoe", 1.05f, 1f);
            Add(m, "B23", "staff_fireball0", "emote_challenge", "spear_poke", "fx_BonemawSerpent_poisonbreath", "fx_BonemawSerpent_Spit_Hit", "line", 1.2f, 1.1f);
            Add(m, "B24", "swing_axe0", "emote_roar", "swing_axe1", "fx_crit", "vfx_foresttroll_hit", "burst", 1.15f, 1.1f);
            Add(m, "B25", "unarmed_attack1", "unarmed_attack0", "unarmed_kick", "fx_crit", "vfx_unbjorn_hit", "burst", 1.15f, 1.1f);
            Add(m, "B26", "knife_stab0", "unarmed_attack0", "knife_stab1", "fx_deathsquito_hit", "fx_deathsquito_hit", "chain", 1.05f, 1f);
            Add(m, "B27", "unarmed_attack1", "swing_sledge", "unarmed_attack1", "fx_crit", "vfx_RockHit", "nova", 1.2f, 1.1f);
            Add(m, "B28", "greatsword0", "emote_roar", "greatsword1", "fx_charred_hit", "fx_charred_hit", "line", 1.2f, 1.05f);

            // ---- Boss 兽武魂 ----
            Add(m, "S01", "unarmed_attack1", "emote_roar", "unarmed_kick", "fx_Lightning", "fx_Lightning", "dash", 1.3f, 1.1f);
            Add(m, "S02", "staff_summon", "emote_roar", "swing_hoe", "fx_greenroots_projectile_hit", "fx_greenroots_projectile_hit", "line", 1.25f, 1.15f);
            Add(m, "S03", "emote_roar", "unarmed_attack1", "staff_summon", "fx_unstablelavarock_explosion", "vfx_BonemassHit", "nova", 1.3f, 1.2f);
            Add(m, "S04", "staff_fireball0", "emote_roar", "staff_frostorb", "fx_fenring_icenova", "vfx_dragon_ice_hit", "line", 1.3f, 1.15f);
            Add(m, "S05", "emote_roar", "staff_fireball0", "swing_sledge", "fx_Fader_Roar", "fx_fader_meteor_hit", "nova", 1.35f, 1.2f);
            Add(m, "S06", "staff_summon", "emote_roar", "knife_stab0", "fx_vines_hit", "fx_vines_hit", "chain", 1.25f, 1.1f);
            Add(m, "S07", "staff_thunder", "emote_roar", "staff_fireball0", "fx_Lightning", "fx_JotunWitch_LightningBolt_Explosion", "line", 1.35f, 1.15f);
            Add(m, "S08", "emote_roar", "unarmed_attack1", "swing_sledge", "fx_frozenking_spikerain_summoning", "vfx_stonegolem_attack_hit", "nova", 1.35f, 1.25f);
            return m;
        }

        private static bool HasTrigger(Animator anim, string name)
        {
            try
            {
                var ps = anim.parameters;
                for (int i = 0; i < ps.Length; i++) if (ps[i].name == name) return true;
            }
            catch { }
            return false;
        }

        // 释放动作 + 施法特效
        // 只允许“小而干净”的特效作为施法特效，避免原版大型爆炸/冰雾糊满屏幕
        private static readonly string[] SmallVfx =
        {
            "fx_crit", "vfx_HitSparks", "fx_backstab", "fx_Adrenaline1",
            "vfx_Potion_health_medium", "fx_StaffShield_Hit", "vfx_FireballHit",
            "vfx_ice_hit", "fx_chainlightning_hit", "vfx_poisonarrow_hit",
            "fx_shield_start", "vfx_arrowhit", "vfx_clubhit", "vfx_sledge_hit"
        };

        private static bool IsSmallVfx(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            for (int i = 0; i < SmallVfx.Length; i++) if (SmallVfx[i] == name) return true;
            return false;
        }

        public static Color ElementColor(string eid)
        {
            switch (eid)
            {
                case "fire": return new Color(1f, 0.55f, 0.2f, 1f);
                case "frost": return new Color(0.6f, 0.85f, 1f, 1f);
                case "lightning": return new Color(1f, 0.9f, 0.35f, 1f);
                case "poison": return new Color(0.6f, 0.95f, 0.5f, 1f);
                case "blood": return new Color(0.95f, 0.35f, 0.45f, 1f);
                case "heal": return new Color(0.55f, 1f, 0.65f, 1f);
                case "shield": return new Color(0.7f, 0.85f, 1f, 1f);
            }
            return new Color(1f, 0.85f, 0.5f, 1f);
        }

        public static void PlayCast(Player player, SoulSkillProfile prof, int slot, string eid)
        {
            if (player == null || prof == null) return;
            // 27b A3（根因⑤）：试放抑制态下兑底也不打真玩家本体（动画+VFX 双抑制）；远程玩家/正式施放不受影响
            if (SkillChoreography.SuppressFor(player)) return;
            try
            {
                var anim = player.GetComponentInChildren<Animator>();
                if (anim != null)
                {
                    string trig = prof.AnimFor(slot);
                    if (!string.IsNullOrEmpty(trig) && HasTrigger(anim, trig))
                    {
                        anim.SetTrigger(trig);
                    }
                }
            }
            catch { }
            try
            {
                Vector3 pos = player.transform.position + player.transform.forward * 1.1f + Vector3.up * 1.2f;
                string vfx = IsSmallVfx(prof.CastVfx) ? prof.CastVfx : "vfx_HitSparks";
                if (eid == "fire") vfx = "vfx_FireballHit";
                else if (eid == "frost") vfx = "vfx_ice_hit";
                else if (eid == "lightning") vfx = "fx_chainlightning_hit";
                else if (eid == "poison") vfx = "vfx_poisonarrow_hit";
                SkillSystem.SpawnVfx(vfx, pos);
            }
            catch { }
        }

        // 按技能形状补一套更显眼的特效（直线轨迹 / 环形 nova / 突进残影 / 爆发）
        public static void SpawnShapeVfx(Player player, SoulSkillProfile prof, string eid, float radius)
        {
            if (player == null) return;
            Vector3 p = player.transform.position;
            Vector3 f = player.transform.forward;
            try
            {
                Color col = ElementColor(eid);
                if (eid == "line")
                {
                    for (int i = 0; i < 4; i++) SkillSystem.SpawnVfx("vfx_HitSparks", p + f * (2f + i * 2f) + Vector3.up * 1f);
                    DdNovaRing.Spawn(p + f * 4f, col, radius * 0.6f, 0.35f);
                }
                else if (eid == "nova")
                {
                    DdNovaRing.Spawn(p, col, radius, 0.45f);
                    SkillSystem.SpawnVfx("vfx_HitSparks", p + Vector3.up * 1f);
                }
                else if (eid == "dash")
                {
                    SkillSystem.SpawnVfx("fx_backstab", p + Vector3.up * 0.8f);
                    DdNovaRing.Spawn(p, col, radius * 0.7f, 0.35f);
                    SkillSystem.SpawnVfx("vfx_HitSparks", p + f * 3f + Vector3.up * 1f);
                }
                else if (eid == "burst")
                {
                    DdNovaRing.Spawn(p, col, radius, 0.4f);
                    SkillSystem.SpawnVfx("vfx_HitSparks", p + f * 1.5f + Vector3.up * 1f);
                }
                else if (eid == "chain")
                {
                    DdNovaRing.Spawn(p, col, radius * 0.5f, 0.3f);
                }
            }
            catch { }
        }

        // 命中/落点特效
        public static void PlayHit(Player player, SoulSkillProfile prof, string eid, Vector3 fallbackPos)
        {
            if (prof == null) return;
            try
            {
                Vector3 pos = fallbackPos;
                if (eid == "nova" || eid == "shield" || eid == "support")
                {
                    if (player != null) pos = player.transform.position + Vector3.up * 0.8f;
                }
                SkillSystem.SpawnVfxScaled(prof.HitVfx, pos, 0.85f);
            }
            catch { }
        }

        // ============================================================================================
        // M2 表现表驱动的招牌程序化特效引擎（vfx_preset / vfx_color / vfx_scale）
        // ============================================================================================

        public static string ResolveSkillId(SkillExecutionContext ctx)
        {
            if (ctx == null) return "";
            if (ctx.Plan != null && !string.IsNullOrEmpty(ctx.Plan.SkillId)) return ctx.Plan.SkillId;
            if (ctx.Resolved != null && !string.IsNullOrEmpty(ctx.Resolved.SkillId)) return ctx.Resolved.SkillId;
            if (ctx.Skill != null && !string.IsNullOrEmpty(ctx.Skill.SkillId)) return ctx.Skill.SkillId;
            return "";
        }

        /// <summary>
        /// 演出覆盖层文本的单一取源（M8-28 C04）：null soul / 未设覆盖层 → ""。
        /// 覆盖层音效与覆盖层表现的取数都走这里，禁止各调用点自行手抄 `soul.PresOverlayText` 的三元判空。
        /// </summary>
        public static string OverlayText(SoulState soul)
        {
            return soul != null ? soul.PresOverlayText : "";
        }

        /// <summary>
        /// ctx 版取源（仅本类内部用）：R2-A-r2 收 private —— 外部业务文件一律传 <c>OverlayText(soul)</c>，
        /// 双公开重载会让 <c>OverlayText(null)</c> 在调用点产生歧义（两个重载都可收 null）。
        /// </summary>
        private static string OverlayText(SkillExecutionContext ctx)
        {
            return ctx != null ? OverlayText(ctx.Soul) : "";
        }

        /// <summary>
        /// 按 skill_id + 覆盖层文本取「覆盖层优先、缺省回落基线 CSV」的施放表现行（返回永不 null，空行 = 无表现）。
        /// 覆盖层接入的单一真源：SkillPrimitiveRunner / SkillChoreography 均经此取数，不再各自手抄 Apply 口径。
        /// </summary>
        public static SkillPresentationRowV2 ResolvePresentation(string skillId, string overlayText)
        {
            SkillPresentationRowV2 row = null;
            if (!string.IsNullOrEmpty(skillId)) TryGetPresentation(skillId, out row);
            return PresentationOverlay.Apply(skillId, row, overlayText);
        }

        /// <summary>取施放表现行（覆盖层优先，缺省回落基线 CSV；返回永不 null，空行 = 无表现）。</summary>
        public static SkillPresentationRowV2 EffectivePresentation(SkillExecutionContext ctx, out string sid)
        {
            sid = ResolveSkillId(ctx);
            return ResolvePresentation(sid, OverlayText(ctx));
        }

        /// <summary>
        /// P2-7：预设名取值链**唯一真源**（preset 的取法只有这一条，禁第二份三元链）：
        /// <c>ctx.PresVfxOverride</c>（= plan.VfxPreset，P2-7 起主计划 = def.VfxPreset）→
        /// 表现行 <c>row.VfxPreset</c> → <see cref="InferPresetFromPlan"/>。
        /// 空 ctx/计划 ⇒ 空串（调用方按旧行为兜底）。返回已 trim + 小写。
        /// </summary>
        public static string ResolvePresetName(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Plan == null) return "";
            string sid;
            var row = EffectivePresentation(ctx, out sid);
            if (!string.IsNullOrEmpty(ctx.PresVfxOverride))
            {
                return ctx.PresVfxOverride.Trim().ToLowerInvariant();
            }
            if (!string.IsNullOrEmpty(row.VfxPreset))
            {
                return row.VfxPreset.Trim().ToLowerInvariant();
            }
            return InferPresetFromPlan(ctx.Plan);
        }

        /// <summary>
        /// 表现色四档（规格 presentation-fix-spec.md §5.4 裁决 D3）：
        /// ① 本次抽中元素（<c>plan.RolledElement</c>）⇒ 元素色，随机元素技严格跟随抽签；
        /// ② <c>def.vfx_color</c>；③ 表现行 <c>vfx_color</c>；④ 兜底 <c>ElementColor(ctx.Element)</c>。
        /// 档位顺序的唯一判据在 Core <see cref="SkillPresentationResolveRules.DecideVfxColor"/>（禁第二份三元链）。
        /// </summary>
        public static Color ResolvePresentationColor(SkillExecutionContext ctx)
        {
            Color fallback = SkillProjectiles.ElementColor(ctx != null ? ctx.Element : "");
            string sid;
            var row = EffectivePresentation(ctx, out sid);
            return ResolveVfxColor(ctx, row, fallback);
        }

        /// <summary>颜色判据的宿主壳（<paramref name="row"/> 由调用方先取好，避免同一条链取两遍行）。</summary>
        public static Color ResolveVfxColor(SkillExecutionContext ctx, SkillPresentationRowV2 row, Color fallback)
        {
            string rolled = ctx != null && ctx.Plan != null ? ctx.Plan.RolledElement : "";
            string defColor = ctx != null && ctx.Plan != null ? ctx.Plan.VfxColor : "";
            switch (SkillPresentationResolveRules.DecideVfxColor(rolled, defColor, row != null ? row.VfxColor : ""))
            {
                case PresentationColorSource.RolledElement:
                    return SkillProjectiles.ElementColor(rolled);
                case PresentationColorSource.Def:
                    return ParseHexColor(defColor, fallback);
                case PresentationColorSource.Row:
                    return ParseHexColor(row.VfxColor, fallback);
                default:
                    return fallback;
            }
        }

        /// <summary>表现缩放：def（作者非中性值）→ 表现行 → 1；判据单源 <see cref="SkillPresentationResolveRules.ResolveVfxScale"/>。</summary>
        public static float ResolvePresentationScale(SkillExecutionContext ctx)
        {
            string sid;
            var row = EffectivePresentation(ctx, out sid);
            return ResolvePresentationScale(ctx, row);
        }

        /// <inheritdoc cref="ResolvePresentationScale(SkillExecutionContext)"/>
        public static float ResolvePresentationScale(SkillExecutionContext ctx, SkillPresentationRowV2 row)
        {
            float defScale = ctx != null && ctx.Plan != null ? ctx.Plan.VfxScale : 0f;
            return SkillPresentationResolveRules.ResolveVfxScale(defScale, row != null ? row.VfxScale : 0f);
        }

        public static void SpawnPresentationVfx(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Caster == null || ctx.Plan == null) return;
            // 27b A3（根因⑤）：试放抑制态下不打真玩家本体 VFX（含引导技 BeginPrimitiveChannel 直调路径）
            if (SkillChoreography.SuppressFor(ctx.Caster)) return;
            try
            {
                string sid;
                var row = EffectivePresentation(ctx, out sid);

                // G41 层 2（12 单 d 片）+ P2-7：真身态变体的本地 vfx 覆盖优先（schema §6 S8）——
                // 取值链抽成单一函数 ResolvePresetName（禁第二份）：PresVfxOverride（= plan.VfxPreset，P2-7 起
                // 主计划 = def 值）→ 表现行 row.VfxPreset → InferPresetFromPlan。
                string preset = ResolvePresetName(ctx);
                // 元素词单一入口（颜色兑底与自身法阵闪的元素徽章/纹层共用）：ctx.Element 优先，空走推断。
                string element = !string.IsNullOrEmpty(ctx.Element) ? ctx.Element : InferElementFromPlan(ctx.Plan);
                Color fallbackColor = SkillProjectiles.ElementColor(element);
                // 颜色/缩放与 ResolvePresentation* 同一份判据（禁第二份三元链），只是兜底色更宽（属性推断）
                Color color = ResolveVfxColor(ctx, row, fallbackColor);
                float scale = ResolvePresentationScale(ctx, row);

                TargetingPlan t = ctx.Plan.Targeting;
                DeliveryPlan d = ctx.Plan.Delivery;
                float mul = Mathf.Max(0.1f, ctx.RadiusMultiplier);
                float radius = (t.Radius > 0f ? t.Radius : (d.Radius > 0f ? d.Radius : (t.Range > 0f ? t.Range : 4.5f))) * mul;
                float length = (t.Length > 0f ? t.Length : (t.Range > 0f ? t.Range : (d.Distance > 0f ? d.Distance : 10f))) * mul;
                float angle = t.Angle > 0f ? t.Angle : 80f;

                Vector3 impactPos = ctx.Origin;
                if (t.Kind == SkillTargeting.EnemyCirclePoint || t.Kind == SkillTargeting.WorldTerrain)
                {
                    impactPos = ctx.Selection != null && ctx.Selection.IsSphereQuery ? ctx.Selection.SphereCenter : ctx.AimPoint;
                }
                else if (t.Kind == SkillTargeting.EnemyFrontSingle && ctx.Selection != null && ctx.Selection.EnemyCharacters.Count > 0)
                {
                    impactPos = ctx.Selection.EnemyCharacters[0].transform.position;
                }

                bool directionalLine = t.Kind == SkillTargeting.EnemyLine || t.Kind == SkillTargeting.EnemyFrontSingle;
                bool hasObstacleHook = ctx.Plan.SpecialHandler == SkillSpecialHandler.SpawnObstacle;
                string wid = !string.IsNullOrEmpty(ctx.Plan.WuhunId) ? ctx.Plan.WuhunId : (ctx.Soul != null ? ctx.Soul.SoulId : "");

                // m10 龙母演出对齐波 片 2：真身 S04 冰霜龙母吐息 = 原版冰雾 + 原版吐息音效（生成在龙口）。
                // 门控硬要求：只看**施法者 soulId**（借用行的 wuhun_id 恒为原行武魂，按 plan.WuhunId 门控会误伤
                // 借行武魂；m16 之前 S08 曾借 S04_A04，该借行关系已退役，判据不变）+ 只认 cone 预设；
                // 判据与资产名单源在 DragonBreathFxRules。
                // 位置：放在 SpawnPresetVfx 之前 ⇒ 一「喷」就起雾；程序化扇形与火花照旧（AoE 可读性零回归）。
                string casterSoulId = ctx.Soul != null ? ctx.Soul.SoulId : "";
                if (DragonBreathFxRules.ShouldPlayBreath(casterSoulId, preset))
                {
                    DdDragonBreathFx.Play(ctx.Caster, ctx.Forward);
                }

                // m14 S01 赤血灵鹿演出对齐波 片 2：真身 S01 的「冲撞 / 践踏」接**原版** Eikthyr 演出
                // （fx_eikthyr_forwardshockwave / fx_eikthyr_stomp，范式 C，生成链在 src/EikthyrFx.cs）。
                // 门控三段单源在 EikthyrFxRules.ResolveFxKind：① 施法者 soulId == S01（不是 plan.WuhunId，
                // 借行武魂不沾光）② 技能行（A01 冲撞 / A09 践踏近似，按行 id 而非软标签预设）
                // ③ 真身怪物技施放中 —— 这一段挡的是 S01 雷电齐射：机制位借的正是 S01_A09 这张伤害计划，
                //    落雷逐点 Execute 会再进本函数一次，那里必须不上跺地。
                // 三段判定与「该读哪个真身标记」都在 DdEikthyrFx.PlayForSkill 里——**本文件不许引用第 0 层输入类**
                // （双口径铁律的结构锁在 tests/SkillTrueBodyVariantWiringTests 的层 2 那一条，明令禁止）。
                // 位置：同吐息一样放在 SpawnPresetVfx 之前（先起原版波纹，再叠可读性程序化特效，零回归）。
                DdEikthyrFx.PlayForSkill(casterSoulId, sid, impactPos, ctx.Forward);

                // m14 S02 古树长老演出对齐：真身期「践踏」接**原版**资产（vfx_gdking_stomp /
                // sfx_gdking_footstep / sfx_gdking_rock_destroyed）。
                // 门控三键全部在 Core `ElderSkillFxRules` 判完（施法者 soulId × 技能行 id × 真身期），
                // 宿主层不自己拼条件。位置：与 m10 吐息同段（SpawnPresetVfx 之前）——
                // 程序化特效照旧叠加，AoE 可读性零回归；普通形态（trueBodyActive=false）一个音都不发。
                // 咆哮（sfx_gdking_scream）已按合并协调搬进通用 BossRoarRules 技能行表（S02|S02_A07 行），
                // 由下方 BossRoarRuntime.PlaySkillRow 统一消费，本段不再另挂（禁同语义两处各写）。
                //
                // ⚠ 真身期口径走**层 2 口径**（SkillTrueBodyState → TrueBodyUntil 窗口），不是
                // `TrueBodyInput.IsActive`（第 0 层专用：真身窗口 ∧ 本魂有怪物技映射，器/辅助恒 false）——
                // 双口径铁律见 `tests/SkillTrueBodyVariantWiringTests.LayerTwo_Code_ReadsNoTrueBodyInput`。
                bool trueBodyActive = SkillTrueBodyState.IsActive(ctx.Soul);
                if (ElderSkillFxRules.ShouldPlayStomp(casterSoulId, sid, trueBodyActive))
                {
                    DdElderSkillFx.PlayStomp(ctx.Caster);
                }

                // m14 S05 亚格鲁斯「咆哮」演出对齐（合并协调：已统一进通用咆哮表 BossRoarRules/BossRoarRuntime，
                // 原 BossTauntFxRules 已删，禁同语义两处各写）。CSV 技能行触发路径：原版 GoblinKing_Taunt 是
                // type=None、damages=0 的纯咆哮（无视觉 prefab），整招演出只有一条 sfx_goblinking_taunt；
                // 真身里承担咆哮语义的是右键 S05_A07（anim_spec=emote_roar）。门控（真身态 ∧ 施法者 soulId ∧ skillId）
                // 全在 Core 单一谓词 BossRoarRules.RoarSfxFor，资产名单/抬高量/寿命全 Core 常量，宿主只递真身态布尔值
                // （G41 层 2 口径 SkillTrueBodyState.IsActive，禁引第 0 层输入类）。只在真身期播，出真身零变化。
                // 位置：与吐息/Eikthyr 同层，SpawnPresetVfx 之前 ⇒ 一开口就有 roar；程序化演出零回归。
                BossRoarRuntime.PlaySkillRow(ctx.Caster, casterSoulId, ctx.Plan.SkillId, SkillTrueBodyState.IsActive(ctx.Soul));

                // A03 止血（2026-12-17 尘拍板 · 方案乙）：cone/shield 几何分支的门控输入（目标形状 + 实际命中的
                // 表现行 key）。只透传给 SpawnPresetVfx 的两个 case 体判断；本层不提前 return ⇒ 下方范围余留圈照常。
                string presentationKey = PresentationVfxGateRules.ResolvePresentationKey(sid, SkillPresentationRuntime.Rows.ContainsKey);
                // 领域/陷阱（PersistentZone）已有常驻法阵（DdPersistentZone / ZoneCircleVfx）承担范围显示，
                // 这里再调 SpawnPresetVfx 会多出一枚「即闪 1.7s 后消失」的预设法阵（尘实机反馈：多闪一个法阵）。
                // 只跳预设闪；引导等其余投送形态与上方原版演出段一律照旧。
                if (d.Kind != SkillDelivery.PersistentZone)
                {
                    SpawnPresetVfx(ctx.Caster, preset, color, scale, ctx.Origin, ctx.Forward, impactPos, radius, angle, length, wid, directionalLine, hasObstacleHook, t.Kind, presentationKey, element);
                }
                // 旧线框余留（DdRangeLingerVfx.SpawnFor）已停用（尘拍板去掉）：瞬时范围显示由法阵即闪（InstantRangeVfx）/
                // 立体范围特效（RangeVolumeVfx）承担；禁止回加无条件余留线框调用（源码锁釘负向）。
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulSkillFx] SpawnPresentationVfx failed: " + e.Message);
                }
            }
        }

        public static void SpawnPresetVfx(
            Player caster,
            string preset,
            Color color,
            float scale,
            Vector3 origin,
            Vector3 forward,
            Vector3 impactPos,
            float radius,
            float angle,
            float length,
            string wuhunId,
            bool directionalLine = false,
            bool hasObstacleHook = false,
            SkillTargeting targeting = SkillTargeting.None,
            string presentationKey = "",
            string element = "")
        {
            if (caster == null) return;
            Vector3 fwd = forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = caster.transform.forward;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();

            string p = PresentationPresetShapes.NormalizePreset(preset);
            float s = Mathf.Clamp(scale, 0.5f, 2.5f);

            // 真特例（门控 / 侧向 / 多圆）保留；其余全部按 Core 形状映射表走统一入口（Stage E2）。
            if (p == "cone" && !PresentationVfxGateRules.ShouldDrawCone(presentationKey, targeting)) return;
            if (p == "shield" && !PresentationVfxGateRules.ShouldDrawShield(presentationKey, targeting)) return;

            switch (p)
            {
                case "chain":
                    SpawnPresetChain(origin, fwd, impactPos, radius, s, color);
                    return;
                case "wall":
                    SpawnPresetWall(origin, fwd, impactPos, s, hasObstacleHook, color);
                    return;
                case "beam":
                    SpawnPresetBeam(origin, fwd, impactPos, radius, length, s, directionalLine, color);
                    return;
            }

            // 一种形状只一个统一入口（圆 / 线 / 扇），参数换算单源在下方小工具函数。
            PresetShapeKind shape = PresentationPresetShapes.ShapeOf(p) ?? PresetShapeKind.Circle;
            if (shape == PresetShapeKind.Cone)
            {
                SpawnPresetConeFlash(origin, fwd, radius, angle, s, color);
            }
            else if (shape == PresetShapeKind.Line)
            {
                SpawnPresetLineFlash(origin, fwd, length, s, color);
            }
            else if (shape == PresetShapeKind.SelfCircle)
            {
                // 【2026-12-22 尘拍板·去自身法阵闪】support 预设不再生成任何地面法阵（与脚底常驻魂环撞位置）：
                // 枚举/映射/skeleton_self 资源与低层 InstantRangeVfx.SpawnSelfCircleFlash 入口保留，本分支零特效；
                // support 的施放反应交由既有魂环浮起演出（SpiritRingFloat.OnSkillCast）承担。
                return;
            }
            else
            {
                SpawnPresetCircleFlash(impactPos, radius, s, color);
            }
        }

        public static void SpawnChainArc(Vector3 fromPos, Vector3 toPos, Color color, float duration = 0.35f)
        {
            DdChainArcVfx.Spawn(fromPos, toPos, color, duration);
        }

        // ---- Stage E2：统一形状入口与参数换算（圆/线/扇各一处；特例走上方小 switch/门控） ----

        private static void SpawnPresetCircleFlash(Vector3 center, float radius, float s, Color color)
        {
            InstantRangeVfx.SpawnCircleFlash(center, PresetCircleRadius(radius, s), color);
        }

        private static void SpawnPresetLineFlash(Vector3 origin, Vector3 fwd, float length, float s, Color color)
        {
            InstantRangeVfx.SpawnLineFlash(origin, fwd, PresetLineLength(length), PresetLineWidth(s), color);
        }

        private static void SpawnPresetConeFlash(Vector3 origin, Vector3 fwd, float radius, float angle, float s, Color color)
        {
            InstantRangeVfx.SpawnConeFlash(origin, fwd, PresetConeRadius(radius, s), PresetConeAngle(angle), color);
        }

        private static float PresetCircleRadius(float radius, float s)
        {
            return Mathf.Clamp(radius, 2.4f, 10f) * (0.85f + 0.15f * s);
        }

        private static float PresetLineLength(float length)
        {
            return Mathf.Clamp(length, 4f, 16f);
        }

        private static float PresetLineWidth(float s)
        {
            return Mathf.Clamp(0.45f * s, 0.25f, 1.2f);
        }

        private static float PresetConeRadius(float radius, float s)
        {
            return Mathf.Clamp(radius, 3.2f, 8.5f) * (0.75f + 0.25f * s);
        }

        private static float PresetConeAngle(float angle)
        {
            return angle > 5f ? angle : 80f;
        }

        private static void SpawnPresetChain(Vector3 origin, Vector3 fwd, Vector3 impactPos, float radius, float s, Color color)
        {
            Vector3 arcEnd = Vector3.Distance(impactPos, origin) > 0.6f
                ? impactPos + Vector3.up * 1.1f
                : origin + fwd * Mathf.Clamp(radius, 4f, 9f) + Vector3.up * 1.1f;
            Vector3 arcStart = origin + Vector3.up * 1.2f;
            for (int i = 0; i < 3; i++)
            {
                Vector3 pos = Vector3.Lerp(arcStart, arcEnd, i / 2f);
                pos.y = origin.y;
                InstantRangeVfx.SpawnCircleFlash(pos, (2.4f - 0.8f * i) * s, color);
            }
        }

        private static void SpawnPresetWall(Vector3 origin, Vector3 fwd, Vector3 impactPos, float s, bool hasObstacleHook, Color color)
        {
            Vector3 wallPos = Vector3.Distance(impactPos, origin) > 0.5f ? impactPos : (origin + fwd * 3.5f);
            Vector3 wallDir = new Vector3(-fwd.z, 0f, fwd.x);
            float wallLength = (hasObstacleHook ? 3.2f : 2.8f) * s;
            InstantRangeVfx.SpawnLineFlash(wallPos, wallDir, wallLength, 1.2f * s, color);
        }

        private static void SpawnPresetBeam(Vector3 origin, Vector3 fwd, Vector3 impactPos, float radius, float length, float s, bool directionalLine, Color color)
        {
            if (directionalLine)
            {
                InstantRangeVfx.SpawnLineFlash(origin, fwd, Mathf.Clamp(length, 8f, 18f), 0.38f * s, color);
            }
            else
            {
                InstantRangeVfx.SpawnCircleFlash(impactPos, Mathf.Clamp(radius * 0.75f, 2.5f, 7f), color);
            }
        }

        private static Color BrightenColor(Color c)
        {
            return new Color(Mathf.Min(1f, c.r + 0.25f), Mathf.Min(1f, c.g + 0.25f), Mathf.Min(1f, c.b + 0.25f), c.a);
        }

        private static string InferPresetFromPlan(SkillPrimitivePlan plan)
        {
            if (plan == null) return "nova";
            if (plan.SpecialHandler == SkillSpecialHandler.ConjureFood) return "food";
            if (plan.SpecialHandler == SkillSpecialHandler.SpawnObstacle) return "wall";
            // 模块组装化批 B5b：`orbit_weapon_volley` 已硬退役 ⇒ “orbit” 预设不再由钩子选出
            // （万剑归宗的环绕视觉由 guide_orbit 通用生成器自己负责，不经过本启发式）。
            // 注意：**禁止**改成 “Projectile ⇒ orbit”——那会把全库数百张普通弹道技的表现一起换掉。
            if (plan.Delivery.Kind == SkillDelivery.PersistentZone) return plan.Delivery.TriggerOnEnter ? "trap" : "zone";
            if (plan.Delivery.Kind == SkillDelivery.DashMove) return "dash";
            if (plan.Delivery.Kind == SkillDelivery.ChainJump) return "chain";
            if (plan.Targeting.Kind == SkillTargeting.EnemyCone) return "cone";
            if (plan.Targeting.Kind == SkillTargeting.EnemyLine) return "line";
            if (plan.HasPayload(SkillPayloadKind.HealResource)) return "heal";
            return "nova";
        }

        // 元素推断单一入口（Slice 3 公开化：原 private，审察 B2 要求 DdPersistentZone 法阵徽章复用同一条链，
        // 禁写第二/第三份推断——颜色兜底与法阵元素都走这里）。
        public static string InferElementFromPlan(SkillPrimitivePlan plan)
        {
            if (plan == null || plan.Payloads == null) return "";
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                var p = plan.Payloads[i];
                if (p != null && (p.Kind == SkillPayloadKind.Damage || p.Kind == SkillPayloadKind.Dot) && p.HasDamageType)
                {
                    return SkillDamageTypeVocabulary.ToWire(p.DamageType);
                }
            }
            return "";
        }
    }

    // ============================================================================================
    // m10 龙母演出对齐波 片 2：真身 S04 冰霜龙母吐息 —— 原版冰雾 + 原版吐息音效
    // ============================================================================================

    /// <summary>
    /// 把**原版** <c>vfx_dragon_coldbreath</c> 的视觉子树在真身克隆体的口部生成，并播原版
    /// <c>sfx_dragon_coldbreath_start</c> / <c>sfx_dragon_coldbreath_trailon</c>。
    ///
    /// 三条纪律（都在本类里守）：
    /// <list type="number">
    /// <item><b>只实例化、不改原版资产</b>：prefab 从 <c>ZNetScene.GetPrefab</c> 现取，实例化后只在实例上工作。</item>
    /// <item><b>非激活 staging 里剥离联网/限时/震屏组件</b>（范式照 <c>BeastTrueFormAnim.PrepareClone</c>）：
    ///   <c>DestroyImmediate</c> 在非激活态同步生效，于是激活时：ZNetView 不会建 ZDO（零新 ZDO）、
    ///   TimedDestruction 不会与我们的存活秒数打架、CamShaker 不会震屏（尘拍板）。</item>
    /// <item><b>粒子留世界自然消散</b>：原版粒子是 World 模拟空间，激活那一刻在口部开始发射，之后按自身寿命
    ///   （4~15s）飘散；实例本身在 <see cref="DragonBreathFxRules.BreathVisualLifetimeSeconds"/> 后回收。</item>
    /// </list>
    /// 时序是**简化口径**：吐息触发瞬间生成视觉 + 同时起手音与持续音，不按原版 2.92s 包络驱动
    /// （mod 吐息是 0.42s 瞬时 cone，包络对齐属观感二段）。
    /// </summary>
    internal static class DdDragonBreathFx
    {
        // 缺失 prefab 告警去重（照 SkillPrimitiveComponents 的 s_missingVanillaPrefab 口径）：同名字只喊一次
        private static readonly HashSet<string> s_missingPrefab = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 生成整场吐息演出（视觉 + 两个音效）。门控**不在这里**——调用点必须已过
        /// <see cref="DragonBreathFxRules.ShouldPlayBreath"/>；本方法只负责「锚点 → 实例化 → 激活」。
        /// 非真身（没有活跃真身克隆体）直接不说话：没有龙口就不喷冰雾，旧观感逐字节不变。
        /// </summary>
        public static void Play(Player caster, Vector3 forward)
        {
            if (caster == null) return;
            try
            {
                Vector3 mouth;
                if (!BeastMorph.TryGetTrueFormMouthPoint(caster, out mouth)) return;

                // 水平朝向 = 单源助手（三审 S5：与口部包围盒兜底共用一份拍平/退化回落口径）
                Vector3 fwd = DdHorizontalAim.Flatten(forward, caster.transform.forward);

                // 音效 prefab 的音量/音高/空间化一律保留原版作者设定——不照 SkillSounds.PlayPrefab 覆写成表值，
                // 这条演出要的就是原版龙口听感（CamShaker 已在剥离名单里，不会震屏）。
                SpawnStaged(DragonBreathFxRules.BreathVfxPrefab, mouth, fwd, DragonBreathFxRules.BreathVisualLifetimeSeconds);
                SpawnStaged(DragonBreathFxRules.BreathStartSfxPrefab, mouth, fwd, DragonBreathFxRules.BreathStartSfxSeconds);
                SpawnStaged(DragonBreathFxRules.BreathTrailSfxPrefab, mouth, fwd, DragonBreathFxRules.BreathTrailSfxSeconds);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[DragonBreath] 原版吐息演出生成失败: " + e.Message);
                }
            }
        }

        /// <summary>
        /// 「非激活 staging 实例化 → 剥离 → 定位 → 激活」四步走；一个 prefab 一份实例，存活到
        /// <paramref name="lifetimeSeconds"/> 后由统一安全销毁收尾。
        /// </summary>
        private static void SpawnStaged(string prefabName, Vector3 pos, Vector3 forward, float lifetimeSeconds)
        {
            if (string.IsNullOrEmpty(prefabName)) return;
            try
            {
                var scene = ZNetScene.instance;
                if (scene == null) return;
                // 取不到就诚实报一次名字（不静默吞）：本片演出跳过，其余观感零变化
                GameObject prefab = scene.GetPrefab(prefabName);
                if (prefab == null)
                {
                    if (s_missingPrefab.Add(prefabName) && DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[DragonBreath] 本版本取不到 prefab: " + prefabName + "（本片演出跳过）");
                    }
                    return;
                }

                // ① 非激活 staging：挂起 Awake/OnEnable，剥离才有意义（激活前组件必须物理不存在）
                GameObject staging = new GameObject("dd_dragonbreath_staging");
                staging.SetActive(false);
                try
                {
                    var go = UnityEngine.Object.Instantiate(prefab, staging.transform);
                    if (go == null) return;
                    go.name = "dd_dragonbreath_" + prefabName;

                    // ② 剥离联网/限时/震屏组件（名单单源 DragonBreathFxRules；staging 非激活 ⇒ DestroyImmediate 安全）
                    StripPlayerSideComponents(go);

                    // ③ 定位到龙口（朝向 = 施法者水平朝向）：粒子是 World 空间，激活那一刻的口部坐标就是发射原点
                    go.transform.position = pos;
                    go.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);

                    // ④ 脱离 staging 的那一刻 activeInHierarchy 变真 ⇒ Awake/ZSFX 起播/粒子 playOnAwake 同时生效
                    go.transform.SetParent(null, true);
                    // 存活秒数到期走统一安全销毁（无 ZNetView 时即普通 Destroy；有 ZDO 也不会留僵尸）
                    ZNetDestroyUtil.ScheduleDestroy(go, lifetimeSeconds);
                }
                finally
                {
                    // 绝不泄漏 staging（子物件已在 ④ 脱离，销毁父节点不会连带带走演出实例）
                    if (staging != null) UnityEngine.Object.Destroy(staging);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[DragonBreath] prefab '" + prefabName + "' 生成失败: " + e.Message);
                }
            }
        }

        // 剥离名单消费点：只按类型名（单源在 DragonBreathFxRules）逐个子物件同步销毁。
        private static void StripPlayerSideComponents(GameObject go)
        {
            if (go == null) return;
            var comps = go.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                var c = comps[i];
                if (c == null) continue;
                if (!DragonBreathFxRules.ShouldStripComponent(c.GetType().Name)) continue;
                c.enabled = false;
                UnityEngine.Object.DestroyImmediate(c);
            }
        }
    }

    /// <summary>
    /// 水平朝向单源（m10 片 2.5 三审 S5 收敛）：把任意朝向拍平到 XZ 平面，退化时回落到
    /// <paramref name="fallbackForward"/> 的水平分量，再退化就落到 +Z，最后 Normalize。
    ///
    /// 两个消费点此前各抄一份这 6 行（改一处漏一处的典型）：
    /// ① 真身吐息冰雾的朝向（<see cref="DdDragonBreathFx.Play"/>，回落源 = 施法者 forward）；
    /// ② 口部锚点全落空时的包围盒近似点方向（<c>BeastMorph.TryFallbackMouthPoint</c>，回落源 = 克隆体 forward）。
    /// 返回长度恒为 1（除非 NaN 输入——NaN 会走到 +Z 分支，与旧内联实现同口径）。
    /// </summary>
    internal static class DdHorizontalAim
    {
        /// <summary>拍平后长度平方低于此值视为退化（与旧内联实现的 <c>1e-4f</c> 逐位一致）。</summary>
        public const float MinSqrMagnitude = 1e-4f;

        /// <summary>拍平 → 退化回落 → 再退化用 +Z → 归一，四步单源。</summary>
        public static Vector3 Flatten(Vector3 forward, Vector3 fallbackForward)
        {
            Vector3 fwd = new Vector3(forward.x, 0f, forward.z);
            if (fwd.sqrMagnitude < MinSqrMagnitude)
            {
                fwd = new Vector3(fallbackForward.x, 0f, fallbackForward.z);
            }
            if (fwd.sqrMagnitude < MinSqrMagnitude) fwd = Vector3.forward;
            fwd.Normalize();
            return fwd;
        }
    }

    // ============================================================================================
    // 轻量程序化 VFX 驱动组件（均在 OnDestroy 自动释放实例 Material，防止内存/GPU 泄漏）
    // ============================================================================================
    public sealed class DdSealVfx : MonoBehaviour
    {
        private Material _mat;
        private Color _color;
        private float _targetScale;
        private float _duration;
        private float _t0;

        public static void Spawn(Vector3 pos, Color color, float radius, float duration)
        {
            var go = new GameObject("dd_vfx_seal");
            go.transform.position = pos + Vector3.up * 0.06f;

            var mat = ProcAssets.GetRangeWireMaterial(color);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = ProcAssets.GetOrCreateSealMesh();
            var mr = go.AddComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;

            var c = go.AddComponent<DdSealVfx>();
            c._mat = mat;
            c._color = color;
            c._targetScale = Mathf.Max(1f, radius);
            c._duration = Mathf.Max(0.25f, duration);
            c._t0 = Time.time;
            go.transform.localScale = Vector3.one * (c._targetScale * 0.35f);
        }

        void Update()
        {
            float t = (Time.time - _t0) / _duration;
            if (t >= 1f) { Destroy(gameObject); return; }

            float grow = Mathf.SmoothStep(0.35f, 1.0f, Mathf.Clamp01(t / 0.25f));
            transform.localScale = Vector3.one * (_targetScale * grow);
            transform.Rotate(0f, 55f * Time.deltaTime, 0f, Space.Self);

            if (_mat != null)
            {
                Color c = _color;
                c.a = t < 0.7f ? 0.92f : Mathf.Lerp(0.92f, 0f, (t - 0.7f) / 0.3f);
                ProcAssets.SetMaterialColor(_mat, c);
            }
        }

        void OnDestroy()
        {
            if (_mat != null) { Destroy(_mat); _mat = null; }
        }
    }

    public sealed class DdBeamVfx : MonoBehaviour
    {
        private Material _outerMat;
        private Material _coreMat;
        private Color _color;
        private float _length;
        private float _radius;
        private float _duration;
        private float _t0;

        public static void Spawn(Vector3 start, Vector3 dir, float length, float radius, Color color, float duration)
        {
            Vector3 d = dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward;
            var go = new GameObject("dd_vfx_beam");
            go.transform.position = start;
            go.transform.rotation = Quaternion.LookRotation(d, Vector3.up);

            Mesh beamMesh = ProcAssets.GetOrCreateBeamMesh();
            Material outerMat = ProcAssets.GetRangeWireMaterial(color);
            Color coreColor = new Color(Mathf.Min(1f, color.r + 0.4f), Mathf.Min(1f, color.g + 0.4f), Mathf.Min(1f, color.b + 0.4f), 1f);
            Material coreMat = ProcAssets.GetRangeWireMaterial(coreColor);

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = beamMesh;
            var mr = go.AddComponent<MeshRenderer>();
            if (outerMat != null) mr.sharedMaterial = outerMat;

            var coreGo = new GameObject("core");
            coreGo.transform.SetParent(go.transform, false);
            coreGo.transform.localScale = new Vector3(0.45f, 0.45f, 1f);
            var cmf = coreGo.AddComponent<MeshFilter>();
            cmf.sharedMesh = beamMesh;
            var cmr = coreGo.AddComponent<MeshRenderer>();
            if (coreMat != null) cmr.sharedMaterial = coreMat;

            var c = go.AddComponent<DdBeamVfx>();
            c._outerMat = outerMat;
            c._coreMat = coreMat;
            c._color = color;
            c._length = Mathf.Max(1f, length);
            c._radius = Mathf.Max(0.15f, radius);
            c._duration = Mathf.Max(0.15f, duration);
            c._t0 = Time.time;
            go.transform.localScale = new Vector3(c._radius, c._radius, c._length * 0.25f);
        }

        void Update()
        {
            float t = (Time.time - _t0) / _duration;
            if (t >= 1f) { Destroy(gameObject); return; }

            float zScale = Mathf.Lerp(_length * 0.25f, _length, Mathf.Clamp01(t / 0.18f));
            float radial = _radius * (t < 0.25f ? Mathf.Lerp(0.6f, 1.25f, t / 0.25f) : Mathf.Lerp(1.25f, 0.15f, (t - 0.25f) / 0.75f));
            transform.localScale = new Vector3(radial, radial, zScale);

            float alpha = Mathf.Lerp(1f, 0f, t);
            Color oc = _color; oc.a = alpha * 0.85f;
            Color cc = Color.Lerp(_color, Color.white, 0.55f); cc.a = alpha;
            ProcAssets.SetMaterialColor(_outerMat, oc);
            ProcAssets.SetMaterialColor(_coreMat, cc);
        }

        void OnDestroy()
        {
            if (_outerMat != null) { Destroy(_outerMat); _outerMat = null; }
            if (_coreMat != null) { Destroy(_coreMat); _coreMat = null; }
        }
    }

    public sealed class DdSpikeWallVfx : MonoBehaviour
    {
        private Material _mat;
        private Color _color;
        private float _scale;
        private float _duration;
        private float _t0;

        public static void Spawn(Vector3 pos, Vector3 forward, Color color, float scale, float duration)
        {
            Vector3 fwd = new Vector3(forward.x, 0f, forward.z);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            var go = new GameObject("dd_vfx_wall");
            go.transform.position = pos;
            go.transform.rotation = Quaternion.LookRotation(fwd.normalized, Vector3.up);

            var mat = ProcAssets.GetRangeWireMaterial(color);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = ProcAssets.GetOrCreateWallSpikeClusterMesh();
            var mr = go.AddComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;

            var c = go.AddComponent<DdSpikeWallVfx>();
            c._mat = mat;
            c._color = color;
            c._scale = Mathf.Max(0.5f, scale);
            c._duration = Mathf.Max(0.25f, duration);
            c._t0 = Time.time;
            go.transform.localScale = new Vector3(c._scale * 1.15f, 0.05f, c._scale);
        }

        void Update()
        {
            float t = (Time.time - _t0) / _duration;
            if (t >= 1f) { Destroy(gameObject); return; }

            float y = t < 0.18f
                ? Mathf.Lerp(0.05f, 2.3f * _scale, t / 0.18f)
                : (t < 0.72f ? 2.3f * _scale : Mathf.Lerp(2.3f * _scale, 0.05f, (t - 0.72f) / 0.28f));
            transform.localScale = new Vector3(_scale * 1.15f, y, _scale);

            if (_mat != null)
            {
                Color c = _color;
                c.a = t < 0.72f ? 0.92f : Mathf.Lerp(0.92f, 0f, (t - 0.72f) / 0.28f);
                ProcAssets.SetMaterialColor(_mat, c);
            }
        }

        void OnDestroy()
        {
            if (_mat != null) { Destroy(_mat); _mat = null; }
        }
    }

    public sealed class DdConeSweepVfx : MonoBehaviour
    {
        private Material _mat;
        private Color _color;
        private float _radius;
        private float _duration;
        private float _t0;

        public static void Spawn(Vector3 pos, Vector3 forward, float angleDeg, float radius, Color color, float duration)
        {
            Vector3 fwd = new Vector3(forward.x, 0f, forward.z);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            var go = new GameObject("dd_vfx_cone");
            go.transform.position = pos;
            go.transform.rotation = Quaternion.LookRotation(fwd.normalized, Vector3.up);

            var mat = ProcAssets.GetRangeWireMaterial(color);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = ProcAssets.GetOrCreateConeSectorMesh(angleDeg);
            var mr = go.AddComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;

            var c = go.AddComponent<DdConeSweepVfx>();
            c._mat = mat;
            c._color = color;
            c._radius = Mathf.Max(1.5f, radius);
            c._duration = Mathf.Max(0.15f, duration);
            c._t0 = Time.time;
            go.transform.localScale = new Vector3(c._radius * 0.25f, 1f, c._radius * 0.25f);
        }

        void Update()
        {
            float t = (Time.time - _t0) / _duration;
            if (t >= 1f) { Destroy(gameObject); return; }

            float r = Mathf.Lerp(_radius * 0.25f, _radius, Mathf.Clamp01(t / 0.45f));
            transform.localScale = new Vector3(r, 1f + t * 0.4f, r);

            if (_mat != null)
            {
                Color c = _color;
                c.a = Mathf.Lerp(0.95f, 0f, t);
                ProcAssets.SetMaterialColor(_mat, c);
            }
        }

        void OnDestroy()
        {
            if (_mat != null) { Destroy(_mat); _mat = null; }
        }
    }

    public sealed class DdLineStreakVfx : MonoBehaviour
    {
        private Material _mat;
        private Color _color;
        private float _length;
        private float _width;
        private float _duration;
        private float _t0;

        /// <summary>
        /// visual4 ④：线光带。宽度**固定米宽**（<see cref="LineStreakFxRules.WidthMeters"/>），
        /// 不再吃调用方的 vfxScale（旧 0.7×vfxScale ⇒ 0.35~1.75m 的整块白板）；alpha 起手 0.32（旧 1.0 = 过曝）。
        /// 参数里已去掉 width —— 尺寸不再由调用方决定，调用方只决定「从哪、朝哪、多长、多久」。
        /// </summary>
        public static void Spawn(Vector3 start, Vector3 forward, float length, Color color, float duration)
        {
            Vector3 d = forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward;
            var go = new GameObject("dd_vfx_line");
            go.transform.position = start;
            go.transform.rotation = Quaternion.LookRotation(d, Vector3.up);

            var mat = ProcAssets.GetRangeWireMaterial(color);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = ProcAssets.GetOrCreateLineRibbonMesh();
            var mr = go.AddComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;

            var c = go.AddComponent<DdLineStreakVfx>();
            c._mat = mat;
            c._color = color;
            c._length = Mathf.Max(2f, length);
            c._width = LineStreakFxRules.MeshScaleFor(LineStreakFxRules.WidthMeters);
            c._duration = Mathf.Max(0.15f, duration);
            c._t0 = Time.time;
            go.transform.localScale = new Vector3(c._width, c._width, c._length * 0.2f);
        }

        void Update()
        {
            float t = (Time.time - _t0) / _duration;
            if (t >= 1f) { Destroy(gameObject); return; }

            float z = Mathf.Lerp(_length * 0.2f, _length, Mathf.Clamp01(t / 0.25f));
            // 宽度只做收束（固定米宽 × 1.0→0.4），**不再**随 t 从 1.1 倍涨出来（那会强调「白板感」）
            float w = _width * Mathf.Lerp(1f, 0.4f, t);
            transform.localScale = new Vector3(w, w, z);

            if (_mat != null)
            {
                Color c = _color;
                c.a = Mathf.Lerp(LineStreakFxRules.AlphaStart, LineStreakFxRules.AlphaEnd, t);
                ProcAssets.SetMaterialColor(_mat, c);
            }
        }

        void OnDestroy()
        {
            if (_mat != null) { Destroy(_mat); _mat = null; }
        }
    }

    public sealed class DdPierceThrustVfx : MonoBehaviour
    {
        private Material _mat;
        private Color _color;
        private Vector3 _start;
        private Vector3 _dir;
        private float _travel;
        private float _duration;
        private float _t0;

        public static void Spawn(Vector3 start, Vector3 forward, Color color, float scale, float duration)
        {
            Vector3 d = forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward;
            var go = new GameObject("dd_vfx_pierce");
            go.transform.position = start;
            go.transform.rotation = Quaternion.LookRotation(d, Vector3.up);
            go.transform.localScale = new Vector3(0.75f * scale, 0.75f * scale, 1.8f * scale);

            var mat = ProcAssets.GetRangeWireMaterial(color);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = ProcAssets.GetOrCreateLanceTipMesh();
            var mr = go.AddComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;

            var c = go.AddComponent<DdPierceThrustVfx>();
            c._mat = mat;
            c._color = color;
            c._start = start;
            c._dir = d;
            c._travel = 4.2f * Mathf.Clamp(scale, 0.7f, 1.8f);
            c._duration = Mathf.Max(0.15f, duration);
            c._t0 = Time.time;
        }

        void Update()
        {
            float t = (Time.time - _t0) / _duration;
            if (t >= 1f) { Destroy(gameObject); return; }

            transform.position = _start + _dir * (_travel * t);
            if (_mat != null)
            {
                Color c = _color;
                c.a = Mathf.Lerp(1f, 0f, t);
                ProcAssets.SetMaterialColor(_mat, c);
            }
        }

        void OnDestroy()
        {
            if (_mat != null) { Destroy(_mat); _mat = null; }
        }
    }

    public sealed class DdShieldVfx : MonoBehaviour
    {
        private Transform _follow;
        private Material _mat;
        private Color _color;
        private float _scale;
        private float _duration;
        private float _t0;

        public static void Spawn(Player caster, Vector3 forward, Color color, float scale, float duration)
        {
            Vector3 fwd = new Vector3(forward.x, 0f, forward.z);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            var go = new GameObject("dd_vfx_shield");
            // visual3 ②：盾弧是「举盾架势壳」（武器/防具演出语义，贴身体不在脚下）⇒ 抬到腰部单源高度。
            // 注意：Update 里每帧 transform.position = _follow.position 会覆盖 y，故那里的跟随也一并抬高（见下）。
            go.transform.position = caster.transform.position + Vector3.up * MeleeFxRules.MeleeFxHeight;
            go.transform.rotation = Quaternion.LookRotation(fwd.normalized, Vector3.up);

            var mat = ProcAssets.GetRangeWireMaterial(color);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = ProcAssets.GetOrCreateShieldArcMesh();
            var mr = go.AddComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;

            var c = go.AddComponent<DdShieldVfx>();
            c._follow = caster.transform;
            c._mat = mat;
            c._color = color;
            c._scale = Mathf.Max(0.6f, scale);
            c._duration = Mathf.Max(0.25f, duration);
            c._t0 = Time.time;
            go.transform.localScale = Vector3.one * (0.75f * c._scale);
        }

        void Update()
        {
            float t = (Time.time - _t0) / _duration;
            if (t >= 1f) { Destroy(gameObject); return; }

            if (_follow != null) transform.position = _follow.position + Vector3.up * MeleeFxRules.MeleeFxHeight;
            float s = _scale * Mathf.SmoothStep(0.65f, 1.05f, Mathf.Clamp01(t / 0.25f));
            transform.localScale = Vector3.one * s;

            if (_mat != null)
            {
                Color c = _color;
                c.a = t < 0.65f ? 0.85f : Mathf.Lerp(0.85f, 0f, (t - 0.65f) / 0.35f);
                ProcAssets.SetMaterialColor(_mat, c);
            }
        }

        void OnDestroy()
        {
            if (_mat != null) { Destroy(_mat); _mat = null; }
        }
    }

    public sealed class DdSlashArcVfx : MonoBehaviour
    {
        private Material _mat;
        private Color _color;
        private Vector3 _start;
        private Vector3 _dir;
        private float _baseScale;
        private float _duration;
        private float _t0;

        public static void Spawn(Vector3 start, Vector3 forward, Color color, float scale, float duration)
        {
            Vector3 d = new Vector3(forward.x, 0f, forward.z);
            if (d.sqrMagnitude < 1e-4f) d = Vector3.forward;
            d.Normalize();

            var go = new GameObject("dd_vfx_slash");
            go.transform.position = start;
            go.transform.rotation = Quaternion.LookRotation(d, Vector3.up) * Quaternion.Euler(0f, 0f, 22f);

            var mat = ProcAssets.GetRangeWireMaterial(color);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = SkillProjectiles.GetOrCreateCrescentMesh();
            var mr = go.AddComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;

            var c = go.AddComponent<DdSlashArcVfx>();
            c._mat = mat;
            c._color = color;
            c._start = start;
            c._dir = d;
            c._baseScale = Mathf.Max(0.8f, scale);
            c._duration = Mathf.Max(0.12f, duration);
            c._t0 = Time.time;
            go.transform.localScale = Vector3.one * c._baseScale;
        }

        void Update()
        {
            float t = (Time.time - _t0) / _duration;
            if (t >= 1f) { Destroy(gameObject); return; }

            transform.position = _start + _dir * (2.6f * t);
            float s = _baseScale * Mathf.Lerp(0.75f, 1.35f, t);
            transform.localScale = new Vector3(s * 1.25f, s, s);
            if (_mat != null)
            {
                Color c = _color;
                c.a = Mathf.Lerp(1f, 0f, t);
                ProcAssets.SetMaterialColor(_mat, c);
            }
        }

        void OnDestroy()
        {
            if (_mat != null) { Destroy(_mat); _mat = null; }
        }
    }

    public sealed class DdImpactBurstVfx : MonoBehaviour
    {
        private Material _mat;
        private Color _color;
        private float _maxScale;
        private float _duration;
        private float _t0;

        public static void Spawn(Vector3 pos, Color color, float maxScale, float duration)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.name = "dd_vfx_burst";
            go.transform.position = pos;

            var mat = ProcAssets.GetGlowMaterial(color);
            var mr = go.GetComponent<Renderer>();
            if (mr != null && mat != null) mr.sharedMaterial = mat;

            var c = go.AddComponent<DdImpactBurstVfx>();
            c._mat = mat;
            c._color = color;
            c._maxScale = Mathf.Max(0.4f, maxScale);
            c._duration = Mathf.Max(0.15f, duration);
            c._t0 = Time.time;
            go.transform.localScale = Vector3.one * 0.25f;
        }

        void Update()
        {
            float t = (Time.time - _t0) / _duration;
            if (t >= 1f) { Destroy(gameObject); return; }

            float s = Mathf.Lerp(0.25f, _maxScale, Mathf.Sqrt(t));
            transform.localScale = Vector3.one * s;
            if (_mat != null)
            {
                Color c = _color;
                c.a = Mathf.Lerp(0.9f, 0f, t);
                ProcAssets.SetMaterialColor(_mat, c);
            }
        }

        void OnDestroy()
        {
            if (_mat != null) { Destroy(_mat); _mat = null; }
        }
    }

    public sealed class DdPhantomVfx : MonoBehaviour
    {
        private Transform _follow;
        private Material _mat;
        private Color _color;
        private float _duration;
        private float _t0;

        public static void Spawn(Player caster, Vector3 impactPos, string wuhunId, Color color, float scale, float duration)
        {
            var go = new GameObject("dd_vfx_phantom_group");
            go.transform.position = caster.transform.position;

            Material mat = ProcAssets.GetGlowMaterial(color);
            int count = (wuhunId == "W10" || wuhunId == "S06") ? 3 : 1;
            for (int i = 0; i < count; i++)
            {
                float angle = count == 1 ? 0f : ((i - 1) * 52f);
                Vector3 localOffset = Quaternion.Euler(0f, caster.transform.eulerAngles.y + angle, 0f)
                    * new Vector3(0f, 0.35f, count == 1 ? -1.4f : -1.25f);
                var p = ProcAssets.CreateWuhunPhantomVisual(wuhunId, mat, 0.65f * scale);
                p.transform.SetParent(go.transform, false);
                p.transform.localPosition = localOffset;
                Vector3 lookDir = (impactPos - (caster.transform.position + localOffset));
                lookDir.y = 0f;
                p.transform.rotation = lookDir.sqrMagnitude > 0.1f
                    ? Quaternion.LookRotation(lookDir.normalized, Vector3.up)
                    : caster.transform.rotation;
            }

            var c = go.AddComponent<DdPhantomVfx>();
            c._follow = caster.transform;
            c._mat = mat;
            c._color = color;
            c._duration = Mathf.Max(0.35f, duration);
            c._t0 = Time.time;
        }

        void Update()
        {
            float t = (Time.time - _t0) / _duration;
            if (t >= 1f) { Destroy(gameObject); return; }

            if (_follow != null) transform.position = _follow.position + Vector3.up * Mathf.Sin(t * Mathf.PI) * 0.25f;
            if (_mat != null)
            {
                Color c = _color;
                c.a = t < 0.7f ? 0.85f : Mathf.Lerp(0.85f, 0f, (t - 0.7f) / 0.3f);
                ProcAssets.SetMaterialColor(_mat, c);
            }
        }

        void OnDestroy()
        {
            if (_mat != null) { Destroy(_mat); _mat = null; }
        }
    }

    public sealed class DdOrbitAuraVfx : MonoBehaviour
    {
        private Transform _follow;
        private Material _mat;
        private Color _color;
        private float _duration;
        private float _t0;

        public static void Spawn(Player caster, string wuhunId, Color color, float scale, float duration)
        {
            var go = new GameObject("dd_vfx_orbit_aura");
            go.transform.position = caster.transform.position + Vector3.up * 1.15f;
            Material mat = ProcAssets.GetGlowMaterial(color);

            var ring = new GameObject("ring");
            ring.transform.SetParent(go.transform, false);
            ring.transform.localScale = Vector3.one * (1.25f * scale);
            var mf = ring.AddComponent<MeshFilter>();
            mf.sharedMesh = ProcAssets.GetOrCreateUnitTorusMesh();
            var mr = ring.AddComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;

            for (int i = 0; i < 3; i++)
            {
                float a = i * (Mathf.PI * 2f / 3f);
                var p = ProcAssets.CreateWuhunPhantomVisual(wuhunId, mat, 0.36f * scale);
                p.transform.SetParent(go.transform, false);
                p.transform.localPosition = new Vector3(Mathf.Cos(a) * 1.25f * scale, 0f, Mathf.Sin(a) * 1.25f * scale);
                p.transform.localRotation = Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 180f);
            }

            var c = go.AddComponent<DdOrbitAuraVfx>();
            c._follow = caster.transform;
            c._mat = mat;
            c._color = color;
            c._duration = Mathf.Max(0.3f, duration);
            c._t0 = Time.time;
        }

        void Update()
        {
            float t = (Time.time - _t0) / _duration;
            if (t >= 1f) { Destroy(gameObject); return; }

            if (_follow != null) transform.position = _follow.position + Vector3.up * 1.15f;
            transform.Rotate(0f, 180f * Time.deltaTime, 0f, Space.Self);

            if (_mat != null)
            {
                Color c = _color;
                c.a = Mathf.Lerp(0.92f, 0f, t);
                ProcAssets.SetMaterialColor(_mat, c);
            }
        }

        void OnDestroy()
        {
            if (_mat != null) { Destroy(_mat); _mat = null; }
        }
    }

    public sealed class DdCauldronVfx : MonoBehaviour
    {
        private Transform _follow;
        private Material _mat;
        private Color _color;
        private readonly List<Transform> _motes = new List<Transform>();
        private float _duration;
        private float _t0;

        public static void Spawn(Player caster, Color color, float scale, float duration)
        {
            var go = new GameObject("dd_vfx_cauldron");
            go.transform.position = caster.transform.position + caster.transform.forward * 0.9f;
            Material mat = ProcAssets.GetGlowMaterial(color);

            var cauldron = ProcAssets.CreateWuhunPhantomVisual("W22", mat, 0.68f * scale);
            cauldron.transform.SetParent(go.transform, false);
            cauldron.transform.localPosition = new Vector3(0f, 0.15f, 0f);

            var c = go.AddComponent<DdCauldronVfx>();
            c._follow = caster.transform;
            c._mat = mat;
            c._color = color;
            c._duration = Mathf.Max(0.35f, duration);
            c._t0 = Time.time;

            for (int i = 0; i < 4; i++)
            {
                var mote = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                var col = mote.GetComponent<Collider>();
                if (col != null) Destroy(col);
                mote.transform.SetParent(go.transform, false);
                float a = i * (Mathf.PI * 0.5f);
                mote.transform.localPosition = new Vector3(Mathf.Cos(a) * 0.38f, 0.65f + i * 0.12f, Mathf.Sin(a) * 0.38f);
                mote.transform.localScale = Vector3.one * (0.16f * scale);
                var r = mote.GetComponent<Renderer>();
                if (r != null && mat != null) r.sharedMaterial = mat;
                c._motes.Add(mote.transform);
            }
        }

        void Update()
        {
            float t = (Time.time - _t0) / _duration;
            if (t >= 1f) { Destroy(gameObject); return; }

            if (_follow != null)
            {
                transform.position = _follow.position + _follow.forward * 0.9f;
            }
            transform.Rotate(0f, 50f * Time.deltaTime, 0f, Space.Self);
            for (int i = 0; i < _motes.Count; i++)
            {
                if (_motes[i] != null)
                {
                    _motes[i].localPosition += Vector3.up * (0.85f * Time.deltaTime);
                }
            }
            if (_mat != null)
            {
                Color c = _color;
                c.a = Mathf.Lerp(0.95f, 0f, t);
                ProcAssets.SetMaterialColor(_mat, c);
            }
        }

        void OnDestroy()
        {
            if (_mat != null) { Destroy(_mat); _mat = null; }
        }
    }

    public sealed class DdRisingMotesVfx : MonoBehaviour
    {
        private Transform _follow;
        private Material _mat;
        private Color _color;
        private readonly List<Transform> _motes = new List<Transform>();
        private float _duration;
        private float _t0;

        public static void Spawn(Player caster, Color color, float scale, float duration)
        {
            var go = new GameObject("dd_vfx_motes");
            go.transform.position = caster.transform.position;
            Material mat = ProcAssets.GetGlowMaterial(color);

            var c = go.AddComponent<DdRisingMotesVfx>();
            c._follow = caster.transform;
            c._mat = mat;
            c._color = color;
            c._duration = Mathf.Max(0.3f, duration);
            c._t0 = Time.time;

            for (int i = 0; i < 5; i++)
            {
                var mote = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                var col = mote.GetComponent<Collider>();
                if (col != null) Destroy(col);
                mote.transform.SetParent(go.transform, false);
                float a = i * (Mathf.PI * 2f / 5f);
                mote.transform.localPosition = new Vector3(Mathf.Cos(a) * 0.85f * scale, 0.25f + i * 0.14f, Mathf.Sin(a) * 0.85f * scale);
                mote.transform.localScale = Vector3.one * (0.14f * scale);
                var r = mote.GetComponent<Renderer>();
                if (r != null && mat != null) r.sharedMaterial = mat;
                c._motes.Add(mote.transform);
            }
        }

        void Update()
        {
            float t = (Time.time - _t0) / _duration;
            if (t >= 1f) { Destroy(gameObject); return; }

            if (_follow != null) transform.position = _follow.position;
            transform.Rotate(0f, 110f * Time.deltaTime, 0f, Space.Self);
            for (int i = 0; i < _motes.Count; i++)
            {
                if (_motes[i] != null) _motes[i].localPosition += Vector3.up * (1.25f * Time.deltaTime);
            }
            if (_mat != null)
            {
                Color c = _color;
                c.a = Mathf.Lerp(0.95f, 0f, t);
                ProcAssets.SetMaterialColor(_mat, c);
            }
        }

        void OnDestroy()
        {
            if (_mat != null) { Destroy(_mat); _mat = null; }
        }
    }

    public sealed class DdChainArcVfx : MonoBehaviour
    {
        private Material _mat;
        private Color _color;
        private float _duration;
        private float _t0;

        public static void Spawn(Vector3 fromPos, Vector3 toPos, Color color, float duration)
        {
            Vector3 diff = toPos - fromPos;
            float dist = diff.magnitude;
            if (dist < 0.2f) return;

            var go = new GameObject("dd_vfx_chain_arc");
            go.transform.position = fromPos;
            Material mat = ProcAssets.GetRangeWireMaterial(color);
            Mesh beamMesh = ProcAssets.GetOrCreateBeamMesh();

            const int segs = 4;
            Vector3 prev = fromPos;
            Vector3 dir = diff / dist;
            Vector3 side = Vector3.Cross(dir, Vector3.up);
            if (side.sqrMagnitude < 1e-4f) side = Vector3.right;
            side.Normalize();

            for (int i = 1; i <= segs; i++)
            {
                float frac = i / (float)segs;
                Vector3 next = i == segs
                    ? toPos
                    : fromPos + diff * frac + side * ((i % 2 == 0 ? 1f : -1f) * 0.35f) + Vector3.up * 0.18f;

                Vector3 segVec = next - prev;
                float segLen = segVec.magnitude;
                if (segLen > 0.05f)
                {
                    var segGo = new GameObject("seg_" + i);
                    segGo.transform.SetParent(go.transform, false);
                    segGo.transform.position = prev;
                    segGo.transform.rotation = Quaternion.LookRotation(segVec / segLen, Vector3.up);
                    segGo.transform.localScale = new Vector3(0.14f, 0.14f, segLen);
                    var mf = segGo.AddComponent<MeshFilter>();
                    mf.sharedMesh = beamMesh;
                    var mr = segGo.AddComponent<MeshRenderer>();
                    if (mat != null) mr.sharedMaterial = mat;
                }
                prev = next;
            }

            var c = go.AddComponent<DdChainArcVfx>();
            c._mat = mat;
            c._color = color;
            c._duration = Mathf.Max(0.15f, duration);
            c._t0 = Time.time;
        }

        void Update()
        {
            float t = (Time.time - _t0) / _duration;
            if (t >= 1f) { Destroy(gameObject); return; }

            if (_mat != null)
            {
                Color c = _color;
                c.a = Mathf.Lerp(1f, 0f, t);
                ProcAssets.SetMaterialColor(_mat, c);
            }
        }

        void OnDestroy()
        {
            if (_mat != null) { Destroy(_mat); _mat = null; }
        }
    }
}
