using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // P3 瑕疵清账批（2026-12-10）：D1 枚举正名 / max_stacks 跳过集正名 / §3 格式压行 / §4 三类措辞去重
    //
    // 口径：
    //   ① 注释枚举锁逐字（禁「旧四」字面、禁 parry 与 counter_attack 连写）；
    //   ② 行为锁**复用**既有 SkillChargeRulesTests.IsLegacyChargeStat_IsTheClosedSetOfThree（禁重造）；
    //   ③ 措辞锁与计数一律动态复算（禁把行数写死），条件抑制安全性用合成 def 直测。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class P3CleanupTests
    {
        private const string ClosedSet = "counter_attack / next_attack_pct / death_ward";

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts)));
        }

        private static int CountOccurrences(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int count = 0, index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }

        /// <summary>去掉 Markdown 反引号再比（注释里枚举成员按 `wire_name` 写法包反引号，比较时不应被格式干扰）。</summary>
        private static string DeTick(string text)
        {
            return text.Replace("`", "");
        }

        // ---------------------------------------------------------------- §2 D1 枚举（注释面）

        [Fact]
        public void D1_CommentEnumerations_AreTheClosedSetOfThree_NotTheOldFour()
        {
            string chargeRules = Src("src", "Core", "SkillChargeRules.cs");
            string executor = Src("src", "SkillPayloadExecutor.cs");

            // 旧四枚举的两种历史格式（裸 / 反引号）都必须消失：类注与方法注已是「三支」时态。
            foreach (string src in new[] { chargeRules, executor })
            {
                Assert.DoesNotContain("parry / counter_attack", src);
                Assert.DoesNotContain("parry` / `counter_attack", src);
                Assert.Contains(ClosedSet, DeTick(src));
            }

            // 「旧三 stat」短语是既有 D1 锁的锚（DescCompletionBatchCTests.D1_…），不得因正名而丢。
            Assert.Contains("旧三 stat", chargeRules);
            Assert.Contains("旧三 stat", executor);

            // 历史注记只能写成「原含 parry 共四支（移出）」，禁写「旧四」字面（既有 D1 锁 DoesNotContain）。
            Assert.Contains("原含 `parry` 共四支", chargeRules);
            Assert.DoesNotContain("旧四", chargeRules);
            Assert.DoesNotContain("旧四", executor);
        }

        [Fact]
        public void D1_MaxStacksSkipSet_IsNamedAsItsOwnSet_NotAsChargeClosedSet()
        {
            string desc = Src("src", "Core", "SkillForgeDescription.cs");

            // 跳过集 = {parry, death_ward, next_attack_pct}（AppendMaxStacks 三支实读），
            // 与 IsLegacyChargeStat 闭集不同 ⇒ 注释必须正名并显式禁止混称。
            Assert.Contains("跳过集", desc);
            Assert.Contains("next_attack_pct", desc);
            Assert.Contains(ClosedSet, DeTick(desc));             // 闭集侧仍按三枚举写清
            Assert.DoesNotContain("旧三 charge stat", desc);
            Assert.DoesNotContain("parry / death_ward / next_attack）", desc);   // 错缩写不得再当集合成员

            // 跳过集实成员的反证锚（与 AppendMaxStacks 的判定支同源，非另写名单）：
            // parry 在跳过集里、NextAttackPct 在闭集里，两者 wire 名分别是 parry / next_attack_pct。
            Assert.Contains("SkillBuffVocabulary.ToWire(StatusStat.Parry)", desc);
            Assert.Contains("SkillBuffVocabulary.ToWire(StatusStat.NextAttackPct)", desc);
            Assert.Equal("parry", SkillBuffVocabulary.ToWire(StatusStat.Parry));
            Assert.Equal("next_attack_pct", SkillBuffVocabulary.ToWire(StatusStat.NextAttackPct));
        }

        // ---------------------------------------------------------------- §3 格式（零语义）

        [Fact]
        public void Format_SkillControlDrRulesApply_HasNoCompressedParamLine()
        {
            string src = Src("src", "Core", "SkillControlDrRules.cs");

            // §3：Apply 形参曾压成一行（零语义，破坏对齐）；:245/246 的尾随注释对齐是合法写法，不在本锁范围。
            Assert.DoesNotContain("baseDurAfterPassive,            ", src);

            int occurrences = 0, index = 0;
            while ((index = src.IndexOf("float baseDurAfterPassive,", index, StringComparison.Ordinal)) >= 0)
            {
                occurrences++;
                index += 5;
            }
            Assert.Equal(1, occurrences);
        }

        // ---------------------------------------------------------------- §4.1 条件抑制安全性（合成 def 直测）

        private static SkillDefV3 HealDef(SkillTargeting targeting, string tpRadius, string payloadRadius,
            SkillDelivery delivery, string creatureFilter)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            def.Delivery = delivery;
            def.Targeting = targeting;
            if (!string.IsNullOrEmpty(creatureFilter)) def.TargetParams["creature_filter"] = creatureFilter;
            if (!string.IsNullOrEmpty(tpRadius)) def.TargetParams["radius"] = tpRadius;
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.HealResource };
            payload.Params["amount"] = "45";
            payload.Params["resource"] = "hp";
            if (!string.IsNullOrEmpty(payloadRadius)) payload.Params["radius"] = payloadRadius;
            def.Payloads.Add(payload);
            return def;
        }

        private static SkillDefV3 ShareDef(string tpRadius, string payloadRadius, SkillDelivery delivery)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            def.Delivery = delivery;
            def.Targeting = SkillTargeting.EnemyCircleSelf;
            def.TargetParams["creature_filter"] = "friendly";
            if (!string.IsNullOrEmpty(tpRadius)) def.TargetParams["radius"] = tpRadius;
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.AllyDamageShare };
            payload.Params["ratio"] = "0.3";
            payload.Params["duration"] = "15";
            if (!string.IsNullOrEmpty(payloadRadius)) payload.Params["radius"] = payloadRadius;
            def.Payloads.Add(payload);
            return def;
        }

        [Fact]
        public void Dedupe_HealRadius_SuppressedOnlyWhenTargetingSaysTheSameCircle()
        {
            // 正例：友军半径圈 + 同值 ⇒ payload 句让位（半径单源 = 目标层）
            string same = SkillForgeDescription.Generate(
                HealDef(SkillTargeting.EnemyCircleSelf, "8", "8", SkillDelivery.Instant, "friendly"));
            Assert.Contains("回复 45 生命给友军", same);
            Assert.Contains("半径 8 米内的友军", same);
            Assert.DoesNotContain("（8 米内的友军）", same);

            // 反例 1：empower —— 目标层整段静默，payload 半径是唯一来源 ⇒ 禁抑
            string empower = SkillForgeDescription.Generate(
                HealDef(SkillTargeting.EnemyCircleSelf, "8", "8", SkillDelivery.Empower, "friendly"));
            Assert.Contains("（8 米内的友军）", empower);
            Assert.DoesNotContain("生命给友军", empower);

            // 反例 2：persistent_zone —— 目标层同样静默 ⇒ 禁抑
            string zone = SkillForgeDescription.Generate(
                HealDef(SkillTargeting.EnemyCircleSelf, "8", "8", SkillDelivery.PersistentZone, "friendly"));
            Assert.Contains("（8 米内的友军）", zone);
            Assert.DoesNotContain("生命给友军", zone);

            // 反例 3：非友军半径圈（enemy_circle_self 无 creature_filter=friendly / 单向瞄准）⇒ 目标层不出友军半径句
            string enemyCircle = SkillForgeDescription.Generate(
                HealDef(SkillTargeting.EnemyCircleSelf, "8", "8", SkillDelivery.Instant, ""));
            Assert.Contains("（8 米内的友军）", enemyCircle);
            Assert.DoesNotContain("生命给友军", enemyCircle);
            string frontSingle = SkillForgeDescription.Generate(
                HealDef(SkillTargeting.EnemyFrontSingle, "", "4", SkillDelivery.Instant, ""));
            Assert.Contains("（4 米内的友军）", frontSingle);

            // 反例 4：异值（15 米圈内 4 米 payload，W18_A08a 式）⇒ 只能说 payload 自己的半径
            string mismatch = SkillForgeDescription.Generate(
                HealDef(SkillTargeting.EnemyCircleSelf, "15", "4", SkillDelivery.Instant, "friendly"));
            Assert.Contains("（4 米内的友军）", mismatch);
            Assert.DoesNotContain("生命给友军", mismatch);

            // 正例 2：allies_radius 走同一单源判据
            string allies = SkillForgeDescription.Generate(
                HealDef(SkillTargeting.AlliesRadius, "10", "10", SkillDelivery.Instant, ""));
            Assert.Contains("回复 45 生命给友军", allies);
            Assert.Contains("半径 10 米内的友军", allies);
            Assert.DoesNotContain("（10 米内的友军）", allies);
        }

        [Fact]
        public void Dedupe_AllyShare_KeepsAmountAndDuration_AndSuppressesOnlySameCircle()
        {
            string same = SkillForgeDescription.Generate(ShareDef("12", "12", SkillDelivery.Instant));
            Assert.Contains("把所受伤害的 30%", same);      // 定量结构保住
            Assert.Contains("持续 15 秒", same);
            Assert.Contains("分摊给友军", same);
            Assert.Contains("半径 12 米内的友军", same);
            Assert.DoesNotContain("12 米内的友军，", same);

            string mismatch = SkillForgeDescription.Generate(ShareDef("15", "4", SkillDelivery.Instant));
            Assert.Contains("分摊给 4 米内的友军", mismatch);
            Assert.DoesNotContain("分摊给友军", mismatch);

            string empower = SkillForgeDescription.Generate(ShareDef("12", "12", SkillDelivery.Empower));
            Assert.Contains("分摊给 12 米内的友军", empower);
            Assert.DoesNotContain("分摊给友军", empower);
        }

        // ---------------------------------------------------------------- §4.2 潮湿归并（合成 composition）

        private static SkillDefV3 CompositionDef(string composition)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            def.Delivery = SkillDelivery.Instant;
            def.Targeting = SkillTargeting.EnemyFrontSingle;
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            payload.Params["composition"] = composition;
            def.Payloads.Add(payload);
            return def;
        }

        [Fact]
        public void Dedupe_WetComposition_MergesIntoOneBracket_AndEnumeratesMembersDynamically()
        {
            // 双规则组：火族 + 冰霜族 ⇒ 一个括号，成员按实际在场类型枚举
            string fireFrost = SkillForgeDescription.Generate(CompositionDef("fire@0.5+frost@0.5"));
            Assert.Contains("（对潮湿目标：火焰减半，冰霜 1.5 倍）", fireFrost);
            Assert.Equal(1, CountOccurrences(fireFrost, "（对潮湿目标"));

            // 冰霜/雷电同族 ⇒ 只列在场的那个（禁硬编码「冰霜、雷电」）
            string fireLightning = SkillForgeDescription.Generate(CompositionDef("lightning@0.5+fire@0.5"));
            Assert.Contains("（对潮湿目标：火焰减半，雷电 1.5 倍）", fireLightning);
            Assert.DoesNotContain("冰霜", fireLightning);

            string fireFrostLightning = SkillForgeDescription.Generate(CompositionDef("fire@0.4+frost@0.3+lightning@0.3"));
            Assert.Contains("（对潮湿目标：火焰减半，冰霜、雷电 1.5 倍）", fireFrostLightning);

            // 单规则组 ⇒ 保持 AppendWetType 原句（逐字不变，含前导空格词形）
            string fireOnly = SkillForgeDescription.Generate(CompositionDef("fire@0.6+poison@0.4"));
            Assert.Contains("（对潮湿目标减半）", fireOnly);
            Assert.DoesNotContain("（对潮湿目标：", fireOnly);

            string frostOnly = SkillForgeDescription.Generate(CompositionDef("frost@0.6+poison@0.4"));
            Assert.Contains("（对潮湿目标 1.5 倍）", frostOnly);
            Assert.DoesNotContain("（对潮湿目标：", frostOnly);

            // 无潮湿相关类型 ⇒ 一句都不出
            string poisonOnly = SkillForgeDescription.Generate(CompositionDef("poison@1"));
            Assert.DoesNotContain("对潮湿目标", poisonOnly);
        }
    }
}
