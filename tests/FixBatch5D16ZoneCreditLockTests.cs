using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// fix 批 5 · D-16 锁（尘拍 ×1：开关型持续区域的持续时间**不提供任何加成**）。
    /// <para>四条钉死：① 开关型（`toggle_origin="1"` 或根 `def.Toggle.Enabled`）计秒数**恒 1**，
    /// duration=60/30/8/5 全部同值（专门防「退回 cap 8 秒」的半档口径：cap 口径下 60/30 会得 8）；② 非开关型照旧
    /// `rate × duration`（含缺省 0 ⇒ 60）；③ 判据单源 = <see cref="SkillParamRules.IsToggleZoneOn"/>
    /// （Description 只转发、计价层只消费，禁第二份判据体）；④ 费率三行文案统一追加
    /// <see cref="SkillIntegralRates.ZoneToggleDurationNote"/>（CountOf == 4 = 1 定义 + 3 引用）。</para>
    /// <para>另含**随包 44 行实算核**：真读 `data/skill_baseline_v4.json`，逐行算旧（rate×duration）与新（rate×1），
    /// 断言合计 680.85 → 24.95、单行最大 W05_A03a 120→10、零影响 3 行 —— 与 spec §3.8 表逐字对齐。
    /// F9 · D21 生命诀 B 后：4 条 toggle zone duration 0→10 ⇒ 旧式合计 680.85 → 560.85（新式 24.95 不变）。</para>
    /// </summary>
    public sealed class FixBatch5D16ZoneCreditLockTests
    {
        /// <summary>三档 rate = 10 + 10 + 10 = 30 分/秒（便于整数断言）。</summary>
        private static SkillDefV3 ZoneDef(string duration, bool toggleOrigin, bool toggleBlock)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, Delivery = SkillDelivery.PersistentZone };
            def.DeliveryParams["drain_spirit_pct"] = "20";    // /2.0 = 10
            def.DeliveryParams["drain_hp_pct"] = "5";         // /0.5 = 10
            def.DeliveryParams["drain_stamina_pct"] = "10";   // /1.0 = 10
            if (duration != null) def.DeliveryParams["duration"] = duration;
            if (toggleOrigin) def.DeliveryParams[SkillParamRules.ToggleOriginParamKey] = "1";
            if (toggleBlock) def.Toggle = new SkillDefToggleV3 { Enabled = true };
            return def;
        }

        private const float Rate = 30f;   // 10+10+10

        // ============================================================================================
        // 一、计秒数：开关型恒 1（四档同值），非开关型照旧 ×duration
        // ============================================================================================

        [Fact]
        public void ToggleZone_AlwaysOneSecond_AllDurationsCollapse()
        {
            string[] durations = { "60", "30", "8", "5", "0" };
            for (int i = 0; i < durations.Length; i++)
            {
                float credits = SkillForgeIntegralRules.CreditsOf(ZoneDef(durations[i], true, false));
                Assert.Equal(Rate, credits, 3);
            }
            // 再钉一次「全档同值」：cap 8 口径下 60/30 会得 8×rate，这里立刻红。
            float at60 = SkillForgeIntegralRules.CreditsOf(ZoneDef("60", true, false));
            float at30 = SkillForgeIntegralRules.CreditsOf(ZoneDef("30", true, false));
            float at8 = SkillForgeIntegralRules.CreditsOf(ZoneDef("8", true, false));
            float at5 = SkillForgeIntegralRules.CreditsOf(ZoneDef("5", true, false));
            Assert.Equal(at60, at30, 3);
            Assert.Equal(at60, at8, 3);
            Assert.Equal(at60, at5, 3);
        }

        [Fact]
        public void ToggleZone_ToggleBlockEnabled_IsAlsoOneSecond_TwoSourceOr()
        {
            // 根 def.Toggle.Enabled（旧库形态，无 toggle_origin 键）同样恒 1 秒。
            Assert.Equal(Rate, SkillForgeIntegralRules.CreditsOf(ZoneDef("30", false, true)), 3);
            Assert.Equal(Rate, SkillForgeIntegralRules.CreditsOf(ZoneDef("60", false, true)), 3);
            // 两源同时在场也还是 1 秒（不是 2 秒或叠加）。
            Assert.Equal(Rate, SkillForgeIntegralRules.CreditsOf(ZoneDef("30", true, true)), 3);
        }

        [Fact]
        public void NonToggleZone_KeepsDurationCredit()
        {
            Assert.Equal(Rate * 30f, SkillForgeIntegralRules.CreditsOf(ZoneDef("30", false, false)), 3);
            Assert.Equal(Rate * 5f, SkillForgeIntegralRules.CreditsOf(ZoneDef("5", false, false)), 3);
            // duration 缺省 / 0 ⇒ 60 秒无限档（老口径逐位不变）
            Assert.Equal(Rate * 60f, SkillForgeIntegralRules.CreditsOf(ZoneDef("0", false, false)), 3);
            Assert.Equal(Rate * 60f, SkillForgeIntegralRules.CreditsOf(ZoneDef(null, false, false)), 3);
        }

        [Fact]
        public void ToggleZone_IsStrictlyLessThanNonToggle_WhenDurationAboveOne()
        {
            float toggle = SkillForgeIntegralRules.CreditsOf(ZoneDef("30", true, false));
            float plain = SkillForgeIntegralRules.CreditsOf(ZoneDef("30", false, false));
            Assert.True(toggle < plain, "开关型产分必须严格小于同时长的非开关型（toggle=" + toggle + " plain=" + plain + "）");
            // 开关键不是 flag 族的 "1" 以外的写法 ⇒ 不算开关（只认字面 "1"，防 "true" 静默读假）。
            var sloppy = ZoneDef("30", false, false);
            sloppy.DeliveryParams[SkillParamRules.ToggleOriginParamKey] = "true";
            Assert.Equal(Rate * 30f, SkillForgeIntegralRules.CreditsOf(sloppy), 3);
        }

        // ============================================================================================
        // 二、随包 44 行实算核（真读 v4；旧 680.85 → 新 24.95）
        // ============================================================================================

        [Fact]
        public void ShippedBaseline_44ToggleZones_Old680_85_ToNew24_95()
        {
            List<SkillDefV3> rows = LoadToggleZoneRows();
            // 44 → 45：荆棘领域改开关型（W12_A09a 进 toggle_origin=1 家族）。它无任何 drain_*_pct 键
            // （荆棘领域不持续耗魂）⇒ rate=0，对下面两个合计零贡献，只多占一条「零计价行」（3 → 4）。
            Assert.Equal(45, rows.Count);

            float oldTotal = 0f;
            float newTotal = 0f;
            float maxOld = 0f;
            float maxNew = 0f;
            string maxId = "";
            int zeroRows = 0;

            for (int i = 0; i < rows.Count; i++)
            {
                SkillDefV3 row = rows[i];
                float rate = RateOf(row);
                float duration = DurationOf(row);
                float oldCredits = rate * duration;
                float newCredits = rate * 1f;

                // 逐行：用真实计价入口验证「新 = rate×1」「旧 = rate×duration（缺省 60）」。
                var mini = new SkillDefV3 { Kind = SkillDefKind.Active, Delivery = SkillDelivery.PersistentZone };
                CopyZoneKeys(row, mini, true);
                Assert.Equal(newCredits, SkillForgeIntegralRules.CreditsOf(mini), 3);
                var miniOld = new SkillDefV3 { Kind = SkillDefKind.Active, Delivery = SkillDelivery.PersistentZone };
                CopyZoneKeys(row, miniOld, false);
                Assert.Equal(oldCredits, SkillForgeIntegralRules.CreditsOf(miniOld), 3);

                oldTotal += oldCredits;
                newTotal += newCredits;
                if (oldCredits > maxOld) { maxOld = oldCredits; maxNew = newCredits; maxId = row.SkillId; }
                if (oldCredits == 0f && newCredits == 0f) zeroRows++;
            }

            // D21 生命诀 B 方案（F9，尘批准）：4 条 toggle zone（W01_A09b / W19_A09b / W02_A08a / W20_A08a）
            // duration 0(→60 无限档)→10 ⇒ 旧式 rate×duration 合计 680.85 − 4×(60−10)×0.6(=120) = 560.85；
            // 开关型新式恒 rate×1 不受 duration 影响（newTotal 24.95 逐位不变）。
            // [规格同步 · 2026-12-24 槽位重排] 剑心诀 W01_A08b / W19_A08b 是 toggle zone（rate 0.45/秒），
            // 持续 30→27 秒 ⇒ oldCredits 每行 −0.45×3=1.35 ⇒ oldTotal 560.85 → **558.15**（newTotal 恒 rate×1 不变）。
            // [规格同步 · 2026-12-26 恢复持续扣魂] 尘拍板恢复组合拳 Step1 清掉的 41 条 drain ⇒ 回到组合拳前：
            //   oldTotal 24.30 → **558.15**｜newTotal 0.90 → **24.95**｜maxId W01_A08b → **W05_A03a**
            //   maxOld 12.15 → **120.0**｜maxNew 0.45 → **10.0**｜zeroRows 43 → **4**。
            Assert.Equal(558.15f, oldTotal, 2);
            Assert.Equal(24.95f, newTotal, 2);
            Assert.Equal("W05_A03a", maxId);
            Assert.Equal(120.0f, maxOld, 2);
            Assert.Equal(10.0f, maxNew, 2);
            Assert.Equal(4, zeroRows);
        }

        private static List<SkillDefV3> LoadToggleZoneRows()
        {
            string path = Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json");
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "随包内置技能库必须可整份载入: " + result.Error);
            var rows = new List<SkillDefV3>();
            for (int i = 0; i < result.Defs.Count; i++)
            {
                SkillDefV3 def = result.Defs[i];
                if (def == null || def.Delivery != SkillDelivery.PersistentZone) continue;
                string raw;
                if (def.DeliveryParams == null
                    || !def.DeliveryParams.TryGetValue(SkillParamRules.ToggleOriginParamKey, out raw)
                    || !string.Equals(raw, "1", StringComparison.Ordinal)) continue;
                rows.Add(def);
            }
            return rows;
        }

        /// <summary>rate = 魂%/2 + 血%/0.5 + 体%/1（与生产同一组点率常数）。</summary>
        private static float RateOf(SkillDefV3 def)
        {
            return Pct(def, "drain_spirit_pct") / SkillIntegralRates.ZoneSpiritPctPerPoint
                   + Pct(def, "drain_hp_pct") / SkillIntegralRates.ZoneHpPctPerPoint
                   + Pct(def, "drain_stamina_pct") / SkillIntegralRates.ZoneStaminaPctPerPoint;
        }

        private static float Pct(SkillDefV3 def, string key)
        {
            string raw;
            if (def.DeliveryParams == null || !def.DeliveryParams.TryGetValue(key, out raw)) return 0f;
            float v;
            if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return 0f;
            return v > 0f ? v : 0f;
        }

        private static float DurationOf(SkillDefV3 def)
        {
            float v = Pct(def, "duration");
            return v > 0f ? v : SkillIntegralRates.ZoneUnlimitedDurationSeconds;
        }

        private static void CopyZoneKeys(SkillDefV3 from, SkillDefV3 to, bool withToggle)
        {
            string[] keys = { "drain_spirit_pct", "drain_hp_pct", "drain_stamina_pct", "duration" };
            for (int i = 0; i < keys.Length; i++)
            {
                string raw;
                if (from.DeliveryParams.TryGetValue(keys[i], out raw)) to.DeliveryParams[keys[i]] = raw;
            }
            if (withToggle) to.DeliveryParams[SkillParamRules.ToggleOriginParamKey] = "1";
        }

        // ============================================================================================
        // 三、判据单源（审察 B-8：禁第二份判据体）+ 文案单源
        // ============================================================================================

        [Fact]
        public void SingleSource_TogglePredicate_LivesOnlyInSkillParamRules()
        {
            string rules = SourceLockKit.StripComments(Src("src", "Core", "SkillV2Enums.cs"));
            string defOverload = SourceLockKit.ExtractMethodBody(rules, "public static bool IsToggleZoneOn(SkillDefV3 def)");
            Assert.Contains("def.Toggle.Enabled", defOverload);
            Assert.Contains("IsToggleZoneOn(def.DeliveryParams)", defOverload);
            string dictOverload = SourceLockKit.ExtractMethodBody(rules,
                "public static bool IsToggleZoneOn(IDictionary<string, string> deliveryParams)");
            Assert.Contains("ToggleOriginParamKey", dictOverload);   // 键引常量（禁字面）
            Assert.Contains("\"1\"", dictOverload);                  // 值只认字面 "1"

            // 描述层只转发：体内不得再出现判据（Toggle.Enabled / 键字面）。
            string desc = SourceLockKit.StripComments(Src("src", "Core", "SkillForgeDescription.cs"));
            string forward = SourceLockKit.ExtractMethodBody(desc, "private static bool IsToggleOriginMarked(");
            Assert.Contains("SkillParamRules.IsToggleZoneOn(", forward);
            Assert.DoesNotContain("Toggle.Enabled", forward);
            Assert.DoesNotContain("toggle_origin", forward);

            // 计价层只消费同一函数：不得出现键常量/键字面（否则就是第二份判据体）。
            string pricing = SourceLockKit.StripComments(Src("src", "Core", "SkillForgeIntegralRules.cs"));
            Assert.DoesNotContain("ToggleOriginParamKey", pricing);
            Assert.DoesNotContain("toggle_origin", pricing);
            string zoneSeconds = SourceLockKit.ExtractMethodBody(pricing, "private static float ZoneCreditSeconds(");
            Assert.Contains("SkillParamRules.IsToggleZoneOn(def)", zoneSeconds);
            Assert.DoesNotContain("Toggle.Enabled", zoneSeconds);
        }

        [Fact]
        public void CreditsOf_UsesZoneCreditSeconds_NotRawDuration()
        {
            string pricing = SourceLockKit.StripComments(Src("src", "Core", "SkillForgeIntegralRules.cs"));
            string credits = SourceLockKit.ExtractMethodBody(pricing, "public static float CreditsOf(");
            Assert.Contains("ZoneCreditSeconds(def)", credits);
            Assert.DoesNotContain("ZoneDurationSeconds(def)", credits);
            // 耗分侧 duration 档不动（对照锚：免费 8 秒/每 5 秒 −1 仍在）。
            Assert.Contains("SkillIntegralRates.ZoneDurationFreeSeconds", pricing);
        }

        [Fact]
        public void RateCopy_CarriesSingleSourceNote_CountFour()
        {
            string raw = Src("src", "Core", "SkillForgeIntegralRules.cs");
            string pricing = SourceLockKit.StripComments(raw);
            // 1 处定义 + 3 处引用（注释里提到常量名不算）。
            Assert.Equal(4, CountOf(pricing, "ZoneToggleDurationNote"));

            // 三行费率文案：都引用常量，且都没有把注记字面抄一遍。
            string[] keys = { "drain_spirit_pct", "drain_hp_pct", "drain_stamina_pct" };
            for (int i = 0; i < keys.Length; i++)
            {
                string line = RateLine(raw, keys[i]);
                Assert.Contains("ZoneToggleDurationNote", line);
                Assert.DoesNotContain("持续时间不计加成", line);
            }
            // 常量终字面钉死（玩家可见诚实口径）。
            Assert.Equal("；开关技：持续时间不计加成（按 1 秒计）", SkillIntegralRates.ZoneToggleDurationNote);
        }

        /// <summary>取 `list.Add(R(LZone, "&lt;key&gt;", …));` 那一整条语句（含跨行）。</summary>
        private static string RateLine(string text, string key)
        {
            int at = text.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
            Assert.True(at > 0, "找不到费率行: " + key);
            int end = text.IndexOf("));", at, StringComparison.Ordinal);
            Assert.True(end > at, "费率行未闭合: " + key);
            return text.Substring(at, end - at + 3);
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static string Src(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts))).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
