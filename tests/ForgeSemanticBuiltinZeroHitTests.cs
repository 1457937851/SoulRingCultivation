using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 语义荒谬收紧批硬前置：新增 4 个 lint 码（1 红 3 黄）必须实扫内置 1082 条库零命中。
    // 读链与运行时同源：SkillBaselineFile.TryParse（v4 JSON → ForgeToV3Adapter → v3 定义）→ SkillDefV3Lint.LintSingle。
    // 另带「守卫真的在干活」的非空自证：内置确实存在大量「朴素谓词会命中、被逃逸闸门放过」的条目。
    // ============================================================================================
    public sealed class ForgeSemanticBuiltinZeroHitTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static List<SkillDefV3> LoadBuiltin()
        {
            string path = Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json");
            Assert.True(File.Exists(path), "找不到内置库：" + path);
            string json = File.ReadAllText(path, Encoding.UTF8);
            List<SkillDefV3> defs;
            string error;
            Assert.True(SkillBaselineFile.TryParse(json, out defs, out error), "内置库解析失败：" + error);
            return defs;
        }

        [Fact]
        public void Builtin1082_FourNewSemanticCodes_ZeroHit()
        {
            List<SkillDefV3> defs = LoadBuiltin();
            Assert.Equal(1562, defs.Count);

            string[] targeted =
            {
                SkillDefV3Lint.RAlliesTargetHostileEffect,
                SkillDefV3Lint.YSelfTargetHostileEffect,
                SkillDefV3Lint.YEnemyTargetFriendlyEffect,
                SkillDefV3Lint.YDuplicatePayloadBlock
            };
            var hits = new List<string>();
            foreach (SkillDefV3 def in defs)
            {
                SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
                foreach (SkillDefLintIssue issue in report.Issues)
                {
                    if (targeted.Contains(issue.Code))
                        hits.Add(def.SkillId + "：" + issue.Code + " @ " + issue.Field + " — " + issue.Message);
                }
            }
            Assert.True(hits.Count == 0, string.Join(" | ", hits.Take(10)));
        }

        /// <summary>
        /// 守卫非空自证（防「闸门写错导致空转，库读成 0 条也全过」）：
        /// ① 内置 v3 里「self × 敌对方向」在 payloads 上确有 7 条（4 条受击修饰键 + 2 条 dash + 1 条持续区域；
        ///    empower 的 123 条载荷搬到 <c>Empower.AttackPayload</c>，不进本池）—— 7 条全部被「有效立即投送」闸门放过；
        /// ② 内置确实存在 enemy_* × 纯友方方向 的条目 ≥30 条，全部靠 creature_filter=friendly 旁路（窄判据真 0 命中）；
        /// ③ 内置确实存在「同 kind 的两个块」（不同参数）—— S9 窄判据真的在比，不是没比。
        /// </summary>
        [Fact]
        public void BuiltinGuardCounts_NonVacuous()
        {
            List<SkillDefV3> defs = LoadBuiltin();
            int selfHostileNaive = 0, selfHostileEscaped = 0;
            int enemyFriendlyFriendlyFilter = 0, enemyFriendlyEscape = 0, enemyFriendlyFlagged = 0;
            int sameKindPairs = 0, identicalPairs = 0;
            foreach (SkillDefV3 def in defs)
            {
                bool immediate = SkillTargetEffectDirectionRules.IsImmediateDelivery(def);
                if (def.Targeting == SkillTargeting.Self && SkillTargetEffectDirectionRules.HasHostilePayload(def.Payloads))
                {
                    selfHostileNaive++;
                    if (!immediate) selfHostileEscaped++;
                }
                if (SkillTargetEffectDirectionRules.IsEnemyTargeting(def.Targeting)
                    && SkillTargetEffectDirectionRules.HasOnlyFriendlyPayload(def.Payloads))
                {
                    if (SkillTargetEffectDirectionRules.IsFriendlyFacingCreatureFilter(def.TargetParams)) enemyFriendlyFriendlyFilter++;
                    else if (!immediate) enemyFriendlyEscape++;
                    else enemyFriendlyFlagged++;
                }
                if (def.Payloads == null) continue;
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    for (int j = i + 1; j < def.Payloads.Count; j++)
                    {
                        if (def.Payloads[i] == null || def.Payloads[j] == null) continue;
                        if (def.Payloads[i].Kind != def.Payloads[j].Kind) continue;
                        sameKindPairs++;
                        if (SkillTargetEffectDirectionRules.IsSamePayloadBlock(def.Payloads[i], def.Payloads[j])) identicalPairs++;
                    }
                }
            }

            Assert.True(selfHostileNaive >= 5, "朴素 S1 命中数异常小：" + selfHostileNaive);
            Assert.Equal(selfHostileNaive, selfHostileEscaped);   // 内置全部靠逃逸闸门放过
            Assert.True(enemyFriendlyFriendlyFilter >= 30, "creature_filter 旁路条数异常小：" + enemyFriendlyFriendlyFilter);
            Assert.Equal(0, enemyFriendlyFlagged);                // 窄判据真 0 命中
            Assert.Equal(0, identicalPairs);                       // 完全相同块真 0
            Assert.True(sameKindPairs >= 5, "内置同 kind 双块过少，S9 判据等于空转：" + sameKindPairs);
        }

        /// <summary>
        /// 第 2 轮补口（尘拍板「敌选区 + 友向过滤 + 伤害类 ⇒ 红 allies_target_hostile_effect，仅 damage/dot」）的内置零命中自证：
        /// ① 内置 v3 里「敌选区 × 生物过滤∈{friendly,all,tamed}」确有 ≥30 条，但其中 **0** 条带 damage/dot（全是友军光环）；
        /// ② 反坐锁：内置换位技「王车易位」（SHARED_CASTLE）就是 enemy_circle_self + creature_filter=friendly +
        ///    apply_debuff(taunt) —— taunt 块确实在场，且 lint 不给它 allies_target_hostile_effect（也不给任何新四码）。
        ///    这是「为何只认 damage/dot、排除 apply_debuff」的事实根据。
        /// </summary>
        [Fact]
        public void Builtin_FriendlyFilterEnemyTarget_NoDamageOrDot_AndCastleTauntReverseLock()
        {
            List<SkillDefV3> defs = LoadBuiltin();
            int friendlyFilterEnemy = 0, friendlyFilterEnemyWithDamageOrDot = 0, friendlyFilterEnemyImmediateWithDamageOrDot = 0;
            SkillDefV3 castle = null;
            foreach (SkillDefV3 def in defs)
            {
                if (!SkillTargetEffectDirectionRules.IsEnemyTargeting(def.Targeting)) continue;
                if (!SkillTargetEffectDirectionRules.IsFriendlyFacingCreatureFilter(def.TargetParams)) continue;
                friendlyFilterEnemy++;
                if (!SkillTargetEffectDirectionRules.HasDamageOrDotPayload(def.Payloads)) continue;
                friendlyFilterEnemyWithDamageOrDot++;
                if (SkillTargetEffectDirectionRules.IsImmediateDelivery(def)) friendlyFilterEnemyImmediateWithDamageOrDot++;
            }
            Assert.True(friendlyFilterEnemy >= 30, "内置敌选区×友向过滤条数异常小：" + friendlyFilterEnemy);
            Assert.Equal(0, friendlyFilterEnemyWithDamageOrDot);
            Assert.Equal(0, friendlyFilterEnemyImmediateWithDamageOrDot);

            // 反坐锁：王车易位（带 apply_debuff taunt）
            foreach (SkillDefV3 def in defs)
            {
                if (def.SkillId == "SHARED_CASTLE") { castle = def; break; }
            }
            Assert.NotNull(castle);
            Assert.Equal(SkillTargeting.EnemyCircleSelf, castle.Targeting);
            Assert.True(SkillTargetEffectDirectionRules.IsFriendlyFacingCreatureFilter(castle.TargetParams));
            Assert.Contains(castle.Payloads, p => p != null && p.Kind == SkillPayloadKind.ApplyDebuff);
            Assert.DoesNotContain(castle.Payloads, p => p != null && (p.Kind == SkillPayloadKind.Damage || p.Kind == SkillPayloadKind.Dot));
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(castle);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RAlliesTargetHostileEffect
                                                 || i.Code == SkillDefV3Lint.YSelfTargetHostileEffect
                                                 || i.Code == SkillDefV3Lint.YEnemyTargetFriendlyEffect
                                                 || i.Code == SkillDefV3Lint.YDuplicatePayloadBlock);
        }
    }
}
