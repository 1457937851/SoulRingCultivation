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
    /// 被动「命中减速敌人」槽位（`hit_slow_pct`，bug 修复方案 A）。
    ///
    /// 背景（`skill-rewrite/passive-move-speed-bug-2026-12-07.md`）：B16_P02「蛛网减速强化」与 B17_P02「寒息滞敌」
    /// 的描述都写着「效果落在目标身上」，但落库时照搬 1:1 写成了 `move_speed_pct: -10 / -8` —— 那是**玩家自身**槽位。
    /// 本波新增唯一对敌槽 `hit_slow_pct`，把两条数据迁过来，并把 `move_speed_pct` 的「对敌减速」第二义彻底摘掉
    /// （运行时改前读 `MoveSpeedPct < 0` 投给敌人，两义并存 ⇒ 任何漏传 skipNegativeMove 的路径都会把玩家自己拖慢）。
    ///
    /// 本文件锁五件事：
    ///   ① 词表：`hit_slow_pct` → <see cref="PassiveSlot.HitSlowPct"/>，且它是**唯一**对敌槽（其余 34 槽仍映射玩家属性）；
    ///   ② 值域：正数可写、0/非数字被既有白名单判据拒收（负值语法合法但引擎只认 &gt; 0，见源码锁）；
    ///   ③ 引擎：on_hit 出包带 HitSlowPct、玩家自身 MoveSpeedPct 恒 0、未命中不触发、event 行不进常驻汇总；
    ///   ④ 源码：宿主 on_hit 只把减速投给 victim，且时效增益包对 IsTargetSide 槽位一律跳过；
    ///   ⑤ 数据：两条已迁移 + 全库 `move_speed_pct` 负值零残留（CSV 与 V3 内置库双查，desc 原文保留）。
    /// </summary>
    public sealed class PassiveHitSlowTests
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        // ============================================================================================
        // ① 词表与作用面
        // ============================================================================================

        [Fact]
        public void Vocabulary_HitSlowPct_IsTheOnlyTargetSideSlot()
        {
            Assert.Equal(35, PassiveSlotKeys.SlotCount);

            PassiveSlot slot;
            Assert.True(PassiveSlotKeys.TryResolve("hit_slow_pct", out slot), "hit_slow_pct 没有落到任何被动槽位");
            Assert.Equal(PassiveSlot.HitSlowPct, slot);
            Assert.Equal("hit_slow_pct", PassiveSlotKeys.WireName(PassiveSlot.HitSlowPct));
            Assert.Contains("hit_slow_pct", SkillParamRules.EffectKeys);
            // 35 键 → 36 键（新增的就是这一个对敌槽位）
            Assert.Equal(36, SkillParamRules.EffectKeys.Count);

            // 作用面铁律：恰好一个对敌槽；它必须**没有** StatusStat 映射（结构上进不了玩家账本），
            // 其余 34 槽仍逐个映射玩家属性（既有口径一位不动）。
            int targetSide = 0;
            int selfSide = 0;
            for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
            {
                var s = (PassiveSlot)i;
                StatusStat stat;
                if (PassiveSlotKeys.IsTargetSide(s))
                {
                    targetSide++;
                    Assert.False(PassiveSlotLedgerMap.TryToStatusStat(s, out stat),
                        "对敌槽位不得映射到玩家属性（否则就是「被动把自己减速」）：" + s);
                }
                else
                {
                    selfSide++;
                    Assert.True(PassiveSlotLedgerMap.TryToStatusStat(s, out stat), "自用槽位缺少账本映射：" + s);
                }
                Assert.False(string.IsNullOrEmpty(PassiveSlotLedgerMap.DisplayNameOf(s)), "槽位缺展示名：" + s);
            }
            Assert.Equal(1, targetSide);
            Assert.Equal(34, selfSide);
            Assert.True(PassiveSlotKeys.IsTargetSide(PassiveSlot.HitSlowPct));
            Assert.False(PassiveSlotKeys.IsTargetSide(PassiveSlot.MoveSpeedPct),
                "move_speed_pct 是玩家自身属性，不得被登记成对敌槽位");
        }

        // ============================================================================================
        // ② 值域
        // ============================================================================================

        [Fact]
        public void ValueDomain_PositiveAccepted_ZeroAndNonNumericRejected()
        {
            string error;

            Assert.True(PassiveDefParamRules.TryValidateEffects(
                new Dictionary<string, string> { { "hit_slow_pct", "10" } }, out error), "合法值被拒：" + error);
            Assert.True(PassiveDefParamRules.TryValidateEffects(
                new Dictionary<string, string> { { "hit_slow_pct", "8.5" } }, out error), "小数值被拒：" + error);

            // 既有判据：写 0 = 没有效果（`TryParseEffects` 单源，本槽位不另立第二套值域）
            Assert.False(PassiveDefParamRules.TryValidateEffects(
                new Dictionary<string, string> { { "hit_slow_pct", "0" } }, out error));
            Assert.False(PassiveDefParamRules.TryValidateEffects(
                new Dictionary<string, string> { { "hit_slow_pct", "abc" } }, out error));

            // 负值语法上合法（与全库 36 键同口径），但「加速敌人」没有消费语义：
            // 引擎汇总保留符号，宿主只认 > 0（源码锁见 RuntimeSource_OnHitRoutesSlowToVictimOnly）。
            Assert.True(PassiveDefParamRules.TryValidateEffects(
                new Dictionary<string, string> { { "hit_slow_pct", "-5" } }, out error), "负值应沿用既有「负值合法」口径：" + error);
        }

        // ============================================================================================
        // ③ 引擎消费
        // ============================================================================================

        [Fact]
        public void Engine_OnHit_ReportsHitSlow_AndNeverTouchesPlayerMoveSpeed()
        {
            // 十年环（ringYear=10）年份倍率 = 1.0，故 10 → 10，便于逐值断言
            var entry = Entry("B16_P02a", "B16", 2, PassiveMode.Event, PassiveTrigger.OnHit, "hit_slow_pct=10", ringYear: 10f);

            var hit = PassiveEngine.EvaluateOnHit(new[] { entry }, new PassiveContext { SoulId = "B16" },
                new PassiveEventInput { HasHit = true });

            Assert.True(hit.Triggered, "on_hit 未触发");
            Assert.Equal(10f, hit.Effects.HitSlowPct, 3);
            Assert.Equal(0f, hit.Effects.MoveSpeedPct, 3);
            Assert.False(hit.Effects.IsEmpty);

            // 年份倍率按既有被动公式（Base × RingYearMultiplier）作用在同一槽位上，不另立缩放
            var scaledEntry = Entry("B17_P02a", "B17", 2, PassiveMode.Event, PassiveTrigger.OnHit, "hit_slow_pct=8", ringYear: 100f);
            var scaled = PassiveEngine.EvaluateOnHit(new[] { scaledEntry }, new PassiveContext { SoulId = "B17" },
                new PassiveEventInput { HasHit = true });
            Assert.True(scaled.Triggered);
            Assert.Equal(8f * ArchetypeRules.RingYearMultiplier(100f), scaled.Effects.HitSlowPct, 3);

            // 未构成命中 ⇒ 整包不触发（减速不能凭空挂上）
            var miss = PassiveEngine.EvaluateOnHit(new[] { entry }, new PassiveContext { SoulId = "B16" },
                new PassiveEventInput { HasHit = false });
            Assert.False(miss.Triggered);
        }

        [Fact]
        public void Engine_HitSlow_StaysOutOfPermanentAggregate()
        {
            // event 行不得进常驻汇总：否则「命中才减速」会变成「一直对敌减速」，也会把对敌槽位混进常驻读数
            var entry = Entry("B16_P02a", "B16", 2, PassiveMode.Event, PassiveTrigger.OnHit, "hit_slow_pct=10");
            var agg = PassiveEngine.Compute(new[] { entry }, new PassiveContext { SoulId = "B16" });
            Assert.True(agg.IsEmpty, "event 触发行混进了常驻汇总");
            Assert.Equal(0f, agg.HitSlowPct, 3);
        }

        // ============================================================================================
        // ④ 宿主源码锁（对敌 / 自用边界）
        // ============================================================================================

        [Fact]
        public void RuntimeSource_OnHitRoutesSlowToVictimOnly()
        {
            string src = ReadSource("src/PassiveRuntime.cs");
            string onHit = ExtractMethodBody(src, "public static void TriggerOnHit(");

            // 消费点存在，且读数来自新槽位；旧的双义口径（负值 move_speed_pct 当对敌减速）不得回退
            Assert.Contains("res.Effects.HitSlowPct", onHit);
            Assert.DoesNotContain("res.Effects.MoveSpeedPct", onHit);
            // 只认正数：负值/零不投给敌人减益通道
            Assert.Contains("res.Effects.HitSlowPct > 0f", onHit);

            // 减速对象只能是 victim —— 逐调用点核首参（含 tag=slow 回退档）
            var slowCalls = ExtractCalls(onHit, "DdEnemyDebuffs.ApplySlow(");
            Assert.True(slowCalls.Count >= 2, "on_hit 至少应有两处减速调用（新槽位 + tag=slow 回退档），实际 " + slowCalls.Count);
            for (int i = 0; i < slowCalls.Count; i++)
            {
                string args = slowCalls[i].TrimStart();
                Assert.StartsWith("victim,", args);
            }

            // 时效增益包：对敌槽位必须被结构性跳过（唯一真源 IsTargetSide，禁手写槽位名比较）
            string pkg = ExtractMethodBody(src, "private static void ApplyEventBuffPackage(");
            Assert.Contains("PassiveSlotKeys.IsTargetSide(slot)", pkg);
        }

        // ============================================================================================
        // ⑤ 数据锁
        // ============================================================================================

        [Fact]
        public void Data_CsvRowsMigratedToHitSlow_WithOriginalDescriptions()
        {
            string csv = ReadText("data/passive_skill_defs.csv");

            // 全库零残留：任何 `move_speed_pct` 负值都不该留在被动表（那正是「玩家自己减速」的数据形态）
            Assert.DoesNotContain("move_speed_pct=-", csv);
            Assert.DoesNotContain("move_speed_pct = -", csv);

            string b16 = FindLine(csv, "B16_P02|");
            Assert.Contains("hit_slow_pct=10", b16);
            Assert.DoesNotContain("move_speed_pct", b16);
            Assert.Contains("|event|on_hit|", b16);
            // desc 保留原文（迁移后语义相符，不再改文案）
            Assert.Contains("把对方的脚步黏住", b16);
            Assert.Contains("使目标移动速度 -10%", b16);

            string b17 = FindLine(csv, "B17_P02|");
            Assert.Contains("hit_slow_pct=8", b17);
            Assert.DoesNotContain("move_speed_pct", b17);
            Assert.Contains("|event|on_hit|", b17);
            Assert.Contains("寒霜滞在对方腿上", b17);
            Assert.Contains("使目标移动速度 -8%", b17);
        }

        [Fact]
        public void Data_V3BaselineRowsMigrated_AndNoNegativeMoveAnywhere()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到内置技能库: " + path);

            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(path);
            Assert.True(loaded.Ok, "内置库载入失败 status=" + loaded.Status + " error=" + loaded.Error);

            SkillDefV3 b16 = null;
            SkillDefV3 b17 = null;
            int negativeMove = 0;
            string negativeWhere = "";
            for (int i = 0; i < loaded.Defs.Count; i++)
            {
                SkillDefV3 def = loaded.Defs[i];
                if (def == null) continue;
                if (string.Equals(def.SkillId, "B16_P02a", StringComparison.Ordinal)) b16 = def;
                if (string.Equals(def.SkillId, "B17_P02a", StringComparison.Ordinal)) b17 = def;

                string raw;
                if (def.PassiveEffects != null && def.PassiveEffects.TryGetValue("move_speed_pct", out raw))
                {
                    float v;
                    if (float.TryParse(raw, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out v) && v < 0f)
                    {
                        if (negativeMove == 0) negativeWhere = def.SkillId + "=" + raw;
                        negativeMove++;
                    }
                }
            }
            Assert.True(negativeMove == 0, "仍有负移速残留：" + negativeWhere);

            Assert.NotNull(b16);
            Assert.NotNull(b17);
            // [规格同步 · 2026-12-25 组合拳批] 被动 Step2 放大：B16_P02a hit_slow_pct 10→42.25 / B17_P02a 8→42.256
            AssertMigratedRow(b16, "42.25");
            AssertMigratedRow(b17, "42.256");
            Assert.Contains("把对方的脚步黏住", b16.DisplayDesc);
            Assert.Contains("寒霜滞在对方腿上", b17.DisplayDesc);
        }

        [Fact]
        public void Data_ActiveTableHasNoNegativeMoveSpeed()
        {
            // 口径兜底：负移速只可能出现在脚本里（技能 buff 走 apply_buff），四表里不该有负值形态
            string active = ReadText("data/active_skill_defs.csv");
            Assert.DoesNotContain("move_speed_pct=-", active);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static void AssertMigratedRow(SkillDefV3 def, string expected)
        {
            Assert.Equal(PassiveTrigger.OnHit, def.PassiveTrigger);
            Assert.Equal(PassiveMode.Event, def.PassiveMode);
            Assert.NotNull(def.PassiveEffects);
            Assert.Single(def.PassiveEffects);
            string raw;
            Assert.True(def.PassiveEffects.TryGetValue("hit_slow_pct", out raw), def.SkillId + " 缺少 hit_slow_pct");
            Assert.Equal(expected, raw);
            Assert.False(def.PassiveEffects.ContainsKey("move_speed_pct"), def.SkillId + " 仍留着 move_speed_pct");
            // 写了被动容器 ⇒ def_version ≥ 2（PassiveDefParamRules.ContainerDefVersion 单源）
            Assert.True(def.DefVersion >= PassiveDefParamRules.ContainerDefVersion);
        }

        private static PassiveSkillEntry Entry(
            string skillId,
            string wuhunId,
            int slot,
            PassiveMode mode,
            PassiveTrigger trigger,
            string effects,
            string condition = "",
            float ringYear = 10f,
            int affixCount = 1)
        {
            SkillParamMap effectMap;
            string error;
            Assert.True(SkillParamRules.TryParseEffects(effects, out effectMap, out error), "effects 非法：" + error);

            SkillParamMap conditionMap;
            Assert.True(SkillParamRules.TryParseCondition(trigger, condition, out conditionMap, out error), "condition 非法：" + error);

            var row = new PassiveSkillRowV2
            {
                SkillId = skillId,
                WuhunId = wuhunId,
                Slot = slot,
                Mode = mode,
                Trigger = trigger,
                Effects = effectMap,
                Condition = conditionMap,
                ScopeTag = ""
            };
            return new PassiveSkillEntry(row, ringYear, affixCount);
        }

        private static string FindLine(string text, string prefix)
        {
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith(prefix, StringComparison.Ordinal)) return lines[i];
            }
            Assert.Fail("找不到行：" + prefix);
            return "";
        }

        /// <summary>按方法签名切出方法体（大括号配平；找不到/不闭合直接断言失败，防静默空串）。</summary>
        private static string ExtractMethodBody(string source, string signature)
        {
            int start = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到方法签名：" + signature);
            int open = source.IndexOf('{', start);
            Assert.True(open >= 0, "方法签名后没有方法体：" + signature);
            int depth = 0;
            for (int i = open; i < source.Length; i++)
            {
                char c = source[i];
                if (c == '{') depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) return source.Substring(open, i - open + 1);
                }
            }
            Assert.Fail("方法大括号不配平：" + signature);
            return "";
        }

        /// <summary>切出所有 `call` 的参数串（到与之配平的右括号为止，不含调用名与括号）。</summary>
        private static List<string> ExtractCalls(string source, string call)
        {
            var list = new List<string>();
            int idx = 0;
            while (true)
            {
                idx = source.IndexOf(call, idx, StringComparison.Ordinal);
                if (idx < 0) break;
                int open = idx + call.Length - 1; // 指向 '('
                int depth = 0;
                for (int i = open; i < source.Length; i++)
                {
                    char c = source[i];
                    if (c == '(') depth++;
                    else if (c == ')')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            list.Add(source.Substring(open + 1, i - open - 1));
                            idx = i + 1;
                            break;
                        }
                    }
                }
            }
            return list;
        }

        private static string ReadText(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到文件：" + path);
            return Utf8NoBom.GetString(File.ReadAllBytes(path));
        }

        private static string ReadSource(string relativePath)
        {
            return ReadText(relativePath);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
