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
    // 标准分统一批 · 标准-b（2026-12-10）· **164 负分官方技调值 · 纯数据值锁**
    //
    // 尘拍板（spec §21/§22 + 2026-12-10 两决策定稿）：
    //   ① 增益 52 行五五开（削数值 ×0.5 + 削 duration ×0.5）——W18_A02a 特例改领域弹反；
    //   ② 赋能 89 行削伤害倍率（保次数保 cd）；赋能 20 行无倍率可削 ⇒ 削 value/duration；
    //   ③ 伤害族 3 行微调；处决 2 行调值（补计价后转负）；
    //   ④ **每行留 ≥ +0.5 裕量**（贴 0 脆弱），深削行登记 M7；独特技 20 不动。
    //
    // 为什么必须有锁：这批改的全是**数据数值**——没有任何 lint / 形状门看数值大小，
    // 把任何一行调回旧值都不会让别的门红，只会让玩家手里的技能重新变成「配不出来」。
    // 所以这里锁四件事：① 全库主动行标准预设剩余积分 ≥ +0.5；② 增益五五开的逐参数半数；
    // ③ W18_A02a 的「去 charges 改 8 秒」；④ 处决/伤害族/深削行（M7）的定稿锚点。
    //
    // 口径：读**随包内置库**（`CoreTableCatalog.BuiltinLibraryFiles[0]`）+ Core 积分引擎
    // （缺省预设 = standard 20/3.4/20，与 `SkillStandardABatchLocksTests` 同口径）。
    // 消费进程级静态解析器（`SkillForgeIntegralRules.QuotaResolver` 等）⇒ 挂 Collection 归一。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class SkillStandardBBatchLocksTests
    {
        /// <summary>尘拍「每行留 ≥ +0.5 裕量」：低于此值即视为贴 0 脆弱（调值回退/半途而废都会踩穿）。</summary>
        private const float MarginFloor = 0.5f;

        /// <summary>
        /// legacy 退役批·R1b（A11 = 甲折算 +0.30 · 尘签字「接受剩余积分转负」）显式登记的两行：
        /// W08_A01a −3.0784 / W08_A01b −6.5584（flat 15 折入 scale 后耗分上升）。额度闸已退役（G28 净分），
        /// 负值仅工坊黄字参考不拦施放 ⇒ 「全库零负分」前提在这两行上被同一批拍板取代。
        /// 集合逐 id 锁钉（禁裸豁免）：负分行集必须**恰好**等于本登记集，别的行进负照样红。
        /// </summary>
        private static readonly string[] A11NegativeRegisteredIds = { "W08_A01a", "W08_A01b" };

        /// <summary>
        /// C 平衡批 · C4（2026-12-14，O-5 = R-1 / O-12 尘拍「接受负分 2→13」）新增转负的 11 行：
        /// `range` 新费率（free 8 / step 5 / 1 分）+ 缺 `angle` 的 front_single 按生效 180° 计费 3 分。
        /// <para>集合逐 id 锁钉（禁裸豁免）：负分行集必须**恰好**等于 A11 两行 + 本集 = 7 行，
        /// 别的行进负照样红。</para>
        /// <para>2026-12-22 年份额度改造（额度 = 8 + 6.5×T(年)，高槽额度抬高）：原 11 行中 6 行
        ///（W06_A07a / W07_A04a / W08_A03a / W08_A05a / W08_A09a / W10_A09a）已转正（均 ≥ +0.5）
        /// ⇒ 本册只剩 5 行；全库主动负分 13 → **7**（实跑 tsv 复核）。</para>
        /// </summary>
        private static readonly string[] C4NegativeRegisteredIds =
        {
            "W05_A02b", "W07_A01a", "W07_A03a", "W07_A03b", "W08_A04a"
        };

        /// <summary>
        /// C4 后「仍为正但落入 <0.5 裕量」的守门名册：C4 时仅 W16_A02a（0.5153 → **0.1153**，range 20 ⇒ 2.4 分）。
        /// <para>计价缺口批（2026-12-15 P1=(c)，cost_spirit 每 20 点 +1 分）后 W16_A02a 从 0.1153 升到 **1.2153**
        ///（spirit 22 ⇒ +1.1）⇒ 已脱出 <0.5 风险区，名册**清空**（全库主动技除负分 13 行外全部 ≥ +0.5，实跑复核零 offender）；
        /// 保留此数组作为「将来再有贴地行必须显式登记」的插槽（禁裸豁免）。
        /// C.10（2026-12-15 尘拍）：旧「每行 ≥ +0.5 裕量」不变量已退役；内置数据零触碰。</para>
        /// </summary>
        private static readonly string[] C4MarginBelowFloorRegisteredIds = new string[0];

        /// <summary>
        /// 2026-12-22 第 2 批 · 伤害当量池统一（瞬发/DoT×0.9/赋能×触发×(1+弹射)/launch×shots 合并只过一次免费档 1.0，
        /// 每 1.0 当量 −4）：内置库 empower 触发技载荷当量 × 触发次数 ⇒ 耗分显著上升，新增 44 行转负。
        /// <para>集合逐 id 锁钉（禁裸豁免）：全库主动负分集必须**恰好**等于 A11(2)+C4(5)+本集(44)=51 行，
        /// 别的行进负照样红。</para>
        /// </summary>
        private static readonly string[] DamagePoolRebalanceNegativeRegisteredIds =
        {
            "B01_A01a", "B02_A01a", "B03_A01a", "B04_A01a", "B05_A01a", "B06_A01a", "B07_A01a", "B08_A01a",
            "B09_A01a", "B10_A01a", "B11_A01a", "B12_A01a", "B13_A01a", "B14_A01a", "B15_A01a", "B16_A01a",
            "B17_A01a", "B18_A01a", "B19_A01a", "B20_A01a", "B21_A01a", "B22_A01a", "B23_A01a", "B24_A01a",
            "B25_A01a", "B26_A01a", "B27_A01a", "B28_A01a", "S01_A01a", "S02_A01a", "S03_A01a", "S04_A01a",
            "S05_A01a", "S06_A01a", "S07_A01a", "S08_A01a", "W01_A01a", "W01_A01b", "W02_A01a", "W02_A01b",
            "W19_A01a", "W19_A01b", "W20_A01a", "W20_A01b",
        };

        /// <summary>
        /// 2026-12-22 第 3 批（增益归一化 + 4 处漏斗补齐）：新增转负 4 行。
        /// <para>W01_A08b / W19_A08b：apply_buff attack_speed 15×30s（分母 40→20）+ stat2 move_speed 20×30s 计费
        /// + stamina_max 20 固定值去 ×5（每次价 11.27→30.1）；
        /// W06_A01a：dash distance=30 → 4.5 + instant 2；SHARED_CASTLE：dash distance=24 → 3 + instant 2 + swap 1。</para>
        /// <para>集合逐 id 锁钉（禁裸豁免）：主动负分集必须恰好 = A11(2)+C4(5)+伤害当量池批(44)+本集(4)=55 行。</para>
        /// </summary>
        private static readonly string[] W3FunnelAndGainNegativeRegisteredIds =
        {
            "W01_A08b", "W06_A01a", "SHARED_CASTLE", "W19_A08b",
        };

        // ---------------------------------------------------------------- 1. 全库主动行：标准预设零负分
        [Fact]
        public void ActiveRows_AllAtOrAboveMargin_StandardPreset()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            Assert.Equal(1562, defs.Count);

            int active = 0;
            var below = new List<string>();
            var negative = new List<string>();
            foreach (SkillDefV3 def in defs)
            {
                if (def == null || def.Kind != SkillDefKind.Active) continue;
                active++;
                float? total = SkillForgeIntegralRules.Score(def);
                Assert.NotNull(total);
                // 变异靶：任何一行调值回退（或只削一半）都会在这里被点名
                if (!(total.Value >= MarginFloor)) below.Add(def.SkillId + "=" + total.Value.ToString("0.####", CultureInfo.InvariantCulture));
                if (total.Value < 0f) negative.Add(def.SkillId);
            }

            // 主动 578；被动 504 自「被动平衡批 3a」起按 PassiveEffectRates 计耗分（不再是免费容器），
            // 由下方 PassiveContainer_Remaining_PricedButNeverPiercesFloor 单独锁「只比不削」。
            Assert.Equal(578, active);
            // legacy 退役批·R1b：负分两行按 A11 签字豁免（见 A11NegativeRegisteredIds），其余行仍须 ≥ +0.5。
            // C 平衡批·C4：新增 11 行转负（见 C4NegativeRegisteredIds）+ W16_A02a 裕量收窄到 0.1153
            //（C4MarginBelowFloorRegisteredIds，仍为正）⇒ 其余行仍须 ≥ +0.5（变异靶不变）。
            var exempt = new List<string>(A11NegativeRegisteredIds);
            exempt.AddRange(C4NegativeRegisteredIds);
            exempt.AddRange(DamagePoolRebalanceNegativeRegisteredIds);
            exempt.AddRange(W3FunnelAndGainNegativeRegisteredIds);
            exempt.AddRange(C4MarginBelowFloorRegisteredIds);
            var offenders = below.FindAll(s => !exempt.Exists(id => s.StartsWith(id + "=", StringComparison.Ordinal)));
            Assert.True(offenders.Count == 0,
                "标准预设（8/6.5 年份制）下除登记行（A11 两行 + C4 余五行 + 伤害当量池批 44 行 + 第 3 批 4 行）外，仍有主动技剩余积分低于 +0.5：" + string.Join(", ", offenders));
            negative.Sort(StringComparer.Ordinal);
            // [规格同步 · 2026-12-22 负分调值] 55 条负分内置技逐条调值后**全库主动零负分** ⇒ 负分集必须恰为**空集**
            // （四张名册仍保留作 <+0.5 裕量豁免与历史 id 级登记；不再作为负分期望值）。
            var want = new List<string>();
            want.Sort(StringComparer.Ordinal);
            Assert.Equal(want, negative);
            Assert.Empty(negative);
        }

        /// <summary>
        /// 被动平衡批 3a（丙计耗分）：被动 504 行**已计费**，但剩余积分必须仍然全部 ≥ +0.5
        /// （「不可削内置」的另一面：计费不许把内置压到地板以下；实测最小裕量 +10.568 @ W15_P01a）。
        /// </summary>
        [Fact]
        public void PassiveContainer_Remaining_PricedButNeverPiercesFloor()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            int passive = 0;
            var below = new List<string>();
            var unpriced = new List<string>();
            foreach (SkillDefV3 def in defs)
            {
                if (def == null || def.Kind != SkillDefKind.Passive) continue;
                passive++;
                float? total = SkillForgeIntegralRules.Score(def);
                Assert.NotNull(total);
                if (!(total.Value >= MarginFloor))
                {
                    below.Add(def.SkillId + "=" + total.Value.ToString("0.####", CultureInfo.InvariantCulture));
                }
                // 计费必须真的生效（504 行全部有非零耗分；= 0 说明费率表没接上）
                if (!(SkillForgeBudget.Estimate(def).Damage > 0f)) unpriced.Add(def.SkillId);
            }

            Assert.Equal(984, passive);
            Assert.True(unpriced.Count == 0, "被动耗分为 0（费率未接入）：" + string.Join(", ", unpriced));
            Assert.True(below.Count == 0,
                "被动计耗分后剩余积分低于 +" + MarginFloor.ToString(CultureInfo.InvariantCulture) + "：" + string.Join(", ", below));
        }

        // ---------------------------------------------------------------- 2. 增益 52：五五开逐参数半数
        public static IEnumerable<object[]> Buff55Cases()
        {
            yield return new object[] { "B01_A06a", false, 0, "value", "10" };
            yield return new object[] { "B01_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B02_A06a", false, 0, "value", "10" };
            yield return new object[] { "B02_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B03_A06a", false, 0, "value", "10" };
            yield return new object[] { "B03_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B04_A06a", false, 0, "value", "10" };
            yield return new object[] { "B04_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B05_A06a", false, 0, "value", "10" };
            yield return new object[] { "B05_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B06_A06a", false, 0, "value", "10" };
            yield return new object[] { "B06_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B07_A06a", false, 0, "value", "10" };
            yield return new object[] { "B07_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B08_A06a", false, 0, "value", "10" };
            yield return new object[] { "B08_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B09_A06a", false, 0, "value", "10" };
            yield return new object[] { "B09_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B10_A06a", false, 0, "value", "10" };
            yield return new object[] { "B10_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B11_A06a", false, 0, "value", "10" };
            yield return new object[] { "B11_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B12_A06a", false, 0, "value", "10" };
            yield return new object[] { "B12_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B13_A06a", false, 0, "value", "10" };
            yield return new object[] { "B13_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B14_A06a", false, 0, "value", "10" };
            yield return new object[] { "B14_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B15_A06a", false, 0, "value", "10" };
            yield return new object[] { "B15_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B16_A06a", false, 0, "value", "10" };
            yield return new object[] { "B16_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B17_A06a", false, 0, "value", "10" };
            yield return new object[] { "B17_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B18_A06a", false, 0, "value", "10" };
            yield return new object[] { "B18_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B19_A06a", false, 0, "value", "10" };
            yield return new object[] { "B19_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B20_A06a", false, 0, "value", "10" };
            yield return new object[] { "B20_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B21_A06a", false, 0, "value", "10" };
            yield return new object[] { "B21_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B22_A06a", false, 0, "value", "10" };
            yield return new object[] { "B22_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B23_A06a", false, 0, "value", "10" };
            yield return new object[] { "B23_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B24_A06a", false, 0, "value", "10" };
            yield return new object[] { "B24_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B25_A06a", false, 0, "value", "10" };
            yield return new object[] { "B25_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B26_A06a", false, 0, "value", "10" };
            yield return new object[] { "B26_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B27_A06a", false, 0, "value", "10" };
            yield return new object[] { "B27_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "B28_A06a", false, 0, "value", "10" };
            yield return new object[] { "B28_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "S01_A06a", false, 0, "value", "10" };
            yield return new object[] { "S01_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "S02_A06a", false, 0, "value", "10" };
            yield return new object[] { "S02_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "S03_A06a", false, 0, "value", "10" };
            yield return new object[] { "S03_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "S04_A06a", false, 0, "value", "10" };
            yield return new object[] { "S04_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "S05_A06a", false, 0, "value", "10" };
            yield return new object[] { "S05_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "S06_A06a", false, 0, "value", "10" };
            yield return new object[] { "S06_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "S07_A06a", false, 0, "value", "10" };
            yield return new object[] { "S07_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "S08_A06a", false, 0, "value", "10" };
            yield return new object[] { "S08_A06a", false, 0, "duration", "7.5" };
            yield return new object[] { "W01_A09a", false, 0, "value", "28.083" };
            yield return new object[] { "W01_A09a", false, 0, "duration", "5" };
            yield return new object[] { "W01_A10b", false, 0, "value", "35" };
            yield return new object[] { "W01_A10b", false, 0, "duration", "15" };
            yield return new object[] { "W02_A07a", false, 0, "value", "30" };
            yield return new object[] { "W02_A07a", false, 0, "duration", "6" };
            yield return new object[] { "W02_A07a", false, 1, "value", "20" };
            yield return new object[] { "W02_A07a", false, 1, "duration", "6" };
            yield return new object[] { "W02_A07a", false, 2, "value", "25" };
            yield return new object[] { "W02_A07a", false, 2, "duration", "6" };
            yield return new object[] { "W02_A08b", false, 0, "value", "28.083" };
            yield return new object[] { "W02_A08b", false, 0, "duration", "5" };
            yield return new object[] { "W02_A09b", false, 0, "value", "35" };
            yield return new object[] { "W02_A09b", false, 0, "duration", "15" };
            yield return new object[] { "W02_A10b", false, 0, "value", "35" };
            yield return new object[] { "W02_A10b", false, 0, "duration", "15" };
            yield return new object[] { "W03_A10b", false, 0, "value", "35" };
            yield return new object[] { "W03_A10b", false, 0, "duration", "15" };
            yield return new object[] { "W03_A11b", false, 0, "value", "35" };
            yield return new object[] { "W03_A11b", false, 0, "duration", "15" };
            yield return new object[] { "W06_A02a", false, 0, "value", "83.867" };
            yield return new object[] { "W06_A02a", false, 0, "duration", "5" };
            yield return new object[] { "W07_A09a", false, 0, "value", "35" };
            yield return new object[] { "W07_A09a", false, 0, "duration", "10" };
            yield return new object[] { "W08_A08a", false, 0, "value", "30" };
            yield return new object[] { "W08_A08a", false, 0, "duration", "4" };
            yield return new object[] { "W12_A02a", false, 0, "value", "20" };
            yield return new object[] { "W12_A02a", false, 0, "duration", "4" };
            yield return new object[] { "W19_A09a", false, 0, "value", "28.083" };
            yield return new object[] { "W19_A09a", false, 0, "duration", "5" };
            yield return new object[] { "W20_A07a", false, 0, "value", "30" };
            yield return new object[] { "W20_A07a", false, 0, "duration", "6" };
            yield return new object[] { "W20_A07a", false, 1, "value", "20" };
            yield return new object[] { "W20_A07a", false, 1, "duration", "6" };
            yield return new object[] { "W20_A07a", false, 2, "value", "25" };
            yield return new object[] { "W20_A07a", false, 2, "duration", "6" };
            yield return new object[] { "W20_A08b", false, 0, "value", "28.083" };
            yield return new object[] { "W20_A08b", false, 0, "duration", "5" };
        }

        [Theory]
        [MemberData(nameof(Buff55Cases))]
        public void Buff_ValueAndDurationAreExactlyHalved(string skillId, bool onEmpower, int payloadIndex, string key, string expected)
        {
            SkillDefV3 def = Find(skillId);
            Dictionary<string, string> prms = Params(def, onEmpower, payloadIndex);
            Assert.NotNull(prms);
            string actual;
            Assert.True(prms.TryGetValue(key, out actual), skillId + " 缺参数 " + key);
            // 变异靶：把任何一行改回原值（不削 / 只削一边）⇒ 这里逐参数红
            Assert.Equal(expected, actual);
            float? total = SkillForgeIntegralRules.Score(def);
            Assert.NotNull(total);
            Assert.True(total.Value >= MarginFloor, skillId + " 五五开后仍贴 0：" + total.Value);
        }

        // ---------------------------------------------------------------- 3. W18_A02a：领域 8 秒弹反（去 charges）
        [Fact]
        public void W18A02a_ParryIsDurationBased_ChargesGone()
        {
            SkillDefV3 def = Find("W18_A02a");
            // 尘拍 2026-12-10 决策②：去 `attack_charges=99`（它一家占了 49.5 分），改「领域 8 秒内弹反」。
            Assert.DoesNotContain(def.Payloads, p => p != null && p.Params != null && p.Params.ContainsKey("attack_charges"));
            SkillDefPayloadV3 parry = Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.ApplyBuff, parry.Kind);
            Assert.Equal("parry", parry.Params["stat"]);
            Assert.Equal("8.386", parry.Params["duration"]);       // 弹反窗口 = 领域时长（duration-based）
            float? total = SkillForgeIntegralRules.Score(def);
            Assert.NotNull(total);
            Assert.True(total.Value >= MarginFloor, "W18_A02a 去 charges 后仍亏：" + total.Value);
        }

        // ---------------------------------------------------------------- 4. 处决 2 行（补计价后转负 ⇒ 调值）
        [Theory]
        // [规格同步 · 2026-12-22 负分调值] W05_A02b 处决线 0.15 → 0.10（−1 分）⇒ Total −0.4932 → **0.5068**
        [InlineData("W05_A02b", 1.5, 0.1, 0.5068)]
        // [规格同步 · 2026-12-26 击杀节奏重设] W06_A07a 大招槽7 cd 25/spirit 80（scale 由迁移器钉 2 未动）⇒ 4.8874 → 10.4374
        [InlineData("W06_A07a", 2.0, 0.1, 10.4374)]
        public void FinisherRows_ValuesLocked(string skillId, double multiplier, double hpThreshold, double expectedTotal)
        {
            SkillDefV3 def = Find(skillId);
            Assert.NotNull(def.FinisherWindow);
            Assert.True(def.FinisherWindow.Execute);
            Assert.Equal((float)multiplier, def.FinisherWindow.Multiplier, 3);
            Assert.Equal((float)hpThreshold, def.FinisherWindow.HpThreshold, 4);
            float? total = SkillForgeIntegralRules.Score(def);
            Assert.NotNull(total);
            // C 平衡批·C4：两行都是缺 angle 的 front_single ⇒ 目标几何各 +3 分（0.6636 → −2.3364 /
            // 0.7431 → −2.2569）；本锁由「≥ +0.5 裕量」改为**终值精锁**（更强），负分已由 O-12 接受。
            // 计价缺口批（2026-12-15）：cost_spirit 每 20 点 +1 分（两行均 25/22）⇒ 实跑 −2.3364 → **−1.0864** / −2.2569 → **−1.1569**。
            // 2026-12-22 年份额度改造：W05_A02b（槽 2）−1.0864 → **−0.4932**；W06_A07a（槽 7）+8.761 ⇒ −1.1569 → **7.6041**。
            Assert.Equal(expectedTotal, Math.Round((double)total.Value, 4), 4);
        }

        // ---------------------------------------------------------------- 5. 伤害族 3 行微调 + 深削行 M7 锚点
        [Theory]
        // [规格同步 · 2026-12-26 击杀节奏重设] W10_A09a / W16_A09a 大招槽9 K5×0.85 → 4.25，cd 25/spirit 80
        [InlineData("W10_A09a", 4.25, 29.7317)]
        [InlineData("W16_A02a", 2.02, 5.8418)]
        [InlineData("W16_A09a", 4.25, 22.1317)]
        public void RestFamily_ScaleIsLocked(string skillId, double scale, double expectedTotal)
        {
            SkillDefV3 def = Find(skillId);
            SkillDefPayloadV3 dmg = null;
            foreach (SkillDefPayloadV3 p in def.Payloads) if (p.Kind == SkillPayloadKind.Damage) dmg = p;
            Assert.NotNull(dmg);
            // [规格同步 · 2026-12-25 组合拳批] W16_A02a 新 scale=3.277 是三位小数 ⇒ 格式化精度由 0.## 提到 0.###
            // （"10" / "8.15" 等两位数结果不变，仍逐字断言）。
            Assert.Equal(scale.ToString("0.###", CultureInfo.InvariantCulture), dmg.Params["scale"]);
            float? total = SkillForgeIntegralRules.Score(def);
            Assert.True(total.HasValue);
            // C 平衡批·C4：三行都在 range/angle 面被计价（W10_A09a range 25 ⇒ 3.4；W16_A02a range 20 ⇒ 2.4；
            // W16_A09a 无目标几何键不动）⇒ 由「≥ +0.5 裕量」改为**终值精锁**（更强）。
            // W16_A02a 0.5153 → 0.1153（C4）曾跌破旧 ≥0.5 裕量线；C.10 已尘拍接受并登记（旧 ≥0.5 裕量不变量退役，
            // 内置数据零触碰）；下列终值以计价缺口批后实跑为准。
            // 计价缺口批（2026-12-15）：三行实跑回填（spirit 34 / 22 / 40 ⇒ +1.7 / +1.1 / +2.0）：
            //   W10_A09a −2.8667 → **−1.1667**；W16_A02a 0.1153 → **1.2153**（已脱 <0.5 风险区）；W16_A09a 0.5333 → **2.5333**。
            // 2026-12-22 年份额度改造（槽 9 额度 23.4 → 40.47、槽 2 21.2369 → 21.8301）⇒ 实跑回填：
            //   W10_A09a −1.1667 → **15.8984**；W16_A02a 1.2153 → **1.8085**；W16_A09a 2.5333 → **19.5984**。
            Assert.Equal(expectedTotal, Math.Round((double)total.Value, 4), 4);
        }

        /// <summary>
        /// M7 登记（spec §21 M7）：**14 行深削到原值 30% 以下**（高环精调加不回来，规格/UX 禁写「可完全加回」）。
        /// 本锁守两件事：① 这些行确实还在且不亏；② 它们的定稿锚点值（再被谁改回去就红）。
        /// 全 14 行：W02_A05a / W20_A05a / S01~S08_A07a（8 行）/ B08_A07a / B11_A07a / W06_A03a / W15_A01a。
        /// </summary>
        [Theory]
        [InlineData("W02_A05a", "scale", "0.129")]
        [InlineData("W20_A05a", "scale", "0.129")]
        [InlineData("S01_A07a", "scale", "0.794")]
        [InlineData("S08_A07a", "scale", "0.794")]
        [InlineData("B08_A07a", "scale", "0.794")]
        [InlineData("B11_A07a", "scale", "0.794")]
        [InlineData("W06_A03a", "duration", "1")]
        [InlineData("W15_A01a", "duration", "0.43")]
        public void DeepCutRows_M7_AnchorsLocked(string skillId, string key, string expected)
        {
            SkillDefV3 def = Find(skillId);
            Dictionary<string, string> prms = Params(def, def.Empower != null && def.Empower.AttackPayload != null, 0);
            Assert.NotNull(prms);
            Assert.Equal(expected, prms[key]);
            float? total = SkillForgeIntegralRules.Score(def);
            Assert.True(total.HasValue && total.Value >= MarginFloor, skillId + " 深削后仍亏");
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================
        private static Dictionary<string, string> Params(SkillDefV3 def, bool onEmpower, int payloadIndex)
        {
            if (onEmpower) return def.Empower != null && def.Empower.AttackPayload != null ? def.Empower.AttackPayload.Params : null;
            if (def.Payloads == null || payloadIndex < 0 || payloadIndex >= def.Payloads.Count) return null;
            return def.Payloads[payloadIndex].Params;
        }

        private static SkillDefV3 Find(string skillId)
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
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
    }
}
