using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 切片二 · MVP-0（spec-passive-proc-2026-12-15.md §⑪.1 ＋ AC-0 五条；尘拍 2026-12-15「A，黄」）回归锁族：
    ///   AC-0.1=(A) ApplyEventBuffPackage 对 NextAttackPct 槽不再写入（进 skip 名单）——堵现役「事件型 4 秒每击 +18%」白嫖洞；
    ///   AC-0.2 新 lint 黄码 passive_event_next_attack_inactive 诚实提示（提醒不禁存；内置零命中 ⇒ BuiltinYellow 132 不变）；
    ///   AC-0.3 C2 暂锁不撤 / AC-0.4 零数据零换包 / AC-0.5 不动面板行构建。
    /// **可测边界如实声明**：tests 程序集不引用插件程序集 ⇒ AC-0.1 的行为面在宿主类 PassiveRuntime（插件），
    /// 本族用「剥注释 + 方法体提取」源码锁钉住 skip 分支与其位于账本 Apply 之前；Core 侧（lint/文案/内置数据）做行为断言。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class Mvp0EventNextAttackTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts))).Replace("\r\n", "\n");
        }

        private static SkillDefV3 EventPassive(string value = "18")
        {
            var effects = new Dictionary<string, string>(StringComparer.Ordinal);
            if (value != null) effects["next_attack_pct"] = value;
            return new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = "dd_custom_mvp0_probe",
                WuhunId = "W01",
                Name = "事件探针",
                DefVersion = PassiveDefParamRules.ContainerDefVersion,
                PassiveMode = PassiveMode.Event,
                PassiveTrigger = PassiveTrigger.OnBlock,
                PassiveChance = 1f,
                PassiveEffects = effects
            };
        }

        // ---------------- AC-0.1：事件通道 skip NextAttackPct（源码锁） ----------------

        [Fact]
        public void AC0_1_ApplyEventBuffPackage_SkipsNextAttackPct_BeforeLedgerApply()
        {
            string runtime = SourceLockKit.StripComments(Src("src", "PassiveRuntime.cs"));
            string body = SourceLockKit.ExtractMethodBody(runtime, "private static void ApplyEventBuffPackage(");
            // skip 名单成员存在（尘拍 A：不再写入，而非 Charges=1）
            Assert.Contains("if (slot == PassiveSlot.NextAttackPct) continue;", body);
            int skip = body.IndexOf("if (slot == PassiveSlot.NextAttackPct) continue;", StringComparison.Ordinal);
            int apply = body.IndexOf("soul.Ledger.Apply(new StatusRequest", StringComparison.Ordinal);
            Assert.True(skip > 0 && apply > skip, "NextAttackPct 的 skip 必须排在账本 Apply 之前（否则仍会写出 4 秒时长条目）");
            // 对敌槽位结构性跳过仍在（既有锁不回归）
            Assert.Contains("PassiveSlotKeys.IsTargetSide(slot)", body);
            // 禁走 Charges=1 方案（尘拍 B 不采，防顺手实现）
            Assert.DoesNotContain("Charges = 1", body);
        }

        // ---------------- AC-0.2：新黄码（事件型 + next_attack_pct） ----------------

        [Fact]
        public void AC0_2_EventPassive_NextAttackPct_EmitsYellowCode()
        {
            var def = EventPassive("18");
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            var issues = report.Issues.Where(i => i.Code == SkillDefV3Lint.YPassiveEventNextAttackInactive).ToList();
            Assert.Single(issues);
            Assert.Equal(SkillDefLintSeverity.Yellow, issues[0].Severity);
            Assert.Equal("passive_effects.next_attack_pct", issues[0].Field);
            Assert.Contains("暂不生效", issues[0].Message);
            Assert.Contains("proc", issues[0].Message);
            // 黄 = 提醒不禁存：该码本身不拦保存
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YPassiveEventNextAttackInactive
                && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void AC0_2_NonMatchingShapes_DoNotEmit()
        {
            // 常驻/条件模式写 next_attack_pct（如内置 W04_P06a 常驻 18）：不命中（事件通道才是被堵的洞）
            var perm = EventPassive("18");
            perm.PassiveMode = PassiveMode.Permanent;
            perm.PassiveTrigger = PassiveTrigger.None;
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(perm).Issues, i => i.Code == SkillDefV3Lint.YPassiveEventNextAttackInactive);

            var cond = EventPassive("18");
            cond.PassiveMode = PassiveMode.Conditional;
            cond.PassiveTrigger = PassiveTrigger.HpBelow;
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(cond).Issues, i => i.Code == SkillDefV3Lint.YPassiveEventNextAttackInactive);

            // 事件型没写该键：不命中
            var evtNoKey = EventPassive(null);
            evtNoKey.PassiveEffects["damage_pct"] = "10";
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(evtNoKey).Issues, i => i.Code == SkillDefV3Lint.YPassiveEventNextAttackInactive);

            // 事件型写 0：等于没写（值域口径），不命中
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(EventPassive("0")).Issues, i => i.Code == SkillDefV3Lint.YPassiveEventNextAttackInactive);

            // 关态被动整块跳过（D-37 设计保留）：不命中
            var off = EventPassive("18");
            off.Enabled = false;
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(off).Issues, i => i.Code == SkillDefV3Lint.YPassiveEventNextAttackInactive);
        }

        [Fact]
        public void AC0_2_LocalizationKeys_Paired_AndReferenced()
        {
            bool orig = L.UseEnglish;
            try
            {
                L.UseEnglish = false;
                string zhMsg = L.T("forge_passive_event_next_attack_inactive");
                string zhHint = L.T("forge_passive_event_next_attack_inactive_hint");
                L.UseEnglish = true;
                string enMsg = L.T("forge_passive_event_next_attack_inactive");
                string enHint = L.T("forge_passive_event_next_attack_inactive_hint");
                foreach (var pair in new[] { Tuple.Create(zhMsg, enMsg), Tuple.Create(zhHint, enHint) })
                {
                    Assert.False(string.IsNullOrWhiteSpace(pair.Item1));
                    Assert.False(string.IsNullOrWhiteSpace(pair.Item2));
                    Assert.NotEqual(pair.Item1, pair.Item2);
                    Assert.Equal(CountPlaceholder(pair.Item1), CountPlaceholder(pair.Item2));
                }
                Assert.Equal(3, CountPlaceholder(zhMsg));
                Assert.Equal(0, CountPlaceholder(zhHint));
                Assert.NotEqual("forge_passive_event_next_attack_inactive", zhMsg);
                Assert.NotEqual("forge_passive_event_next_attack_inactive_hint", zhHint);
            }
            finally
            {
                L.UseEnglish = orig;
            }

            string lint = Src("src", "Core", "SkillDefV3Lint.cs");
            Assert.Contains("\"forge_passive_event_next_attack_inactive\"", lint);
            Assert.Contains("\"forge_passive_event_next_attack_inactive_hint\"", lint);
        }

        private static int CountPlaceholder(string text)
        {
            int n = 0;
            for (int i = 0; i + 1 < (text ?? "").Length; i++)
            {
                if (text[i] == '{' && text[i + 1] >= '0' && text[i + 1] <= '9') n++;
            }
            return n;
        }

        // ---------------- AC-0.2：内置零命中双源扫描（v4 + passive CSV） ----------------

        [Fact]
        public void AC0_2_BuiltinLibrary_ZeroEventNextAttackPct_BothSources()
        {
            string v4Path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(v4Path);
            Assert.True(loaded.Ok, "内置库载入失败：" + loaded.Error);
            int v4Passive = 0, v4Event = 0, v4Hit = 0;
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def.Kind != SkillDefKind.Passive) continue;
                v4Passive++;
                if (def.PassiveMode != PassiveMode.Event) continue;
                v4Event++;
                if (def.PassiveEffects != null && def.PassiveEffects.ContainsKey("next_attack_pct")) v4Hit++;
            }
            Assert.Equal(984, v4Passive);
            Assert.Equal(0, v4Hit);
            Assert.True(v4Event > 0, "事件型内置被动应存在（扫描口径自证，防全空假绿）");

            string csv = Src("data", "passive_skill_defs.csv");
            string[] lines = csv.Split('\n');
            int csvEvent = 0, csvHit = 0, csvRows = 0, csvNextAtk = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                csvRows++;
                string[] cols = line.Split('|');
                if (cols.Length < 10) continue;
                if (cols[5] == "event") csvEvent++;
                if (cols[9].Contains("next_attack_pct"))
                {
                    csvNextAtk++;
                    if (cols[5] == "event") csvHit++;
                }
            }
            Assert.Equal(504, csvRows);
            Assert.Equal(0, csvHit);
            Assert.Equal(9, csvEvent);
            Assert.Equal(1, csvNextAtk); // 内置唯一带 next_attack_pct 的行 = W04_P06（permanent 18，常驻非事件）
        }

        // ---------------- AC-0.3：C2 暂锁不撤 ----------------

        [Fact]
        public void AC0_3_C2Lock_RemainsIntact()
        {
            Assert.Single(PassiveLockedStatRules.LockedPassiveStatWires);
            Assert.Equal("next_attack_pct", PassiveLockedStatRules.LockedPassiveStatWires[0]);
            Assert.True(PassiveLockedStatRules.IsLockedStatWire("next_attack_pct"));
            // 下拉仍 34（词表 35）——与 ForgeFieldMetaTableTests/ForgeVocabularyTests 互锁
            ForgeFieldMeta meta = ForgeFieldMetaTable.All.First(m => m.Layer == "passive" && m.Field == "effects.stat");
            Assert.Equal(34, meta.EnumValues.Length);
            Assert.Equal(35, ForgeStatVocabulary.PassiveOptions().Count);
        }
    }
}
