using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-03a 演出覆盖层（纯核心，零 UnityEngine）。
    //
    // 为什么需要：M2 演出真源 `data/skill_presentation.csv` 是「一表定型」，改任何一行都会动四表指纹，
    // 逼朋友换整包。尘要的「点点点自选动作 + 试播」必须落在**角色存档**层面，而不是改 CSV。
    // 所以这里按 `skill_id` 持久化 7 个演出字段（anim_spec / sound_key / volume / pitch /
    // vfx_preset / vfx_color / vfx_scale）进 customData 新键 `dd_pres_overlay`，施放时覆盖层优先、
    // 缺省回落基线 presentation。不碰 CSV、不改指纹。
    //
    // 字段独立标记 Has*：false = 未覆盖（回落基线）；true = 用覆盖值（允许显式空串 = 不播放/无）。
    // 这是「additive 覆盖」：只动想改的字段，其余照旧。
    // ============================================================================================

    /// <summary>一条技能演出覆盖（7 字段 + 3 组独立覆盖标记）。</summary>
    public sealed class PresentationOverlayEntry
    {
        public string SkillId = "";
        public string AnimSpec = "";
        public string SoundKey = "";
        public float Volume = 1f;
        public float Pitch = 1f;
        public string VfxPreset = "";
        public string VfxColor = "";
        public float VfxScale = 1f;

        public bool HasAnim;
        public bool HasSound;
        public bool HasVfx;

        public bool IsEmpty { get { return !HasAnim && !HasSound && !HasVfx; } }

        public PresentationOverlayEntry Clone()
        {
            return new PresentationOverlayEntry
            {
                SkillId = SkillId,
                AnimSpec = AnimSpec,
                SoundKey = SoundKey,
                Volume = Volume,
                Pitch = Pitch,
                VfxPreset = VfxPreset,
                VfxColor = VfxColor,
                VfxScale = VfxScale,
                HasAnim = HasAnim,
                HasSound = HasSound,
                HasVfx = HasVfx
            };
        }
    }

    public static class PresentationOverlay
    {
        /// <summary>存档键（additive：老档无此键 = 空覆盖层，回落基线，schema 版本无需步进）。</summary>
        public const string Key = SoulSaveCodec.KeyPresOverlay;

        private const int FlagAnim = 1;
        private const int FlagSound = 2;
        private const int FlagVfx = 4;

        private const int FieldCount = 9; // skill_id|anim_spec|sound_key|volume|pitch|vfx_preset|vfx_color|vfx_scale|flags

        // ---------------- 编解码 ----------------

        /// <summary>条目列表 → 存档字符串（`;` 分隔条目，`|` 分隔字段，SoulSaveCodec 转义口径）。</summary>
        public static string Encode(IReadOnlyList<PresentationOverlayEntry> entries)
        {
            if (entries == null || entries.Count == 0) return "";
            var parts = new List<string>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null || string.IsNullOrEmpty(e.SkillId)) continue;
                if (e.IsEmpty) continue; // 三组都没覆盖的孤儿条目不落盘
                int flags = (e.HasAnim ? FlagAnim : 0) | (e.HasSound ? FlagSound : 0) | (e.HasVfx ? FlagVfx : 0);
                string[] fields =
                {
                    e.SkillId,
                    e.AnimSpec ?? "",
                    e.SoundKey ?? "",
                    FloatStr(e.Volume),
                    FloatStr(e.Pitch),
                    e.VfxPreset ?? "",
                    e.VfxColor ?? "",
                    FloatStr(e.VfxScale),
                    flags.ToString(CultureInfo.InvariantCulture)
                };
                parts.Add(SoulSaveCodec.JoinEscaped('|', fields));
            }
            return string.Join(";", parts.ToArray());
        }

        private static string s_cacheRaw;
        private static List<PresentationOverlayEntry> s_cacheList;

        /// <summary>
        /// 存档字符串 → 条目列表（容错：坏条目跳过，绝不抛）。
        /// 同一原始串的结果缓存后返回浅拷贝，供施放路径多次查询复用（减全量 Decode）；
        /// 返回的是调用方私有副本，调用方增删列表不会污染缓存。
        /// </summary>
        public static List<PresentationOverlayEntry> Decode(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return new List<PresentationOverlayEntry>();
            if (s_cacheRaw == raw && s_cacheList != null) return new List<PresentationOverlayEntry>(s_cacheList);
            var list = DecodeCore(raw);
            s_cacheRaw = raw;
            s_cacheList = list;
            return new List<PresentationOverlayEntry>(list);
        }

        private static List<PresentationOverlayEntry> DecodeCore(string raw)
        {
            var list = new List<PresentationOverlayEntry>();
            var records = SoulSaveCodec.SplitRaw(raw, ';');
            for (int i = 0; i < records.Count; i++)
            {
                if (string.IsNullOrEmpty(records[i])) continue;
                var fields = SoulSaveCodec.SplitEscaped(records[i], '|');
                if (fields.Count < FieldCount) continue;

                string skillId = fields[0] == null ? "" : fields[0].Trim();
                if (skillId.Length == 0) continue;

                int flags;
                if (!int.TryParse(fields[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out flags)) flags = 0;

                var e = new PresentationOverlayEntry
                {
                    SkillId = skillId,
                    AnimSpec = fields[1] ?? "",
                    SoundKey = fields[2] ?? "",
                    Volume = ParseFloat(fields[3], 1f),
                    Pitch = ParseFloat(fields[4], 1f),
                    VfxPreset = fields[5] ?? "",
                    VfxColor = fields[6] ?? "",
                    VfxScale = ParseFloat(fields[7], 1f),
                    HasAnim = (flags & FlagAnim) != 0,
                    HasSound = (flags & FlagSound) != 0,
                    HasVfx = (flags & FlagVfx) != 0
                };
                if (e.IsEmpty) continue; // 全组未覆盖 = 无意义，丢弃
                list.Add(e);
            }
            return list;
        }

        /// <summary>按 skill_id 查覆盖条目（口径归一 + 原样兜底，大小写不敏感）。</summary>
        public static bool TryGetEntry(string raw, string skillId, out PresentationOverlayEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(raw) || string.IsNullOrEmpty(skillId)) return false;

            string norm = SkillIdFormat.Normalize(skillId);
            string trimmed = skillId.Trim();

            var list = Decode(raw);
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                if (e == null || string.IsNullOrEmpty(e.SkillId)) continue;
                if (string.Equals(e.SkillId, trimmed, StringComparison.OrdinalIgnoreCase)) { entry = e; return true; }
                string eNorm = SkillIdFormat.Normalize(e.SkillId);
                if (norm.Length > 0 && eNorm.Length > 0 && string.Equals(norm, eNorm, StringComparison.OrdinalIgnoreCase)) { entry = e; return true; }
            }
            return false;
        }

        // ---------------- 覆盖层优先、缺省回落基线 ----------------

        /// <summary>
        /// 把覆盖层套到基线表现行上，返回一份**全新**有效行（绝不改动传入的 baseline 共享缓存）。
        /// baseline 可空（空 = 全空基线，覆盖层全权决定）。
        /// </summary>
        public static SkillPresentationRowV2 Apply(string skillId, SkillPresentationRowV2 baseline, string overlayText)
        {
            var row = new SkillPresentationRowV2
            {
                SkillId = baseline != null && !string.IsNullOrEmpty(baseline.SkillId) ? baseline.SkillId : (skillId ?? ""),
                AnimSpec = baseline != null ? (baseline.AnimSpec ?? "") : "",
                EffectText = baseline != null ? (baseline.EffectText ?? "") : "",
                SoundKey = baseline != null ? (baseline.SoundKey ?? "") : "",
                Volume = baseline != null ? baseline.Volume : 1f,
                Pitch = baseline != null ? baseline.Pitch : 1f,
                VfxPreset = baseline != null ? (baseline.VfxPreset ?? "") : "",
                VfxColor = baseline != null ? (baseline.VfxColor ?? "") : "",
                VfxScale = baseline != null ? baseline.VfxScale : 1f,
                Line = baseline != null ? baseline.Line : 0
            };

            PresentationOverlayEntry e;
            if (!TryGetEntry(overlayText, skillId, out e)) return row;

            if (e.HasAnim) row.AnimSpec = e.AnimSpec ?? "";
            if (e.HasSound && !string.IsNullOrEmpty(e.SoundKey))
            {
                row.SoundKey = e.SoundKey ?? "";
                row.Volume = e.Volume;
                row.Pitch = e.Pitch;
            }
            if (e.HasVfx && !string.IsNullOrEmpty(e.VfxPreset))
            {
                row.VfxPreset = e.VfxPreset ?? "";
                row.VfxColor = e.VfxColor ?? "";
                row.VfxScale = e.VfxScale;
            }
            return row;
        }

        // ---------------- 内部 ----------------

        private static string FloatStr(float v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        private static float ParseFloat(string s, float fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            float v;
            if (float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return fallback;
        }
    }
}
