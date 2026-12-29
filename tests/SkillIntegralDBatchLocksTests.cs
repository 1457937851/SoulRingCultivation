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
    // 积分-d 收尾批 · 单 1a：A = duration-based parry（引擎 + 计价）
    //
    // 尘拍 2026-12-10：「领域 X 秒内格挡必弹反（不限次数）」要成为引擎能力，费率 **2.5 分/秒**
    //（8 秒 = 20 分）。本文件锁四件事：
    //   ① 账本新谓词 `HasActiveStat`（任一条目在 → true，不看次数型）；
    //   ② 弹反门槛：duration 条目期间**每次格挡都弹反**且不核销；次数型（W04/reactive 四行）逐位不变；
    //   ③ 计价：duration-based parry 按秒计（整体替换一次性 3 分），次数型仍 3×次数 + 0.5 次数费；
    //   ④ 费率单源：独立 field 键 `parry_window`（禁撞 meta 同源锁）+ 2.5 字面锁 + 非有限 duration 兜底。
    //
    // 消费进程级静态账本/解析器 ⇒ 挂 `StaticRuntimeState` 集合（仓库既有口径）。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class SkillIntegralDBatchLocksTests
    {
        private const float MarginFloor = 0.5f;

        // ---------------------------------------------------------------- 0. 构造器

        private static SkillDefV3 Def()
        {
            return new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = 1f };
        }

        /// <summary>造一条 `apply_buff:parry`：charges=null ⇒ 不写 `attack_charges`（duration-based）。</summary>
        private static SkillDefV3 ParryDef(string duration, string charges = null)
        {
            var def = Def();
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            payload.Params["stat"] = "parry";
            payload.Params["value"] = "1";
            if (!string.IsNullOrEmpty(duration)) payload.Params["duration"] = duration;
            if (charges != null) payload.Params[SkillParamRules.AttackChargesKey] = charges;
            def.Payloads.Add(payload);
            return def;
        }

        private static float ParryCost(string duration, string charges = null)
        {
            SkillDefV3 def = ParryDef(duration, charges);
            return SkillForgeIntegralRules.PayloadCost(def, def.Payloads[0]);
        }

        private static StatusRequest ParryRequest(float duration, int charges, string key)
        {
            return new StatusRequest
            {
                SourceKey = key,
                Stat = StatusStat.Parry,
                Value = 1f,
                MaxStacks = 1,
                Duration = duration,
                Charges = charges
            };
        }

        private static void AssertParried(StatusLedger ledger, float now, bool expectParried)
        {
            var res = CombatPipeline.ResolveIncomingPlayerHit(
                new IncomingDamagePacket { Slash = 300f },
                ledger,
                new PlayerDefenseProfile(),
                isBlocking: true,
                now: now,
                out bool parried,
                out _);
            Assert.Equal(expectParried, parried);
            if (expectParried) Assert.Equal(0f, res.FinalHealthDamage, 3);
        }

        // ---------------------------------------------------------------- 1. 账本谓词

        [Fact]
        public void HasActiveStat_SeesNonChargeEntry_AndDiesWithDuration()
        {
            // duration-based parry = Charges=0 的非次数型条目：HasActiveCharge 恒 false，HasActiveStat 恒 true（窗口内）。
            var ledger = new StatusLedger();
            ledger.Apply(ParryRequest(8f, charges: 0, key: "skill:W18_A02a:parry"), 10f);

            Assert.False(ledger.HasActiveCharge(StatusStat.Parry, 10f));
            Assert.True(ledger.HasActiveStat(StatusStat.Parry, 10f));
            Assert.True(ledger.HasActiveStat(StatusStat.Parry, 17.9f));
            Assert.False(ledger.HasActiveStat(StatusStat.Parry, 18f));      // 到期即清（Tick）
            Assert.False(ledger.HasActiveStat(StatusStat.CounterAttack, 10f));
        }

        [Fact]
        public void HasActiveStat_SeesChargeEntry_UntilItIsConsumed()
        {
            // 次数型条目：HasActiveStat 与 HasActiveCharge 同真；扣完即两者同假。
            var ledger = new StatusLedger();
            ledger.Apply(ParryRequest(8f, charges: 1, key: "skill:W04_A07a:parry"), 10f);

            Assert.True(ledger.HasActiveStat(StatusStat.Parry, 10f));
            Assert.True(ledger.HasActiveCharge(StatusStat.Parry, 10f));
            ledger.ConsumeCharge(StatusStat.Parry, 10f);
            Assert.False(ledger.HasActiveStat(StatusStat.Parry, 10f));
            Assert.False(ledger.HasActiveCharge(StatusStat.Parry, 10f));
        }

        // ---------------------------------------------------------------- 2. 弹反门槛

        [Fact]
        public void DurationParry_EveryBlockWithinWindow_Parries_AndIsNotConsumed()
        {
            var ledger = new StatusLedger();
            ledger.Apply(ParryRequest(8f, charges: 0, key: "skill:W18_A02a:parry"), 10f);

            // 窗口内连续三次格挡：全部弹反（非次数条目 TryConsumeCharge 自动跳过 ⇒ 不核销）。
            AssertParried(ledger, 10f, true);
            AssertParried(ledger, 11f, true);
            AssertParried(ledger, 17.9f, true);
            Assert.True(ledger.HasActiveStat(StatusStat.Parry, 17.9f), "duration 条目不许被格挡核销掉");

            // 到期后回落普通格挡（伤害不再归零）。
            var after = CombatPipeline.ResolveIncomingPlayerHit(
                new IncomingDamagePacket { Slash = 300f },
                ledger,
                new PlayerDefenseProfile(),
                isBlocking: true,
                now: 18f,
                out bool parriedAfter,
                out _);
            Assert.False(parriedAfter);
            Assert.True(after.FinalHealthDamage > 0f);
        }

        [Fact]
        public void ChargeParry_StillConsumesOnePerBlock()
        {
            // 变异靶：W04 去 charges ⇒ 这条会退化成「无限弹反」而红（见施工报告变异证据）。
            var ledger = new StatusLedger();
            ledger.Apply(ParryRequest(8f, charges: 1, key: "skill:W04_A07a:parry"), 10f);

            AssertParried(ledger, 10f, true);
            Assert.False(ledger.HasActiveStat(StatusStat.Parry, 10f), "次数型弹反必须逐次核销");
            AssertParried(ledger, 11f, false);
        }

        [Fact]
        public void DurationParry_RequiresBlocking()
        {
            var ledger = new StatusLedger();
            ledger.Apply(ParryRequest(8f, charges: 0, key: "skill:W18_A02a:parry"), 10f);

            var res = CombatPipeline.ResolveIncomingPlayerHit(
                new IncomingDamagePacket { Slash = 300f },
                ledger,
                new PlayerDefenseProfile(),
                isBlocking: false,
                now: 10f,
                out bool parried,
                out _);
            Assert.False(parried);
            Assert.True(res.FinalHealthDamage > 0f);
        }

        [Fact]
        public void DurationParry_CounterAttackBranchStaysChargeBased()
        {
            // CounterAttack 子支仍走次数型闭集：弹反不限次数，但反击只给一次。
            var ledger = new StatusLedger();
            ledger.Apply(ParryRequest(8f, charges: 0, key: "skill:W18_A02a:parry"), 10f);
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:counter:counter_attack",
                Stat = StatusStat.CounterAttack,
                Value = 140f,
                Duration = 8f,
                Charges = 1
            }, 10f);

            var first = CombatPipeline.ResolveIncomingPlayerHit(
                new IncomingDamagePacket { Slash = 300f }, ledger, new PlayerDefenseProfile(),
                isBlocking: true, now: 10f, out bool parriedFirst, out float counterFirst);
            Assert.True(parriedFirst);
            Assert.Equal(140f, counterFirst, 3);
            Assert.Equal(0f, first.FinalHealthDamage, 3);

            var second = CombatPipeline.ResolveIncomingPlayerHit(
                new IncomingDamagePacket { Slash = 300f }, ledger, new PlayerDefenseProfile(),
                isBlocking: true, now: 11f, out bool parriedSecond, out float counterSecond);
            Assert.True(parriedSecond, "duration 弹反第 2 次仍成立");
            Assert.Equal(0f, counterSecond, 3);                            // 反击层已用尽
            Assert.Equal(0f, second.FinalHealthDamage, 3);
        }

        // ---------------------------------------------------------------- 3. 计价

        [Fact]
        public void ParryWindowRate_IsLiteralTwoPointFive_AndHasTextLine()
        {
            // 拍板费率锁字面（尘 2026-12-10：2.5 分/秒）。
            Assert.Equal(2.5f, SkillIntegralRates.ParryWindowCostPerSecond);
            string text = SkillIntegralRates.Text("effect.apply_buff", "parry_window");
            Assert.False(string.IsNullOrEmpty(text), "费率表必须有 parry_window 行");
            Assert.Contains("2.5", text);
        }

        [Fact]
        public void DurationParry_PricedPerSecond_NotOneShot()
        {
            // 8 × 2.5 = 20（整体替换一次性 3 分，禁叠加；无 charges ⇒ 无次数费）。
            Assert.Equal(20f, ParryCost("8"), 4);
            Assert.Equal(2.5f, ParryCost("1"), 4);
        }

        [Fact]
        public void ChargeParry_StaysOneShotPlusCharges()
        {
            // 次数型：一次性 3 分（value=1）+ 次数费 1 次 = 0.5 ⇒ 3.5（不按 duration 计）。
            Assert.Equal(3.5f, ParryCost("8", charges: "1"), 4);
        }

        [Theory]
        [InlineData("Infinity")]
        [InlineData("-Infinity")]
        [InlineData("NaN")]
        [InlineData("")]
        [InlineData("abc")]
        public void NonFiniteDuration_IsRejectedAtParse_AndFallsBackToOneShot(string duration)
        {
            // R5 防御口径：定义面 `SkillParamSyntax.TryParseNumber` 继续拒收 NaN/∞/非数字（锁住这条事实），
            // 被拒 ⇒ ParseNumber 归 0 ⇒ duration 不进窗口计价，落回一次性 3 分（无永久条目可换 3 分漏洞）。
            float parsed;
            Assert.False(SkillParamSyntax.TryParseNumber(duration, out parsed),
                "定义面必须继续拒收 NaN/∞/非数字：" + duration);
            Assert.Equal(3f, ParryCost(duration), 4);
        }

        [Theory]
        [InlineData("-3")]
        [InlineData("0")]
        public void NonPositiveDuration_FallsBackToOneShot(string duration)
        {
            // duration ≤ 0：运行期 ExpiresAt=now（Tick 即清，无永久漏洞），计价同口径落回一次性 3 分。
            float parsed;
            Assert.True(SkillParamSyntax.TryParseNumber(duration, out parsed));
            Assert.Equal(3f, ParryCost(duration), 4);
        }

        [Fact]
        public void W18_A02a_And_W04_A07a_ScoresLocked()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            Assert.Equal(1562, defs.Count);
            SkillDefV3 w18 = Find(defs, "W18_A02a");
            SkillDefV3 w04 = Find(defs, "W04_A07a");

            // W18：quota 21.2369 + credits − 20（8×2.5）= Total
            // fix 批 5 · D-16（开关型 zone 持续时间不计加成）：W18_A02a 带 toggle_origin="1"（44 行之一，
            // 魂 0.9%/s ⇒ rate 0.45，duration 8）⇒ zone 产分 0.45×8 = 3.6 → 0.45×1 = 0.45（Δ −3.15）
            // ⇒ credits 4.6667 → 1.5167，Total 5.9036 → **2.7536**（quota / cost 两个分量逐位不变）。
            // 计价缺口批（2026-12-15 P1=(c)：cost_spirit 每 20 点 +1 分）——**spec §4.5 清单未列入的同类翻面锁**（提请监工复核）：
            //   W18_A02a（spirit 22 ⇒ +1.1）2.7536 → **3.8536**；W04_A07a（spirit 12 ⇒ +0.6）19.4631 → **20.0631**；
            //   两行 Cost 断言逐位不变（Cost 不涉及产分），quota 分量也不变。
            // 2026-12-22 年份额度改造（额度 = 8 + 6.5×T(年)，按槽上限）：
            //   W18_A02a（槽 2）quota 21.2369 → **21.8301**（+0.5932），Total 3.8536 → **4.4468**；
            //   W04_A07a（槽 7）quota 22.4297 → **31.1908**（+8.7611），Total 20.0631 → **28.8241**；
            //   两行 Cost 断言逐位不变（Cost 不碰额度）。
            // [规格同步 · 2026-12-26 击杀节奏重设] W18_A02a：cd 15/spirit 24（原 1/1）⇒ Total 0.9818 → 3.0651（Cost 20.965 不变）
            Assert.Equal(3.5151f, SkillForgeIntegralRules.Score(w18).Value, 4);
            Assert.Equal(20.965f, SkillForgeIntegralRules.Estimate(w18).Cost, 4);
            // W04：quota 31.1908 + credits 1.1333 − 3 − 0.5（1 次次数费）= 28.8241
            // [规格同步 · 2026-12-24 槽位重排] W04_A07a 7 档→4 档（额度 31.1908→25.7575）⇒ 28.8241 → **23.3908**
            // [规格同步 · 2026-12-26 击杀节奏重设] W04_A07a：cd 15/spirit 24（原 1/1）⇒ Total 22.3741 → 24.4575（Cost 3.5 不变）
            Assert.Equal(24.4575f, SkillForgeIntegralRules.Score(w04).Value, 4);
            Assert.Equal(3.5f, SkillForgeIntegralRules.Estimate(w04).Cost, 4);

            Assert.True(SkillForgeIntegralRules.Score(w18).Value >= MarginFloor);
            Assert.True(SkillForgeIntegralRules.Score(w04).Value >= MarginFloor);
        }

        // ---------------------------------------------------------------- 4. 描述（§3.3 / R6）

        [Fact]
        public void DurationParry_Description_ReplacesGenericPrefix()
        {
            // W18_A02a：无 charges ⇒「最长 8 秒…不限次数」；通用前缀「弹反 +1」必须**整句消失**（替换非追加）。
            SkillDefV3 w18 = Find(LoadShippedDefs(), "W18_A02a");
            string desc = SkillForgeDescription.Generate(w18);
            // [规格同步 · 2026-12-25 组合拳批] payload duration 8→8.386 ⇒ 渲染「最长 8.39 秒」
            Assert.Contains("格挡必弹反：最长 8.39 秒内每次格挡必定弹反（该次伤害整份归零），不限次数；开关可提前结束", desc);
            Assert.DoesNotContain("弹反 +1", desc);
            Assert.DoesNotContain("前 1 次", desc);
            Assert.DoesNotContain("下一次", desc);
        }

        [Fact]
        public void ChargeParry_Description_ReadsCharges_NotHardcodedNext()
        {
            // W04_A07a（charges=1）⇒「8 秒内下一次格挡…」；charges>1 必须说「前 N 次」而不是「下一次」（R6）。
            SkillDefV3 w04 = Find(LoadShippedDefs(), "W04_A07a");
            string w04Desc = SkillForgeDescription.Generate(w04);
            Assert.Contains("格挡必弹反：8 秒内下一次格挡必定弹反（该次伤害整份归零）", w04Desc);
            Assert.DoesNotContain("不限次数", w04Desc);
            Assert.DoesNotContain("弹反 +1", w04Desc);

            string three = SkillForgeDescription.Generate(ParryDef("6", charges: "3"));
            Assert.Contains("格挡必弹反：6 秒内前 3 次格挡必定弹反（该次伤害整份归零）", three);
            Assert.DoesNotContain("下一次", three);
            Assert.DoesNotContain("不限次数", three);
        }

        [Fact]
        public void DurationParry_Description_HandlesMissingDurationHonestly()
        {
            // 未写 duration 时不得编造秒数（运行期回落到默认时长/开关跟随）。
            string desc = SkillForgeDescription.Generate(ParryDef(""));
            Assert.Contains("状态存在期间每次格挡必定弹反", desc);
            Assert.DoesNotContain("0 秒", desc);
        }

        // ---------------------------------------------------------------- 4. 源码锁（口径不许分叉）

        [Fact]
        public void SourceLock_ParryGateUsesHasActiveStat_NoInlineLoop()
        {
            string pipeline = ReadSource("src/Core/CombatPipeline.cs");
            Assert.Contains("ledger.HasActiveStat(StatusStat.Parry, now)", pipeline);
            Assert.DoesNotContain("ledger.HasActiveCharge(StatusStat.Parry, now)", pipeline);
            // CounterAttack 子支仍按次数型（逐位旧行为）
            Assert.Contains("ledger.HasActiveCharge(StatusStat.CounterAttack, now)", pipeline);

            string ledger = ReadSource("src/Core/StatusLedger.cs");
            Assert.Equal(1, CountOccurrences(ledger, "public bool HasActiveStat(StatusStat stat, float now)"));
            Assert.Equal(1, CountOccurrences(ledger, "public bool HasActiveCharge(StatusStat stat, float now)"));
        }

        [Fact]
        public void SourceLock_ParryPricingReadsKeyDirectly_NoSecondLegacyCall()
        {
            // 红线：禁新增第二处 `IsLegacyChargeStat` 调用；计价分支直接读 `attack_charges` 键。
            string integral = ReadSource("src/Core/SkillForgeIntegralRules.cs");
            Assert.Contains("ParryWindowCostPerSecond", integral);
            Assert.Contains("\"parry_window\"", integral);
            Assert.DoesNotContain("IsLegacyChargeStat", integral);
            Assert.Equal(1, CountOccurrences(AllCoreSrcText(), "SkillChargeRules.IsLegacyChargeStat(stat)"));
        }

        // ---------------------------------------------------------------- 5. 基建

        private static SkillDefV3 Find(IReadOnlyList<SkillDefV3> defs, string skillId)
        {
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("内置库找不到技能：" + skillId);
            return null;
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadSource(string relative)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), relative.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static string AllCoreSrcText()
        {
            string srcRoot = Path.Combine(RepoRoot(), "src");
            var sb = new System.Text.StringBuilder();
            foreach (string f in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string norm = f.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                sb.Append(File.ReadAllText(f)).Append('\n');
            }
            return sb.ToString();
        }

        private static int CountOccurrences(string text, string token)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(token, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += token.Length;
            }
            return count;
        }
    }
}
