using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 单 C1：精调（魂力投入）纯规则测试（random-ring-tune-spec-draft-2026-12-07.md §5 / 定案 #12；
    // 同日「伤害段 / CD 段」两段手动分配修订）。
    // 覆盖：0/满/超上限/环 1 十年/环 8/环 9/NaN/负数、两段钳制、两段消耗、Parse-Format 往返、
    //       旧单段格式兼容、重复 id、非法段、常量关系。
    // 手算对照（报告同步登记）：
    //   环 1（423 年，系数 ≈0.31427）追平 = (1/0.31427−1)/0.005 ≈ 436.4 → floor 436
    //   环 8（80,000 年，系数 ≈0.75413）追平 = (1/0.75413−1)/0.005 ≈ 65.2 → floor 65（与方案 §5.2 的 65 一致）
    //   环 9（1,500,000 年，系数 1.0）追平 = 0
    //   十年档（≤10 年，系数下限 0.2）追平 = (1/0.2−1)/0.005 = 800
    //   十万年档（100,000 年，系数 ≈0.77279）追平 = (1/0.77279−1)/0.005 ≈ 58.8 → floor 58
    public sealed class TuneInvestmentRulesTests
    {
        private const float Eps = 1e-4f;
        private const float Ring1Year = 423f;        // SoulProgression.DefaultRingCaps[0]
        private const float Ring8Year = 80000f;      // DefaultRingCaps[7]
        private const float Ring9Year = 1500000f;    // DefaultRingCaps[8]
        private const float HundredThousandYear = 100000f;   // 十万年档（面板手算用的 58 上限来源）

        // ---------------- 加成曲线 ----------------

        [Fact]
        public void ZeroInvestment_IsBitIdenticalBaseline()
        {
            Assert.Equal(1f, TuneInvestmentRules.DamageMultiplier(0));
            Assert.Equal(1f, TuneInvestmentRules.CooldownMultiplier(0));
            Assert.Equal(15f, TuneInvestmentRules.EffectiveCost(15f, 0));
            Assert.Equal(0f, TuneInvestmentRules.EffectiveCost(0f, 0));
            // 负数投入 = 无投入（不产生负倍率/负消耗）
            Assert.Equal(1f, TuneInvestmentRules.DamageMultiplier(-50));
            Assert.Equal(1f, TuneInvestmentRules.CooldownMultiplier(-50));
            Assert.Equal(15f, TuneInvestmentRules.EffectiveCost(15f, -50));
        }

        [Fact]
        public void Investment100_ManualCheck()
        {
            // 方案 §5 手算：投入 100 ⇒ 伤害 ×1.5、CD ×0.5（触底）、单发消耗 +100
            Assert.Equal(1.5f, TuneInvestmentRules.DamageMultiplier(100), 4);
            Assert.Equal(0.5f, TuneInvestmentRules.CooldownMultiplier(100), 4);
            Assert.Equal(115f, TuneInvestmentRules.EffectiveCost(15f, 100), 4);
            // 投入 50 ⇒ CD ×0.5 恰好触底；投入 30 ⇒ 0.7（方案 §5.1「投入 30 → 10s→7s」）
            Assert.Equal(0.5f, TuneInvestmentRules.CooldownMultiplier(50), 4);
            Assert.Equal(0.7f, TuneInvestmentRules.CooldownMultiplier(30), 4);
        }

        [Fact]
        public void CooldownMultiplier_NeverBelowFloor()
        {
            Assert.Equal(TuneInvestmentRules.MinCooldownMultiplier, TuneInvestmentRules.CooldownMultiplier(50));
            Assert.Equal(TuneInvestmentRules.MinCooldownMultiplier, TuneInvestmentRules.CooldownMultiplier(9999));
        }

        [Fact]
        public void EffectiveCost_NaNOrNegativeBase_SettlesToInvestment()
        {
            Assert.Equal(0f, TuneInvestmentRules.EffectiveCost(float.NaN, 0));
            Assert.Equal(30f, TuneInvestmentRules.EffectiveCost(-10f, 30));
            Assert.Equal(30f, TuneInvestmentRules.EffectiveCost(float.NaN, 30));
        }

        // ---------------- 两段投入（伤害段 / CD 段）----------------

        [Fact]
        public void TwoSegment_ZeroInvestment_IsBitIdenticalBaseline()
        {
            // 两段都 0 ⇒ 逐位原样（含 0 费技与 NaN 基础值）
            Assert.Equal(15f, TuneInvestmentRules.EffectiveCost(15f, 0, 0));
            Assert.Equal(0f, TuneInvestmentRules.EffectiveCost(0f, 0, 0));
            Assert.Equal(0f, TuneInvestmentRules.EffectiveCost(float.NaN, 0, 0));
            // 单段为负 ⇒ 与 0 同义（不产生负消耗）
            Assert.Equal(15f, TuneInvestmentRules.EffectiveCost(15f, -20, 0));
            Assert.Equal(15f, TuneInvestmentRules.EffectiveCost(15f, 0, -20));
        }

        [Fact]
        public void TwoSegment_ManualCheck_60DamagePlus40Cooldown()
        {
            // 任务书手算：伤害段 60 ⇒ ×1.30；CD 段 40 ⇒ ×0.60；消耗 = 基础 + 100
            Assert.Equal(1.30f, TuneInvestmentRules.DamageMultiplier(60), 4);
            Assert.Equal(0.60f, TuneInvestmentRules.CooldownMultiplier(40), 4);
            Assert.Equal(178f, TuneInvestmentRules.EffectiveCost(78f, 60, 40), 4);   // 面板例：基础 78 + 60 + 40
            Assert.Equal(115f, TuneInvestmentRules.EffectiveCost(15f, 60, 40), 4);   // 15 + 60 + 40
            Assert.Equal(100f, TuneInvestmentRules.EffectiveCost(0f, 60, 40), 4);    // 0 + 100
            Assert.Equal(75f, TuneInvestmentRules.EffectiveCost(15f, 60, 0), 4);     // 单开伤害段：15 + 60
            Assert.Equal(55f, TuneInvestmentRules.EffectiveCost(15f, 0, 40), 4);     // 单开 CD 段：15 + 40
        }

        [Fact]
        public void TwoSegment_ManualCheck_58DamageAt100kRingPlus50Cooldown()
        {
            // 面板手算：十万年档伤害段上限 58 + CD 段满 50 ⇒ ×1.29 / ×0.50 / 基础 + 108
            Assert.Equal(58, TuneInvestmentRules.MaxDamageInvestment(HundredThousandYear, 327.5f));
            Assert.Equal(1.29f, TuneInvestmentRules.DamageMultiplier(58), 4);
            Assert.Equal(0.50f, TuneInvestmentRules.CooldownMultiplier(50), 4);
            Assert.Equal(108f, TuneInvestmentRules.EffectiveCost(0f, 58, 50), 4);
            Assert.Equal(188f, TuneInvestmentRules.EffectiveCost(80f, 58, 50), 4);
        }

        [Fact]
        public void MaxCooldownInvestment_IsExactlyWhereFloorIsReached()
        {
            // 常量绑定锁：CD 段上限 50 点必须刚好把倍率压到地板（改兑换系数/地板而不改上限会立刻红）
            Assert.Equal(TuneInvestmentRules.MinCooldownMultiplier,
                TuneInvestmentRules.CooldownMultiplier(TuneInvestmentRules.MaxCooldownInvestment), 4);
            // 同一条关系的另一面：1 − 兑换系数 × 上限 == 地板（1 − 0.01×50 = 0.5）
            Assert.Equal(TuneInvestmentRules.MinCooldownMultiplier,
                1f - TuneInvestmentRules.CooldownPerSpirit * TuneInvestmentRules.MaxCooldownInvestment, 4);
        }

        [Fact]
        public void MaxDamageInvestment_IsSameAsMaxInvestment()
        {
            // 两段版的名字不能偷偷改口径：逐环位与单值 API 逐位相等
            Assert.Equal(TuneInvestmentRules.MaxInvestment(Ring1Year, 484f), TuneInvestmentRules.MaxDamageInvestment(Ring1Year, 484f));
            Assert.Equal(TuneInvestmentRules.MaxInvestment(Ring8Year, 327.5f), TuneInvestmentRules.MaxDamageInvestment(Ring8Year, 327.5f));
            Assert.Equal(TuneInvestmentRules.MaxInvestment(Ring9Year, 327.5f), TuneInvestmentRules.MaxDamageInvestment(Ring9Year, 327.5f));
            Assert.Equal(0, TuneInvestmentRules.MaxDamageInvestment(Ring1Year, 0f));
        }

        [Fact]
        public void ClampCooldownInvestment_60to50()
        {
            Assert.Equal(0, TuneInvestmentRules.ClampCooldownInvestment(-5));
            Assert.Equal(0, TuneInvestmentRules.ClampCooldownInvestment(0));
            Assert.Equal(30, TuneInvestmentRules.ClampCooldownInvestment(30));
            Assert.Equal(50, TuneInvestmentRules.ClampCooldownInvestment(50));
            Assert.Equal(50, TuneInvestmentRules.ClampCooldownInvestment(60));
            Assert.Equal(50, TuneInvestmentRules.ClampCooldownInvestment(int.MaxValue));
        }

        [Fact]
        public void ClampDamageInvestment_SameAsClampInvestment()
        {
            Assert.Equal(0, TuneInvestmentRules.ClampDamageInvestment(-3, Ring1Year, 484f));
            Assert.Equal(100, TuneInvestmentRules.ClampDamageInvestment(100, Ring1Year, 484f));
            Assert.Equal(65, TuneInvestmentRules.ClampDamageInvestment(500, Ring8Year, 484f));
            Assert.Equal(0, TuneInvestmentRules.ClampDamageInvestment(10, Ring9Year, 484f));
            Assert.Equal(58, TuneInvestmentRules.ClampDamageInvestment(999, HundredThousandYear, 327.5f));
        }

        // ---------------- 追平投入（环位） ----------------

        [Fact]
        public void CatchUp_Ring9_IsZero()
        {
            Assert.Equal(0f, TuneInvestmentRules.CatchUpInvestment(Ring9Year), 3);
            Assert.Equal(0, TuneInvestmentRules.MaxInvestment(Ring9Year, 327.5f));
        }

        [Fact]
        public void CatchUp_Ring8_MatchesSpecTable_65()
        {
            // 环 8 = 8 万年 → 系数 ≈0.75413 → 追平 ≈65.2（方案 §5.2 表值 65）
            float catchUp = TuneInvestmentRules.CatchUpInvestment(Ring8Year);
            Assert.InRange(catchUp, 65.0f, 65.5f);
            Assert.Equal(65, TuneInvestmentRules.MaxInvestment(Ring8Year, 327.5f));
        }

        [Fact]
        public void CatchUp_Ring8_AtTenThousandYears_IsAbout145()
        {
            // 任务书里举例的「环 8 万年（系数 0.58）」= 10,000 年档（不是环 8 表值 8 万年）：
            // 系数 0.5796 ⇒ (1/0.5796−1)/0.005 ≈ 145.1 → floor 145（任务书的「≈145」对得上）。
            float catchUp = TuneInvestmentRules.CatchUpInvestment(10000f);
            Assert.InRange(catchUp, 145.0f, 145.2f);
            Assert.Equal(145, TuneInvestmentRules.MaxInvestment(10000f, 327.5f));
        }

        [Fact]
        public void CatchUp_Ring1_IsAbout436_ThenClampedBySpiritCap()
        {
            float catchUp = TuneInvestmentRules.CatchUpInvestment(Ring1Year);
            Assert.InRange(catchUp, 436.0f, 437.0f);   // 手算 436.4（方案 §5.2 表值 436）
            Assert.Equal(436, TuneInvestmentRules.MaxInvestment(Ring1Year, 484f));   // 弓弩峰值 484 > 追平 ⇒ 取追平
            Assert.Equal(327, TuneInvestmentRules.MaxInvestment(Ring1Year, 327.5f)); // 基线 327.5 < 追平 ⇒ 取魂力上限
        }

        [Fact]
        public void CatchUp_TenYearRing_FallsBackTo800_ThenClamped()
        {
            // 年 ≤ 10 / NaN ⇒ ArchetypeRules 返回系数下限 0.2 ⇒ 追平 800（不是除零）
            Assert.Equal(800f, TuneInvestmentRules.CatchUpInvestment(10f), 3);
            Assert.Equal(800f, TuneInvestmentRules.CatchUpInvestment(0f), 3);
            Assert.Equal(800f, TuneInvestmentRules.CatchUpInvestment(-5f), 3);
            Assert.Equal(800f, TuneInvestmentRules.CatchUpInvestment(float.NaN), 3);
            // 十年档 + 魂力上限 327.5 ⇒ 上限仍受魂力钳制
            Assert.Equal(327, TuneInvestmentRules.MaxInvestment(10f, 327.5f));
            // 极限堆叠 788 ⇒ 仍低于 800 ⇒ 取 788
            Assert.Equal(788, TuneInvestmentRules.MaxInvestment(10f, 788f));
        }

        [Fact]
        public void MaxInvestment_FallbackConstantStaysConsistentWithCoefficientFloor()
        {
            // 常量关系锁：MaxInvestmentFallback 必须等于「环系数下限档」的追平值（改下限不改兜底会立刻红）
            int derived = (int)Math.Floor((1.0 / ArchetypeRules.RingCoefficientMin - 1.0) / TuneInvestmentRules.DamagePerSpirit + 1e-4);
            Assert.Equal(TuneInvestmentRules.MaxInvestmentFallback, derived);
            Assert.Equal(TuneInvestmentRules.MaxInvestmentFallback, (int)TuneInvestmentRules.CatchUpInvestment(1f));
        }

        [Fact]
        public void MaxInvestment_BadSpiritCap_IsZero()
        {
            Assert.Equal(0, TuneInvestmentRules.MaxInvestment(Ring1Year, 0f));
            Assert.Equal(0, TuneInvestmentRules.MaxInvestment(Ring1Year, -10f));
            Assert.Equal(0, TuneInvestmentRules.MaxInvestment(Ring1Year, float.NaN));
        }

        // ---------------- 钳制 ----------------

        [Fact]
        public void ClampInvestment_NegativeZeroAndOverCap()
        {
            Assert.Equal(0, TuneInvestmentRules.ClampInvestment(-3, Ring1Year, 484f));
            Assert.Equal(0, TuneInvestmentRules.ClampInvestment(0, Ring1Year, 484f));
            Assert.Equal(100, TuneInvestmentRules.ClampInvestment(100, Ring1Year, 484f));
            // 超上限 ⇒ 收到上限（环 8 追平仅 65）
            Assert.Equal(65, TuneInvestmentRules.ClampInvestment(500, Ring8Year, 484f));
            // 环 9 追平 0 ⇒ 任何正数都被收到 0
            Assert.Equal(0, TuneInvestmentRules.ClampInvestment(10, Ring9Year, 484f));
        }

        // ---------------- 持久化编码（`skillId:dmg:cd`，但兼容旧 `skillId:value`）----------------

        private static Dictionary<string, TuneEntry> Table(params KeyValuePair<string, TuneEntry>[] entries)
        {
            var table = new Dictionary<string, TuneEntry>(StringComparer.Ordinal);
            for (int i = 0; i < entries.Length; i++) table[entries[i].Key] = entries[i].Value;
            return table;
        }

        private static KeyValuePair<string, TuneEntry> Pair(string id, int damage, int cooldown)
        {
            return new KeyValuePair<string, TuneEntry>(id, new TuneEntry(damage, cooldown));
        }

        [Fact]
        public void ParseFormat_TwoSegmentRoundTrip()
        {
            var table = Table(Pair("W01_A01a", 100, 0), Pair("W02_A03b", 7, 50));
            string text = TuneInvestmentRules.FormatTable(table);
            Assert.Equal("W01_A01a:100:0,W02_A03b:7:50", text);   // Ordinal 排序 + 固定三段 ⇒ 确定性串

            var back = TuneInvestmentRules.ParseTable(text);
            Assert.Equal(2, back.Count);
            Assert.Equal(100, TuneInvestmentRules.Get(back, "W01_A01a").Damage);
            Assert.Equal(0, TuneInvestmentRules.Get(back, "W01_A01a").Cooldown);
            Assert.Equal(7, TuneInvestmentRules.Get(back, "W02_A03b").Damage);
            Assert.Equal(50, TuneInvestmentRules.Get(back, "W02_A03b").Cooldown);
            // 二次往返幂等
            Assert.Equal(text, TuneInvestmentRules.FormatTable(back));
        }

        [Fact]
        public void Parse_LegacySingleValue_IsAllDamage()
        {
            // 旧格式（单段）必须读作「全部计入伤害段」，CD 段为 0 —— 换包兼容的硬约束
            var table = TuneInvestmentRules.ParseTable("W01_A01a:100");
            Assert.Single(table);
            TuneEntry entry = TuneInvestmentRules.Get(table, "W01_A01a");
            Assert.Equal(100, entry.Damage);
            Assert.Equal(0, entry.Cooldown);
            Assert.Equal(100, entry.Total);
            // 读进来之后再写出去就是新格式（旧串升格为三段，数值不变）
            Assert.Equal("W01_A01a:100:0", TuneInvestmentRules.FormatTable(table));
        }

        [Fact]
        public void Parse_TwoSegment_AssignsBoth()
        {
            var table = TuneInvestmentRules.ParseTable("W01_A01a:30:50");
            TuneEntry entry = TuneInvestmentRules.Get(table, "W01_A01a");
            Assert.Equal(30, entry.Damage);
            Assert.Equal(50, entry.Cooldown);
        }

        [Fact]
        public void Parse_EmptyAndWhitespace_IsEmptyTable()
        {
            Assert.Empty(TuneInvestmentRules.ParseTable(null));
            Assert.Empty(TuneInvestmentRules.ParseTable(""));
            Assert.Empty(TuneInvestmentRules.ParseTable("   "));
            Assert.Equal("", TuneInvestmentRules.FormatTable(null));
            Assert.Equal("", TuneInvestmentRules.FormatTable(new Dictionary<string, TuneEntry>()));
        }

        [Fact]
        public void Parse_DuplicateId_LastWins()
        {
            var table = TuneInvestmentRules.ParseTable("W01_A01a:10,W01_A01a:33");
            Assert.Equal(33, TuneInvestmentRules.Get(table, "W01_A01a").Damage);
            // 重复 id 第二种格式也后者胜（旧格式 → 新格式）
            var mixed = TuneInvestmentRules.ParseTable("W01_A01a:10,W01_A01a:5:7");
            Assert.Equal(5, TuneInvestmentRules.Get(mixed, "W01_A01a").Damage);
            Assert.Equal(7, TuneInvestmentRules.Get(mixed, "W01_A01a").Cooldown);
            // 后者显式归零 ⇒ 条目消失（同样是后者胜；0/0 与旧格式 0 同义）
            var zeroed = TuneInvestmentRules.ParseTable("W01_A01a:10,W01_A01a:0");
            Assert.Equal(0, TuneInvestmentRules.Get(zeroed, "W01_A01a").Damage);
            Assert.Empty(zeroed);
            Assert.Empty(TuneInvestmentRules.ParseTable("W01_A01a:10:50,W01_A01a:0:0"));
        }

        [Fact]
        public void Parse_IllegalSegments_AreSkipped()
        {
            // 缺冒号 / 空 id / 空值 / 非整数 / 空段 / 负值 —— 一律跳过，绝不抛异常
            var table = TuneInvestmentRules.ParseTable(",W01_A01a,W02_A01a:,W03_A01a:abc,:12,,W04_A01a:-5, W05_A01a : 9 ");
            Assert.Single(table);
            Assert.Equal(9, TuneInvestmentRules.Get(table, "W05_A01a").Damage);
            // 三段形态的非法输入同样跳过：段数 > 3 / 中间空段 / 尾段非整数
            Assert.Empty(TuneInvestmentRules.ParseTable("W01_A01a:1:2:3"));
            Assert.Empty(TuneInvestmentRules.ParseTable("W01_A01a::50"));
            Assert.Empty(TuneInvestmentRules.ParseTable("W01_A01a:30:abc"));
            Assert.Empty(TuneInvestmentRules.ParseTable("W01_A01a:30:"));
        }

        [Fact]
        public void Format_SkipsNonPositiveEntries()
        {
            var table = Table(Pair("W01_A01a", 0, 0), Pair("W02_A01a", -3, -1), Pair("W03_A01a", 4, 0));
            Assert.Equal("W03_A01a:4:0", TuneInvestmentRules.FormatTable(table));
            // 只有 CD 段 > 0 的条目也必须写出来（旧实现只看一个值）
            Assert.Equal("W02_A01a:0:9", TuneInvestmentRules.FormatTable(Table(Pair("W02_A01a", 0, 9))));
        }

        [Fact]
        public void Get_NullTableOrMissingKey_IsZero()
        {
            Assert.True(TuneInvestmentRules.Get(null, "W01_A01a").IsEmpty);
            var table = TuneInvestmentRules.ParseTable("W01_A01a:5");
            Assert.Equal(0, TuneInvestmentRules.Get(table, "W09_A01a").Damage);
            Assert.Equal(0, TuneInvestmentRules.Get(table, "").Damage);
            Assert.True(TuneInvestmentRules.Get(table, "W09_A01a").IsEmpty);
        }

        [Fact]
        public void ParseTable_FeedFromSaveCodec_RoundTrip()
        {
            // 存档串走 SoulSaveCodec 的同一条字符串通道（无转义需求：id 只含字母数字下划线、值只含数字与冒号）
            var data = new SoulSaveData { TuneText = "W01_A01a:120:9,W03_A02b:9:0" };
            var target = new Dictionary<string, string>(StringComparer.Ordinal);
            SoulSaveCodec.Encode(data, target);
            Assert.Equal("W01_A01a:120:9,W03_A02b:9:0", target[SoulSaveCodec.KeyTune]);

            var decoded = SoulSaveCodec.Decode(target);
            Assert.Equal(data.TuneText, decoded.TuneText);
            var back = TuneInvestmentRules.ParseTable(decoded.TuneText);
            Assert.Equal(120, TuneInvestmentRules.Get(back, "W01_A01a").Damage);
            Assert.Equal(9, TuneInvestmentRules.Get(back, "W01_A01a").Cooldown);
        }

        [Fact]
        public void RingLabel_UsesCoreTierVocabulary()
        {
            // 面板「10万年魂环」一栏的文字也走 Core 单源（词表 = MonsterScalingRules.RingTierNames）
            Assert.Equal("十万年魂环", TuneInvestmentRules.RingLabel(100000));
            Assert.Equal("万年魂环", TuneInvestmentRules.RingLabel(10000));
            Assert.Equal("千年魂环", TuneInvestmentRules.RingLabel(1000));
            Assert.Equal("十年魂环", TuneInvestmentRules.RingLabel(10));
            Assert.Equal("百万年魂环", TuneInvestmentRules.RingLabel(1500000));
            Assert.Equal("未关联魂环", TuneInvestmentRules.RingLabel(0));
            Assert.Equal("未关联魂环", TuneInvestmentRules.RingLabel(-5));
            for (int i = 0; i < MonsterScalingRules.RingTierNames.Length; i++)
            {
                int[] sampleYears = { 10, 100, 1000, 10000, 100000, 1500000 };
                Assert.Equal(MonsterScalingRules.RingTierNames[i] + "魂环", TuneInvestmentRules.RingLabel(sampleYears[i]));
            }
        }

        // ---------------- Rested 状态名 ----------------

        [Fact]
        public void RestedStatusName_ToleratesCloneSuffixAndLocalizationKey()
        {
            Assert.True(TuneInvestmentRules.IsRestedStatusName("SE_Rested"));
            Assert.True(TuneInvestmentRules.IsRestedStatusName("SE_Rested(Clone)"));
            Assert.True(TuneInvestmentRules.IsRestedStatusName("Rested"));
            Assert.True(TuneInvestmentRules.IsRestedStatusName("$se_rested"));
            Assert.False(TuneInvestmentRules.IsRestedStatusName("SE_Rested_Temp"));
            Assert.False(TuneInvestmentRules.IsRestedStatusName("Wet"));
            Assert.False(TuneInvestmentRules.IsRestedStatusName(""));
            Assert.False(TuneInvestmentRules.IsRestedStatusName(null));
        }
    }

    // 接线源码锁（tests 只引用 Core ⇒ 宿主侧接线只能靠读源码文本钉住）。
    // 目的：① 环系数只此一份（精调不另写 log10 曲线）；② 三条消费点各一处、不散落；
    //       ③ 被动禁调写在唯一读写口；④ ZDO 键在 S1 键表内（存档编码/解码/旧键清理一起认它）。
    public sealed class TuneInvestmentWiringLockTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Read(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "缺少文件：" + path);
            return File.ReadAllText(path);
        }

        [Fact]
        public void CoreRules_DelegateToRingCoefficient_NoSecondCurve()
        {
            string core = Read("src", "Core", "TuneInvestmentRules.cs");
            Assert.Contains("ArchetypeRules.RingYearCoefficient", core);
            // 禁第二份 log10 曲线/禁自带 year→系数 公式
            Assert.DoesNotContain("Math.Log", core);
            Assert.DoesNotContain("MathF.Log", core);
            Assert.DoesNotContain("Math.Pow", core);
        }

        [Fact]
        public void Damage_ConsumptionPoint_IsSingle()
        {
            string applier = Read("src", "CombatDamageApplier.cs");
            Assert.Contains("TuneInvestmentRuntime.DamageMultiplier", applier);
            // 不得绕开 Core 自己乘 0.005
            Assert.DoesNotContain("0.005f", applier);
        }

        [Fact]
        public void CostAndCooldown_ConsumptionPoints_Wired()
        {
            string system = Read("src", "SkillSystem.cs");
            // 消耗：既有 Resolve 行原文保留（三处既有源码锁的锚点，禁改），加价走紧跟其后的一行
            Assert.Contains("SkillCostRules.Resolve(v2Plan.Extras, SpendSpirit(soul, v2Plan.SpiritCost))", system);
            Assert.Contains("costs = TuneInvestmentRuntime.WithInvestment(soul, skill, costs);", system);
            // CD：乘区收口在唯一写 CD 点（SoulState.SetCooldown），调用点原文不变
            Assert.Contains("soul.SetCooldown(skill.Order, v2Plan.Cd)", system);
            string soul = Read("src", "DouluoDalu.cs");
            Assert.Contains("float tunedCd = cd * TuneInvestmentRuntime.CooldownMultiplierOfOrder(this, slot);", soul);
            // 引导释放写 CD 不得在调用点再乘一次（双算防线）
            Assert.DoesNotContain("TuneInvestmentRuntime.CooldownMultiplier", Read("src", "SkillProjectiles.cs"));
        }

        [Fact]
        public void Passive_IsExcludedInSingleReadWritePort()
        {
            string runtime = Read("src", "TuneInvestmentRuntime.cs");
            Assert.Contains("SkillIdFormat.IsPassiveType(skill.Type)", runtime);
            Assert.Contains("SkillSlotRules.TrueBodyType", runtime);
        }

        [Fact]
        public void Conditions_ReuseExistingOutOfCombatJudgement()
        {
            string runtime = Read("src", "TuneInvestmentRuntime.cs");
            Assert.Contains("PassiveRuntime.IsOutOfCombat(player, soul)", runtime);
            Assert.Contains("TuneInvestmentRules.IsRestedStatusName", runtime);
            Assert.Contains("TuneInvestmentRules.FullMastery", runtime);

            // 脱战判定单源：被动 tick 与精调门槛共用同一个公共方法（禁各写一份「战斗中」算术）
            string passive = Read("src", "PassiveRuntime.cs");
            Assert.Contains("public static bool IsOutOfCombat(Player player, SoulState soul)", passive);
            Assert.Contains("bool isOoc = IsOutOfCombat(player, soul);", passive);
        }

        [Fact]
        public void TuneKey_IsRegisteredInPlayerKeyTable()
        {
            var keys = new List<string>(SoulSaveCodec.S1PlayerKeys);
            Assert.Contains(SoulSaveCodec.KeyTune, keys);
            Assert.Equal("DdTune", SoulSaveCodec.KeyTune);
        }

        [Fact]
        public void MigrationHooks_CoverLoadAbsorbSwitchReroll()
        {
            Assert.Contains("TuneInvestmentRuntime.PruneOrphansAndSave(s)", Read("src", "DouluoDalu.cs"));
            Assert.Contains("TuneInvestmentRuntime.PruneOrphans(soul)", Read("src", "SoulRing.cs"));
            Assert.Contains("TuneInvestmentRuntime.PruneOrphans(soul)", Read("src", "AdminOps.cs"));
            // dd_setsoul（换魂的第二个装配点）
            Assert.Contains("TuneInvestmentRuntime.PruneOrphans(s);", Read("src", "ConsoleCommands.cs"));
        }

        [Fact]
        public void DebugCommand_Registered()
        {
            string console = Read("src", "ConsoleCommands.cs");
            Assert.Contains("RegisterAdminCheat(\"dd_tune\"", console);
            Assert.Contains("private static void DdTune(Terminal.ConsoleEventArgs args)", console);
        }
    }
}
