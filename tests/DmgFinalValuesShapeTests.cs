using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 伤害定档批 · 波 II（2026-12-08）· **纯数据值锁**
    //
    // 本波零代码零 schema，只动 50 行数据的 92 个位点：
    //   ① W19-W21 档位表对齐 9 行（W19_A01a/b 2.768→2.8、W19_A02a 2.032→2.0、W19_A12b 6.256→6.24、
    //      W20_A01a/b 2.944→2.96、W20_A02a 6.624→6.72、W20_A02b 5.52→5.6、W21_A04a 4.048→4.0）；
    //   ② S 系 8 Boss × 5 行（A01a/A02a/A04a/A07a/A08a）dmg_scale 2.6→4.16 + 各自 desc 内唯一「2.6」→「4.16」；
    //   ③ SHARED_TAUNT dmg_scale 3.2→0 + desc_auto true→false + desc 换成定稿（纯控制、无伤害）。
    //
    // 为什么必须有锁：这三个面**都没有任何既有测试在看内容**——
    //   · `dmg_scale` 只是预算分与伤害应用的一个系数，改回旧值不触发任何 lint / 形状门；
    //   · S 系 desc 里的倍率是手写文案，与 `dmg_scale` 是两份独立真源（说 4.16 而值是 2.6 也无人红）；
    //   · TAUNT 的 `dmg_scale=0` 是「无伤害载荷 ⇒ 预算 Damage 恒 0」的显式声明，写回 3.2 会让
    //     `FourCsvValidator` 的「有倍率却无 damage 载荷」判据在别的入口炸，而内置库载入路径不跑那条校验；
    //   · 本批最大的操作风险是**全局替换**（raw「2.6」83 处、raw「3.2」6 处），误伤 W11_A02a 的走廊
    //     真实宽度 `"2.6"` 会静默改掉头槌的判定形状 ⇒ 第 6 例专门守这三处合法残留。
    //
    // 口径：读**随包内置库原文**（`CoreTableCatalog.BuiltinLibraryFiles[0]`），不读 C# 字面量、不新增第二份
    // 期望表（档位表即拍板值，逐行字面锁）。纯数据读锁、不消费进程级静态账本 ⇒ 按 GapClear2 先例不挂 Collection。
    // ============================================================================================
    public sealed class DmgFinalValuesShapeTests
    {
        // ---------------------------------------------------------------- 拍板值（尘 2026-12-08 签字）
        /// <summary>S 系 8 只 Boss 的武魂号（S01 赤血灵鹿 … S08 冰霜之王）。</summary>
        private static readonly string[] BossPrefixes =
        {
            "S01_", "S02_", "S03_", "S04_", "S05_", "S06_", "S07_", "S08_",
        };

        /// <summary>S 系本波 5 个技能位（A03/A05/A06 不在本波，无倍率）。</summary>
        private static readonly string[] BossSlots = { "A01a", "A02a", "A04a", "A07a", "A08a" };

        /// <summary>波后 S 系统一倍率（2.6 × 1.6）。</summary>
        private const double SBossScale = 4.16;

        /// <summary>SHARED_TAUNT 定稿文案（逐字，与数据行同源）。</summary>
        private const string TauntDesc = "嘲讽：身周 10 米内的敌人被迫攻击你 15 秒（纯控制，无伤害）。W12 / W18 共用同一份定义。";

        // ---------------------------------------------------------------- 1. W19-W21：24 行档位终值（逐行字面锁）
        //
        // 【标准分批 a · 2026-12-10 重表达后的锁口径】倍率不再住在根字段（253 行根已统一为 1），
        // 而是**乘进了块内 scale**（= 拍板根倍率 × 该行既有命中系数）。所以本表改成三元组
        // (skillId, 拍板根倍率, 命中系数)，断言**有效倍率 = 根 × 块内 scale = 拍板值 × 命中系数**：
        //   · 拍板值（2.8 / 1.84 …）仍然逐行可见，档位漂移照样红；
        //   · 命中系数（1.0 / 0.5 / 0.3）同时被锁住：只改块内系数不改根、或反过来，都会被这条抓；
        //   · 重表达的保值性 = 两个因子的乘积不变（数值由改前库逐行核对，见标准-a 报告）。
        // 防误读：这不是「改了拍板值」，拍板值一列一字未动，只补了它的载体因子。
        public static IEnumerable<object[]> TierTableCases()
        {
            // [规格同步 · 2026-12-22 负分调值] W19_A01a 1.52 → 0.64 / W19_A01b 2.32 → 1.63（乙组赋能耗分回落）
            yield return new object[] { "W19_A01a", 0.64 };
            yield return new object[] { "W19_A01b", 1.63 };
            yield return new object[] { "W19_A02a", 3.3 };
            // 片 B6-a（乙案）：W19_A06a 的固定 120 反击折算成 damage{scale:1,type:slash} + dmg_scale 2.88
            // （= W18_A01a 净反击倍率 3.84×0.75；尘拍「随强度缩放」，规格 §15 定稿）。只在 W19 系补这一行。
            // 豁免：W19_A06a 属 MIGRATOR_SYNTH（迁移器写死 root 2.88 / scale 1）⇒ 标准分批 a **字节不动**，
            // 根倍率仍是 2.88、块内仍是 1（乘积 2.88 与其余行同口径核）。
            yield return new object[] { "W19_A06a", 2.88 };
            yield return new object[] { "W19_A10a", 1.075 };
            yield return new object[] { "W19_A10b", 2.725 };
            yield return new object[] { "W19_A11a", 1.075 };
            yield return new object[] { "W19_A11b", 2.725 };
            // [规格同步 · 2026-12-26 击杀节奏重设] W19_A12a/b 双手大招 slot9：K5×0.85 → 4.25
            yield return new object[] { "W19_A12a", 4.25 };
            yield return new object[] { "W19_A12b", 4.25 };
            // [规格同步 · 2026-12-22 负分调值] W20_A01a 1.52 → 0.65 / W20_A01b 2.33 → 1.65（乙组赋能耗分回落）
            yield return new object[] { "W20_A01a", 0.65 };
            yield return new object[] { "W20_A01b", 1.65 };
            yield return new object[] { "W20_A02a", 5.05 };
            // [规格同步 · 2026-12-26 击杀节奏重设] W20_A02b 强攻 slot2：K2.5×2.02 → 5.05
            yield return new object[] { "W20_A02b", 5.05 };
            yield return new object[] { "W20_A05a", 0.129 };   // DoT 块：原 1.84 × 0.3 = 0.552
            yield return new object[] { "W20_A05b", 0.285 };
            yield return new object[] { "W20_A09a", 1.075 };
            yield return new object[] { "W20_A09b", 2.725 };
            yield return new object[] { "W20_A10a", 1.075 };
            yield return new object[] { "W20_A10b", 2.725 };
            // [规格同步 · 2026-12-26 击杀节奏重设] W21_A04a 双手锤 slot4：K1.0×1.58 → 1.58（school=防御）
            yield return new object[] { "W21_A04a", 1.58 };
            yield return new object[] { "W21_A10a", 1.075 };
            yield return new object[] { "W21_A10b", 2.725 };
            yield return new object[] { "W21_A11a", 1.075 };
            yield return new object[] { "W21_A11b", 2.725 };
        }

        [Theory]
        [MemberData(nameof(TierTableCases))]
        public void W1921_TierTable_ValueIsLocked(string skillId, double expectedEffective)
        {
            SkillDefV3 def = Find(skillId);
            Assert.Equal(SkillDefKind.Active, def.Kind);
            // 精度 4 位：2.8 与旧值 2.768 差 0.032 ⇒ 变异必红；2.0 与 2.032 同理。
            // 【标准分批 b · 2026-12-10】本列 = **调值后定稿有效倍率**（根 1 × 块内 scale）：
            //   未动的 19 行仍等于「拍板档位 × 命中系数」（原式见上方逐行注释），
            //   被 164 负分调值削过的 6 行（W19_A01a/b、W20_A01a/b、W20_A05a/b）写调值后的值。
            Assert.Equal(expectedEffective, EffectiveDamageScale(def), 4);
            // 档位表只动倍率，**不补文案**（24 行 desc 均不写倍率，已核实）——写进 desc 就会与值二次真源
            Assert.DoesNotContain("dmg_scale", def.DisplayDesc);
        }

        // ---------------------------------------------------------------- 2. W19-W21：正倍率行集合恰为这 25 行
        [Fact]
        public void W1921_ExactlyTwentyFiveActiveRowsCarryDamage()
        {
            var positive = new SortedSet<string>(StringComparer.Ordinal);
            int activeRows = 0;
            foreach (SkillDefV3 def in LoadShippedDefs())
            {
                if (def.Kind != SkillDefKind.Active) continue;      // 被动行的 DmgScale 是容器默认值，不在口径内
                if (!IsW1921(def.SkillId)) continue;
                activeRows++;
                // 重表达后根倍率统一为 1 ⇒ 判据必须是**有效**倍率（根 × 块内），否则「有块但根 0」会被漏判。
                if (EffectiveDamageScale(def) > 0.0) positive.Add(def.SkillId);
            }

            var expected = new SortedSet<string>(StringComparer.Ordinal);
            foreach (object[] row in TierTableCases()) expected.Add((string)row[0]);
            Assert.Equal(expected, positive);
            Assert.Equal(25, positive.Count);   // 24 → 25（片 B6-a：W19_A06a 折算出 damage 块 + dmg_scale 2.88）
            Assert.Equal(51, activeRows);   // W19/W20/W21 主动技各 17 行 = 51（25 有倍率 + 26 零倍率）
        }

        // ---------------------------------------------------------------- 3. S 系：40 行倍率统一 4.16
        public static IEnumerable<object[]> SBossCases()
        {
            foreach (string prefix in BossPrefixes)
            {
                foreach (string slot in BossSlots) yield return new object[] { prefix + slot };
            }
        }

        /// <summary>
        /// S 系各技能位的**既有命中系数**（重表达前就是块内 scale；标准分批 a 把根 4.16 乘进来，系数本身不动）。
        /// A04a = 0.4（普通命中系数）、A07a = 0.5（DoT 每跳系数），其余位 1.0。
        /// </summary>
        private static double SBossBlockFactor(string skillId)
        {
            if (skillId.EndsWith("A04a", StringComparison.Ordinal)) return 0.4;
            if (skillId.EndsWith("A07a", StringComparison.Ordinal)) return 0.5;
            return 1.0;
        }

        [Theory]
        [MemberData(nameof(SBossCases))]
        public void SBoss_ScaleIsLockedPerSlot(string skillId)
        {
            SkillDefV3 def = Find(skillId);
            Assert.Equal(SkillDefKind.Active, def.Kind);
            // 【标准分批 a】重表达后 4.16 住进块内（根 → 1）：有效倍率 = 4.16 × 该位命中系数。
            // 【标准分批 b · 2026-12-10】164 负分调值削了两档：A01a 4.16 → 1.83、A07a 2.08 → 0.47
            //（8 只 Boss 同档同削 ⇒「统一档位」不变量仍在，只是档位号变小）。
            // [规格同步 · 2026-12-22 负分调值] A01a 1.83 → 1.67（甲组 36 条同步：scale 1.83→1.67 + 删 stagger "2"）。
            Assert.Equal(SBossScaleAfterStandardB(skillId), EffectiveDamageScale(def), 4);
        }

        /// <summary>标准分批 b 调值后的 S 系有效倍率：A01a / A07a 两档被削，其余位仍 = 4.16 × 命中系数。</summary>
        private static double SBossScaleAfterStandardB(string skillId)
        {
            // [规格同步 · 2026-12-25 组合拳批] 组合拳（Step1 降代价 + Step2 放大主效果）后，8 只 Boss 同档同值不变量仍在，
            // 但每档新值变为：A01a 1.67（未动）/ A02a 5.585 / A04a 5.514 / A07a 0.794 / A08a 7.93
            //（Step2 把 S 系 A02a/A04a/A07a/A08a 的 scale 放大到新值以吃盈余）。
            // [规格同步 · 2026-12-26 击杀节奏重设] A02a/A04a/A08a 按 school×槽重设（A01a/A07a 未动）
            if (skillId.EndsWith("A01a", StringComparison.Ordinal)) return 1.67;
            if (skillId.EndsWith("A02a", StringComparison.Ordinal)) return 5.05;
            if (skillId.EndsWith("A04a", StringComparison.Ordinal)) return 1.58;
            if (skillId.EndsWith("A07a", StringComparison.Ordinal)) return 0.794;
            if (skillId.EndsWith("A08a", StringComparison.Ordinal)) return 5.60;
            return SBossScale * SBossBlockFactor(skillId);
        }

        // ---------------------------------------------------------------- 4. S 系：desc 与值同源（零 2.6、恰一处 4.16）
        [Theory]
        [MemberData(nameof(SBossCases))]
        public void SBoss_DescShowsNewScaleOnly(string skillId)
        {
            SkillDefV3 def = Find(skillId);
            string desc = def.DisplayDesc;
            Assert.False(string.IsNullOrWhiteSpace(desc), skillId + " 的 display_desc 为空");
            Assert.DoesNotContain("2.6", desc);
            // 【积分-d 单 2 · ③ 2026-12-10】全量 auto 回写后，desc 就是**生成串**（不再有手写的设计值「4.16」）：
            // 生成器讲的是块内有效倍率（4.16 是设计空间的值，重表达后落到块内并按命中系数缩放 ⇒ 文案写它反而是旧值）。
            // 本断言改为「desc == Generate(def)」，保留「零 2.6」的反回退意图，并把展示口径钉在运行时口径上。
            Assert.Equal(SkillForgeDescription.Generate(def), desc);
            // 注：S 系 72 条主动行实测 **desc_auto 全为 true**（波前波后一致，本波不动它）。
            // 已知事实：`SkillForgeDescription.Resolve` 在 desc_auto=true 时返回**生成串**而不是 display_desc
            // （消费面 = 工坊预览 `SkillForgeEditing.WrapCustomForCatalog` / 自定义定义目录条目
            // `SkillCatalog.CreateCustomDefData`）。内置行的玩家可见文案到底走 V3 库 display_desc 还是四表 CSV
            // （`SkillCatalog` 基线池走 CSV 行），本批未实证 ⇒ 本条只锁**数据文本**本身，不对展示链路下结论；
            // 是否批量翻 desc_auto=false 属另单决策，此处不越权改。
        }

        // ---------------------------------------------------------------- 5. SHARED_TAUNT：纯控制归零
        [Fact]
        public void SharedTaunt_ZeroDamageWithManualControlDesc()
        {
            SkillDefV3 def = Find("SHARED_TAUNT");
            // 无伤害载荷 ⇒ 倍率必须是 0（显式声明，不是留 3.2 靠载荷缺席兜底）
            Assert.Equal(0f, def.DmgScale);
            Assert.False(def.DescAuto, "SHARED_TAUNT 的 desc_auto 被翻成 true（自动串会写出内部键名）");
            Assert.Equal(TauntDesc, def.DisplayDesc);

            // 控制面逐字不变：嘲讽 debuff 1/5s、自身圆心 10 米、cd 26、34 魂力、共用标记
            SkillDefPayloadV3 taunt = Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.ApplyDebuff, taunt.Kind);
            Assert.Equal("taunt", taunt.Params["stat"]);
            Assert.Equal("1", taunt.Params["value"]);
            Assert.Equal("15", taunt.Params["duration"]);
            Assert.Equal(SkillTargeting.EnemyCircleSelf, def.Targeting);
            Assert.Equal("10", def.TargetParams["radius"]);
            // [规格同步 · 2026-12-26 击杀节奏重设] SHARED_TAUNT 控制技回填 cd 10 / 魂力 18（原 1/1）
            Assert.Equal(10f, def.Cd);
            Assert.Equal(18f, def.CostSpirit);
            Assert.NotEmpty(def.SharedFor);

            // 「纯控制，无伤害」是声明也是事实：载荷里不能出现 damage / dot
            foreach (SkillDefPayloadV3 payload in def.Payloads)
            {
                Assert.NotEqual(SkillPayloadKind.Damage, payload.Kind);
                Assert.NotEqual(SkillPayloadKind.Dot, payload.Kind);
            }

            // 负控：3.2 只准 SHARED_TAUNT 一家掉（全局 3.2→0 会顺手清掉这四行的输出倍率）。
            // 【标准分批 a】四行分两类，逐一按现状锁（禁统一写成根倍率断言）：
            //   · W08_A03a / W08_A09a = DEAD_ROOT 豁免行（无伤害实例可选）⇒ 本批**字节不动**：根倍率仍 3.2、无伤害块；
            //   · W15_A02a / W15_A04a 参与重表达 ⇒ 根 1 + 块内 3.2 ⇒ 有效倍率仍 3.2。
            string[] deadRoot = { "W08_A03a", "W08_A09a" };
            foreach (string id in deadRoot)
            {
                Assert.Equal(3.2f, Find(id).DmgScale);
                Assert.Equal(0.0, EffectiveDamageScale(Find(id)), 4);
            }
            // [规格同步 · 2026-12-25 组合拳批] W15_A02a / W15_A04a 的 payload scale 被 Step2 放大（3.2→6.016 / 6.723）
            // ⇒ 负控只保留「SHARED_TAUNT 是唯一 0 倍率」语义，两行按新实值锁。
            // [规格同步 · 2026-12-26 击杀节奏重设] W15_A02a 强攻 slot2 → 5.05；W15_A04a 位移不受限未动
            Assert.Equal(5.05, EffectiveDamageScale(Find("W15_A02a")), 4);
            Assert.Equal(2.84, EffectiveDamageScale(Find("W15_A04a")), 4);
        }

        // ---------------------------------------------------------------- 6. 合法残留：走廊真实宽度 2.6 等三处原样
        [Fact]
        public void LegalTwoPointSixResiduals_UntouchedByBulkReplace()
        {
            // 第 1/2 处：头槌走廊真实宽度（GapClear2 白名单行；改成 4.16 就把判定形状改了）
            SkillDefV3 dash = Find("W11_A02a");
            Assert.Equal("2.6", dash.TargetParams["width"]);
            Assert.Contains("2.6 米宽", dash.DisplayDesc);

            // 第 3 处：W18_A03a 文案里的旧倍率「2.6×」——**已由积分-d 单 2 的全量 auto 回写清除**：
            // 该行 desc_auto=true，回写后描述=生成串（现在说 4.16× 的真实块内倍率），不再残留旧值。
            // 反回退意图保留：文案必须等于生成串，且不得再出现旧值 2.6。
            SkillDefV3 w18 = Find("W18_A03a");
            Assert.Equal(SkillForgeDescription.Generate(w18), w18.DisplayDesc);
            Assert.DoesNotContain("2.6", w18.DisplayDesc);
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================
        private static bool IsW1921(string skillId)
        {
            return skillId.StartsWith("W19_", StringComparison.Ordinal)
                || skillId.StartsWith("W20_", StringComparison.Ordinal)
                || skillId.StartsWith("W21_", StringComparison.Ordinal);
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        /// <summary>
        /// **有效伤害倍率**（标准分批 a 之后的值锁口径）：运行期伤害系数 = 根 <c>dmg_scale</c> × 块内 <c>scale</c>
        /// （算伤器把块内 scale 当 skillCoeff 系数传入，与根倍率相乘）。重表达只把因子从根搬到块、乘积不变，
        /// 所以值锁必须锁乘积——锁根字段会在「倍率进块」的行上假红。
        /// <para>取各 <b>damage / dot</b> 块 <c>scale</c> 的最大值（多块各计各的，本锁只关心主伤害量级），
        /// 以及 <c>empower.attack_payload</c> 的伤害族载荷；无伤害块 ⇒ 0（「无伤害载荷」是声明的一部分）。</para>
        /// </summary>
        private static double EffectiveDamageScale(SkillDefV3 def)
        {
            double best = 0.0;
            if (def.Payloads != null)
            {
                foreach (SkillDefPayloadV3 payload in def.Payloads)
                {
                    if (payload == null) continue;
                    if (payload.Kind != SkillPayloadKind.Damage && payload.Kind != SkillPayloadKind.Dot) continue;
                    best = Math.Max(best, ParseScale(payload));
                }
            }
            if (def.Empower != null && def.Empower.AttackPayload != null)
            {
                SkillPayloadKind kind = def.Empower.AttackPayload.Kind;
                if (kind == SkillPayloadKind.Damage || kind == SkillPayloadKind.Dot
                    || kind == SkillPayloadKind.LaunchProjectile)
                {
                    best = Math.Max(best, ParseScale(def.Empower.AttackPayload));
                }
            }
            return (double)def.DmgScale * best;
        }

        private static double ParseScale(SkillDefPayloadV3 payload)
        {
            string raw;
            if (payload.Params == null || !payload.Params.TryGetValue("scale", out raw) || string.IsNullOrEmpty(raw)) return 0.0;
            double value;
            if (!double.TryParse(raw, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out value)) return 0.0;
            return value > 0.0 && !double.IsInfinity(value) ? value : 0.0;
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

        private static string LibraryPath()
        {
            return Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = LibraryPath();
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
