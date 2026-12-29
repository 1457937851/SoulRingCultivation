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
    // 工坊组合摸底修复批 ①/②/③/⑤/⑦ 硬前置：新增 lint 值域/成对红必须实扫内置 1082 条库零命中。
    // 本锁用 Core 真入口 SkillBaselineFile.TryParse 读 data/skill_baseline_v4.json（与 ComboSweep `builtin` 同路），
    // 逐条断言：①stat2/value2 成对、②on_lethal_cleanse 四词合法、③damage/dot type 在 10 词表内、
    // ⑤per_tick 只在 damage/heal_resource、⑦无 to_marked_point_plain 投送目的地；并复核对应 lint 码零命中。
    // ============================================================================================
    public sealed class ForgeComboFixBuiltinZeroHitTests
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
        public void Builtin1082_NewValueRules_ZeroHit()
        {
            List<SkillDefV3> defs = LoadBuiltin();
            Assert.Equal(1562, defs.Count);

            var violations = new List<string>();
            int applyBuff = 0, pairedStat2 = 0, lethalCleanse = 0, damageType = 0, dotType = 0, perTick = 0;
            foreach (SkillDefV3 def in defs)
            {
                var blocks = new List<SkillDefPayloadV3>();
                if (def.Payloads != null) blocks.AddRange(def.Payloads);
                if (def.Empower != null && def.Empower.AttackPayload != null) blocks.Add(def.Empower.AttackPayload);
                {
                    for (int i = 0; i < blocks.Count; i++)
                    {
                        SkillDefPayloadV3 p = blocks[i];
                        if (p == null || p.Params == null) continue;
                        if (p.Kind == SkillPayloadKind.ApplyBuff)
                        {
                            applyBuff++;
                            string s2, v2;
                            bool hasS2 = p.Params.TryGetValue("stat2", out s2) && !string.IsNullOrEmpty(s2);
                            bool hasV2 = p.Params.TryGetValue("value2", out v2) && !string.IsNullOrEmpty(v2);
                            if (hasS2 != hasV2) violations.Add("① " + def.SkillId + " 块" + i + " stat2/value2 不成对");
                            if (hasS2) pairedStat2++;
                            string s1raw;
                            if (p.Params.TryGetValue("stat", out s1raw) && SkillBuffVocabulary.AreSameStat(s1raw, s2))
                                violations.Add("①补 " + def.SkillId + " 块" + i + " stat==stat2=" + s1raw);
                            string cleanse;
                            if (p.Params.TryGetValue(DeathWardSaveRules.OnLethalCleanseKey, out cleanse))
                            {
                                lethalCleanse++;
                                bool hasCleanse;
                                SkillCleanseScope scope;
                                if (!DeathWardSaveRules.TryParseCleanse(cleanse, out hasCleanse, out scope))
                                    violations.Add("② " + def.SkillId + " 块" + i + " on_lethal_cleanse=" + cleanse + " 非法");
                            }
                        }
                        if (p.Kind == SkillPayloadKind.Damage || p.Kind == SkillPayloadKind.Dot)
                        {
                            string type;
                            if (p.Params.TryGetValue("type", out type))
                            {
                                if (p.Kind == SkillPayloadKind.Damage) damageType++; else dotType++;
                                SkillDamageType parsed;
                                if (!SkillDamageTypeVocabulary.TryParse(type, out parsed))
                                    violations.Add("③ " + def.SkillId + " 块" + i + " type=" + type + " 不在 10 词表内");
                            }
                        }
                        if (string.Equals(p.Timing, SkillZoneTimingRules.PerTick, StringComparison.Ordinal))
                        {
                            perTick++;
                            if (!SkillZoneTimingRules.IsPerTickKindAllowed(p.Kind))
                                violations.Add("⑤ " + def.SkillId + " 块" + i + " per_tick 用在 " + p.Kind);
                        }
                    }
                }
                if (def.DeliveryParams != null)
                {
                    string rawMode;
                    SkillDestinationMode mode;
                    if (def.DeliveryParams.TryGetValue(SkillDisplacementRules.DestinationModeKey, out rawMode)
                        && SkillDisplacementRules.TryParseDestinationMode(rawMode, out mode)
                        && SkillDisplacementRules.RequiresPlainForcedChannel(mode))
                    {
                        violations.Add("⑦ " + def.SkillId + " destination_mode=" + rawMode);
                    }
                }
            }

            Assert.True(violations.Count == 0, string.Join(" | ", violations.Take(10)));
            // 非空抽样自证（防「库读空了也全过」的空锁）
            Assert.True(applyBuff > 0);
            Assert.True(pairedStat2 > 0);
            Assert.True(lethalCleanse > 0);
            Assert.True(damageType > 0 && dotType > 0);
            Assert.True(perTick > 0);
        }

        [Fact]
        public void Builtin1082_TargetedLintCodes_ZeroHit()
        {
            List<SkillDefV3> defs = LoadBuiltin();
            string[] targeted =
            {
                SkillDefV3Lint.RPayloadRequiredKeyMissing,
                SkillDefV3Lint.RParamValueSymbol,
                SkillDefV3Lint.RPayloadTimingInvalid,
                SkillDefV3Lint.RPlainTeleportForcedChannel,
                // 区域跟随恢复批（zone-follow）：两枚新红码内置 1082 条零命中自证
                SkillDefV3Lint.RSmokeZoneFollowForbidden,
                SkillDefV3Lint.RRemotePointFollowForbidden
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
    }
}
