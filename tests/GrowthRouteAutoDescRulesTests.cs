using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 可视化成长路线 · B18（2026-12-23 尘拍板）：「自动描述（desc_auto）按本槽数值重生成」。
    //   ① 真值锁：W01_A05a 剑阵束缚在 423 年槽 ⇒ 描述减速值 = 60 × ValueMultiplier(423)（不再 60），
    //      duration 1.2 秒不被误缩放；与 BuildSkillPreview 的 TargetText 同数值。
    //   ② desc_auto=false（W01_P02a 锋锐 / W01_A01a 剑气斩）原样返回 SkillForgeDescription.Resolve。
    //   ③ 数据面锁：v4 全部 desc_auto:true（439 条）调新函数不抛 / 非空；逐条核对主要数值键
    //      （apply_buff·apply_debuff 的 value、heal 的 amount、damage/dot/launch 的 scale）在描述里是缩放后的值。
    //   ④ 克隆保真锁：全部内置定义 Generate(Clone(def)) == Generate(def)（克隆没漏字段）。
    //   ⑤ 面板源码锁：详情路径走新函数、不再对描述直接调 Resolve；悬停时才算（不预生成）。
    // ============================================================================================
    public sealed class GrowthRouteAutoDescRulesTests
    {
        private const string PanelFile = "GrowthRoutePanel.cs";

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static SkillBaselineLoadResult LoadShippedV4()
        {
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            Assert.Equal(SkillBaselineLoadStatus.Loaded, loaded.Status);
            Assert.True(loaded.Defs != null && loaded.Defs.Count > 500, "内置库条数异常");
            return loaded;
        }

        private static SkillDefV3 ShippedDef(string skillId)
        {
            foreach (SkillDefV3 def in LoadShippedV4().Defs)
            {
                if (def != null && string.Equals(def.SkillId, skillId, StringComparison.Ordinal)) return def;
            }
            return null;
        }

        private static string Fmt2(float v)
        {
            return v.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        // ---------------- 1. 真值：W01_A05a 剑阵束缚 @423 年 ----------------

        [Fact]
        public void W01A05a_Slot423_DescUsesSlotSlowValue_NotBase60_AndKeepsDuration12()
        {
            SkillDefV3 def = ShippedDef("W01_A05a");
            Assert.NotNull(def);
            Assert.True(def.DescAuto, "W01_A05a 必须是 desc_auto=true（本单口径前提）");

            // 缩放前（原 Resolve）：描述里是未缩放的 60（问题现场）
            string baseDesc = SkillForgeDescription.Resolve(def);
            Assert.Contains("+60", baseDesc, StringComparison.Ordinal);

            const float target = 423f;
            float mult = GrowthRoutePreviewRules.ValueMultiplier(target);
            float expected = 60f * mult;
            Assert.True(Math.Abs(expected - 74.637f) < 0.05f, "ValueMultiplier(423) 漂移：" + expected.ToString("R", CultureInfo.InvariantCulture));
            string expectedText = Fmt2(expected);   // "74.64"（描述层 FmtNum = 0.## 两位）

            // B24：BuildSlotDescription 已删 ⇒ 直接测现役纯函数（ScaleForYear → Generate）
            string desc = SkillForgeDescription.Generate(GrowthRouteAutoDescRules.ScaleForYear(def, target));
            Assert.False(string.IsNullOrEmpty(desc));

            // ① 减速值已按本槽年重算（描述层两位小数 = 74.64）
            Assert.Contains("减速 +" + expectedText, desc, StringComparison.Ordinal);
            // ② 旧数字不再与 "减速 +" 连用（不再是 60）
            Assert.DoesNotContain("减速 +60", desc, StringComparison.Ordinal);
            // ③ duration 10 秒（[组合拳批] 1.2→10）不被误缩（apply_debuff 时长运行期不缩）
            Assert.Contains("持续 10 秒", desc, StringComparison.Ordinal);
            Assert.DoesNotContain("持续 12.44", desc, StringComparison.Ordinal);

            // ④ 与 BuildSkillPreview 的 TargetText 同数值（预览 1 位小数 +74.6%）
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 423f, 423f);
            GrowthPreviewItem slow = null;
            for (int i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Label, "减速", StringComparison.Ordinal)) slow = items[i];
            }
            Assert.NotNull(slow);
            Assert.Equal("+74.6%", slow.TargetText);
            Assert.True(Math.Abs(expected - 74.6f) < 0.05f);

            // ⑤ 原定义不被改（纯函数：克隆后缩放）
            Assert.Contains("+60", SkillForgeDescription.Resolve(def), StringComparison.Ordinal);
            Assert.Equal("60", def.Payloads[0].Params["value"]);
        }

        // ---------------- 2. 手写描述（desc_auto=false）原样 ----------------

        [Theory]
        [InlineData("W01_P02a")]   // 锋锐（被动，手写）
        [InlineData("W01_A01a")]   // 剑气斩（主动，手写）
        public void DescAutoFalse_ReturnsResolveVerbatim(string skillId)
        {
            // B24：BuildSlotDescription 已删（它是唯一分辨 desc_auto 的分支函数）⇒ 改为钉「手写行 Resolve 原样」这一前提
            SkillDefV3 def = ShippedDef(skillId);
            Assert.NotNull(def);
            Assert.False(def.DescAuto, skillId + " 应为手写描述（desc_auto=false）");
            string resolved = SkillForgeDescription.Resolve(def);
            Assert.Equal(def.DisplayDesc, resolved);
            // 缩放后的克隆件若被 Generate 会丢掉手写原文（证明 desc_auto=false 绝不能走自动生成）
            if (def.Kind == SkillDefKind.Active)
                Assert.NotEqual(resolved, SkillForgeDescription.Generate(GrowthRouteAutoDescRules.ScaleForYear(def, 423f)));
        }

        [Fact]
        public void NullDef_ReturnsEmpty_NoThrow()
        {
            Assert.Null(GrowthRouteAutoDescRules.ScaleForYear(null, 423f));
            Assert.Null(GrowthRouteAutoDescRules.CloneForDescription(null));
        }

        // ---------------- 3. 缩放面真值（系数各自归位） ----------------

        [Fact]
        public void DamageScale_UsesYearCoefficient_AndIsNotAffectedByQualitySwitch()
        {
            SkillDefV3 def = ShippedDef("W01_A02a");   // damage scale 的 desc_auto 行
            Assert.NotNull(def);
            Assert.True(def.DescAuto);
            float scale = float.Parse(def.Payloads[0].Params["scale"], CultureInfo.InvariantCulture);
            float coeff = ArchetypeRules.RingYearCoefficient(423f);

            string on = SkillForgeDescription.Generate(GrowthRouteAutoDescRules.ScaleForYear(def, 423f));
            Assert.Contains(Fmt2(scale * coeff) + "×", on, StringComparison.Ordinal);
            Assert.DoesNotContain(Fmt2(scale) + "×", on, StringComparison.Ordinal);

            // 年份质量总开关关掉：质量/范围取 1，但伤害侧年系数不受该开关影响（与 BuildSkillPreview 同口径）
            string off = SkillForgeDescription.Generate(GrowthRouteAutoDescRules.ScaleForYear(def, 423f,
                ArchetypeRules.DefaultYearStepPct, ArchetypeRules.DefaultYearMaxPct, false));
            Assert.Equal(on, off);
        }

        [Fact]
        public void ApplyBuff_ValueAndDuration_ScaleByQuality_QualitySwitchOffKeepsRaw()
        {
            SkillDefV3 def = ShippedDef("W01_A09a");
            Assert.NotNull(def);
            Assert.True(def.DescAuto);
            SkillDefPayloadV3 p = null;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                if (def.Payloads[i].Kind == SkillPayloadKind.ApplyBuff) { p = def.Payloads[i]; break; }
            }
            Assert.NotNull(p);
            float value = float.Parse(p.Params["value"], CultureInfo.InvariantCulture);
            float duration = float.Parse(p.Params["duration"], CultureInfo.InvariantCulture);
            float q = GrowthRoutePreviewRules.ValueMultiplier(423f);

            string on = SkillForgeDescription.Generate(GrowthRouteAutoDescRules.ScaleForYear(def, 423f));
            Assert.Contains(Fmt2(value * q), on, StringComparison.Ordinal);
            Assert.Contains(Fmt2(duration * q) + " 秒", on, StringComparison.Ordinal);

            string off = SkillForgeDescription.Generate(GrowthRouteAutoDescRules.ScaleForYear(def, 423f,
                ArchetypeRules.DefaultYearStepPct, ArchetypeRules.DefaultYearMaxPct, false));
            Assert.Contains(Fmt2(value), off, StringComparison.Ordinal);
            Assert.Contains(Fmt2(duration) + " 秒", off, StringComparison.Ordinal);
            Assert.NotEqual(on, off);
        }

        [Fact]
        public void ElementConvert_Value2ElementCode_IsNotScaled_PercentIsScaled()
        {
            SkillDefV3 def = ShippedDef("W01_A10a");   // apply_buff stat=damage_convert_pct stat2=damage_convert_type value=70 value2=2（[组合拳批] 35→70）
            Assert.NotNull(def);
            Assert.True(def.DescAuto);
            float q = GrowthRoutePreviewRules.ValueMultiplier(423f);

            string on = SkillForgeDescription.Generate(GrowthRouteAutoDescRules.ScaleForYear(def, 423f));
            // 百分比按质量层缩放
            Assert.Contains(Fmt2(70f * q) + "%", on, StringComparison.Ordinal);   // 组合拳批 value 35→70
            // 元素转换句仍在（value2 = 元素编号 2 没被缩放，否则 FromCode 认不出 ⇒ 整句消失）
            Assert.Contains("从原类型转为", on, StringComparison.Ordinal);
            Assert.Contains("总伤不变", on, StringComparison.Ordinal);
            Assert.Equal("2", def.Payloads[0].Params["value2"]);
        }

        // ---------------- 4. 数据面：全部 desc_auto:true（v4） ----------------

        [Fact]
        public void ShippedV4_AllDescAutoTrue_NonEmpty_AndMainValuesScaled()
        {
            SkillBaselineLoadResult loaded = LoadShippedV4();
            const float targetYear = 423f;
            float coeff = ArchetypeRules.RingYearCoefficient(targetYear);
            float q = GrowthRoutePreviewRules.ValueMultiplier(targetYear);

            int descAuto = 0, sawValue = 0, sawScale = 0, sawAmount = 0;
            var bad = new List<string>();
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null || !def.DescAuto) continue;
                descAuto++;
                string desc = SkillForgeDescription.Generate(GrowthRouteAutoDescRules.ScaleForYear(def, targetYear));
                if (string.IsNullOrEmpty(desc)) { bad.Add(def.SkillId + ": 空描述"); continue; }

                var payloads = new List<SkillDefPayloadV3>();
                if (def.Payloads != null) payloads.AddRange(def.Payloads);
                if (def.Empower != null && def.Empower.AttackPayload != null) payloads.Add(def.Empower.AttackPayload);
                foreach (SkillDefPayloadV3 p in payloads)
                {
                    if (p == null || p.Params == null) continue;
                    string kind = p.Kind.ToString();
                    if (p.Kind == SkillPayloadKind.Damage || p.Kind == SkillPayloadKind.Dot || p.Kind == SkillPayloadKind.LaunchProjectile)
                    {
                        string raw;
                        if (p.Params.TryGetValue("scale", out raw) && !string.IsNullOrEmpty(raw))
                        {
                            float v = float.Parse(raw, CultureInfo.InvariantCulture);
                            if (v > 0f && coeff != 1f)
                            {
                                sawScale++;
                                if (!desc.Contains(Fmt2(v * coeff) + "×", StringComparison.Ordinal))
                                    bad.Add(def.SkillId + ": scale 未见 " + Fmt2(v * coeff) + "×");
                            }
                        }
                    }
                    if (p.Kind == SkillPayloadKind.ApplyBuff || p.Kind == SkillPayloadKind.ApplyDebuff)
                    {
                        string stat, raw;
                        p.Params.TryGetValue("stat", out stat);
                        bool isDotDebuff = p.Kind == SkillPayloadKind.ApplyDebuff
                            && string.Equals((stat ?? "").Trim(), "dot", StringComparison.OrdinalIgnoreCase);
                        if (!isDotDebuff && p.Params.TryGetValue("value", out raw) && !string.IsNullOrEmpty(raw))
                        {
                            float v = float.Parse(raw, CultureInfo.InvariantCulture);
                            SkillDebuffKind dk = SkillDebuffKind.Slow;
                            bool known = p.Kind == SkillPayloadKind.ApplyDebuff && SkillDebuffVocabulary.TryParse(stat, out dk);
                            bool valueRendered = p.Kind == SkillPayloadKind.ApplyBuff
                                ? !string.Equals((stat ?? "").Trim(), "parry", StringComparison.OrdinalIgnoreCase)
                                : (!known || (dk != SkillDebuffKind.Stun && dk != SkillDebuffKind.Taunt && dk != SkillDebuffKind.Dot));
                            if (valueRendered && v > 0f && q != 1f)
                            {
                                sawValue++;
                                if (!desc.Contains(Fmt2(v * q), StringComparison.Ordinal))
                                    bad.Add(def.SkillId + "(" + kind + (stat ?? "") + "): value 未见 " + Fmt2(v * q));
                            }
                        }
                    }
                    if (p.Kind == SkillPayloadKind.HealResource)
                    {
                        string raw;
                        if (p.Params.TryGetValue("amount", out raw) && !string.IsNullOrEmpty(raw))
                        {
                            float v = float.Parse(raw, CultureInfo.InvariantCulture);
                            if (v > 0f && q != 1f)
                            {
                                sawAmount++;
                                if (!desc.Contains(Fmt2(v * q), StringComparison.Ordinal))
                                    bad.Add(def.SkillId + ": amount 未见 " + Fmt2(v * q));
                            }
                        }
                    }
                }
            }
            Assert.True(descAuto >= 400, "desc_auto 条数异常：" + descAuto);
            Assert.True(sawValue > 200, "核对样本偏少（value）：" + sawValue);
            Assert.True(sawScale > 150, "核对样本偏少（scale）：" + sawScale);
            Assert.True(sawAmount >= 5, "核对样本偏少（amount）：" + sawAmount);
            Assert.True(bad.Count == 0, "以下 desc_auto 定义的描述数值与缩放口径不符：" + string.Join("；", bad));
        }

        // ---------------- 5. 克隆保真：Generate(Clone(def)) == Generate(def) ----------------

        [Fact]
        public void CloneForDescription_Faithful_ForAllShippedDefs_AndDeepCopiesPayloadParams()
        {
            SkillBaselineLoadResult loaded = LoadShippedV4();
            int n = 0;
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null) continue;
                n++;
                SkillDefV3 clone = GrowthRouteAutoDescRules.CloneForDescription(def);
                Assert.NotNull(clone);
                Assert.Equal(SkillForgeDescription.Generate(def), SkillForgeDescription.Generate(clone));
            }
            Assert.True(n > 1000, "内置定义条数异常：" + n);

            // 新克隆件的 Params 是独立字典（缩放不污染原定义）
            SkillDefV3 w = ShippedDef("W01_A05a");
            SkillDefV3 c = GrowthRouteAutoDescRules.CloneForDescription(w);
            Assert.False(ReferenceEquals(w.Payloads[0].Params, c.Payloads[0].Params));
            c.Payloads[0].Params["value"] = "999";
            Assert.Equal("60", w.Payloads[0].Params["value"]);
        }

        // ---------------- 6. 面板源码锁：详情走新函数、不直接 Resolve、悬停时才算 ----------------

        [Fact]
        public void SourceLock_PickerDetailBody_B20_NoDescNoAutoDescRules()
        {
            // B20（2026-12-23 尘改口径）：选技详情只放徽章 + 数值明细，**不再放介绍文案** ⇒
            // 面板详情正文只调 GrowthRoutePreviewRules.BuildSlotDetailText；面板不再引用 GrowthRouteAutoDescRules 与 SkillForgeDescription。
            // （本用例 B18 版钉的是「面板调 BuildSlotDescription」；按 B20 新口径反转并加严：面板整文件零引用。）
            string code = SourceLockKit.StripComments(ReadSource("src", PanelFile));
            string helper = SourceLockKit.ExtractMethodBody(code,
                "private static string BuildPickerDetailBody(SkillDefV3 def, int presetBonusYear, int targetBonusYear)");
            Assert.Contains("GrowthRoutePreviewRules.BuildSlotDetailText(def, presetBonusYear, targetBonusYear,", helper, StringComparison.Ordinal);
            Assert.Contains("SkillSystem.SkillQualityStepPct", helper, StringComparison.Ordinal);
            Assert.Contains("SkillSystem.SkillQualityCapPct", helper, StringComparison.Ordinal);
            Assert.Contains("SkillSystem.SkillQualityYearEnabled", helper, StringComparison.Ordinal);
            Assert.DoesNotContain("BuildSlotDescription", helper, StringComparison.Ordinal);
            Assert.DoesNotContain("BuildSlotEffectiveLine", helper, StringComparison.Ordinal);
            Assert.DoesNotContain("HandwrittenNote", helper, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", helper, StringComparison.Ordinal);

            string row = SourceLockKit.ExtractMethodBody(code,
                "private void BuildPickerRow(SkillSystem.GrantPoolViewEntry v, GrowthRoutePickStatus status, int tier,");
            // 悬停时才算（PointerEntered 回调里现算；不预算、不缓存）
            Assert.Contains("hover.PointerEntered = delegate (PointerEventData e) { ShowPickerTooltip(rt, tipTitle, BuildPickerDetailBody(hoverDef, hoverPresetYear, hoverTargetYear)); };", row, StringComparison.Ordinal);

            string detail = SourceLockKit.ExtractMethodBody(code, "private void RefreshPickerDetail(string skillId, int targetBonus)");
            Assert.Contains("BuildPickerDetailBody(def, presetBonus, targetBonus)", detail, StringComparison.Ordinal);

            // 面板整文件：不引用自动描述 / 技能介绍（B20 反转·加严）
            Assert.DoesNotContain("GrowthRouteAutoDescRules", code, StringComparison.Ordinal);
            Assert.DoesNotContain("SkillForgeDescription", code, StringComparison.Ordinal);
            Assert.DoesNotContain("HandwrittenNote", code, StringComparison.Ordinal);

            // Core 侧 GrowthRouteAutoDescRules 仍保留（无人调用也不删；零 catch、不写第二份缩放公式）
            string auto = SourceLockKit.StripComments(ReadSource("src", "Core", "GrowthRouteAutoDescRules.cs"));
            Assert.DoesNotContain("catch", auto, StringComparison.Ordinal);
            Assert.DoesNotContain("Math.Log10", auto, StringComparison.Ordinal);
            Assert.DoesNotContain("Math.Pow", auto, StringComparison.Ordinal);
            Assert.DoesNotContain("MathF.Log10", auto, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePreviewRules.YearCoefficient(targetCapYear)", auto, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePreviewRules.ValueMultiplier(targetCapYear, stepPct, capPct)", auto, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePreviewRules.RangeMultiplier(targetCapYear, stepPct, capPct)", auto, StringComparison.Ordinal);
            Assert.Contains("SkillRingQualityRules.ScalesValue(payload.Kind, debuffKind, hasDebuffKind)", auto, StringComparison.Ordinal);
            // B24：BuildSlotDescription 已删（无调用点）；防回潮：Core 文件不得再出现该标识符
            Assert.DoesNotContain("BuildSlotDescription", auto, StringComparison.Ordinal);
        }
    }
}
