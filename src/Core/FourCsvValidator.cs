using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    /// <summary>四张表的原始输入（文本优先，其次字节；字节路径会强制校验 UTF-8 无 BOM + LF）。</summary>
    public sealed class FourCsvSourceData
    {
        public string WuhunText;
        public string ActiveText;
        public string PassiveText;
        public string PresentationText;

        public byte[] WuhunBytes;
        public byte[] ActiveBytes;
        public byte[] PassiveBytes;
        public byte[] PresentationBytes;

        public string WuhunFileName = CoreTableCatalog.CoreTableFiles[0];
        public string ActiveFileName = CoreTableCatalog.CoreTableFiles[1];
        public string PassiveFileName = CoreTableCatalog.CoreTableFiles[2];
        public string PresentationFileName = CoreTableCatalog.CoreTableFiles[3];

        public static FourCsvSourceData FromTexts(string wuhun, string active, string passive, string presentation)
        {
            return new FourCsvSourceData
            {
                WuhunText = wuhun,
                ActiveText = active,
                PassiveText = passive,
                PresentationText = presentation
            };
        }

        public static FourCsvSourceData FromBytes(byte[] wuhun, byte[] active, byte[] passive, byte[] presentation)
        {
            return new FourCsvSourceData
            {
                WuhunBytes = wuhun,
                ActiveBytes = active,
                PassiveBytes = passive,
                PresentationBytes = presentation
            };
        }
    }

    /// <summary>四表校验选项：全量/局部模式 + `.wav` 资源清单（函数探针或集合二选一）。</summary>
    public sealed class FourCsvValidatorOptions
    {
        /// <summary>true = 全量门禁（56 / 505 / 504 / 表现表行数 与 55 条真身联动）；false = 局部数据自检。</summary>
        public bool FullDataset = true;

        /// <summary>
        /// 仅在表现表有行、`active_skill_defs.csv` / `passive_skill_defs.csv` 无行的「v4 侧主动技能基 ID」闭集
        /// （2026-12-24 器武魂音效批：v4 内置库里 W01/02/03/19/20/21 槽 10~12、W16 槽 10 与 6 条 `SHARED_*` 共 19 个基 ID）。
        /// 这是 active + passive 主键之外**唯一**允许出现表现行的来源：
        ///   · 校验器要求此集合里每个 id 都必须在表现表里有行（缺一报错）；
        ///   · 表现表里除 active + passive ∪ 本集合之外的任何行仍按「孤儿表现行」硬拒（不是放宽）。
        /// 调用方必须从随包内置库实测派生后注入（GateTool 读 data/ 下的随包内置库 JSON，xUnit 同源）；
        /// null / 空 ⇒ 沿用旧口径（表现表只准覆盖 active + passive 的 1009 行）。
        /// </summary>
        public IReadOnlyCollection<string> ExtraPresentationSkillIds;

        /// <summary>归一化后的 `.wav` 文件名探针（如 `sword_wave.wav`）。优先于 <see cref="AvailableWavKeys"/>。</summary>
        public Func<string, bool> WavExists;

        /// <summary>动作名探针：token 是否存在于运行时 Animator Trigger 基线。null = 跳过动作名白名单校验（bootstrap 态）。</summary>
        public Func<string, bool> AnimTriggerExists;

        /// <summary>可用的 `.wav` 文件名集合（`x` 与 `x.wav` 两种写法都接受，内部统一归一化）。</summary>
        public IReadOnlyCollection<string> AvailableWavKeys;

        public static FourCsvValidatorOptions Full(IEnumerable<string> wavKeys)
        {
            return new FourCsvValidatorOptions { FullDataset = true, AvailableWavKeys = ToCollection(wavKeys) };
        }

        public static FourCsvValidatorOptions Partial(IEnumerable<string> wavKeys)
        {
            return new FourCsvValidatorOptions { FullDataset = false, AvailableWavKeys = ToCollection(wavKeys) };
        }

        public static FourCsvValidatorOptions Full(Func<string, bool> wavExists)
        {
            return new FourCsvValidatorOptions { FullDataset = true, WavExists = wavExists };
        }

        public static FourCsvValidatorOptions Full(Func<string, bool> wavExists, Func<string, bool> animTriggerExists)
        {
            return new FourCsvValidatorOptions { FullDataset = true, WavExists = wavExists, AnimTriggerExists = animTriggerExists };
        }

        public static FourCsvValidatorOptions Partial(Func<string, bool> wavExists)
        {
            return new FourCsvValidatorOptions { FullDataset = false, WavExists = wavExists };
        }

        public static FourCsvValidatorOptions Partial(Func<string, bool> wavExists, Func<string, bool> animTriggerExists)
        {
            return new FourCsvValidatorOptions { FullDataset = false, WavExists = wavExists, AnimTriggerExists = animTriggerExists };
        }

        private static IReadOnlyCollection<string> ToCollection(IEnumerable<string> keys)
        {
            if (keys == null) return null;
            var list = new List<string>();
            foreach (string k in keys) list.Add(k);
            return list;
        }
    }

    /// <summary>四表校验结果：错误清单 + 各表行数摘要。</summary>
    public sealed class FourCsvValidationReport
    {
        public readonly List<string> Errors = new List<string>();

        /// <summary>
        /// 警告通道（模块组装化批 B5b 新增）：不影响 <see cref="IsValid"/>。
        /// 当前唯一生产者 = CSV 的 `special_handler` **墓碑映射**（战斗 4 个退役值认 none）；
        /// 放在这里是为了让校验入口有一条非致命的登记面，而不是把可灰不灰的事报成错误。
        /// </summary>
        public readonly List<string> Warnings = new List<string>();

        public int WuhunCount;
        public int ActiveCount;
        public int PassiveCount;
        public int PresentationCount;

        /// <summary>anim_spec 动作名白名单校验命中数（token 存在于运行时 Trigger 基线）。</summary>
        public int AnimTriggerKnownCount;

        /// <summary>anim_spec 动作名白名单校验未命中数（token 不在运行时 Trigger 基线）。</summary>
        public int AnimTriggerUnknownCount;

        public bool IsValid { get { return Errors.Count == 0; } }

        public string ToReport()
        {
            var sb = new StringBuilder();
            if (IsValid)
            {
                sb.Append("4-CSV OK -> wuhun=").Append(WuhunCount.ToString(CultureInfo.InvariantCulture))
                  .Append(", active=").Append(ActiveCount.ToString(CultureInfo.InvariantCulture))
                  .Append(", passive=").Append(PassiveCount.ToString(CultureInfo.InvariantCulture))
                  .Append(", presentation=").Append(PresentationCount.ToString(CultureInfo.InvariantCulture));
                AppendWarnings(sb);
                return sb.ToString();
            }
            sb.Append("4-CSV FAIL (").Append(Errors.Count.ToString(CultureInfo.InvariantCulture)).Append(" 项)");
            for (int i = 0; i < Errors.Count; i++)
            {
                sb.Append('\n').Append("FAIL ").Append(Errors[i]);
            }
            AppendWarnings(sb);
            return sb.ToString();
        }

        private void AppendWarnings(StringBuilder sb)
        {
            for (int i = 0; i < Warnings.Count; i++)
            {
                sb.Append('\n').Append("WARN ").Append(Warnings[i]);
            }
        }
    }

    /// <summary>
    /// 四张 `|` 分隔 CSV 的跨表静态门禁（工单 03）。
    /// 覆盖：编码/换行、表头与列数、56 武魂与双手倍率、唯一 `skill_id`、外键、
    /// `cd`/耗魂/倍率的 ADR-0007 4 档窗口（按技能自身属性定档，不按槽号）、原语枚举与参数、
    /// `ally_damage_share` 冲突、表现表双向外键与 `.wav` 物理存在性、
    /// `.wav` 16-bit PCM 容器可读性、55 条真身联动、`B18~B28` 防克隆改名。
    /// </summary>
    public static class FourCsvValidator
    {
        public const int ExpectedWuhunCount = 56;
        public const int ExpectedActiveCount = 505;
        public const int ExpectedPassiveCount = 504;
        /// <summary>active + passive 主键总数（表现表「旧 1:1 口径」基线行数 = 505 + 504）。</summary>
        public const int ExpectedOwnedPresentationCount = 1009;
        /// <summary>全量真实数据表现表行数：505 主动 + 504 被动 + 19 条 v4-only 主动基行（2026-12-24 器武魂音效批）= 1028。</summary>
        public const int ExpectedPresentationCount = 1028;
        /// <summary>v4 内置库有定义但主动/被动 CSV 无行的主动技能基 ID 个数（13 条 W 槽 10~12/槽 10 + 6 条 SHARED_*）。</summary>
        public const int ExpectedExtraPresentationCount = 19;
        public const int ExpectedWeaponCount = 20;
        public const int ExpectedBeastCount = 28;
        public const int ExpectedBossCount = 8;
        public const int MinTrueBodyLinkSkills = 55;

        public const float TwoHandedBasePanelMult = 1.35f;
        public const float TwoHandedGrowthMult = 1.25f;

        public const float MinCd = 6f;
        public const float MaxCd = 30f;

        public const float FloatTolerance = 0.0005f;

        /// <summary>引导技固定落在第 4 档；非引导技只能落在 1~3 档。</summary>
        public const int ChannelHoldTier = 4;

        /// <summary>
        /// 一条 ADR-0007 主动技档位窗口。档位由技能自身属性决定，**与槽位无关**：
        /// 引导技（`delivery == channel_hold`，例如万剑归宗这类持续引导）可能出现在任意槽位，
        /// 非引导的大招（3 档）也允许出现在 7~9 槽。
        /// </summary>
        public sealed class ActiveTierWindow
        {
            public int Tier;
            public string Label = "";

            /// <summary>true = 该档只接受 `delivery == channel_hold` 的引导技（唯一带持续耗魂的档）。</summary>
            public bool ChannelHoldOnly;

            public float CdMin;
            public float CdMax;
            public float SpiritMin;
            public float SpiritMax;
            public float DmgMin;
            public float DmgMax;
            public float DrainMin;
            public float DrainMax;

            /// <summary>`第 1 档(轻技/身法/短反击): cd 6-8s / 耗魂 10-15 / dmg_scale 1.3-1.6` 形式的一行摘要。</summary>
            public string Describe()
            {
                var sb = new StringBuilder();
                sb.Append("第 ").Append(Tier.ToString(CultureInfo.InvariantCulture)).Append(" 档(").Append(Label).Append("): cd ")
                  .Append(SkillParamSyntax.Fmt(CdMin)).Append('-').Append(SkillParamSyntax.Fmt(CdMax))
                  .Append("s / 耗魂 ").Append(SkillParamSyntax.Fmt(SpiritMin)).Append('-').Append(SkillParamSyntax.Fmt(SpiritMax));
                if (ChannelHoldOnly)
                {
                    sb.Append(" / spirit_drain_per_sec ").Append(SkillParamSyntax.Fmt(DrainMin)).Append('-').Append(SkillParamSyntax.Fmt(DrainMax));
                }
                sb.Append(" / dmg_scale ").Append(FmtScale(DmgMin)).Append('-').Append(FmtScale(DmgMax));
                return sb.ToString();
            }
        }

        /// <summary>
        /// ADR-0007（承接 14 号决策单）的 4 档 CD / 耗魂 / 倍率窗口。
        /// 1~3 档：`cd 6-8 / 12-15 / 22-30`、`耗魂 10-15 / 20-25 / 35-45`、`dmg_scale 1.3-1.6 / 2.0-2.4 / 3.0-3.6`；
        /// 4 档（仅引导）：`cd 20-25`、起手 `耗魂 8-15`、`spirit_drain_per_sec 8-12`、每段 `dmg_scale 0.6-1.2`。
        /// 无 `damage`/`dot` 负载的技能（纯辅助/产食物）不承担倍率，`dmg_scale` 允许为 0。
        /// </summary>
        public static readonly IReadOnlyList<ActiveTierWindow> ActiveTierWindows = new[]
        {
            new ActiveTierWindow
            {
                Tier = 1, Label = "轻技/身法/短反击",
                CdMin = 6f, CdMax = 8f, SpiritMin = 10f, SpiritMax = 15f, DmgMin = 1.3f, DmgMax = 1.6f
            },
            new ActiveTierWindow
            {
                Tier = 2, Label = "主力输出/常规盾奶",
                CdMin = 12f, CdMax = 15f, SpiritMin = 20f, SpiritMax = 25f, DmgMin = 2.0f, DmgMax = 2.4f
            },
            new ActiveTierWindow
            {
                Tier = 3, Label = "大招/领域/强控",
                CdMin = 22f, CdMax = 30f, SpiritMin = 35f, SpiritMax = 45f, DmgMin = 3.0f, DmgMax = 3.6f
            },
            new ActiveTierWindow
            {
                Tier = ChannelHoldTier, Label = "引导魂技", ChannelHoldOnly = true,
                CdMin = 20f, CdMax = 25f, SpiritMin = 8f, SpiritMax = 15f,
                DmgMin = 0.6f, DmgMax = 1.2f, DrainMin = 8f, DrainMax = 12f
            }
        };

        // 编号永久退役（**编号域**，与 SkillBaselineRetirementRules 的「运行时退役 19 武魂」不同域，
        // 全工坊化波 0 · S3 改名切割：旧名与本波退役集合同名不同义，混用会让「W09 编号跳域」和
        // 「W01–W21 运行时退役」被读成同一张表）。W09 已删、W14 从不存在（器武魂编号跳过 09/14）。
        /// <summary>W09 已永久退役；W14 从不存在（器武魂编号跳过 09/14）。</summary>
        public static readonly IReadOnlyList<string> PermanentlyRemovedWuhunIds = new[] { "W09" };

        /// <summary>最终 56 武魂清单：20 器 + 28 兽 + 8 Boss（W22 灵肴鼎为第 56 个）。</summary>
        public static IReadOnlyList<string> ExpectedWuhunIds()
        {
            var list = new List<string>(ExpectedWuhunCount);
            for (int i = 1; i <= 8; i++) list.Add("W" + i.ToString("00", CultureInfo.InvariantCulture));
            for (int i = 10; i <= 13; i++) list.Add("W" + i.ToString("00", CultureInfo.InvariantCulture));
            for (int i = 15; i <= 22; i++) list.Add("W" + i.ToString("00", CultureInfo.InvariantCulture));
            for (int i = 1; i <= 28; i++) list.Add("B" + i.ToString("00", CultureInfo.InvariantCulture));
            for (int i = 1; i <= 8; i++) list.Add("S" + i.ToString("00", CultureInfo.InvariantCulture));
            return list;
        }

        /// <summary>槽位合法区间只能是 1~9。档位不由槽位决定，见 <see cref="ActiveTierWindows"/>。</summary>
        public static bool IsValidSlot(int slot)
        {
            return slot >= 1 && slot <= 9;
        }

        /// <summary>
        /// W22 灵肴鼎扩池白名单：仅 W22 允许第 10 主动槽（其余 55 武魂仍只允许 1~9），
        /// 对应切片 5「生命链接加入 W22 池、扩池到 10 条主动候选」的尘拍板，不全局放宽槽位。
        /// </summary>
        public static bool IsW22ExtraSlot(string wuhunId, int slot)
        {
            return string.Equals(wuhunId, "W22", StringComparison.Ordinal) && slot == 10;
        }

        /// <summary>
        /// 按技能自身属性判定其是否落入 ADR-0007 的 4 档之一：返回 null 表示合法，否则返回可直接进报告的说明。
        /// 引导技（`delivery == channel_hold`）只允许第 4 档；非引导技必须 `spirit_drain_per_sec == 0` 且命中 1~3 档之一。
        /// 不含 `damage`/`dot` 负载的技能 `dmg_scale` 允许为 0（不承担倍率）。
        /// </summary>
        public static string CheckActiveTier(ActiveSkillRowV2 row)
        {
            if (row == null) return "主动技行为空，无法定档";

            bool channel = row.Delivery == SkillDelivery.ChannelHold;
            bool dmgIsNeutral = row.DmgScale == 0f && !HasDamagePayload(row);

            if (MatchTierWindow(row, channel, dmgIsNeutral) != null) return null;

            var sb = new StringBuilder();
            sb.Append("主动技参数未命中 ADR-0007 ").Append(channel ? "第 4 档引导窗口" : "非引导 1~3 档任一窗口");
            if (!channel)
            {
                sb.Append("（cd 全局 ").Append(SkillParamSyntax.Fmt(MinCd)).Append('-').Append(SkillParamSyntax.Fmt(MaxCd))
                  .Append(" 秒，且非引导技 spirit_drain_per_sec 必须为 0）");
            }
            sb.Append("；实际 ").Append(DescribeActual(row));

            // 逐档列出「差在哪个字段」，跨档乱配（cd 取 1 档、耗魂取 3 档）一眼可见
            sb.Append("；落差：");
            bool first = true;
            for (int i = 0; i < ActiveTierWindows.Count; i++)
            {
                var w = ActiveTierWindows[i];
                if (w.ChannelHoldOnly != channel) continue;
                string miss = DescribeMissFields(row, w, dmgIsNeutral);
                if (!first) sb.Append("；");
                first = false;
                sb.Append("第 ").Append(w.Tier.ToString(CultureInfo.InvariantCulture)).Append(" 档差在 ")
                  .Append(miss.Length == 0 ? "无" : miss);
            }
            sb.Append("（窗口：");
            first = true;
            for (int i = 0; i < ActiveTierWindows.Count; i++)
            {
                var w = ActiveTierWindows[i];
                if (w.ChannelHoldOnly != channel) continue;
                if (!first) sb.Append("；");
                first = false;
                sb.Append(w.Describe());
            }
            sb.Append("）");
            return sb.ToString();
        }

        private static ActiveTierWindow MatchTierWindow(ActiveSkillRowV2 row, bool channel, bool dmgIsNeutral)
        {
            for (int i = 0; i < ActiveTierWindows.Count; i++)
            {
                var w = ActiveTierWindows[i];
                if (w.ChannelHoldOnly != channel) continue;
                if (DescribeMissFields(row, w, dmgIsNeutral).Length == 0) return w;
            }
            return null;
        }

        private static string DescribeMissFields(ActiveSkillRowV2 row, ActiveTierWindow w, bool dmgIsNeutral)
        {
            var miss = new List<string>();
            if (!InBand(row.Cd, w.CdMin, w.CdMax)) miss.Add("cd");
            if (!InBand(row.SpiritCost, w.SpiritMin, w.SpiritMax)) miss.Add("spirit_cost");
            if (w.ChannelHoldOnly)
            {
                if (!InBand(row.SpiritDrainPerSec, w.DrainMin, w.DrainMax)) miss.Add("spirit_drain_per_sec");
            }
            else if (row.SpiritDrainPerSec != 0f)
            {
                // 非引导技不允许持续耗魂（14 号决策单：只有引导技扣每秒魂力）
                miss.Add("spirit_drain_per_sec");
            }
            if (!dmgIsNeutral && !InBand(row.DmgScale, w.DmgMin, w.DmgMax)) miss.Add("dmg_scale");
            return miss.Count == 0 ? "" : string.Join(", ", miss);
        }

        /// <summary>倍率展示统一保留一位小数（`2.0-2.4` 而不是 `2-2.4`）。</summary>
        private static string FmtScale(float value)
        {
            return value.ToString("0.0#", CultureInfo.InvariantCulture);
        }

        private static string DescribeActual(ActiveSkillRowV2 row)
        {
            var sb = new StringBuilder();
            sb.Append("cd=").Append(SkillParamSyntax.Fmt(row.Cd))
              .Append(", spirit_cost=").Append(SkillParamSyntax.Fmt(row.SpiritCost))
              .Append(", spirit_drain_per_sec=").Append(SkillParamSyntax.Fmt(row.SpiritDrainPerSec))
              .Append(", dmg_scale=").Append(SkillParamSyntax.Fmt(row.DmgScale))
              .Append(", delivery=").Append(SkillV2Enums.ToWire(row.Delivery));
            return sb.ToString();
        }

        private static bool HasDamagePayload(ActiveSkillRowV2 row)
        {
            return row.HasPayload(SkillPayloadKind.Damage) || row.HasPayload(SkillPayloadKind.Dot);
        }

        /// <summary>浮点区间比较带 <see cref="FloatTolerance"/> 容差，避免十进制字面量解析误差误伤边界值。</summary>
        private static bool InBand(float value, float min, float max)
        {
            return value >= min - FloatTolerance && value <= max + FloatTolerance;
        }

        // ============================================================================================
        // 入口
        // ============================================================================================

        public static FourCsvValidationReport Validate(FourCsvSourceData input, FourCsvValidatorOptions options)
        {
            var report = new FourCsvValidationReport();
            if (input == null)
            {
                report.Errors.Add("未提供四表输入");
                return report;
            }
            var opt = options ?? new FourCsvValidatorOptions();

            string wuhunText = ResolveText(input.WuhunText, input.WuhunBytes, input.WuhunFileName, report);
            string activeText = ResolveText(input.ActiveText, input.ActiveBytes, input.ActiveFileName, report);
            string passiveText = ResolveText(input.PassiveText, input.PassiveBytes, input.PassiveFileName, report);
            string presentationText = ResolveText(input.PresentationText, input.PresentationBytes, input.PresentationFileName, report);
            if (wuhunText == null || activeText == null || passiveText == null || presentationText == null) return report;

            var wuhun = SkillCsvV2Parser.ParseWuhunCsv(wuhunText, input.WuhunFileName, report.Errors);
            var active = SkillCsvV2Parser.ParseActiveCsv(activeText, input.ActiveFileName, report.Errors, report.Warnings);
            var passive = SkillCsvV2Parser.ParsePassiveCsv(passiveText, input.PassiveFileName, report.Errors, report.Warnings);
            var presentation = SkillCsvV2Parser.ParsePresentationCsv(presentationText, input.PresentationFileName, report.Errors);

            report.WuhunCount = wuhun.Count;
            report.ActiveCount = active.Count;
            report.PassiveCount = passive.Count;
            report.PresentationCount = presentation.Count;

            var wuhunIds = new HashSet<string>(StringComparer.Ordinal);
            ValidateWuhun(wuhun, input.WuhunFileName, opt, report, wuhunIds);
            ValidateActive(active, input.ActiveFileName, wuhunIds, opt, report);
            ValidatePassive(passive, input.PassiveFileName, wuhunIds, opt, report);
            ValidatePresentation(presentation, input.PresentationFileName, active, passive, wuhunIds, opt, report);
            ValidateNameDeduplication(active, passive, input, report);

            return report;
        }

        private static string ResolveText(string text, byte[] bytes, string fileName, FourCsvValidationReport report)
        {
            if (bytes != null && bytes.Length > 0)
            {
                string decoded;
                string error;
                if (!SkillCsvV2Parser.TryDecodeUtf8(bytes, fileName, out decoded, out error))
                {
                    report.Errors.Add(error);
                    return null;
                }
                return decoded;
            }
            string textError = SkillCsvV2Parser.ValidateTextNoBomAndLf(text, fileName);
            if (textError != null)
            {
                report.Errors.Add(textError);
                return null;
            }
            return text;
        }

        // ============================================================================================
        // wuhun.csv
        // ============================================================================================

        private static void ValidateWuhun(List<WuhunRowV2> rows, string file, FourCsvValidatorOptions opt, FourCsvValidationReport report, HashSet<string> wuhunIds)
        {
            foreach (var row in rows)
            {
                if (string.IsNullOrEmpty(row.WuhunId))
                {
                    Fail(report, file, row.Line, "wuhun_id 不能为空");
                    continue;
                }
                if (!wuhunIds.Add(row.WuhunId))
                {
                    Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 重复（主键必须唯一）");
                }
                if (row.Category != "weapon" && row.Category != "beast" && row.Category != "boss")
                {
                    Fail(report, file, row.Line, "wuhun_category '" + row.Category + "' 非法（只能是 weapon / beast / boss）");
                }
                if (row.TwoHandedFlag != 0 && row.TwoHandedFlag != 1)
                {
                    Fail(report, file, row.Line, "two_handed 只能是 0 或 1（实际 " + row.TwoHandedFlag.ToString(CultureInfo.InvariantCulture) + "）");
                }
                if (string.IsNullOrEmpty(row.Name))
                {
                    Fail(report, file, row.Line, "wuhun_name 不能为空");
                }
                if (!(row.BasePanelMult > 0f))
                {
                    Fail(report, file, row.Line, "base_panel_mult 必须 > 0（实际 " + SkillParamSyntax.Fmt(row.BasePanelMult) + "）");
                }
                if (!(row.GrowthMult > 0f))
                {
                    Fail(report, file, row.Line, "growth_mult 必须 > 0（实际 " + SkillParamSyntax.Fmt(row.GrowthMult) + "）");
                }

                // M4-02 切片 A2 外观两列硬校验 + truebody-glow 波口径变更：
                // form_kit 仍只属于 beast/boss（器武魂必须留空）；
                // tint_rgb 自 truebody-glow 波起器武魂也可填（真身武器光膜与远端 tint 通道消费），
                // 允许留空（回落 TintFor 默认暖沙色）但填了必须是合法 #RRGGBB。
                // form_kit 白名单唯一真源是 FormKitCatalog.KnownKits，乱填别名/打错名一律报行号拦截。
                if (row.Category == "weapon")
                {
                    if (!string.IsNullOrEmpty(row.TintRgb) && !IsHexColor(row.TintRgb))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 tint_rgb '" + row.TintRgb + "' 非法（必须是 #RRGGBB 或 RRGGBB 6 位十六进制色值）");
                    }
                    if (!string.IsNullOrEmpty(row.FormKit))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 form_kit 必须留空（外观套件列仅 beast/boss 可填，实际 '" + row.FormKit + "'）");
                    }
                }
                else if (row.Category == "beast" || row.Category == "boss")
                {
                    if (string.IsNullOrEmpty(row.TintRgb))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 tint_rgb 不能为空（beast/boss 必须填 #RRGGBB 附体染色）");
                    }
                    else if (!IsHexColor(row.TintRgb))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 tint_rgb '" + row.TintRgb + "' 非法（必须是 #RRGGBB 或 RRGGBB 6 位十六进制色值）");
                    }
                    if (string.IsNullOrEmpty(row.FormKit))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 form_kit 不能为空（beast/boss 必须填 FormKitCatalog 白名单 kit ID）");
                    }
                    else if (!FormKitCatalog.IsKnownKit(row.FormKit))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 form_kit '" + row.FormKit + "' 未收录（合法清单见 FormKitCatalog.KnownKits）");
                    }
                }

                // M5-01 切片 1b：剖面五列硬校验（profile/tri_speed/tri_atkspd/tri_armor/weakness_profile）。
                // 取值白名单唯一真源是 BeastProfileRules，与校验不分离；乱填别名/打错名一律报行号拦截。
                if (row.Category == "weapon")
                {
                    if (!string.IsNullOrEmpty(row.Profile))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 profile 必须留空（剖面列仅 beast/boss 可填，实际 '" + row.Profile + "'）");
                    }
                    if (!string.IsNullOrEmpty(row.TriSpeed))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 tri_speed 必须留空（剖面列仅 beast/boss 可填，实际 '" + row.TriSpeed + "'）");
                    }
                    if (!string.IsNullOrEmpty(row.TriAtkSpd))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 tri_atkspd 必须留空（剖面列仅 beast/boss 可填，实际 '" + row.TriAtkSpd + "'）");
                    }
                    if (!string.IsNullOrEmpty(row.TriArmor))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 tri_armor 必须留空（剖面列仅 beast/boss 可填，实际 '" + row.TriArmor + "'）");
                    }
                    if (!string.IsNullOrEmpty(row.WeaknessProfile))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 weakness_profile 必须留空（剖面列仅 beast/boss 可填，实际 '" + row.WeaknessProfile + "'）");
                    }
                }
                else if (row.Category == "beast" || row.Category == "boss")
                {
                    if (string.IsNullOrEmpty(row.Profile))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 profile 不能为空（beast/boss 必须填 BeastProfileRules 白名单定位）");
                    }
                    else if (!BeastProfileRules.IsKnownProfile(row.Profile))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 profile '" + row.Profile + "' 未收录（合法清单见 BeastProfileRules.ProfileValues）");
                    }
                    if (string.IsNullOrEmpty(row.TriSpeed))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 tri_speed 不能为空（beast/boss 必须填 高/中/低）");
                    }
                    else if (!BeastProfileRules.IsKnownTri(row.TriSpeed))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 tri_speed '" + row.TriSpeed + "' 非法（必须是 高/中/低）");
                    }
                    if (string.IsNullOrEmpty(row.TriAtkSpd))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 tri_atkspd 不能为空（beast/boss 必须填 高/中/低）");
                    }
                    else if (!BeastProfileRules.IsKnownTri(row.TriAtkSpd))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 tri_atkspd '" + row.TriAtkSpd + "' 非法（必须是 高/中/低）");
                    }
                    if (string.IsNullOrEmpty(row.TriArmor))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 tri_armor 不能为空（beast/boss 必须填 高/中/低）");
                    }
                    else if (!BeastProfileRules.IsKnownTri(row.TriArmor))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 tri_armor '" + row.TriArmor + "' 非法（必须是 高/中/低）");
                    }
                    if (string.IsNullOrEmpty(row.WeaknessProfile))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 weakness_profile 不能为空（beast/boss 必须填 BeastProfileRules 白名单虚弱定位）");
                    }
                    else if (!BeastProfileRules.IsKnownWeakness(row.WeaknessProfile))
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 的 weakness_profile '" + row.WeaknessProfile + "' 未收录（合法清单见 BeastProfileRules.WeaknessValues）");
                    }
                }

                for (int i = 0; i < PermanentlyRemovedWuhunIds.Count; i++)
                {
                    if (row.WuhunId == PermanentlyRemovedWuhunIds[i])
                    {
                        Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 已永久退役，不得出现在 wuhun.csv");
                    }
                }

                if (row.WuhunId == "W19" || row.WuhunId == "W20" || row.WuhunId == "W21")
                {
                    if (!row.TwoHanded)
                    {
                        Fail(report, file, row.Line, row.WuhunId + " 是双手武器，two_handed 必须为 1");
                    }
                    if (Math.Abs(row.BasePanelMult - TwoHandedBasePanelMult) > FloatTolerance
                        || Math.Abs(row.GrowthMult - TwoHandedGrowthMult) > FloatTolerance)
                    {
                        Fail(report, file, row.Line,
                            row.WuhunId + " 双手 base_panel_mult/growth_mult 必须是 1.35 / 1.25（实际 "
                            + SkillParamSyntax.Fmt(row.BasePanelMult) + " / " + SkillParamSyntax.Fmt(row.GrowthMult) + "）");
                    }
                }
            }

            if (!opt.FullDataset) return;

            if (rows.Count != ExpectedWuhunCount)
            {
                Fail(report, file, 0, "wuhun 行数 " + rows.Count.ToString(CultureInfo.InvariantCulture)
                    + " 不符（应为 " + ExpectedWuhunCount.ToString(CultureInfo.InvariantCulture) + "）");
            }

            var expected = ExpectedWuhunIds();
            for (int i = 0; i < expected.Count; i++)
            {
                if (!wuhunIds.Contains(expected[i]))
                {
                    Fail(report, file, 0, "wuhun 缺少武魂 '" + expected[i] + "'"
                        + (expected[i] == "W22" ? "（第 56 武魂「灵肴鼎」）" : ""));
                }
            }
            foreach (string id in wuhunIds)
            {
                if (!ContainsExpected(expected, id))
                {
                    Fail(report, file, 0, "wuhun 出现预期外武魂 '" + id + "'（56 武魂清单固定，W09 已永久退役）");
                }
            }

            int weapon = 0, beast = 0, boss = 0;
            foreach (var row in rows)
            {
                if (row.Category == "weapon") weapon++;
                else if (row.Category == "beast") beast++;
                else if (row.Category == "boss") boss++;
            }
            if (weapon != ExpectedWeaponCount || beast != ExpectedBeastCount || boss != ExpectedBossCount)
            {
                Fail(report, file, 0, "wuhun 分类数量不符（weapon=" + weapon.ToString(CultureInfo.InvariantCulture)
                    + " beast=" + beast.ToString(CultureInfo.InvariantCulture)
                    + " boss=" + boss.ToString(CultureInfo.InvariantCulture)
                    + "，应为 " + ExpectedWeaponCount.ToString(CultureInfo.InvariantCulture)
                    + " / " + ExpectedBeastCount.ToString(CultureInfo.InvariantCulture)
                    + " / " + ExpectedBossCount.ToString(CultureInfo.InvariantCulture) + "）");
            }
        }

        private static bool ContainsExpected(IReadOnlyList<string> expected, string id)
        {
            for (int i = 0; i < expected.Count; i++)
            {
                if (expected[i] == id) return true;
            }
            return false;
        }

        // ============================================================================================
        // active_skill_defs.csv
        // ============================================================================================

        private static void ValidateActive(List<ActiveSkillRowV2> rows, string file, HashSet<string> wuhunIds, FourCsvValidatorOptions opt, FourCsvValidationReport report)
        {
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var covered = new HashSet<string>(StringComparer.Ordinal);

            foreach (var row in rows)
            {
                if (!IsValidSlot(row.Slot) && !IsW22ExtraSlot(row.WuhunId, row.Slot))
                {
                    Fail(report, file, row.Line, "slot " + row.Slot.ToString(CultureInfo.InvariantCulture) + " 非法（只能是 1~9；仅 W22 允许第 10 槽）");
                    continue;
                }

                string expectedId = row.WuhunId + "_A" + row.Slot.ToString("00", CultureInfo.InvariantCulture);
                if (!string.Equals(row.SkillId, expectedId, StringComparison.Ordinal))
                {
                    Fail(report, file, row.Line, "skill_id 必须为 '" + expectedId + "'（实际 '" + row.SkillId + "'）");
                }
                if (!seenIds.Add(row.SkillId))
                {
                    Fail(report, file, row.Line, "skill_id '" + row.SkillId + "' 重复（主键必须唯一）");
                }
                covered.Add(row.WuhunId + "|" + row.Slot.ToString(CultureInfo.InvariantCulture));

                if (!wuhunIds.Contains(row.WuhunId))
                {
                    Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 不在 wuhun.csv（外键缺失）");
                }
                if (string.IsNullOrEmpty(row.School))
                {
                    Fail(report, file, row.Line, "school 不能为空");
                }
                if (string.IsNullOrEmpty(row.NameBase))
                {
                    Fail(report, file, row.Line, "name_base 不能为空");
                }
                if (string.IsNullOrEmpty(row.DisplayDesc))
                {
                    Fail(report, file, row.Line, "display_desc 不能为空");
                }

                // cd / 耗魂 / 倍率的基础范围（先纠硬伤，避免与后边的档位误差异叠）
                bool basicsOk = true;
                if (!(row.Cd > 0f))
                {
                    Fail(report, file, row.Line, "cd 必须 > 0（实际 " + SkillParamSyntax.Fmt(row.Cd) + "）");
                    basicsOk = false;
                }

                if (row.SpiritCost < 0f)
                {
                    Fail(report, file, row.Line, "spirit_cost 必须 >= 0（实际 " + SkillParamSyntax.Fmt(row.SpiritCost) + "）");
                    basicsOk = false;
                }

                // spirit_drain_per_sec：只有引导技才允许持续耗魂
                if (row.SpiritDrainPerSec < 0f)
                {
                    Fail(report, file, row.Line, "spirit_drain_per_sec 必须 >= 0（实际 " + SkillParamSyntax.Fmt(row.SpiritDrainPerSec) + "）");
                    basicsOk = false;
                }
                else if (row.SpiritDrainPerSec > 0f && row.Delivery != SkillDelivery.ChannelHold)
                {
                    Fail(report, file, row.Line, "spirit_drain_per_sec > 0 只允许出现在 delivery=channel_hold 的引导技（实际 delivery="
                        + SkillV2Enums.ToWire(row.Delivery) + "）");
                    basicsOk = false;
                }

                // dmg_scale
                bool hasDamagePayload = row.HasPayload(SkillPayloadKind.Damage) || row.HasPayload(SkillPayloadKind.Dot);
                if (row.DmgScale < 0f)
                {
                    Fail(report, file, row.Line, "dmg_scale 必须 >= 0（实际 " + SkillParamSyntax.Fmt(row.DmgScale) + "）");
                    basicsOk = false;
                }
                else if (row.DmgScale == 0f && hasDamagePayload)
                {
                    Fail(report, file, row.Line, "dmg_scale=0 但 payloads 里声明了 damage/dot（会造成零伤空跑）");
                    basicsOk = false;
                }
                else if (row.DmgScale > 0f && !hasDamagePayload)
                {
                    Fail(report, file, row.Line, "dmg_scale=" + SkillParamSyntax.Fmt(row.DmgScale) + " 但 payloads 里没有 damage/dot（倍率无处生效）");
                    basicsOk = false;
                }

                // 4 档定档：按技能自身属性（cd / 耗魂 / 每秒耗魂 / 倍率与 delivery）判定，
                // 不再按槽号硬绑定——引导技可以出现在任意槽位，非引导大招也可以落在 7~9 槽。
                if (basicsOk)
                {
                    string tierError = CheckActiveTier(row);
                    if (tierError != null) Fail(report, file, row.Line, tierError);
                }

                // 07 refine#4 P1b：delivery_params 离线校验（白名单/值域/形态归属）——
                // 与运行时计划编译同一个入口（SkillParamRules.TryValidateDeliveryParams），
                // 坏 prefab 或把 07 键写在错的投送形态上，这里就红，不用等端内试放。
                string deliveryParamError;
                if (!SkillParamRules.TryValidateDeliveryParams(row.Delivery, row.DeliveryParams ?? SkillParamMap.Empty, out deliveryParamError))
                {
                    Fail(report, file, row.Line, "delivery_params 非法：" + deliveryParamError);
                }

                string conflict = SkillV2ConflictRules.CheckAllyDamageShareConflict(
                    row.Payloads, row.TargetParams, row.DeliveryParams, row.SpecialHandler);
                if (conflict != null)
                {
                    Fail(report, file, row.Line, conflict);
                }
            }

            if (!opt.FullDataset) return;

            if (rows.Count != ExpectedActiveCount)
            {
                Fail(report, file, 0, "active 行数 " + rows.Count.ToString(CultureInfo.InvariantCulture)
                    + " 不符（应为 " + ExpectedActiveCount.ToString(CultureInfo.InvariantCulture) + "）");
            }
            ValidateCoverage(covered, wuhunIds, file, "主动技", report);
        }

        // ============================================================================================
        // passive_skill_defs.csv
        // ============================================================================================

        private static void ValidatePassive(List<PassiveSkillRowV2> rows, string file, HashSet<string> wuhunIds, FourCsvValidatorOptions opt, FourCsvValidationReport report)
        {
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var covered = new HashSet<string>(StringComparer.Ordinal);
            var trueBodyByWuhun = new HashSet<string>(StringComparer.Ordinal);
            int trueBodyRows = 0;

            foreach (var row in rows)
            {
                if (!IsValidSlot(row.Slot))
                {
                    Fail(report, file, row.Line, "slot " + row.Slot.ToString(CultureInfo.InvariantCulture) + " 非法（只能是 1~9）");
                    continue;
                }

                string expectedId = row.WuhunId + "_P" + row.Slot.ToString("00", CultureInfo.InvariantCulture);
                if (!string.Equals(row.SkillId, expectedId, StringComparison.Ordinal))
                {
                    Fail(report, file, row.Line, "skill_id 必须为 '" + expectedId + "'（实际 '" + row.SkillId + "'）");
                }
                if (!seenIds.Add(row.SkillId))
                {
                    Fail(report, file, row.Line, "skill_id '" + row.SkillId + "' 重复（主键必须唯一）");
                }
                covered.Add(row.WuhunId + "|" + row.Slot.ToString(CultureInfo.InvariantCulture));

                if (!wuhunIds.Contains(row.WuhunId))
                {
                    Fail(report, file, row.Line, "wuhun_id '" + row.WuhunId + "' 不在 wuhun.csv（外键缺失）");
                }
                if (string.IsNullOrEmpty(row.NameBase))
                {
                    Fail(report, file, row.Line, "name_base 不能为空");
                }
                if (string.IsNullOrEmpty(row.DisplayDesc))
                {
                    Fail(report, file, row.Line, "display_desc 不能为空");
                }
                if (!string.IsNullOrEmpty(row.ScopeTag) && !PassiveScopeTags.IsKnown(row.ScopeTag))
                {
                    // 被动入池波 S1（决策③）：字段从「小写标识符」收紧到运行时真实匹配的 18 词流派标签。
                    // 此前 "sword" 这类死标签能进 CSV，但 EvaluateScopeModifier 永不匹配 ⇒ 静默失效；
                    // 现在与 V3 侧（PassiveDefParamRules.TryValidateScopeTag）同一谓词，两套口径合一。
                    Fail(report, file, row.Line, "scope_tag '" + row.ScopeTag + "' 不是流派标签（留空 = 通用，或 "
                        + string.Join(", ", PassiveScopeTags.AllTags) + "）");
                }

                if (row.Trigger == PassiveTrigger.TrueBodyActive)
                {
                    trueBodyRows++;
                    trueBodyByWuhun.Add(row.WuhunId);
                    if (row.WuhunId == "W22")
                    {
                        Fail(report, file, row.Line, "W22 灵肴鼎 不应配置 trigger=true_body_active（第 7~9 槽专注团队辅助，真身联动只覆盖原有 55 武魂）");
                    }
                }
            }

            if (!opt.FullDataset) return;

            if (rows.Count != ExpectedPassiveCount)
            {
                Fail(report, file, 0, "passive 行数 " + rows.Count.ToString(CultureInfo.InvariantCulture)
                    + " 不符（应为 " + ExpectedPassiveCount.ToString(CultureInfo.InvariantCulture) + "）");
            }
            ValidateCoverage(covered, wuhunIds, file, "被动技", report);

            if (trueBodyRows < MinTrueBodyLinkSkills)
            {
                Fail(report, file, 0, "true_body_active 只有 " + trueBodyRows.ToString(CultureInfo.InvariantCulture)
                    + " 条（至少 " + MinTrueBodyLinkSkills.ToString(CultureInfo.InvariantCulture) + " 条，对应原有 55 武魂的第 7~9 槽）");
            }
            foreach (string wid in wuhunIds)
            {
                if (wid == "W22") continue;
                if (!trueBodyByWuhun.Contains(wid))
                {
                    Fail(report, file, 0, "武魂 '" + wid + "' 缺少第 7~9 槽「真身联动」被动（trigger=true_body_active）");
                }
            }
        }

        private static void ValidateCoverage(HashSet<string> covered, HashSet<string> wuhunIds, string file, string what, FourCsvValidationReport report)
        {
            foreach (string wid in wuhunIds)
            {
                for (int slot = 1; slot <= 9; slot++)
                {
                    string key = wid + "|" + slot.ToString(CultureInfo.InvariantCulture);
                    if (covered.Contains(key)) continue;
                    Fail(report, file, 0, "缺少 (" + wid + ", slot " + slot.ToString(CultureInfo.InvariantCulture) + ") 的" + what
                        + "（56 武魂 × 9 槽必须全覆盖）");
                }
            }
        }

        // ============================================================================================
        // skill_presentation.csv
        // ============================================================================================

        private static void ValidatePresentation(
            List<SkillPresentationRowV2> rows,
            string file,
            List<ActiveSkillRowV2> active,
            List<PassiveSkillRowV2> passive,
            HashSet<string> wuhunIds,
            FourCsvValidatorOptions opt,
            FourCsvValidationReport report)
        {
            var wavSet = BuildWavSet(opt);
            bool hasWavProvider = (opt.WavExists != null) || (wavSet != null);
            if (!hasWavProvider)
            {
                Fail(report, file, 0, "未提供 .wav 资源清单（WavExists 或 AvailableWavKeys 必须给一个，否则无法做音频零遗漏校验）");
            }

            var seenIds = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                if (string.IsNullOrEmpty(row.SkillId))
                {
                    Fail(report, file, row.Line, "skill_id 不能为空");
                    continue;
                }
                if (seenIds.ContainsKey(row.SkillId))
                {
                    Fail(report, file, row.Line, "skill_id '" + row.SkillId + "' 重复（表现表主键必须唯一）");
                }
                else
                {
                    seenIds[row.SkillId] = row.Line;
                }
                if (string.IsNullOrEmpty(row.AnimSpec))
                {
                    Fail(report, file, row.Line, "anim_spec 不能为空");
                }
                if (opt.AnimTriggerExists != null)
                {
                    ValidateAnimTriggers(report, file, row, opt);
                }
                if (string.IsNullOrEmpty(row.VfxPreset))
                {
                    Fail(report, file, row.Line, "vfx_preset 不能为空");
                }
                if (row.Volume < 0f || row.Volume > 1f)
                {
                    Fail(report, file, row.Line, "volume 必须落在 [0, 1]（实际 " + SkillParamSyntax.Fmt(row.Volume) + "）");
                }
                if (!(row.Pitch > 0f))
                {
                    Fail(report, file, row.Line, "pitch 必须 > 0（实际 " + SkillParamSyntax.Fmt(row.Pitch) + "）");
                }
                if (row.VfxScale < 0f)
                {
                    Fail(report, file, row.Line, "vfx_scale 必须 >= 0（实际 " + SkillParamSyntax.Fmt(row.VfxScale) + "）");
                }
                if (!string.IsNullOrEmpty(row.VfxColor) && !IsHexColor(row.VfxColor))
                {
                    Fail(report, file, row.Line, "vfx_color '" + row.VfxColor + "' 必须是 #RRGGBB 或 RRGGBB");
                }
                if (string.IsNullOrEmpty(row.SoundKey))
                {
                    Fail(report, file, row.Line, "sound_key 不能为空（每个魂技都必须有可播放的 .wav 或原版 prefab 音效）");
                    continue;
                }
                // 2026-12-24 兽/首領音效批：原版 prefab 键（sfx_* / Enemy_*）不走自建 wav 盘面核对
                // （运行时由 SkillSounds.PlayPrefab 从 ZNetScene 取件）；其余仍按 file:/裸名 → <name>.wav 查盘。
                if (SkillCsvV2Parser.IsVanillaPrefabSoundKey(row.SoundKey)) continue;
                string wav = SkillCsvV2Parser.NormalizeSoundKey(row.SoundKey);
                if (wav.Length == 0)
                {
                    Fail(report, file, row.Line, "sound_key '" + row.SoundKey + "' 无法解析成 .wav 文件名");
                    continue;
                }
                if (!hasWavProvider) continue;
                bool exists = opt.WavExists != null ? opt.WavExists(wav) : wavSet.Contains(wav);
                if (!exists)
                {
                    Fail(report, file, row.Line, "sound_key '" + row.SoundKey + "' 对应的 .wav 音频资源不存在（data/Sounds/" + wav + "）");
                }
            }

            // 双向外键：active + passive 的全部 skill_id 与表现表严格 1:1，另加可选的 v4-only 主动基 ID 闭集（见 ExtraPresentationSkillIds）。
            var owner = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in active) owner.Add(row.SkillId);
            foreach (var row in passive) owner.Add(row.SkillId);

            var extraOwner = new HashSet<string>(StringComparer.Ordinal);
            if (opt.ExtraPresentationSkillIds != null)
            {
                foreach (string rawId in opt.ExtraPresentationSkillIds)
                {
                    string id = rawId == null ? "" : rawId.Trim();
                    if (id.Length == 0)
                    {
                        Fail(report, file, 0, "ExtraPresentationSkillIds 含空 skill_id");
                        continue;
                    }
                    if (owner.Contains(id)) continue;   // 已在主被动表内的 id 归 owner 管，不重复计数
                    extraOwner.Add(id);
                }
            }

            foreach (string id in owner)
            {
                if (!seenIds.ContainsKey(id))
                {
                    Fail(report, file, 0, "缺少 skill_id '" + id + "' 的表现行（active + passive 的每条魂技都必须有表现规格）");
                }
            }
            foreach (string id in extraOwner)
            {
                if (!seenIds.ContainsKey(id))
                {
                    Fail(report, file, 0, "缺少 v4-only 主动技能 '" + id + "' 的表现行（ExtraPresentationSkillIds 已声明该 id，表现表必须有行）");
                }
            }
            foreach (var kv in seenIds)
            {
                if (owner.Contains(kv.Key) || extraOwner.Contains(kv.Key)) continue;
                Fail(report, file, kv.Value, "skill_id '" + kv.Key + "' 不存在于主被动表（孤儿表现行，第 " + kv.Value + " 行）");
            }

            int expectedPresentationCount = ExpectedOwnedPresentationCount + extraOwner.Count;
            if (opt.FullDataset && rows.Count != expectedPresentationCount)
            {
                Fail(report, file, 0, "presentation 行数 " + rows.Count.ToString(CultureInfo.InvariantCulture)
                    + " 不符（应为 " + expectedPresentationCount.ToString(CultureInfo.InvariantCulture) + "）");
            }
        }

        private static void ValidateAnimTriggers(FourCsvValidationReport report, string file, SkillPresentationRowV2 row, FourCsvValidatorOptions opt)
        {
            var tokens = SkillActionParser.ExtractTriggerTokens(row.AnimSpec);
            for (int i = 0; i < tokens.Count; i++)
            {
                string token = tokens[i];
                if (opt.AnimTriggerExists(token))
                {
                    report.AnimTriggerKnownCount++;
                }
                else
                {
                    report.AnimTriggerUnknownCount++;
                    Fail(report, file, row.Line, "skill_id '" + row.SkillId + "' 的 anim_spec 动作名 '" + token
                        + "' 不存在于运行时 Animator Trigger 基线（打错字会导致角色静默不播动作）");
                }
            }
        }

        private static HashSet<string> BuildWavSet(FourCsvValidatorOptions opt)
        {
            if (opt.WavExists != null) return null;
            if (opt.AvailableWavKeys == null) return null;
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (string key in opt.AvailableWavKeys)
            {
                string normalized = SkillCsvV2Parser.NormalizeSoundKey(key);
                if (normalized.Length > 0) set.Add(normalized);
            }
            return set;
        }

        // ============================================================================================
        // `.wav` 容器可读性（纯核心、无 IO：`GateTool check-data-v2` 与 xUnit 共用）
        // ============================================================================================

        /// <summary>WAV 文件头最小字节数（标准 44 字节 RIFF/`fmt `/`data` 布局）。</summary>
        public const int MinWavBytes = 44;

        /// <summary>
        /// 校验一段字节是否是可直接播放的 **16-bit PCM RIFF/WAVE**：长度 >= 44、`RIFF`/`WAVE` 标记、
        /// 存在 `fmt ` 且 `audio_format == 1`（整数 PCM，非 IEEE float/ADPCM）、`bits_per_sample == 16`、
        /// 存在非空 `data` chunk。通过返回 true（`reason` 为 null），否则返回 false 并把具体原因写进 `reason`。
        /// </summary>
        public static bool IsValidPcm16Wav(byte[] bytes, out string reason)
        {
            reason = null;
            if (bytes == null)
            {
                reason = "字节内容为空（null）";
                return false;
            }
            if (bytes.Length < MinWavBytes)
            {
                reason = "文件只有 " + bytes.Length.ToString(CultureInfo.InvariantCulture) + " 字节，小于 WAV 头最小 "
                    + MinWavBytes.ToString(CultureInfo.InvariantCulture) + " 字节";
                return false;
            }
            if (!HasAsciiTag(bytes, 0, "RIFF"))
            {
                reason = "缺少 'RIFF' 标记（不是 RIFF 容器）";
                return false;
            }
            if (!HasAsciiTag(bytes, 8, "WAVE"))
            {
                reason = "缺少 'WAVE' 标记（不是 WAVE 音频）";
                return false;
            }

            long declared = ReadUInt32Le(bytes, 4) + 8L;
            if (declared > bytes.Length)
            {
                reason = "RIFF 头声明 " + declared.ToString(CultureInfo.InvariantCulture) + " 字节，实际只有 "
                    + bytes.Length.ToString(CultureInfo.InvariantCulture) + " 字节（文件被截断）";
                return false;
            }

            bool fmtSeen = false;
            bool dataSeen = false;
            int offset = 12;
            while (offset + 8 <= bytes.Length)
            {
                string chunkId = ReadAsciiTag(bytes, offset);
                long chunkSize = ReadUInt32Le(bytes, offset + 4);
                int payload = offset + 8;
                long remain = bytes.Length - payload;
                if (chunkSize > remain)
                {
                    reason = "chunk '" + chunkId + "' 声明 " + chunkSize.ToString(CultureInfo.InvariantCulture)
                        + " 字节，超出文件剩余 " + remain.ToString(CultureInfo.InvariantCulture) + " 字节";
                    return false;
                }

                if (chunkId == "fmt ")
                {
                    if (chunkSize < 16)
                    {
                        reason = "fmt chunk 只有 " + chunkSize.ToString(CultureInfo.InvariantCulture) + " 字节（至少 16）";
                        return false;
                    }
                    int audioFormat = ReadUInt16Le(bytes, payload);
                    if (audioFormat != 1)
                    {
                        reason = "fmt audio_format=" + audioFormat.ToString(CultureInfo.InvariantCulture)
                            + "，只接受 1（整数 PCM；2=ADPCM、3=IEEE float 都不能直接播）";
                        return false;
                    }
                    int bitsPerSample = ReadUInt16Le(bytes, payload + 14);
                    if (bitsPerSample != 16)
                    {
                        reason = "fmt bits_per_sample=" + bitsPerSample.ToString(CultureInfo.InvariantCulture) + "，只接受 16";
                        return false;
                    }
                    fmtSeen = true;
                }
                else if (chunkId == "data")
                {
                    if (chunkSize == 0)
                    {
                        reason = "data chunk 为空（没有任何采样数据）";
                        return false;
                    }
                    dataSeen = true;
                }

                offset = payload + (int)chunkSize;
                if ((chunkSize & 1L) != 0L) offset++; // RIFF chunk 按偶数对齐补 1 字节
            }

            if (!fmtSeen)
            {
                reason = "缺少 'fmt ' chunk（无法确认音频格式）";
                return false;
            }
            if (!dataSeen)
            {
                reason = "缺少非空 'data' chunk（没有音频采样）";
                return false;
            }
            return true;
        }

        private static bool HasAsciiTag(byte[] bytes, int offset, string tag)
        {
            if (offset < 0 || offset + tag.Length > bytes.Length) return false;
            for (int i = 0; i < tag.Length; i++)
            {
                if (bytes[offset + i] != (byte)tag[i]) return false;
            }
            return true;
        }

        private static string ReadAsciiTag(byte[] bytes, int offset)
        {
            var chars = new char[4];
            for (int i = 0; i < 4; i++) chars[i] = (char)bytes[offset + i];
            return new string(chars);
        }

        private static int ReadUInt16Le(byte[] bytes, int offset)
        {
            return bytes[offset] | (bytes[offset + 1] << 8);
        }

        private static long ReadUInt32Le(byte[] bytes, int offset)
        {
            return (uint)(bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24));
        }

        private static bool IsHexColor(string raw)
        {
            string s = raw.Trim();
            if (s.Length > 0 && s[0] == '#') s = s.Substring(1);
            if (s.Length != 6) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex) return false;
            }
            return true;
        }

        // ============================================================================================
        // B18~B28 防克隆改名
        // ============================================================================================

        private static void ValidateNameDeduplication(
            List<ActiveSkillRowV2> active,
            List<PassiveSkillRowV2> passive,
            FourCsvSourceData input,
            FourCsvValidationReport report)
        {
            CheckActiveNames(active, input.ActiveFileName, report);
            CheckPassiveNames(passive, input.PassiveFileName, report);
        }

        private static void CheckActiveNames(List<ActiveSkillRowV2> rows, string file, FourCsvValidationReport report)
        {
            var early = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                if (!IsEarlyBeast(row.WuhunId) || string.IsNullOrEmpty(row.NameBase)) continue;
                if (!early.ContainsKey(row.NameBase)) early[row.NameBase] = row.SkillId;
            }
            foreach (var row in rows)
            {
                if (!IsLateBeast(row.WuhunId) || string.IsNullOrEmpty(row.NameBase)) continue;
                string other;
                if (!early.TryGetValue(row.NameBase, out other)) continue;
                Fail(report, file, row.Line, row.SkillId + " 的 name_base '" + row.NameBase + "' 与 " + other
                    + " 逐字重复（B18~B28 禁止克隆 B01~B15 技能名）");
            }
        }

        private static void CheckPassiveNames(List<PassiveSkillRowV2> rows, string file, FourCsvValidationReport report)
        {
            var early = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                if (!IsEarlyBeast(row.WuhunId) || string.IsNullOrEmpty(row.NameBase)) continue;
                if (!early.ContainsKey(row.NameBase)) early[row.NameBase] = row.SkillId;
            }
            foreach (var row in rows)
            {
                if (!IsLateBeast(row.WuhunId) || string.IsNullOrEmpty(row.NameBase)) continue;
                string other;
                if (!early.TryGetValue(row.NameBase, out other)) continue;
                Fail(report, file, row.Line, row.SkillId + " 的 name_base '" + row.NameBase + "' 与 " + other
                    + " 逐字重复（B18~B28 禁止克隆 B01~B15 技能名）");
            }
        }

        /// <summary>`B01`~`B15`：早期兽武魂。</summary>
        public static bool IsEarlyBeast(string wuhunId)
        {
            int n = BeastNumber(wuhunId);
            return n >= 1 && n <= 15;
        }

        /// <summary>`B18`~`B28`：后期兽武魂（11 对克隆返工对象）。</summary>
        public static bool IsLateBeast(string wuhunId)
        {
            int n = BeastNumber(wuhunId);
            return n >= 18 && n <= 28;
        }

        private static int BeastNumber(string wuhunId)
        {
            if (string.IsNullOrEmpty(wuhunId) || wuhunId.Length != 3) return -1;
            if (wuhunId[0] != 'B') return -1;
            int value;
            if (!int.TryParse(wuhunId.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return -1;
            return value;
        }

        private static void Fail(FourCsvValidationReport report, string file, int line, string message)
        {
            var sb = new StringBuilder();
            sb.Append(file);
            if (line > 0) sb.Append(':').Append(line.ToString(CultureInfo.InvariantCulture));
            sb.Append(' ').Append(message);
            report.Errors.Add(sb.ToString());
        }
    }
}
