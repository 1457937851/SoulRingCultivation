using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    /// <summary>`wuhun.csv`（V2，14 列，`|` 分隔）的一行。</summary>
    public sealed class WuhunRowV2
    {
        public string WuhunId = "";
        public string Category = "";
        public string Name = "";
        public string Alias = "";
        public int TwoHandedFlag;
        public bool TwoHanded;
        public float BasePanelMult = 1f;
        public float GrowthMult = 1f;
        // M4-02 切片 A1 新增：附体染色（#RRGGBB，仅 beast/boss 非空）与附体局部形态套件名
        public string TintRgb = "";
        public string FormKit = "";
        // M5-01 切片 1a 新增：玩法定位剖面（profile）与三维倾向（高/中/低）与虚弱定位
        public string Profile = "";
        public string TriSpeed = "";
        public string TriAtkSpd = "";
        public string TriArmor = "";
        public string WeaknessProfile = "";
        public int Line;
    }

    /// <summary>`active_skill_defs.csv`（17 列）的一行。</summary>
    public sealed class ActiveSkillRowV2
    {
        public string SkillId = "";
        public string WuhunId = "";
        public int Slot;
        public string School = "";
        public string NameBase = "";
        public string DisplayDesc = "";
        public string TemplateRef = "";
        public float Cd;
        public float SpiritCost;
        public float SpiritDrainPerSec;
        public float DmgScale;
        public SkillTargeting Targeting;
        public SkillParamMap TargetParams = SkillParamMap.Empty;
        public SkillDelivery Delivery;
        public SkillParamMap DeliveryParams = SkillParamMap.Empty;
        public List<SkillPayloadSpec> Payloads = new List<SkillPayloadSpec>();
        public SkillSpecialHandler SpecialHandler;
        public int Line;

        public bool HasPayload(SkillPayloadKind kind)
        {
            for (int i = 0; i < Payloads.Count; i++)
            {
                if (Payloads[i].Kind == kind) return true;
            }
            return false;
        }
    }

    /// <summary>`passive_skill_defs.csv`（11 列）的一行。</summary>
    public sealed class PassiveSkillRowV2
    {
        public string SkillId = "";
        public string WuhunId = "";
        public int Slot;
        public string NameBase = "";
        public string DisplayDesc = "";
        public PassiveMode Mode;
        public PassiveTrigger Trigger;
        public SkillParamMap Condition = SkillParamMap.Empty;
        public string ScopeTag = "";
        public SkillParamMap Effects = SkillParamMap.Empty;
        public SkillSpecialHandler SpecialHandler;
        public int Line;
    }

    /// <summary>`skill_presentation.csv`（9 列）的一行。</summary>
    public sealed class SkillPresentationRowV2
    {
        public string SkillId = "";
        public string AnimSpec = "";
        public string EffectText = "";
        public string SoundKey = "";
        public float Volume = 1f;
        public float Pitch = 1f;
        public string VfxPreset = "";
        public string VfxColor = "";
        public float VfxScale = 1f;
        public int Line;
    }

    /// <summary>
    /// M2 四张 `|` 分隔 CSV 的结构层解析器。
    /// 这里只管「写得对不对」（编码、换行、表头、列数、枚举、参数语法）；
    /// 行数、唯一性、外键、范围、重名、音频存在性等跨表门禁在 <see cref="FourCsvValidator"/>。
    /// </summary>
    public static class SkillCsvV2Parser
    {
        public const char Separator = '|';

        public static readonly IReadOnlyList<string> WuhunColumns = new[]
        {
            "wuhun_id", "wuhun_category", "wuhun_name", "alias", "two_handed", "base_panel_mult", "growth_mult",
            "tint_rgb", "form_kit", "profile", "tri_speed", "tri_atkspd", "tri_armor", "weakness_profile"
        };

        public static readonly IReadOnlyList<string> ActiveColumns = new[]
        {
            "skill_id", "wuhun_id", "slot", "school", "name_base", "display_desc", "template_ref",
            "cd", "spirit_cost", "spirit_drain_per_sec", "dmg_scale",
            "targeting", "target_params", "delivery", "delivery_params", "payloads", "special_handler"
        };

        public static readonly IReadOnlyList<string> PassiveColumns = new[]
        {
            "skill_id", "wuhun_id", "slot", "name_base", "display_desc",
            "mode", "trigger", "condition", "scope_tag", "effects", "special_handler"
        };

        public static readonly IReadOnlyList<string> PresentationColumns = new[]
        {
            "skill_id", "anim_spec", "effect_text", "sound_key", "volume", "pitch",
            "vfx_preset", "vfx_color", "vfx_scale"
        };

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        // ============================================================================================
        // 编码与换行门禁
        // ============================================================================================

        /// <summary>
        /// 严格校验「UTF-8 无 BOM + 仅 LF 换行 + 合法 UTF-8 字节」。
        /// 返回 null 表示通过，否则返回可直接打日志的错误说明。
        /// </summary>
        public static string ValidateUtf8NoBomAndLf(byte[] rawBytes, string fileName)
        {
            string text;
            string error;
            return TryDecodeUtf8(rawBytes, fileName, out text, out error) ? null : error;
        }

        /// <summary>字符串版本的同一条门禁（供已经以文本形式持有内容的调用方复用）。</summary>
        public static string ValidateTextNoBomAndLf(string text, string fileName)
        {
            if (text == null || text.Length == 0) return fileName + " 内容为空";
            if (text[0] == '\uFEFF') return fileName + " 含 UTF-8 BOM，必须保存为 UTF-8 无 BOM";
            int cr = text.IndexOf('\r');
            if (cr >= 0) return fileName + ":" + (LineNumberAt(text, cr).ToString(CultureInfo.InvariantCulture)) + " 含 CR（\\r），必须统一为 LF 换行";
            return null;
        }

        public static bool TryDecodeUtf8(byte[] rawBytes, string fileName, out string text, out string error)
        {
            text = null;
            error = null;
            if (rawBytes == null || rawBytes.Length == 0)
            {
                error = fileName + " 内容为空";
                return false;
            }
            if (rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF)
            {
                error = fileName + " 含 UTF-8 BOM（EF BB BF），必须保存为 UTF-8 无 BOM";
                return false;
            }
            for (int i = 0; i < rawBytes.Length; i++)
            {
                if (rawBytes[i] != 0x0D) continue;
                error = fileName + ":" + (ByteLineNumberAt(rawBytes, i).ToString(CultureInfo.InvariantCulture))
                        + " 含 CR（\\r），必须统一为 LF 换行";
                return false;
            }
            if (!IsValidUtf8(rawBytes))
            {
                error = fileName + " 不是合法的 UTF-8 编码";
                return false;
            }
            text = StrictUtf8.GetString(rawBytes);
            return ValidateTextNoBomAndLf(text, fileName) == null;
        }

        private static int LineNumberAt(string text, int index)
        {
            int line = 1;
            for (int i = 0; i < index && i < text.Length; i++)
            {
                if (text[i] == '\n') line++;
            }
            return line;
        }

        private static int ByteLineNumberAt(byte[] raw, int index)
        {
            int line = 1;
            for (int i = 0; i < index && i < raw.Length; i++)
            {
                if (raw[i] == 0x0A) line++;
            }
            return line;
        }

        /// <summary>
        /// 纯函数 UTF-8 合法性校验（RFC 3629：拒绝过长编码、代理区、> U+10FFFF）。
        /// 刻意不用 try/catch 解码：Core 层保持「零空/静默 catch」门禁不受影响。
        /// </summary>
        private static bool IsValidUtf8(byte[] bytes)
        {
            int n = bytes.Length;
            int i = 0;
            while (i < n)
            {
                byte b = bytes[i];
                if (b < 0x80)
                {
                    i++;
                    continue;
                }

                int extra;
                byte lo = 0x80;
                byte hi = 0xBF;
                if (b >= 0xC2 && b <= 0xDF)
                {
                    extra = 1;
                }
                else if (b == 0xE0)
                {
                    extra = 2;
                    lo = 0xA0;
                }
                else if (b >= 0xE1 && b <= 0xEC)
                {
                    extra = 2;
                }
                else if (b == 0xED)
                {
                    extra = 2;
                    hi = 0x9F;
                }
                else if (b >= 0xEE && b <= 0xEF)
                {
                    extra = 2;
                }
                else if (b == 0xF0)
                {
                    extra = 3;
                    lo = 0x90;
                }
                else if (b >= 0xF1 && b <= 0xF3)
                {
                    extra = 3;
                }
                else if (b == 0xF4)
                {
                    extra = 3;
                    hi = 0x8F;
                }
                else
                {
                    return false;
                }

                if (i + extra >= n) return false;
                byte b1 = bytes[i + 1];
                if (b1 < lo || b1 > hi) return false;
                for (int k = 2; k <= extra; k++)
                {
                    byte bk = bytes[i + k];
                    if (bk < 0x80 || bk > 0xBF) return false;
                }
                i += extra + 1;
            }
            return true;
        }

        // ============================================================================================
        // 解析入口
        // ============================================================================================

        public static List<WuhunRowV2> ParseWuhunCsv(string text, string fileName, IList<string> errors)
        {
            var rows = new List<WuhunRowV2>();
            var lines = SplitDataRows(text, fileName, WuhunColumns, errors);
            for (int i = 0; i < lines.Count; i++)
            {
                string[] c = lines[i].Text.Split(Separator);
                var row = new WuhunRowV2
                {
                    Line = lines[i].Line,
                    WuhunId = c[0].Trim(),
                    Category = c[1].Trim(),
                    Name = c[2].Trim(),
                    Alias = c[3].Trim()
                };
                int flag;
                if (!TryParseInt(c[4], out flag))
                {
                    AddError(errors, fileName, row.Line, "two_handed 值 '" + c[4].Trim() + "' 不是整数（只能是 0 或 1）");
                    continue;
                }
                row.TwoHandedFlag = flag;
                row.TwoHanded = flag == 1;

                float baseMult;
                if (!SkillParamSyntax.TryParseNumber(c[5], out baseMult))
                {
                    AddError(errors, fileName, row.Line, "base_panel_mult 值 '" + c[5].Trim() + "' 不是数字");
                    continue;
                }
                float growth;
                if (!SkillParamSyntax.TryParseNumber(c[6], out growth))
                {
                    AddError(errors, fileName, row.Line, "growth_mult 值 '" + c[6].Trim() + "' 不是数字");
                    continue;
                }
                row.BasePanelMult = baseMult;
                row.GrowthMult = growth;
                row.TintRgb = c[7].Trim();
                row.FormKit = c[8].Trim();
                row.Profile = c[9].Trim();
                row.TriSpeed = c[10].Trim();
                row.TriAtkSpd = c[11].Trim();
                row.TriArmor = c[12].Trim();
                row.WeaknessProfile = c[13].Trim();
                rows.Add(row);
            }
            return rows;
        }

        /// <param name="warnings">警告通道（可选）。**退役批 R4b 起墓碑映射已摘空**（`active_skill_defs.csv` 22 行
        /// 的退役 `special_handler` 已真改清空）⇒ 本通道目前**没有报警来源**，保留它是为了不改调用方签名；
        /// 退役值/拼写错现在一律走硬错（`special_handler` 只认 6 个活钩子 + 空/`none`）。</param>
        public static List<ActiveSkillRowV2> ParseActiveCsv(string text, string fileName, IList<string> errors, IList<string> warnings = null)
        {
            var rows = new List<ActiveSkillRowV2>();
            var lines = SplitDataRows(text, fileName, ActiveColumns, errors);
            for (int i = 0; i < lines.Count; i++)
            {
                string[] c = lines[i].Text.Split(Separator);
                int line = lines[i].Line;
                var row = new ActiveSkillRowV2
                {
                    Line = line,
                    SkillId = c[0].Trim(),
                    WuhunId = c[1].Trim(),
                    School = c[3].Trim(),
                    NameBase = c[4].Trim(),
                    DisplayDesc = c[5].Trim(),
                    TemplateRef = c[6].Trim()
                };

                int slot;
                if (!TryParseInt(c[2], out slot))
                {
                    AddError(errors, fileName, line, "slot 值 '" + c[2].Trim() + "' 不是整数");
                    continue;
                }
                row.Slot = slot;

                bool ok = true;
                ok &= TryReadFloat(c[7], "cd", fileName, line, errors, out row.Cd);
                ok &= TryReadFloat(c[8], "spirit_cost", fileName, line, errors, out row.SpiritCost);
                ok &= TryReadFloat(c[9], "spirit_drain_per_sec", fileName, line, errors, out row.SpiritDrainPerSec);
                ok &= TryReadFloat(c[10], "dmg_scale", fileName, line, errors, out row.DmgScale);
                if (!ok) continue;

                SkillTargeting targeting;
                if (!SkillV2Enums.TryParseTargeting(c[11], out targeting))
                {
                    AddError(errors, fileName, line, "targeting 值 '" + c[11].Trim() + "' 非法（合法值：" + SkillV2Enums.TargetingWireList + "）");
                    continue;
                }
                row.Targeting = targeting;

                SkillParamMap targetParams;
                string paramError;
                if (!SkillParamRules.TryParseTargetParams(targeting, c[12], out targetParams, out paramError))
                {
                    AddError(errors, fileName, line, "target_params 非法：" + paramError);
                    continue;
                }
                row.TargetParams = targetParams;

                SkillDelivery delivery;
                if (!SkillV2Enums.TryParseDelivery(c[13], out delivery))
                {
                    AddError(errors, fileName, line, "delivery 值 '" + c[13].Trim() + "' 非法（合法值：" + SkillV2Enums.DeliveryWireList + "）");
                    continue;
                }
                row.Delivery = delivery;

                SkillParamMap deliveryParams;
                if (!SkillParamRules.TryParseDeliveryParams(delivery, c[14], out deliveryParams, out paramError))
                {
                    AddError(errors, fileName, line, "delivery_params 非法：" + paramError);
                    continue;
                }
                row.DeliveryParams = deliveryParams;

                List<SkillPayloadSpec> payloads;
                if (!SkillParamRules.TryParsePayloads(c[15], out payloads, out paramError))
                {
                    AddError(errors, fileName, line, "payloads 非法：" + paramError);
                    continue;
                }
                row.Payloads = payloads;

                SkillSpecialHandler handler;
                if (!SkillV2Enums.TryParseSpecialHandler(c[16], out handler))
                {
                    // 退役批 R4b：墓碑容忍已摘空（CSV 22 行已真改清空）⇒ 退役值/陌名词一律硬错。
                    AddError(errors, fileName, line, "special_handler 值 '" + c[16].Trim() + "' 非法（只能留空或填：" + SkillV2Enums.SpecialHandlerWireList + "）");
                    continue;
                }
                row.SpecialHandler = handler;

                rows.Add(row);
            }
            return rows;
        }

        /// <param name="warnings">同上（警告通道保留，当前无报警来源；兼容调用方签名）。</param>
        public static List<PassiveSkillRowV2> ParsePassiveCsv(string text, string fileName, IList<string> errors, IList<string> warnings = null)
        {
            var rows = new List<PassiveSkillRowV2>();
            var lines = SplitDataRows(text, fileName, PassiveColumns, errors);
            for (int i = 0; i < lines.Count; i++)
            {
                string[] c = lines[i].Text.Split(Separator);
                int line = lines[i].Line;
                var row = new PassiveSkillRowV2
                {
                    Line = line,
                    SkillId = c[0].Trim(),
                    WuhunId = c[1].Trim(),
                    NameBase = c[3].Trim(),
                    DisplayDesc = c[4].Trim(),
                    ScopeTag = c[8].Trim()
                };

                int slot;
                if (!TryParseInt(c[2], out slot))
                {
                    AddError(errors, fileName, line, "slot 值 '" + c[2].Trim() + "' 不是整数");
                    continue;
                }
                row.Slot = slot;

                PassiveMode mode;
                if (!SkillV2Enums.TryParsePassiveMode(c[5], out mode))
                {
                    AddError(errors, fileName, line, "mode 值 '" + c[5].Trim() + "' 非法（合法值：" + SkillV2Enums.PassiveModeWireList + "）");
                    continue;
                }
                row.Mode = mode;

                PassiveTrigger trigger;
                if (!SkillV2Enums.TryParsePassiveTrigger(c[6], out trigger))
                {
                    AddError(errors, fileName, line, "trigger 值 '" + c[6].Trim() + "' 非法（合法值：" + SkillV2Enums.PassiveTriggerWireList + "）");
                    continue;
                }
                row.Trigger = trigger;

                if (!SkillV2Enums.IsPassiveTriggerAllowed(mode, trigger))
                {
                    AddError(errors, fileName, line,
                        "mode=" + SkillV2Enums.ToWire(mode) + " 不允许 trigger=" + SkillV2Enums.ToWire(trigger)
                        + "（该 mode 只接受：" + SkillV2Enums.DescribeAllowedTriggers(mode) + "）");
                    continue;
                }

                SkillParamMap condition;
                string paramError;
                if (!SkillParamRules.TryParseCondition(trigger, c[7], out condition, out paramError))
                {
                    AddError(errors, fileName, line, "condition 非法：" + paramError);
                    continue;
                }
                row.Condition = condition;

                SkillParamMap effects;
                if (!SkillParamRules.TryParseEffects(c[9], out effects, out paramError))
                {
                    AddError(errors, fileName, line, "effects 非法：" + paramError);
                    continue;
                }
                row.Effects = effects;

                SkillSpecialHandler handler;
                if (!SkillV2Enums.TryParseSpecialHandler(c[10], out handler))
                {
                    // 退役批 R4b：墓碑容忍已摘空（同主动表口径）⇒ 退役值/陌名词一律硬错。
                    AddError(errors, fileName, line, "special_handler 值 '" + c[10].Trim() + "' 非法（只能留空或填：" + SkillV2Enums.SpecialHandlerWireList + "）");
                    continue;
                }
                row.SpecialHandler = handler;

                rows.Add(row);
            }
            return rows;
        }

        public static List<SkillPresentationRowV2> ParsePresentationCsv(string text, string fileName, IList<string> errors)
        {
            var rows = new List<SkillPresentationRowV2>();
            var lines = SplitDataRows(text, fileName, PresentationColumns, errors);
            for (int i = 0; i < lines.Count; i++)
            {
                string[] c = lines[i].Text.Split(Separator);
                int line = lines[i].Line;
                var row = new SkillPresentationRowV2
                {
                    Line = line,
                    SkillId = c[0].Trim(),
                    AnimSpec = c[1].Trim(),
                    EffectText = c[2].Trim(),
                    SoundKey = c[3].Trim(),
                    VfxPreset = c[6].Trim(),
                    VfxColor = c[7].Trim()
                };

                bool ok = true;
                ok &= TryReadFloat(c[4], "volume", fileName, line, errors, out row.Volume);
                ok &= TryReadFloat(c[5], "pitch", fileName, line, errors, out row.Pitch);
                ok &= TryReadFloat(c[8], "vfx_scale", fileName, line, errors, out row.VfxScale);
                if (!ok) continue;

                rows.Add(row);
            }
            return rows;
        }

        // ============================================================================================
        // 公共小工具
        // ============================================================================================

        /// <summary>
        /// 原版 prefab 音效键判定（2026-12-24 兽/首領音效批，单源）：`skill_presentation.csv` 的 `sound_key` 允许两种形态——
        ///   · 自建 wav：`file:<name>.wav`（走 <see cref="NormalizeSoundKey"/> + 盘面存在校验）；
        ///   · 原版 prefab 名：`sfx_*` 或 `Enemy_*`（来自 Valheim SoftRef manifest，如 `sfx_wolf_alerted` / `Enemy_Barka_Idle`），
        ///     运行时由宿主 `SkillSounds.PlayPrefab` 从 ZNetScene 取件，不进 data/Sounds，故不做盘面存在校验。
        /// 只认闭集形状（前缀区分大小写；尾部限 `[A-Za-z0-9_]+`），其余拼法一律按 wav 口径或报错。
        /// </summary>
        public static bool IsVanillaPrefabSoundKey(string rawSoundKey)
        {
            string s = rawSoundKey == null ? "" : rawSoundKey.Trim();
            if (s.Length == 0) return false;
            bool hasPrefix = s.StartsWith("sfx_", StringComparison.Ordinal)
                || s.StartsWith("Enemy_", StringComparison.Ordinal);
            if (!hasPrefix) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';
                if (!ok) return false;
            }
            // 前缀本身已含 `sfx_`/`Enemy_`，至少还得有尾字符（拒绝 `sfx_` / `Enemy_` 裸前缀）
            return s.Length > (s.StartsWith("Enemy_", StringComparison.Ordinal) ? 6 : 4);
        }

        /// <summary>把 `sound_key` 归一化成 `<name>.wav`：允许 `file:` / `Sounds/` 前缀与显式 `.wav` 后缀。</summary>
        public static string NormalizeSoundKey(string rawSoundKey)
        {
            string s = rawSoundKey == null ? "" : rawSoundKey.Trim();
            if (s.Length == 0) return "";
            if (s.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) s = s.Substring(5).Trim();
            s = s.Replace('\\', '/');
            int slash = s.LastIndexOf('/');
            if (slash >= 0) s = s.Substring(slash + 1);
            if (s.Length == 0) return "";
            if (!s.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) s = s + ".wav";
            return s;
        }

        private static bool TryParseInt(string raw, out int value)
        {
            value = 0;
            if (string.IsNullOrEmpty(raw)) return false;
            return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryReadFloat(string raw, string column, string fileName, int line, IList<string> errors, out float value)
        {
            if (SkillParamSyntax.TryParseNumber(raw, out value)) return true;
            AddError(errors, fileName, line, column + " 值 '" + (raw == null ? "" : raw.Trim()) + "' 不是数字");
            return false;
        }

        private static void AddError(IList<string> errors, string fileName, int line, string message)
        {
            if (errors == null) return;
            errors.Add(fileName + ":" + line.ToString(CultureInfo.InvariantCulture) + " " + message);
        }

        private sealed class RawRow
        {
            public int Line;
            public string Text;
        }

        /// <summary>
        /// 切分成「已确认列数正确」的数据行：跳过空行与 `#` 注释，首行必须是逐字相符的表头。
        /// </summary>
        private static List<RawRow> SplitDataRows(string text, string fileName, IReadOnlyList<string> columns, IList<string> errors)
        {
            var list = new List<RawRow>();
            string textError = ValidateTextNoBomAndLf(text, fileName);
            if (textError != null)
            {
                if (errors != null) errors.Add(textError);
                return list;
            }

            string expected = string.Join(Separator.ToString(), JoinColumns(columns));
            string[] lines = text.Split('\n');
            int count = lines.Length;
            if (count > 0 && lines[count - 1].Length == 0) count--;

            bool headerSeen = false;
            for (int i = 0; i < count; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                if (line[0] == '#') continue;
                if (!headerSeen)
                {
                    headerSeen = true;
                    if (!string.Equals(line, expected, StringComparison.Ordinal))
                    {
                        AddError(errors, fileName, i + 1, "表头不符：应为 '" + expected + "'，实际 '" + line + "'");
                        return list;
                    }
                    continue;
                }
                string[] cols = line.Split(Separator);
                if (cols.Length != columns.Count)
                {
                    AddError(errors, fileName, i + 1, "列数 " + cols.Length.ToString(CultureInfo.InvariantCulture)
                        + " 不符（应为 " + columns.Count.ToString(CultureInfo.InvariantCulture) + " 列）");
                    continue;
                }
                list.Add(new RawRow { Line = i + 1, Text = line });
            }

            if (!headerSeen) AddError(errors, fileName, 1, "缺少表头行（应为 '" + expected + "'）");
            return list;
        }

        private static string[] JoinColumns(IReadOnlyList<string> columns)
        {
            var arr = new string[columns.Count];
            for (int i = 0; i < columns.Count; i++) arr[i] = columns[i];
            return arr;
        }
    }
}
