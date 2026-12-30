using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ================================================================================================
    // 工单 05：五页签「魂环与魂技 (N/MaxRings)」逐环档案与「魂骨 (N/6)」同框管理页的纯核心层。
    // 纯 netstandard2.1：不引用 UnityEngine / BepInEx / Harmony / Jotunn，供离线 xUnit 锁定行为。
    // 职责：
    //   1) 页签动态标题 `魂环与魂技 (N/MaxRings)` / `魂骨 (N/6)`（计数钳制到槽位上限，异常存档不越界；
    //      MaxRings 分母随最大魂环数动态化，M8-17）；
    //   2) `dd_rings`（SoulSaveCodec.KeyRings 存档键）逐环档案：真实年份、六档年份色、
    //      全部继承怪物词缀明细与所授主动/被动技名称，富文本行零乱码字符；
    //   3) 魂技槽真实数值：主动经 CombatPipeline.ComputeCooldownWithCdr 折算真实冷却；
    //      被动经 PassiveEngine（吸收年份倍率 × 多属性类型衰减 × 多词缀衰减 × valueScale）
    //      算出真实数值与「真身联动」说明；
    //   4) 魂骨 6 部位对比：背包最佳增量、一键融合最佳判定、满包禁剥离、`5s` 部位锁倒计时、
    //      顶部「魂骨」页签金色 `↑` 角标增消。
    // ================================================================================================

    /// <summary>年份档位色（sRGB 浮点三元组，UI 层转 Color；Hex 供富文本着色）。</summary>
    public struct YearTierColor
    {
        public readonly float R;
        public readonly float G;
        public readonly float B;

        public YearTierColor(float r, float g, float b)
        {
            R = r;
            G = g;
            B = b;
        }

        /// <summary>六位大写 hex（与 ColorUtility.ToHtmlStringRGB 同口径，十/百/千/万/十万/百万年六档）。</summary>
        public string Hex
        {
            get
            {
                return ToHexByte(R) + ToHexByte(G) + ToHexByte(B);
            }
        }

        private static string ToHexByte(float v)
        {
            int i = (int)Math.Round(Math.Max(0f, Math.Min(1f, v)) * 255f, MidpointRounding.AwayFromZero);
            return i.ToString("X2", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>单环档案行（纯数据 + 成品富文本行）。</summary>
    public sealed class RingArchiveRow
    {
        public int Slot;
        public bool HasRing;
        public int Year;
        public string TierName = "";
        public string YearHex = "";
        public float YearR;
        public float YearG;
        public float YearB;
        public List<string> AffixDetails = new List<string>();
        public string LineText = "";
    }

    // ---------- 逐环档案与页签标题 ----------

    public static class RingArchiveRules
    {
        // M8-17：const 改访问器（运行时读最大魂环数注入点，与 SkillSlotRules.MaxSlots 同源）。
        public static int MaxRings { get { return SkillSlotRules.MaxSlots; } }

        /// <summary>「魂环与魂技 (N/MaxRings)」：N = 已吸收环数（钳制 0..MaxRings），分母动态读最大魂环数。</summary>
        public static string RingsTabTitle(int absorbed)
        {
            return L.F("tab_rings_count", Math.Clamp(absorbed, 0, MaxRings), MaxRings);
        }

        // R6（T4′b 尘拍）：旧的 YearColor 六档亮色副本已删（S19 单源收编）——档案行/预览行年份色统一走
        // MonsterYearColorRules.RingBodyRgb / RingBodyHex（见 BuildRingRow）；详情卡边框另加 J2 提亮下限
        // （RingCardBorderRules.TryCardBorderRgb）。注意：YearTierColor 结构保留（公开类型零删除面），但已无生产者。

        public static string TierName(int year)
        {
            return MonsterScalingRules.TierName(year);
        }

        /// <summary>固定不变文化格式化年份（如 `18,000年`），与 MonsterScalingRules.YearText 同口径。</summary>
        public static string YearText(int year)
        {
            return year.ToString("N0", CultureInfo.InvariantCulture) + "年";
        }

        /// <summary>词缀继承明细：`壮硕（生命+15%·体质）`；无继承效果时只留词缀名，不挂空括号。</summary>
        public static string AffixInheritText(AffixDef def)
        {
            if (def == null) return "";
            var parts = new List<string>(4);
            if (def.RingHp > 0f) parts.Add(L.F("affix_life", def.RingHp.ToString("0", CultureInfo.InvariantCulture)));
            if (def.RingDmg > 0f) parts.Add(L.F("affix_dmg", def.RingDmg.ToString("0", CultureInfo.InvariantCulture)));
            if (!string.IsNullOrEmpty(def.ResType) && def.ResPct > 0f)
                parts.Add(L.F("affix_res", ResLabel(def.ResType), def.ResPct.ToString("0", CultureInfo.InvariantCulture)));
            if (def.Physique) parts.Add(L.T("affix_physique"));
            string name = def.Name ?? "";
            if (parts.Count == 0) return name;
            return L.F("ring_affix_inherit", name, string.Join("·", parts.ToArray()));
        }

        private static string ResLabel(string resType)
        {
            switch (resType)
            {
                case "blunt": return L.T("res_blunt");
                case "slash": return L.T("res_slash");
                case "pierce": return L.T("res_pierce");
                case "chop": return L.T("res_chop");
                case "fire": return L.T("res_fire");
                case "frost": return L.T("res_frost");
                case "lightning": return L.T("res_lightning");
                case "poison": return L.T("res_poison");
            }
            return resType ?? "";
        }

        /// <summary>
        /// 环档案「所授魂技」归环判据：该已学魂技是否属于第 <paramref name="ringNo"/> 环。
        /// 真身条目（Type=truebody）恒挂第 7 环：真身只由第 7 环授予（<see cref="SkillSlotRules.TrueBodySlot"/>），
        /// 存档里的 Order 只是「第几个学到」的顺序号，拿它当环号会把第 7 环授予的真身显示到第 2 环下
        /// （名实对齐波端内回归发现）。普通技能仍按 Order 原样比较，**不按槽位兜底**——这是环档案的旧口径，
        /// 保持一致才能零行为变更（这也是本函数没有直接复用 SkillSlotRules.RingYearFallbackOrder 的原因：
        /// 那个函数在 Order 缺失时会退槽位，属年份回退专有口径）。
        /// </summary>
        public static bool SkillBelongsToRing(string type, int order, int ringNo)
        {
            if (ringNo <= 0) return false;
            int ring = string.Equals(type, SkillSlotRules.TrueBodyType, StringComparison.Ordinal)
                ? SkillSlotRules.TrueBodySlot
                : order;
            return ring == ringNo;
        }

        /// <summary>
        /// 单环档案行：年份档位着色 + 全部继承词缀明细；未知词缀 ID 直接跳过。
        /// R6（T4′b）：年份色改走六档本体色单源 <see cref="MonsterYearColorRules.RingBodyRgb"/> / RingBodyHex。
        /// names 参数按尘 D3/J10 移除：档案行不再拼「所授魂技」段（技能页档案整块撤除；环预览 tooltip 的名单行
        /// 由 ShowRingTooltip 自行经 SkillBelongsToRing 单源拼出）。
        /// </summary>
        public static RingArchiveRow BuildRingRow(
            AbsorbedRingRecord ring,
            Func<string, AffixDef> lookup)
        {
            if (ring == null || ring.Year <= 0)
            {
                return EmptyRingRow(ring != null && ring.Slot > 0 ? ring.Slot : 1);
            }

            var row = new RingArchiveRow();
            row.Slot = ring.Slot > 0 ? ring.Slot : 1;
            row.HasRing = true;
            row.Year = ring.Year;
            row.TierName = TierName(ring.Year);
            MonsterYearColorRules.RingBodyRgb(ring.Year, out row.YearR, out row.YearG, out row.YearB);
            row.YearHex = MonsterYearColorRules.RingBodyHex(ring.Year);

            Func<string, AffixDef> resolve = lookup ?? Affix.ById;
            if (ring.AffixIds != null)
            {
                for (int i = 0; i < ring.AffixIds.Count; i++)
                {
                    var def = resolve(ring.AffixIds[i]);
                    if (def == null) continue;
                    row.AffixDetails.Add(AffixInheritText(def));
                }
            }
            var sb = new StringBuilder();
            sb.Append(L.F("ring_archive_ring", row.Slot)).Append("  ");
            sb.Append("<color=#").Append(row.YearHex).Append('>')
              .Append(YearText(row.Year)).Append('（').Append(row.TierName).Append("）</color>");
            if (row.AffixDetails.Count > 0)
                sb.Append("  ").Append(L.F("ring_archive_affixes", string.Join(" · ", row.AffixDetails.ToArray())));
            row.LineText = sb.ToString();
            return row;
        }

        /// <summary>未吸收环位：`第{slot}环  空`。</summary>
        public static RingArchiveRow EmptyRingRow(int slot)
        {
            var row = new RingArchiveRow();
            row.Slot = slot > 0 ? slot : 1;
            row.LineText = L.F("ring_archive_ring", row.Slot) + "  " + L.T("bone_empty");
            return row;
        }
    }

    // ---------- 9 槽主动/被动真实数值简表 ----------

    public static class SkillTableRules
    {
        /// <summary>主动行：真实冷却 = 基础冷却 × (1 - CDR)，CDR 与战斗管道同款钳制（0~50%）。</summary>
        public static string ActiveLine(string keyLabel, string name, float baseCdSeconds, float cdrPct, float spiritCost)
        {
            float realCd = CombatPipeline.ComputeCooldownWithCdr(baseCdSeconds, cdrPct);
            float shownCdr = Math.Min(Math.Max(0f, cdrPct), StatusLedger.HardCooldownCapPct);
            string key = keyLabel ?? "";
            string nm = name ?? "";
            if (shownCdr > 0f)
            {
                return L.F("rings_skill_active_cdr", key, nm,
                    Num(realCd, "0.0"), Num(shownCdr, "0"), Num(Math.Max(0f, spiritCost), "0"));
            }
            return L.F("rings_skill_active", key, nm, Num(realCd, "0.0"), Num(Math.Max(0f, spiritCost), "0"));
        }

        /// <summary>被动行：真实数值 + 可选「真身联动」说明（分隔符统一为「·」，零乱码字符）。</summary>
        public static string PassiveLine(string keyLabel, string name, string previewText, string trueBodyNote)
        {
            string line = L.F("rings_skill_passive", keyLabel ?? "", name ?? "", previewText ?? "");
            if (!string.IsNullOrEmpty(trueBodyNote)) line += CharSheetRules.SepSpaced + trueBodyNote;
            return line;
        }

        public static string EmptyLine(string keyLabel)
        {
            return L.F("rings_skill_empty", keyLabel ?? "");
        }

        /// <summary>
        /// 流派标签 → 中文领域名（内部英文代号绝不直接进 UI；元素四系复用 elem_*，范围/控制/治疗/护盾/突进复用 eff_*，其余用 scope_*）。
        /// 消费点 2 处：骨包档案卡流派修饰行 + 被动入池波 S1 的工坊被动下拉（<c>SkillForgeFieldLabels.EnumValue("scope_tag")</c>）——
        /// 因此 public；两者必须同一套词，禁在编辑器侧另写一份中文表。
        /// </summary>
        public static string ScopeLabel(string tag)
        {
            // 内部英文代号绝不直接进 UI：全部经 L.T 双语词条（元素四系复用 elem_*，范围/控制/治疗/护盾/突进复用 eff_*，其余用 scope_*）
            switch ((tag ?? "").Trim().ToLowerInvariant())
            {
                case PassiveScopeTags.All: return L.T("scope_all");
                case PassiveScopeTags.Slash: return L.T("scope_slash");
                case PassiveScopeTags.Blunt: return L.T("scope_blunt");
                case PassiveScopeTags.Pierce: return L.T("scope_pierce");
                case "chop": return L.T("scope_chop");
                case PassiveScopeTags.Fire: return L.T("elem_fire");
                case PassiveScopeTags.Frost: return L.T("elem_frost");
                case PassiveScopeTags.Lightning: return L.T("elem_lightning");
                case PassiveScopeTags.Poison: return L.T("elem_poison");
                case PassiveScopeTags.Aoe: return L.T("eff_aoe");
                case PassiveScopeTags.Control: return L.T("eff_control");
                case PassiveScopeTags.Heal: return L.T("eff_heal");
                case PassiveScopeTags.Shield: return L.T("eff_shield");
                case PassiveScopeTags.Dash: return L.T("eff_dash");
                case PassiveScopeTags.Ranged: return L.T("scope_ranged");
                case PassiveScopeTags.TwoHanded: return L.T("scope_two_handed");
                case PassiveScopeTags.Undead: return L.T("scope_undead");
                case PassiveScopeTags.Projectile: return L.T("scope_projectile");
                case PassiveScopeTags.Channel: return L.T("scope_channel");
            }
            return tag ?? "";
        }

        /// <summary>
        /// 被动真实数值预览：单条目经 PassiveEngine（年份倍率 × 类型衰减 × 词缀衰减 × valueScale）结算，
        /// 触发器预览强制视为已触发（与 PassiveRuntime.FormatSkillPreview 同口径），
        /// 输出「显示名+值+单位」列表（固定不变文化，值 1 位小数）。
        /// </summary>
        public static string PassivePreviewText(PassiveSkillRowV2 row, float ringYear, int affixCount, PassiveContext ctx, float enhanceScale = 1f)
        {
            if (row == null) return "";
            var context = ctx != null ? CloneContext(ctx) : new PassiveContext();
            var entry = new PassiveSkillEntry(row, Math.Max(10f, ringYear), Math.Max(1, affixCount));
            if (enhanceScale > 0f && !float.IsNaN(enhanceScale)) entry.EnhanceScale = enhanceScale;

            if (row.Trigger == PassiveTrigger.HpBelow) context.HpRatio = 0.001f;
            else if (row.Trigger == PassiveTrigger.OutOfCombat) context.IsOutOfCombat = true;
            else if (row.Trigger == PassiveTrigger.AllyAura) context.HasFriendlyAlliesInAura = true;
            var list = new List<PassiveSkillEntry>(1) { entry };

            PassiveAggregateResult agg;
            if (row.Mode == PassiveMode.Permanent || row.Mode == PassiveMode.TrueBodyLink)
            {
                agg = PassiveEngine.Compute(list, context);
            }
            else if (row.Trigger != PassiveTrigger.None)
            {
                var ev = PassiveEngine.EvaluateTrigger(list, context, row.Trigger, new PassiveEventInput
                {
                    HasHit = true,
                    HasIncomingHit = true,
                    HasBackstabFlag = true
                });
                agg = ev.Effects;
            }
            else
            {
                agg = PassiveAggregateResult.Empty;
            }

            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(row.ScopeTag))
            {
                var mod = PassiveEngine.EvaluateScopeModifier(list, context, "", new[] { row.ScopeTag });
                if (mod.DamageMult != 1f)
                    sb.Append(ScopeLabel(row.ScopeTag)).Append("伤+").Append(Num((mod.DamageMult - 1f) * 100f, "0.0")).Append('%');
                else if (mod.RadiusMult != 1f)
                    sb.Append("范围+").Append(Num((mod.RadiusMult - 1f) * 100f, "0.0")).Append('%');
                else if (mod.ControlDurationMult != 1f)
                    sb.Append("控制+").Append(Num((mod.ControlDurationMult - 1f) * 100f, "0.0")).Append('%');
            }

            for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
            {
                var slot = (PassiveSlot)i;
                float val = agg.Get(slot);
                if (Math.Abs(val) <= 0.0001f) continue;
                if (sb.Length > 0) sb.Append("  ");
                sb.Append(PassiveSlotLedgerMap.DisplayNameOf(slot))
                  .Append(val >= 0f ? "+" : "")
                  .Append(Num(val, "0.0"))
                  .Append(PassiveSlotKeys.UnitSuffixWire(slot));
            }
            return sb.ToString();
        }

        /// <summary>
        /// 真身联动说明：仅 `true_body_link` 模式且武魂支持（W22 灵肴鼎不支持）时输出；
        /// 开启真身 → `真身联动：真身期间 ×2`；未开启 → 提示 70 级真身生效。
        /// </summary>
        public static string TrueBodyLinkNote(PassiveSkillRowV2 row, string soulId, bool isTrueBodyActive)
        {
            if (row == null || row.Mode != PassiveMode.TrueBodyLink) return "";
            if (!PassiveEngineRules.SupportsTrueBodyLink(soulId)) return "";
            string factor = PassiveEngineRules.TrueBodyLinkAmplifyFactor.ToString("0", CultureInfo.InvariantCulture);
            return isTrueBodyActive ? L.F("rings_truebody_on", factor) : L.F("rings_truebody_idle", factor);
        }

        private static PassiveContext CloneContext(PassiveContext src)
        {
            return new PassiveContext
            {
                SoulId = src.SoulId ?? "",
                HpRatio = src.HpRatio,
                IsOutOfCombat = src.IsOutOfCombat,
                IsTrueBodyActive = src.IsTrueBodyActive,
                HasFriendlyAlliesInAura = src.HasFriendlyAlliesInAura,
                ResistCapPct = src.ResistCapPct,
                ValueScale = src.ValueScale,
                TypeDiminish = src.TypeDiminish,
                AffixDiminish = src.AffixDiminish,
                PlayerLevel = src.PlayerLevel,
            };
        }

        // 固定不变文化格式化：面板文本在测试与任何系统区域设置下都必须逐字一致
        private static string Num(float v, string format)
        {
            return v.ToString(format, CultureInfo.InvariantCulture);
        }
    }

    // ---------- 魂骨 6 部位对比与金色 ↑ 角标 ----------

    /// <summary>单部位对比快照：已装备年份（0=空部位）与背包同部位最高年份（0=背包无）。</summary>
    public struct BoneSlotSnapshot
    {
        public string Slot;
        public int EquippedYear;
        public int BestBagYear;
    }

    public static class BoneCompareRules
    {
        public const int MaxBoneSlots = 6;

        /// <summary>「魂骨 (N/6)」：N = 已融合骨数（钳制 0..6）。</summary>
        public static string BonesTabTitle(int equipped)
        {
            return L.F("tab_bones_count", Math.Clamp(equipped, 0, MaxBoneSlots));
        }

        /// <summary>可升级 = 背包存在同部位魂骨，且（空部位可装备 或 背包年份严格高于当前已装备）。</summary>
        public static bool CanUpgrade(BoneSlotSnapshot s)
        {
            return s.BestBagYear > 0 && (s.EquippedYear <= 0 || s.BestBagYear > s.EquippedYear);
        }

        public static int FusableCount(IReadOnlyList<BoneSlotSnapshot> slots)
        {
            int n = 0;
            if (slots != null)
            {
                for (int i = 0; i < slots.Count; i++)
                {
                    if (CanUpgrade(slots[i])) n++;
                }
            }
            return n;
        }

        /// <summary>顶部「魂骨」页签金色 ↑ 角标：任意部位可升级即为 true；融合或移出后即回 false。</summary>
        public static bool HasUpgradeBadge(IReadOnlyList<BoneSlotSnapshot> slots)
        {
            return FusableCount(slots) > 0;
        }

        /// <summary>增量文本：`+6,000 ↑`（固定不变文化千分位）。</summary>
        public static string DiffText(int equippedYear, int bestYear)
        {
            return "+" + Math.Max(0, bestYear - equippedYear).ToString("N0", CultureInfo.InvariantCulture) + " ↑";
        }

        /// <summary>
        /// 卡片背包最佳对比行：无背包骨返回空串；空部位 → 可装备；
        /// 严格更高 → 带增量 ↑；不高于当前 → 只报年份不挂箭头。
        /// </summary>
        public static string BestBagLine(BoneSlotSnapshot s)
        {
            if (s.BestBagYear <= 0) return "";
            string yearText = s.BestBagYear.ToString("N0", CultureInfo.InvariantCulture);
            if (s.EquippedYear <= 0) return L.F("bone_best_empty", yearText);
            if (s.BestBagYear > s.EquippedYear) return L.F("bone_best_up", yearText, DiffText(s.EquippedYear, s.BestBagYear));
            return L.F("bone_best_plain", yearText);
        }

        /// <summary>剥离部位锁倒计时文本：`剥离锁 4.3s`（1 位小数，固定不变文化）。</summary>
        public static string StripLockText(float remainingSeconds)
        {
            return L.F("bone_strip_lock", Math.Max(0f, remainingSeconds).ToString("0.0", CultureInfo.InvariantCulture));
        }

        /// <summary>背包已满时的剥离禁用明示文本。</summary>
        public static string StripFullBagText()
        {
            return L.T("bone_strip_full");
        }

        /// <summary>一键融合按钮态：存在更优魂骨才启用；否则置灰并明示原因。</summary>
        public static string FuseAllText(IReadOnlyList<BoneSlotSnapshot> slots, out bool enabled)
        {
            enabled = FusableCount(slots) > 0;
            return enabled ? L.T("bone_fuse_all_better") : L.T("bone_fuse_all_disabled");
        }
    }
}
