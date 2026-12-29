using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 被动平衡重设计批 1（解析层约束）的**数据驱动锁**：帽表与键数上限必须与随包数据自洽，禁靠人肉对表。
    ///
    /// 三条不动点：
    /// 1. **帽 = 两类单源**（2026-12-25 尘拍板 F2 + P2）：百分比类基础帽恒
    ///    <see cref="PassiveSlotKeys.PercentDeclaredCapBase"/>（100），定值类基础帽 = 内置最大值 ×
    ///    <see cref="PassiveSlotKeys.FlatDeclaredCapMultiplier"/>（10）；实际帽再乘键数系数 f(n)。
    ///    「百分比类」与费率表 `PassivePricingKind.Percent` 逐槽等价（26 / 9 槽）。
    /// 2. **内置不削**：504 行逐键 |value| ≤ 帽（数据面 0 违例是「帽不削内置」的唯一硬证据）。
    /// 3. **键数上限与数据自洽**：没有任何随包被动超过 <see cref="SkillParamRules.MaxPassiveEffects"/> 行，
    ///    且数据里确实存在正好写到上限的行（W15_P01a）——否则上限是「凭空收紧」而不是「对齐内置」。
    /// </summary>
    public sealed class PassiveCapDataLocksTests
    {
        private const string PassiveCsvName = "passive_skill_defs.csv";

        [Fact]
        public void DeclaredCap_TwoFamilies_Percent100_FlatBuiltinTimes10()
        {
            // 两类帽单源（2026-12-25 尘拍板 F2）：百分比类 100；定值类 = 内置最大值 × 10；键数系数 f(n) 不变
            Assert.Equal(100f, PassiveSlotKeys.PercentDeclaredCapBase);
            Assert.Equal(10f, PassiveSlotKeys.FlatDeclaredCapMultiplier);
            Assert.Equal(1f, PassiveSlotKeys.CountFactor(1));
            Assert.Equal(0.6f, PassiveSlotKeys.CountFactor(2));
            Assert.Equal(0.5f, PassiveSlotKeys.CountFactor(3));

            Dictionary<PassiveSlot, float> dataMax = BuiltinMaxBySlot();
            // 35 个槽位全部有随包数据（attack_pct 是 damage_pct 的同槽别名，不额外占槽）
            Assert.Equal(PassiveSlotKeys.SlotCount, dataMax.Count);

            int percent = 0, flat = 0;
            foreach (KeyValuePair<PassiveSlot, float> kv in dataMax)
            {
                float cap = PassiveSlotKeys.DeclaredCapBase(kv.Key);
                bool isPercent = PassiveSlotKeys.IsPercentPricingSlot(kv.Key);
                // 分类单源等价：单位后缀 `%` == 费率表 PassivePricingKind.Percent（逐槽一致）
                PassiveEffectRate row;
                Assert.True(PassiveEffectRates.TryGetRow(kv.Key, out row), kv.Key.ToString());
                Assert.Equal(row.Pricing == PassivePricingKind.Percent, isPercent);
                if (isPercent)
                {
                    percent++;
                    Assert.Equal(PassiveSlotKeys.PercentDeclaredCapBase, cap, 3);
                }
                else
                {
                    flat++;
                    Assert.Equal(kv.Value * PassiveSlotKeys.FlatDeclaredCapMultiplier, cap, 3);
                }
            }
            Assert.Equal(26, percent);
            Assert.Equal(9, flat);

            // 拍板锚点：百分比类一律 100；定值类 = 内置 max × 10
            Assert.Equal(100f, PassiveSlotKeys.DeclaredCapBase(PassiveSlot.DamagePct), 3);
            Assert.Equal(100f, PassiveSlotKeys.DeclaredCapBase(PassiveSlot.AttackSpeedPct), 3);
            Assert.Equal(100f, PassiveSlotKeys.DeclaredCapBase(PassiveSlot.HpMaxPct), 3);
            Assert.Equal(100f, PassiveSlotKeys.DeclaredCapBase(PassiveSlot.FallDmgReducePct), 3);   // 最大内置 max 15 仍为 100
            Assert.Equal(300f, PassiveSlotKeys.DeclaredCapBase(PassiveSlot.CarryWeight), 3);        // 30 × 10
            Assert.Equal(200f, PassiveSlotKeys.DeclaredCapBase(PassiveSlot.ShieldHp), 3);           // 20 × 10
            Assert.Equal(200f, PassiveSlotKeys.DeclaredCapBase(PassiveSlot.StaminaMax), 3);         // 20 × 10
            Assert.Equal(200f, PassiveSlotKeys.DeclaredCapBase(PassiveSlot.BlockValue), 3);         // 20 × 10
            Assert.Equal(150f, PassiveSlotKeys.DeclaredCapBase(PassiveSlot.HpMaxFlat), 3);         // 15 × 10
            Assert.Equal(150f, PassiveSlotKeys.DeclaredCapBase(PassiveSlot.SpiritMax), 3);         // 15 × 10
            Assert.Equal(30f, PassiveSlotKeys.DeclaredCapBase(PassiveSlot.HpRegen), 3);            // 3 × 10
            Assert.Equal(30f, PassiveSlotKeys.DeclaredCapBase(PassiveSlot.ArmorFlat), 3);          // 3 × 10
            Assert.Equal(20f, PassiveSlotKeys.DeclaredCapBase(PassiveSlot.SpiritRegen), 3);        // 2 × 10

            // 非法枚举值不认作百分比类（仍须抛）
            Assert.Throws<ArgumentOutOfRangeException>(() => { PassiveSlotKeys.DeclaredCapBase((PassiveSlot)99); });
        }

        [Fact]
        public void DeclaredCap_TwoFamilies_OneTwoThreeRows_AndOverCapStillRejected()
        {
            // 新帽值（1 行 = 基础帽；2 行 ×0.6；3 行 ×0.5）
            Assert.Equal(100f, PassiveSlotKeys.DeclaredCap(PassiveSlot.DamagePct, 1), 3);
            Assert.Equal(60f, PassiveSlotKeys.DeclaredCap(PassiveSlot.DamagePct, 2), 3);
            Assert.Equal(50f, PassiveSlotKeys.DeclaredCap(PassiveSlot.DamagePct, 3), 3);
            Assert.Equal(300f, PassiveSlotKeys.DeclaredCap(PassiveSlot.CarryWeight, 1), 3);
            Assert.Equal(180f, PassiveSlotKeys.DeclaredCap(PassiveSlot.CarryWeight, 2), 3);
            Assert.Equal(150f, PassiveSlotKeys.DeclaredCap(PassiveSlot.CarryWeight, 3), 3);

            // 写侧越帽仍拒（解析层同门；1/2/3 行 + 定值类）+ 贴边仍收
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseEffects("damage_pct=100", out map, out error), error);
            Assert.False(SkillParamRules.TryParseEffects("damage_pct=100.5", out map, out error));
            Assert.Contains("百分比类上限 100 × 键数系数", error);
            Assert.True(SkillParamRules.TryParseEffects("damage_pct=60;hp_max_pct=50", out map, out error), error);
            Assert.False(SkillParamRules.TryParseEffects("damage_pct=60.5;hp_max_pct=50", out map, out error));
            Assert.True(SkillParamRules.TryParseEffects("damage_pct=50;hp_max_pct=50;hp_regen=15", out map, out error), error);
            Assert.False(SkillParamRules.TryParseEffects("damage_pct=50.5;hp_max_pct=50;hp_regen=15", out map, out error));
            Assert.True(SkillParamRules.TryParseEffects("carry_weight=300", out map, out error), error);
            Assert.False(SkillParamRules.TryParseEffects("carry_weight=300.5", out map, out error));
            Assert.Contains("定值类上限 = 内置最大值 × 10 × 键数系数", error);
            Assert.True(SkillParamRules.TryParseEffects("hp_regen=30", out map, out error), error);
            Assert.False(SkillParamRules.TryParseEffects("hp_regen=30.5", out map, out error));
        }

        [Fact]
        public void EveryEffectKey_ResolvesToASlot_WithPositiveCap_AndAliasSharesCapWithDamage()
        {
            // 36 wire 键 → 35 槽：每个键都必须能解析出槽并取到正帽（新增键漏登记槽/帽 = 解析层静默无帽）
            for (int i = 0; i < SkillParamRules.EffectKeys.Count; i++)
            {
                string wire = SkillParamRules.EffectKeys[i];
                float cap;
                Assert.True(PassiveSlotKeys.TryGetDeclaredCapBase(wire, out cap), "键未登记写侧帽：" + wire);
                Assert.True(cap > 0f, "写侧帽必须为正：" + wire);
            }

            // attack_pct 与 damage_pct 同槽 ⇒ 帽必须逐位相同（禁第二份别名帽）
            float damageCap;
            float attackCap;
            Assert.True(PassiveSlotKeys.TryGetDeclaredCapBase("damage_pct", out damageCap));
            Assert.True(PassiveSlotKeys.TryGetDeclaredCapBase("attack_pct", out attackCap));
            Assert.Equal(damageCap, attackCap);
        }

        [Fact]
        public void Builtin504_AllEffectsWithinDeclaredCap_AndAtMostMaxPassiveEffectsRows()
        {
            List<PassiveSkillRowV2> rows = ParseBuiltinPassiveCsv();
            Assert.Equal(504, rows.Count);

            int maxRows = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                PassiveSkillRowV2 row = rows[i];
                Assert.True(row.Effects.Count <= SkillParamRules.MaxPassiveEffects,
                    row.SkillId + " 的被动效果行数 " + row.Effects.Count + " 超过上限 " + SkillParamRules.MaxPassiveEffects);
                if (row.Effects.Count > maxRows) maxRows = row.Effects.Count;

                foreach (string key in row.Effects.Keys)
                {
                    float v = row.Effects.GetFloat(key, 0f);
                    float cap;
                    Assert.True(PassiveSlotKeys.TryGetDeclaredCap(key, row.Effects.Count, out cap), row.SkillId + " 未知键：" + key);
                    Assert.True(Math.Abs(v) <= cap,
                        row.SkillId + " 的 " + key + "=" + v + " 超过写侧帽 " + cap + "（帽不削内置红线）");
                }
            }

            // 数据里确实有写到上限的行（W15_P01a：damage 4 / stagger 6 / stamina_cost -4）⇒ 上限 = 对齐内置，不是凭空收紧
            Assert.Equal(SkillParamRules.MaxPassiveEffects, maxRows);
            // 上限常量本身：3 = 内置最大键数（改动此值必须同步改数据与帽表，故写死成锁）
            Assert.Equal(3, SkillParamRules.MaxPassiveEffects);
        }

        [Fact]
        public void OverCapOrOverCountPassive_Rejected_WithUpgradeHintInDiagnostics()
        {
            // 兼容边界（换包声明）：存量超帽 / 超 3 行的工坊被动更新后会被入池门拒收 ⇒ 被动失效。
            // 拒收本身有日志（非静默），但玩家需要知道「这是升级带来的新约束」而不是自己刚改坏 ⇒ 诊断必须带自救指引。
            // 旧直帽 20→40 → 新两类帽（百分比类 100）：现在「超帽」要写 > 100（100 合法贴边）
            SkillCustomRegistryResult overCap = SkillCustomGrantRegistry.Build(new[] { OldWorkshopPassive("dd_custom_oldcap01", "damage_pct", "101") });
            Assert.Empty(overCap.PassiveRows);
            string capDiag = Assert.Single(overCap.Diagnostics);
            Assert.Contains("dd_custom_oldcap01", capDiag);
            Assert.Contains("写侧帽", capDiag);
            Assert.Contains("回工坊", capDiag);

            SkillDefV3 fourRows = OldWorkshopPassive("dd_custom_oldrows01", "damage_pct", "4");
            fourRows.PassiveEffects["hp_max_pct"] = "5";
            fourRows.PassiveEffects["hp_regen"] = "1";
            fourRows.PassiveEffects["armor_flat"] = "2";
            SkillCustomRegistryResult overCount = SkillCustomGrantRegistry.Build(new[] { fourRows });
            Assert.Empty(overCount.PassiveRows);
            string rowsDiag = Assert.Single(overCount.Diagnostics);
            Assert.Contains("passive_effect_count_exceeded", rowsDiag);
            Assert.Contains("回工坊", rowsDiag);

            // 对照：帽内 + 3 行的被动照常入池，诊断必须为空（提示不得误伤新数据）
            // 3 行 ⇒ 每键上限 = 基础帽 × 0.5（damage 10 / hp_max_pct 6 / hp_regen 3）
            SkillDefV3 legal = OldWorkshopPassive("dd_custom_newok01", "damage_pct", "10");
            legal.PassiveEffects["hp_max_pct"] = "6";
            legal.PassiveEffects["hp_regen"] = "1";
            SkillCustomRegistryResult ok = SkillCustomGrantRegistry.Build(new[] { legal });
            Assert.Single(ok.PassiveRows);
            Assert.Empty(ok.Diagnostics);
        }

        [Fact]
        public void TryParseEffects_EnforcesRowCapAndValueCap_AtParseLayer()
        {
            // 解析层就是单源门：CSV 列、V3 容器、入池 TryBuild 全经 TryParseEffects —— 这里直测它，
            // 不靠 lint（lint 只是同一条判据的第二张脸；解析层被绕过的变异必须由本用例直接抓到）。
            SkillParamMap map;
            string error;

            // 键数：3 行合法（W15_P01a 同形）/ 4 行拒
            Assert.True(SkillParamRules.TryParseEffects("damage_pct=10;hp_max_pct=6;hp_regen=3", out map, out error), error);
            Assert.Equal(3, map.Count);

            Assert.False(SkillParamRules.TryParseEffects("damage_pct=4;hp_max_pct=4;hp_regen=1;armor_flat=2", out map, out error));
            Assert.Contains("最多写 3 个属性", error);

            // 值域帽 × 键数系数 f(n)：1 键 1.0 / 2 键 0.6 / 3 键 0.5（百分比类基础帽 100；定值类 hp_regen 3×10=30）
            Assert.True(SkillParamRules.TryParseEffects("damage_pct=100", out map, out error), error);
            Assert.False(SkillParamRules.TryParseEffects("damage_pct=100.5", out map, out error));
            Assert.Contains("超过上限", error);
            Assert.True(SkillParamRules.TryParseEffects("damage_pct=60;hp_max_pct=5", out map, out error), error);
            Assert.False(SkillParamRules.TryParseEffects("damage_pct=61;hp_max_pct=5", out map, out error));
            Assert.False(SkillParamRules.TryParseEffects("damage_pct=51;hp_max_pct=6;hp_regen=1", out map, out error));
            Assert.True(SkillParamRules.TryParseEffects("hp_regen=30", out map, out error), error);
            Assert.False(SkillParamRules.TryParseEffects("hp_regen=30.5", out map, out error));

            // 负值同帽 + 别名同帽：stamina_cost_pct 1 键帽 -100、2 键帽 -60；attack_pct 与 damage_pct 同步递减
            Assert.False(SkillParamRules.TryParseEffects("stamina_cost_pct=-100.5", out map, out error));
            Assert.True(SkillParamRules.TryParseEffects("stamina_cost_pct=-100", out map, out error), error);
            Assert.True(SkillParamRules.TryParseEffects("stamina_cost_pct=-60;hp_regen=1", out map, out error), error);
            Assert.False(SkillParamRules.TryParseEffects("stamina_cost_pct=-60.5;hp_regen=1", out map, out error));
            Assert.True(SkillParamRules.TryParseEffects("stamina_regen=100", out map, out error), error);
            Assert.False(SkillParamRules.TryParseEffects("stamina_regen=100.5", out map, out error));
            Assert.True(SkillParamRules.TryParseEffects("attack_pct=60;hp_max_pct=5", out map, out error), error);
            Assert.False(SkillParamRules.TryParseEffects("attack_pct=61;hp_max_pct=5", out map, out error));
        }

        [Fact]
        public void CountFactor_IsSingleSourced_AndMatchesBaseTimesFactorForEveryWire()
        {
            // 键数系数单源：1 键 1.0 / 2 键 0.6 / 3 键 0.5（属性越多每键上限越低）
            Assert.Equal(1f, PassiveSlotKeys.CountFactor(1));
            Assert.Equal(0.6f, PassiveSlotKeys.CountFactor(2));
            Assert.Equal(0.5f, PassiveSlotKeys.CountFactor(3));

            // 每个 wire × 每种键数：实际帽必须 == 基础帽 × f(n)（别名 attack_pct 同步继承）
            for (int i = 0; i < SkillParamRules.EffectKeys.Count; i++)
            {
                string wire = SkillParamRules.EffectKeys[i];
                float baseCap;
                Assert.True(PassiveSlotKeys.TryGetDeclaredCapBase(wire, out baseCap), wire);
                for (int n = 1; n <= SkillParamRules.MaxPassiveEffects; n++)
                {
                    float cap;
                    Assert.True(PassiveSlotKeys.TryGetDeclaredCap(wire, n, out cap), wire);
                    Assert.Equal(baseCap * PassiveSlotKeys.CountFactor(n), cap, 5);
                }
            }

            float d1, a2, d2;
            PassiveSlotKeys.TryGetDeclaredCap("damage_pct", 2, out d2);
            PassiveSlotKeys.TryGetDeclaredCap("attack_pct", 2, out a2);
            PassiveSlotKeys.TryGetDeclaredCap("damage_pct", 1, out d1);
            Assert.Equal(d2, a2);            // 别名同帽（含键数系数）
            Assert.True(d1 > d2);            // 2 键比 1 键更紧
        }

        [Fact]
        public void Builtin_TwoKeyRowsAtBuiltinMax_KeepMargin_AndW15P01a_WithinCap()
        {
            // 不削内置的算术硬证据（F2 两类帽：百分比类 100 × f(n)；定值类 = 内置 max × 10 × f(n)）
            List<PassiveSkillRowV2> rows = ParseBuiltinPassiveCsv();
            int twoKeyAtMax = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                PassiveSkillRowV2 row = rows[i];
                if (row.Effects.Count != 2) continue;
                foreach (string key in row.Effects.Keys)
                {
                    PassiveSlot slot;
                    Assert.True(PassiveSlotKeys.TryResolve(key, out slot), key);
                    // 内置最大值单源 = 费率行 DoseMaxBuiltin（不再从帽反推）
                    PassiveEffectRate rateRow;
                    Assert.True(PassiveEffectRates.TryGetRow(slot, out rateRow), key);
                    float builtinMax = rateRow.DoseMaxBuiltin;
                    float v = Math.Abs(row.Effects.GetFloat(key, 0f));
                    if (Math.Abs(v - builtinMax) > 0.0001f) continue;
                    twoKeyAtMax++;
                    // 值 == 内置 max 的 2 键行：帽余量仍 ≥ 1×内置 max（百分比类 60 − max，定值类 6×max − max）
                    float cap = PassiveSlotKeys.DeclaredCap(slot, 2);
                    Assert.True(cap - v >= builtinMax - 0.0001f,
                        row.SkillId + " 的 " + key + "=" + v + " 帽余量不足：" + cap);
                }
            }
            Assert.True(twoKeyAtMax >= 50, "2 键满值样本应 ≥50 处，实际 " + twoKeyAtMax);

            // 唯一 3 键行（W15_P01a）：stagger 是百分比类 ⇒ 3 键帽 100×0.5 = 50，6 ≪ 50
            PassiveSkillRowV2 three = null;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Effects.Count == 3) { three = rows[i]; break; }
            }
            Assert.NotNull(three);
            Assert.Equal("W15_P01", three.SkillId);
            Assert.Equal(6f, three.Effects.GetFloat("stagger_pct", 0f));
            Assert.Equal(50f, PassiveSlotKeys.DeclaredCap(PassiveSlot.StaggerPct, 3));   // 100 × 0.5 = 50（百分比类）
            Assert.True(three.Effects.GetFloat("damage_pct", 0f) <= PassiveSlotKeys.DeclaredCap(PassiveSlot.DamagePct, 3));
            Assert.True(Math.Abs(three.Effects.GetFloat("stamina_cost_pct", 0f)) <= PassiveSlotKeys.DeclaredCap(PassiveSlot.StaminaCostPct, 3));
        }

        [Fact]
        public void RuntimeLayer_DoesNotUseKeyCountAsAffixDiminish()
        {
            // 灾难级禁令（审察）：帽递减只在**写侧解析层**；运行期 AffixCount 必须仍是「授予那枚魂环的词缀数」，
            // 绝不能被改成 passive_effects 键数 —— 否则内置 2/3 键行会凭空吃 0.7/0.49（削内置）。
            // 行为面：真实 3 键行（W15_P01a）挂 1 词缀环 ⇒ 三个槽都必须原样落到账本量，不带任何键数衰减。
            List<PassiveSkillRowV2> rows = ParseBuiltinPassiveCsv();
            PassiveSkillRowV2 w15 = null;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Effects.Count == 3) { w15 = rows[i]; break; }
            }
            Assert.NotNull(w15);
            var entries = new List<PassiveSkillEntry> { new PassiveSkillEntry(w15, 10f, 1) };
            PassiveAggregateResult agg = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W15" });
            Assert.Equal(4f, agg.DamagePct, 3);
            Assert.Equal(6f, agg.StaggerPct, 3);
            Assert.Equal(-4f, agg.StaminaCostPct, 3);
        }

        [Fact]
        public void SourceLock_KeyCountNeverEntersRuntimeAffixCount()
        {
            // 源码锁：引擎层不得从 effects 行数推任何衰减；AffixCount 的唯一生产写入点仍在授予链。
            string engine = ReadSource("src", "Core", "PassiveEngine.cs");
            Assert.DoesNotContain("Effects.Count", engine);
            Assert.Contains("Math.Max(1, entry.AffixCount)", engine);

            string host = ReadSource("src", "SkillSystem.cs");
            Assert.Equal(1, CountOccurrences(host, "AffixCount = Mathf.Max(1, Affix.FromCsv"));
        }

        [Fact]
        public void UpgradeHint_QuotesTheSingleSourceMultiplier_NotALiteral()
        {
            // 第 1 轮审察打回：SkillCatalog 的升级提示曾写死「内置最大值 × 2」（帽翻倍后变谎）。
            // 本锁：提示文案里的倍率必须现取 PassiveSlotKeys.DeclaredCapMultiplier，禁再写死 2/4 字面量。
            string catalog = ReadSource("src", "Core", "SkillCatalog.cs");
            int at = catalog.IndexOf("private static string PassiveWriteCapUpgradeHint(", StringComparison.Ordinal);
            Assert.True(at > 0, "SkillCatalog 缺 PassiveWriteCapUpgradeHint（锚点漂移请同步本锁）");
            int end = catalog.IndexOf("private static string DescribeIssues(", at, StringComparison.Ordinal);
            Assert.True(end > at, "PassiveWriteCapUpgradeHint 之后缺 DescribeIssues（锚点漂移请同步本锁）");
            string body = catalog.Substring(at, end - at);
            Assert.Contains("PassiveSlotKeys.PercentDeclaredCapBase", body);
            Assert.Contains("PassiveSlotKeys.FlatDeclaredCapMultiplier", body);
            Assert.DoesNotContain("内置最大值 × 2", body);
            Assert.DoesNotContain("内置最大值 × 4", body);   // 禁字面量：要现取常量
        }

        // ---------------- helpers ----------------

        /// <summary>旧版工坊被动形态（批 1 之前写出来的那种：只有 kind/effects 骨架）。</summary>
        private static SkillDefV3 OldWorkshopPassive(string id, string key, string value)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = id,
                WuhunId = "W01",
                Name = id,
                DefVersion = PassiveDefParamRules.ContainerDefVersion,
                Enabled = true,
                PassiveMode = PassiveMode.Permanent,
                PassiveTrigger = PassiveTrigger.None,
                PassiveChance = 1f,
                PassiveEffects = new Dictionary<string, string>(StringComparer.Ordinal) { { key, value } }
            };
        }

        private static Dictionary<PassiveSlot, float> BuiltinMaxBySlot()
        {
            List<PassiveSkillRowV2> rows = ParseBuiltinPassiveCsv();
            var maxBySlot = new Dictionary<PassiveSlot, float>();
            for (int i = 0; i < rows.Count; i++)
            {
                foreach (string key in rows[i].Effects.Keys)
                {
                    PassiveSlot slot;
                    Assert.True(PassiveSlotKeys.TryResolve(key, out slot), "未知键：" + key);
                    float v = Math.Abs(rows[i].Effects.GetFloat(key, 0f));
                    float seen;
                    if (!maxBySlot.TryGetValue(slot, out seen) || v > seen) maxBySlot[slot] = v;
                }
            }
            return maxBySlot;
        }

        private static List<PassiveSkillRowV2> ParseBuiltinPassiveCsv()
        {
            string path = Path.Combine(RepoRoot(), "data", PassiveCsvName);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string csv = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            List<PassiveSkillRowV2> rows = SkillCsvV2Parser.ParsePassiveCsv(csv, PassiveCsvName, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static int CountOccurrences(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir, ".."));
        }
    }
}
