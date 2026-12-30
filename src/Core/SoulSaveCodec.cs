using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    public sealed class AbsorbedRingRecord
    {
        public int Slot;
        public int Year;
        public List<string> AffixIds = new List<string>();
    }

    public sealed class SkillRefRecord
    {
        public string WuhunId = "";
        public string SkillId = "";
        public string Name = "";
        public string Type = "";
        public int Slot = 1;
        public int Order = 1;
        public int RingYear;
        public string Element = "";
        public int AffixCount = 1;
        public string Prefix = "";
        // M8-12b1：定义引用哈希（自定义定义的 SHA256，见 SkillDefV3Hash）。
        // 空串 = 基线技或 12b1 之前的旧档（老档没有第 11 列，解码即空）⇒ 不做定义引用校验，逐位等价旧行为。
        public string DefHash = "";
    }

    public sealed class SoulSaveData
    {
        public int SchemaVersion = SoulSaveCodec.CurrentSchemaVersion;
        public int Level = 1;
        public float Exp;
        public float Spirit = 50f;
        public string SoulId = "";
        public string SoulCategory = "";
        public int ModelTier;
        public float Mastery;
        public int RerollCount;
        public List<AbsorbedRingRecord> Rings = new List<AbsorbedRingRecord>();
        public List<SkillRefRecord> Skills = new List<SkillRefRecord>();
        public List<BoneEntry> Bones = new List<BoneEntry>();
        public string CooldownsText = "";
        // 单 C2：精调（魂力投入）档位表（`skillId:value,skillId:value`，单键逗号分隔）。
        // 解析/序列化单源在 Core TuneInvestmentRules.ParseTable/FormatTable；本字段只做搬运。
        public string TuneText = "";
        // M8-03：演出覆盖层原始文本（PresentationOverlay.Encode/Decode 口径）
        public string PresentationOverlayText = "";

        public int RingsAbsorbed
        {
            get { return Rings != null ? Rings.Count : 0; }
        }

        public string RingYearsCsv
        {
            get { return SoulSaveCodec.FormatRingYearsCsv(Rings); }
        }
    }

    public static partial class SoulSaveCodec
    {
        public const int CurrentSchemaVersion = 3;
        public const int CurrentItemSchemaVersion = 1;

        public const string KeySchemaVersion = "dd_schema_version";
        // v2→v3 迁移的临时通知键（如满 9/9 退还技能提示）：仅由迁移步进写入、LoadAndMigrate 读取后立即移除，绝不落盘。
        public const string KeyMigrationNotice = "dd_migration_notice";
        public const string KeyItemSchema = "dd_item_schema";
        public const string KeyRingYear = "dd_year";
        public const string KeyRingAffix = "dd_affix";
        public const string KeyBoneSlot = "dd_bone";
        public const string KeyBoneYear = "dd_bone_year";
        public const string KeyBoneAffix = BoneSpecial.AffixKey;
        public const string KeyBoneSource = BoneSpecial.SourceKey;
        // 2026-12-30 拍板：魂骨自带被动（skill_id，全被动池随机抽，5% 概率）。空/缺键 = 无被动（旧物品不受影响）。
        public const string KeyBonePassive = "dd_bone_passive";
        // B6（mp-world-store spec §5.2；B1 移交 #3 别名引用义务）：物品世界出生证键。
        // 单一真源＝ItemWorldStampRules.KeyItemWorldUid（值 "dd_world_uid"）；此处只加别名引用，禁第二份字面量。
        public const string KeyItemWorldUid = ItemWorldStampRules.KeyItemWorldUid;

        public const string KeyLevel = "dd_level";
        public const string KeyExp = "dd_exp";
        public const string KeySpirit = "dd_spirit";
        public const string KeySoulId = "dd_soul_id";
        public const string KeySoulCategory = "dd_soul_category";
        public const string KeyModelTier = "dd_model_tier";
        public const string KeyMastery = "dd_mastery";
        public const string KeyRerolls = "dd_rerolls";
        public const string KeyRings = "dd_rings";
        public const string KeySkills = "dd_skills";
        public const string KeyBones = "dd_bones";
        public const string KeyCooldowns = "dd_cd";
        // 单 C2：精调档位表（additive；老档无此键 = 空表 = 全部未投入，逐位旧行为，schema 无需步进）。
        // 键名沿用任务书口径 `DdTune`（与既有 dd_* 前缀不同体例，但同属玩家自定义数据层，语义等价；
        // 若后续统一到 dd_* 只需改这一处常量 —— 读写两侧都只认本常量）。
        public const string KeyTune = "DdTune";
        // M8-03：演出覆盖层（additive，老档无此键 = 空覆盖层回落基线，schema 版本无需步进）
        public const string KeyPresOverlay = "dd_pres_overlay";

        public static readonly string[] S1PlayerKeys =
        {
            KeySchemaVersion,
            KeyLevel,
            KeyExp,
            KeySpirit,
            KeySoulId,
            KeySoulCategory,
            KeyModelTier,
            KeyMastery,
            KeyRerolls,
            KeyRings,
            KeySkills,
            KeyBones,
            KeyCooldowns,
            KeyTune,
            KeyPresOverlay
        };

        // 11 词缀累加键 + dd_ring_years + dd_soul_name + 旧 dd_model
        public static readonly string[] LegacyRemovedKeys =
        {
            "dd_affix_hp",
            "dd_affix_dmg",
            "dd_phys",
            "dd_res_blunt",
            "dd_res_slash",
            "dd_res_pierce",
            "dd_res_chop",
            "dd_res_fire",
            "dd_res_frost",
            "dd_res_lightning",
            "dd_res_poison",
            "dd_ring_years",
            "dd_soul_name",
            "dd_model"
        };

        public static string Escape(string value)
        {
            return EscapeInternal(value, escapeComma: true);
        }

        public static string EscapeFieldPreserveComma(string value)
        {
            return EscapeInternal(value, escapeComma: false);
        }

        private static string EscapeInternal(string value, bool escapeComma)
        {
            if (string.IsNullOrEmpty(value)) return "";
            var sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char ch = value[i];
                switch (ch)
                {
                    case '\\': sb.Append(@"\\"); break;
                    case ';': sb.Append(@"\;"); break;
                    case '|': sb.Append(@"\|"); break;
                    case ':': sb.Append(@"\:"); break;
                    case ',': sb.Append(escapeComma ? @"\," : ","); break;
                    case '\r': sb.Append(@"\r"); break;
                    case '\n': sb.Append(@"\n"); break;
                    default: sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }

        public static string Unescape(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            var sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char ch = value[i];
                if (ch == '\\' && i + 1 < value.Length)
                {
                    char next = value[i + 1];
                    switch (next)
                    {
                        case '\\': sb.Append('\\'); i++; continue;
                        case ';': sb.Append(';'); i++; continue;
                        case '|': sb.Append('|'); i++; continue;
                        case ':': sb.Append(':'); i++; continue;
                        case ',': sb.Append(','); i++; continue;
                        case 'r': sb.Append('\r'); i++; continue;
                        case 'n': sb.Append('\n'); i++; continue;
                    }
                }
                sb.Append(ch);
            }
            return sb.ToString();
        }

        public static List<string> SplitRaw(string input, char delimiter)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(input)) return result;

            var sb = new StringBuilder();
            bool escaped = false;
            for (int i = 0; i < input.Length; i++)
            {
                char ch = input[i];
                if (escaped)
                {
                    sb.Append(ch);
                    escaped = false;
                    continue;
                }
                if (ch == '\\')
                {
                    sb.Append(ch);
                    escaped = true;
                    continue;
                }
                if (ch == delimiter)
                {
                    result.Add(sb.ToString());
                    sb.Length = 0;
                    continue;
                }
                sb.Append(ch);
            }
            result.Add(sb.ToString());
            return result;
        }

        public static List<string> SplitEscaped(string input, char delimiter)
        {
            var rawParts = SplitRaw(input, delimiter);
            for (int i = 0; i < rawParts.Count; i++)
            {
                rawParts[i] = Unescape(rawParts[i]);
            }
            return rawParts;
        }

        public static string JoinEscaped(char delimiter, IEnumerable<string> values)
        {
            if (values == null) return "";
            var sb = new StringBuilder();
            bool first = true;
            foreach (string val in values)
            {
                if (!first) sb.Append(delimiter);
                first = false;
                sb.Append(Escape(val));
            }
            return sb.ToString();
        }

        public static bool HasAnyDouluoKey(IDictionary<string, string> source)
        {
            if (source == null || source.Count == 0) return false;
            foreach (var kv in source)
            {
                if (kv.Key != null && kv.Key.StartsWith("dd_", StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        public static int PeekSchemaVersion(IDictionary<string, string> source)
        {
            if (source == null) return 0;
            string raw;
            if (!source.TryGetValue(KeySchemaVersion, out raw) || string.IsNullOrWhiteSpace(raw))
                return 0;

            string trimmed = raw.Trim();
            long verLong;
            if (!long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out verLong))
                return 0;
            if (verLong > int.MaxValue) return int.MaxValue;
            if (verLong < int.MinValue) return int.MinValue;
            return (int)verLong;
        }

        public static void RemoveLegacyKeys(IDictionary<string, string> target)
        {
            if (target == null) return;
            for (int i = 0; i < LegacyRemovedKeys.Length; i++)
            {
                target.Remove(LegacyRemovedKeys[i]);
            }
        }

        public static void Encode(SoulSaveData data, IDictionary<string, string> target, bool persistCooldowns = false)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            var d = data ?? new SoulSaveData();

            RemoveLegacyKeys(target);

            target[KeySchemaVersion] = (d.SchemaVersion > 0 ? d.SchemaVersion : CurrentSchemaVersion).ToString(CultureInfo.InvariantCulture);
            target[KeyLevel] = Math.Max(1, d.Level).ToString(CultureInfo.InvariantCulture);
            target[KeyExp] = Math.Max(0f, d.Exp).ToString(CultureInfo.InvariantCulture);
            target[KeySpirit] = Math.Max(0f, d.Spirit).ToString(CultureInfo.InvariantCulture);
            target[KeySoulId] = d.SoulId ?? "";
            target[KeySoulCategory] = d.SoulCategory ?? "";
            target[KeyModelTier] = Math.Max(0, d.ModelTier).ToString(CultureInfo.InvariantCulture);
            target[KeyMastery] = Math.Clamp(d.Mastery, 0f, 100f).ToString(CultureInfo.InvariantCulture);
            target[KeyRerolls] = Math.Max(0, d.RerollCount).ToString(CultureInfo.InvariantCulture);
            target[KeyRings] = EncodeRings(d.Rings);
            target[KeySkills] = EncodeSkills(d.Skills);
            target[KeyBones] = SoulBoneRules.Save(d.Bones);
            target[KeyCooldowns] = persistCooldowns ? (d.CooldownsText ?? "") : "";
            target[KeyPresOverlay] = d.PresentationOverlayText ?? "";
            target[KeyTune] = d.TuneText ?? "";
        }

        public static SoulSaveData Decode(IDictionary<string, string> source, float defaultSpirit = 50f, bool persistCooldowns = true)
        {
            var d = new SoulSaveData();
            d.Spirit = defaultSpirit;
            if (source == null) return d;

            int ver = PeekSchemaVersion(source);
            if (ver > 0) d.SchemaVersion = ver;

            d.Level = Math.Max(1, ReadInt(source, KeyLevel, 1));
            d.Exp = Math.Max(0f, ReadFloat(source, KeyExp, 0f));
            d.Spirit = Math.Max(0f, ReadFloat(source, KeySpirit, defaultSpirit));
            d.SoulId = ReadString(source, KeySoulId, "");
            d.SoulCategory = ReadString(source, KeySoulCategory, "");
            d.ModelTier = Math.Max(0, ReadInt(source, KeyModelTier, 0));
            d.Mastery = Math.Clamp(ReadFloat(source, KeyMastery, 0f), 0f, 100f);
            d.RerollCount = Math.Max(0, ReadInt(source, KeyRerolls, 0));
            d.Rings = DecodeRings(ReadString(source, KeyRings, ""));
            d.Skills = DecodeSkills(ReadString(source, KeySkills, ""));
            d.Bones = SoulBoneRules.Parse(ReadString(source, KeyBones, ""));
            d.CooldownsText = persistCooldowns ? ReadString(source, KeyCooldowns, "") : "";
            d.PresentationOverlayText = ReadString(source, KeyPresOverlay, "");
            d.TuneText = ReadString(source, KeyTune, "");
            return d;
        }

        public static string EncodeRings(IReadOnlyList<AbsorbedRingRecord> rings)
        {
            if (rings == null || rings.Count == 0) return "";
            var ordered = new List<AbsorbedRingRecord>(rings.Count);
            for (int i = 0; i < rings.Count; i++)
            {
                if (rings[i] != null && rings[i].Year > 0) ordered.Add(rings[i]);
            }
            ordered.Sort((a, b) => a.Slot.CompareTo(b.Slot));

            var parts = new List<string>(ordered.Count);
            for (int i = 0; i < ordered.Count; i++)
            {
                var r = ordered[i];
                // M8-17：写入侧上限保持 9（槽位域满宽），不读 MaxSlots —— 只写不改：
                // 服主调低最大魂环数后，内存里已吸收的高环（>MaxSlots）在本次会话仍按原槽位写回存档；
                // 但「调回 9 无损恢复」不成立——DecodeRings 读档即按 MaxSlots 裁剪，下一次 Save 落地即永久丢失。
                // 需要保留高环请先备份存档（或调低前先确认成员环数不超目标上限）。
                int slot = r.Slot > 0 ? Math.Clamp(r.Slot, 1, 9) : Math.Clamp(i + 1, 1, 9);
                string affixJoined = JoinEscaped(',', r.AffixIds);
                parts.Add(slot.ToString(CultureInfo.InvariantCulture)
                    + "|" + r.Year.ToString(CultureInfo.InvariantCulture)
                    + "|" + affixJoined);
            }
            return string.Join(";", parts.ToArray());
        }

        public static List<AbsorbedRingRecord> DecodeRings(string raw)
        {
            var list = new List<AbsorbedRingRecord>();
            if (string.IsNullOrEmpty(raw)) return list;

            var records = SplitRaw(raw, ';');
            for (int i = 0; i < records.Count; i++)
            {
                if (string.IsNullOrEmpty(records[i])) continue;
                var fields = SplitRaw(records[i], '|');
                if (fields.Count < 2) continue;

                int slot;
                if (!int.TryParse(Unescape(fields[0]), NumberStyles.Integer, CultureInfo.InvariantCulture, out slot))
                    slot = list.Count + 1;
                int year;
                if (!int.TryParse(Unescape(fields[1]), NumberStyles.Integer, CultureInfo.InvariantCulture, out year) || year <= 0)
                    continue;

                var affixes = new List<string>();
                if (fields.Count > 2 && !string.IsNullOrEmpty(fields[2]))
                {
                    var parsedIds = SplitEscaped(fields[2], ',');
                    for (int k = 0; k < parsedIds.Count; k++)
                    {
                        if (!string.IsNullOrEmpty(parsedIds[k])) affixes.Add(parsedIds[k]);
                    }
                }

                list.Add(new AbsorbedRingRecord
                {
                    Slot = Math.Clamp(slot, 1, SkillSlotRules.MaxSlots),
                    Year = year,
                    AffixIds = affixes
                });
            }

            list.Sort((a, b) => a.Slot.CompareTo(b.Slot));
            // M8-17：读档截断阈值由 9 改为当前最大魂环数（服主调低 = 进度治理：超出环被裁剪）。
            if (list.Count > SkillSlotRules.MaxSlots) list.RemoveRange(SkillSlotRules.MaxSlots, list.Count - SkillSlotRules.MaxSlots);
            return list;
        }

        public static string FormatRingYearsCsv(IReadOnlyList<AbsorbedRingRecord> rings)
        {
            if (rings == null || rings.Count == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < rings.Count; i++)
            {
                var r = rings[i];
                if (r == null || r.Year <= 0) continue;
                if (sb.Length > 0) sb.Append(',');
                sb.Append(r.Year.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static string EncodeSkillRecord(SkillRefRecord skill)
        {
            if (skill == null) return "";
            var fields = new List<string>(11)
            {
                skill.WuhunId ?? "",
                skill.SkillId ?? "",
                skill.Name ?? "",
                skill.Type ?? "",
                skill.Slot.ToString(CultureInfo.InvariantCulture),
                skill.Order.ToString(CultureInfo.InvariantCulture),
                Math.Max(0, skill.RingYear).ToString(CultureInfo.InvariantCulture),
                skill.Element ?? "",
                Math.Max(1, skill.AffixCount).ToString(CultureInfo.InvariantCulture),
                skill.Prefix ?? ""
            };
            // M8-12b1 第 11 列：定义引用哈希。只在自定义技上写（非空才追加），
            // 基线技与旧档产出的存档文本与 12a 逐字节相同（无自定义时零变化的前提）。
            if (!string.IsNullOrEmpty(skill.DefHash)) fields.Add(skill.DefHash);
            return JoinEscaped('|', fields);
        }

        public static SkillRefRecord DecodeSkillRecord(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            var p = SplitEscaped(raw, '|');
            if (p.Count < 4) return null;

            int slot = 1;
            if (p.Count > 4)
            {
                int parsedSlot;
                if (int.TryParse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedSlot) && parsedSlot > 0)
                    slot = parsedSlot;
            }
            int order = slot;
            if (p.Count > 5)
            {
                int parsedOrder;
                if (int.TryParse(p[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedOrder) && parsedOrder > 0)
                    order = parsedOrder;
            }
            int ringYear = 0;
            if (p.Count > 6)
            {
                int parsedYear;
                if (int.TryParse(p[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedYear) && parsedYear > 0)
                    ringYear = parsedYear;
            }
            string element = p.Count > 7 ? p[7] : "";
            int affixCount = 1;
            if (p.Count > 8)
            {
                int parsedAffix;
                if (int.TryParse(p[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedAffix) && parsedAffix > 0)
                    affixCount = parsedAffix;
            }
            string prefix = p.Count > 9 ? p[9] : "";
            // M8-12b1 第 11 列：定义引用哈希（旧档/基线技没有这一列 ⇒ 空串 = 不校验）
            string defHash = p.Count > 10 ? p[10] : "";

            return new SkillRefRecord
            {
                WuhunId = p[0],
                SkillId = p[1],
                Name = p[2],
                Type = p[3],
                Slot = slot,
                Order = order,
                RingYear = ringYear,
                Element = element,
                AffixCount = affixCount,
                Prefix = prefix,
                DefHash = defHash ?? ""
            };
        }

        public static string EncodeSkills(IReadOnlyList<SkillRefRecord> skills)
        {
            if (skills == null || skills.Count == 0) return "";
            var parts = new List<string>(skills.Count);
            for (int i = 0; i < skills.Count; i++)
            {
                if (skills[i] == null) continue;
                parts.Add(EncodeSkillRecord(skills[i]));
            }
            return string.Join(";", parts.ToArray());
        }

        public static List<SkillRefRecord> DecodeSkills(string raw)
        {
            var list = new List<SkillRefRecord>();
            if (string.IsNullOrEmpty(raw)) return list;
            var records = SplitRaw(raw, ';');
            for (int i = 0; i < records.Count; i++)
            {
                if (string.IsNullOrEmpty(records[i])) continue;
                var rec = DecodeSkillRecord(records[i]);
                if (rec != null) list.Add(rec);
            }
            return list;
        }

        private static string ReadString(IDictionary<string, string> src, string key, string def)
        {
            string val;
            return src.TryGetValue(key, out val) && val != null ? val : def;
        }

        private static int ReadInt(IDictionary<string, string> src, string key, int def)
        {
            string raw;
            if (!src.TryGetValue(key, out raw) || string.IsNullOrWhiteSpace(raw)) return def;
            int v;
            return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        private static float ReadFloat(IDictionary<string, string> src, string key, float def)
        {
            string raw;
            if (!src.TryGetValue(key, out raw) || string.IsNullOrWhiteSpace(raw)) return def;
            float v;
            return float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        public static int PeekItemSchemaVersion(IDictionary<string, string> customData)
        {
            if (customData == null) return 0;
            string raw;
            if (!customData.TryGetValue(KeyItemSchema, out raw) || string.IsNullOrWhiteSpace(raw))
                return 0;
            long verLong;
            if (!long.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out verLong))
                return 0;
            if (verLong > int.MaxValue) return int.MaxValue;
            if (verLong < int.MinValue) return int.MinValue;
            return (int)verLong;
        }

        public static void WriteRingItemData(IDictionary<string, string> customData, int year, string affixCsv)
        {
            if (customData == null) throw new ArgumentNullException(nameof(customData));
            customData[KeyItemSchema] = CurrentItemSchemaVersion.ToString(CultureInfo.InvariantCulture);
            customData[KeyRingYear] = Math.Max(0, year).ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(affixCsv))
                customData[KeyRingAffix] = affixCsv;
            else
                customData.Remove(KeyRingAffix);
            // B6（spec §5.2）：出生证写入点收口到 codec 内部 ⇒ 全部魂环创建调用点（SoulRing 掉落/封装 + ConsoleCommands 调试）自动覆盖。
            ItemWorldStampRules.Stamp(customData);
        }

        public static bool TryReadRingItemData(IDictionary<string, string> customData, out RingItemSaveData data)
        {
            data = null;
            if (customData == null) return false;
            string rawYear;
            if (!customData.TryGetValue(KeyRingYear, out rawYear) || string.IsNullOrWhiteSpace(rawYear))
                return false;
            int year;
            if (!int.TryParse(rawYear.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out year) || year <= 0)
                return false;

            int ver = PeekItemSchemaVersion(customData);
            string affix;
            if (!customData.TryGetValue(KeyRingAffix, out affix) || affix == null) affix = "";

            data = new RingItemSaveData
            {
                ItemSchemaVersion = ver,
                IsFutureSchema = ver > CurrentItemSchemaVersion,
                Year = year,
                AffixCsv = affix
            };
            return true;
        }

        public static void WriteBoneItemData(IDictionary<string, string> customData, string slot, int year, string affix, string source = "", string passive = "")
        {
            if (customData == null) throw new ArgumentNullException(nameof(customData));
            customData[KeyItemSchema] = CurrentItemSchemaVersion.ToString(CultureInfo.InvariantCulture);
            customData[KeyBoneSlot] = slot ?? "";
            customData[KeyBoneYear] = Math.Max(0, year).ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(affix))
                customData[KeyBoneAffix] = affix;
            else
                customData.Remove(KeyBoneAffix);
            if (!string.IsNullOrEmpty(source))
                customData[KeyBoneSource] = source;
            else
                customData.Remove(KeyBoneSource);
            if (!string.IsNullOrEmpty(passive))
                customData[KeyBonePassive] = passive;
            else
                customData.Remove(KeyBonePassive);
            // B6（spec §5.2）：出生证写入点收口到 codec 内部 ⇒ 全部魂骨创建调用点（SoulBone 退包/掉落 + ConsoleCommands 调试）自动覆盖。
            ItemWorldStampRules.Stamp(customData);
        }

        public static bool TryReadBoneItemData(IDictionary<string, string> customData, out BoneItemSaveData data)
        {
            data = null;
            if (customData == null) return false;
            string slot;
            if (!customData.TryGetValue(KeyBoneSlot, out slot) || string.IsNullOrEmpty(slot))
                return false;

            int ver = PeekItemSchemaVersion(customData);
            int year = 10000;
            string rawYear;
            if (customData.TryGetValue(KeyBoneYear, out rawYear) && !string.IsNullOrWhiteSpace(rawYear))
            {
                int parsedYear;
                if (int.TryParse(rawYear.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedYear) && parsedYear > 0)
                    year = parsedYear;
            }
            string affix;
            if (!customData.TryGetValue(KeyBoneAffix, out affix) || affix == null) affix = "";
            string source;
            if (!customData.TryGetValue(KeyBoneSource, out source) || source == null) source = "";
            string passive;
            if (!customData.TryGetValue(KeyBonePassive, out passive) || passive == null) passive = "";

            data = new BoneItemSaveData
            {
                ItemSchemaVersion = ver,
                IsFutureSchema = ver > CurrentItemSchemaVersion,
                Slot = slot,
                Year = year,
                Affix = affix,
                Source = source,
                Passive = passive
            };
            return true;
        }
    }

    public sealed class RingItemSaveData
    {
        public int ItemSchemaVersion;
        public bool IsFutureSchema;
        public int Year;
        public string AffixCsv = "";
    }

    public sealed class BoneItemSaveData
    {
        public int ItemSchemaVersion;
        public bool IsFutureSchema;
        public string Slot = "";
        public int Year;
        public string Affix = "";
        public string Source = "";
        public string Passive = "";
    }
}
