using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 被动入池波 · S4（规格 `passive-pool-spec.md` §3 P2 / §5 P4 / §9 S4）：W22 9 条 CSV 被动退役 + 9 条 V3 定义落库。
    ///
    /// 锁面（对应规格 §3.6 / §5.6，以及附录 C 的「一断两留」）：
    ///   ① **数据快照**：内置库里 W22 的 9 条 `type=passive`（被动 504 批后全库被动子集 = 504 条），逐条逐键字面量（id / 名 / slot / mode / trigger /
    ///      def_version=2 / passive_effects 每个值）——防手改漂移，也是「506 → 515」的内容侧证据；
    ///   ② **落库 1:1**：全库 504 条被动的效果键/值与 `data/passive_skill_defs.csv` 旧行**逐字节相等**（M2；
    ///      被动 504 批起遍历域从 9 条扩到 504 条 —— 它是「单条数值漂移」的唯一 xUnit 真网）；
    ///   ③ **一条消费链**：V3 定义 → `PassiveDefRows` → 引擎，与 CSV 旧行在 34 槽上**逐槽相等**（M4）——
    ///      含 `chance` 单位换算、`radius=12` 缺省等价（光环）、`out_of_combat` 事件包；
    ///   ④ **一断两留**：池侧过滤的宿主落点源码锁（只断池；行表 `PassiveRuntime.RegisterDefinitions` 与
    ///      显示目录 `SkillCatalog.CreateFromV2Rows` 一律不许过滤）+ 谓词单消费者锁；
    ///   ⑤ **行表与显示保留**：CSV 504 行一个字节没动（9 条旧行仍在），这是老档被动不静默消失的前提。
    /// </summary>
    public sealed class PassiveW22LandingTests
    {
        private const string PassiveFile = "passive_skill_defs.csv";

        /// <summary>
        /// [2026-12-25 W22_P07a 差异化] 四表 CSV 按红线冻结（仍写 hp_regen）、v3 活源换键的唯一登记：
        /// skill_id → (CSV 旧键 → v3 新键)。**只许这 1 条**（下方断言 Assert.Single）——其余被动键集合仍必须与 CSV 完全一致。
        /// 尘拍板：W22 第 1 档两条被动同属性雷同，保留 W22_P01a（常驻 hp_regen），W22_P07a「同食共暖」改体力回复光环。
        /// </summary>
        private static readonly Dictionary<string, KeyValuePair<string, string>> s_legacyKeySwap =
            new Dictionary<string, KeyValuePair<string, string>>(StringComparer.Ordinal)
            {
                { "W22_P07a", new KeyValuePair<string, string>("hp_regen", "stamina_regen") },
                // [2026-12-25 条件型被动扩充批 · 批 B 旧同档同键修补]
                //   B09_P01a / B22_P01a（档1 stamina_cost_pct 撞键）→ stamina_max（换属性不换分）
                //   B10/B14/B28/S01/S03/S05/S06_P09a（档3 damage_pct 撞键）→ stagger_pct（换属性不换分）
                { "B09_P01a", new KeyValuePair<string, string>("stamina_cost_pct", "stamina_max") },
                { "B22_P01a", new KeyValuePair<string, string>("stamina_cost_pct", "stamina_max") },
                { "B10_P09a", new KeyValuePair<string, string>("damage_pct", "stagger_pct") },
                { "B14_P09a", new KeyValuePair<string, string>("damage_pct", "stagger_pct") },
                { "B28_P09a", new KeyValuePair<string, string>("damage_pct", "stagger_pct") },
                { "S01_P09a", new KeyValuePair<string, string>("damage_pct", "stagger_pct") },
                { "S03_P09a", new KeyValuePair<string, string>("damage_pct", "stagger_pct") },
                { "S05_P09a", new KeyValuePair<string, string>("damage_pct", "stagger_pct") },
                { "S06_P09a", new KeyValuePair<string, string>("damage_pct", "stagger_pct") }
            };

        /// <summary>落库后的 9 条（规格 §5.3 表，顺序 = slot）。</summary>
        private static readonly string[] ExpectedIds =
        {
            "W22_P01a", "W22_P02a", "W22_P03a", "W22_P04a", "W22_P05a",
            "W22_P06a", "W22_P07a", "W22_P08a", "W22_P09a"
        };

        /// <summary>[2026-12-25 条件型被动扩充批] W22 新增 7 条条件被动（candidates.tsv；P10a~P16a，库内序 = 追加序）。</summary>
        private static readonly string[] ExpectedNewIds =
        {
            "W22_P10a", "W22_P11a", "W22_P12a", "W22_P13a",
            "W22_P14a", "W22_P15a", "W22_P16a"
        };

        // ============================================================================================
        // ① 数据快照：9 条的内容一字不差
        // ============================================================================================

        [Fact]
        public void Landing_NinePassives_SnapshotExact()
        {
            List<SkillDefV3> defs = LoadLibrary();
            // 【S 系落库波 2026-12-07】1010 → 1082（+72 条 S 系 Boss 主动技）（+495 条 CSV 被动，全库被动子集 = 504 条）。
            // 本用例的锁定域**只限 W22 的 9 条**（S4 的数据快照）；其余 495 条的内容侧真网是
            // `SkillBaselineRetirementTests.RetiredPassiveIds_AllLandInLibrary_WithSuffixAndDefVersion2`
            // + F2/F5（逐条 lint 零红 / 逐条可编译）+ A 片的 47 项离线字节对账。
            Assert.Equal(1562, defs.Count);

            var allW22 = defs.Where(d => d.Kind == SkillDefKind.Passive && d.WuhunId == "W22").ToList();
            // [规格同步 · 2026-12-25 条件型被动扩充批] W22 新增 7 条条件被动（P10a~P16a）⇒ W22 被动 9 → 16；
            // 全库被动 504 → 984。原 9 条快照原样保留（库内前 9 位），新 7 条在下方另建快照逐条锁。
            Assert.Equal(16, allW22.Count);
            Assert.Equal(984, defs.Count(d => d.Kind == SkillDefKind.Passive));
            Assert.Equal(ExpectedIds, allW22.Take(9).Select(d => d.SkillId).ToArray());
            Assert.Equal(ExpectedNewIds, allW22.Skip(9).Select(d => d.SkillId).ToArray());
            var passives = allW22.Take(9).ToList();

            // 逐条字面量（名 / slot / mode / trigger / effects 每个值）+ 身份与容器口径。
            // [规格同步 · 2026-12-24 槽位重排] W22_P07a/P08a/P09a 原 7/8/9 档 → 1/2/3 档（第 2 轮尘拍「保序映射」：
            // 原 7 档→1、8→2、9→3；被动只许住 1~6 档；重排来源 .scratch/surplus-spend/reslot-draft.tsv，其余 6 条 slot 未动）。
            // [规格同步 · 2026-12-25 组合拳批] 9 条 W22 被动的效果值按 Step2 放大（吃盈余）逐条同步：
            //   hp_regen 2→7.44 / carry_weight 30→102.06 + stamina_cost_pct -4→-13.608 / spirit_regen 1.5→6.252 /
            //   hp_max_pct 6→12.138 + stamina_max 20→40.46 / res_all_pct 5→12.935 / hp_regen 3→14.229 /
            //   hp_regen 1→9.902 / spirit_regen 0.8→8.286 / phys_res_pct 4→25.9。
            // [规格同步 · 2026-12-25 W22_P07a 差异化] 第 1 档两条被动同属性（W22_P01a 常驻 hp_regen / W22_P07a 光环 hp_regen）
            // 去雷同：保留「食髓知味」，W22_P07a「同食共暖」改**体力回复光环** hp_regen 9.902 → stamina_regen **10.593**
            // （换属性不换分：P2 三段累进反解，耗分 19.6864 → 19.686、余额 1.0018 → 1.0022，仅 3 位小数舍入差 0.0004；display_desc 同改）。
            var expected = new[]
            {
                new { Id = "W22_P01a", Name = "食髓知味", Slot = 1, Mode = PassiveMode.Permanent, Trigger = PassiveTrigger.None, Effects = new[] { "hp_regen=7.44" } },
                new { Id = "W22_P02a", Name = "灵材辨识", Slot = 2, Mode = PassiveMode.Permanent, Trigger = PassiveTrigger.None, Effects = new[] { "carry_weight=102.06", "stamina_cost_pct=-13.608" } },
                new { Id = "W22_P03a", Name = "魂食回涌", Slot = 3, Mode = PassiveMode.Permanent, Trigger = PassiveTrigger.None, Effects = new[] { "spirit_regen=6.252" } },
                new { Id = "W22_P04a", Name = "鼎沸体魄", Slot = 4, Mode = PassiveMode.Permanent, Trigger = PassiveTrigger.None, Effects = new[] { "hp_max_pct=12.138", "stamina_max=40.46" } },
                new { Id = "W22_P05a", Name = "五味调和", Slot = 5, Mode = PassiveMode.Permanent, Trigger = PassiveTrigger.None, Effects = new[] { "res_all_pct=12.935" } },
                new { Id = "W22_P06a", Name = "余香未散", Slot = 6, Mode = PassiveMode.Conditional, Trigger = PassiveTrigger.OutOfCombat, Effects = new[] { "hp_regen=14.229" } },
                new { Id = "W22_P07a", Name = "同食共暖", Slot = 1, Mode = PassiveMode.Aura, Trigger = PassiveTrigger.AllyAura, Effects = new[] { "stamina_regen=10.593" } },
                new { Id = "W22_P08a", Name = "鼎息相通", Slot = 2, Mode = PassiveMode.Aura, Trigger = PassiveTrigger.AllyAura, Effects = new[] { "spirit_regen=8.286" } },
                new { Id = "W22_P09a", Name = "分甘同味", Slot = 3, Mode = PassiveMode.Aura, Trigger = PassiveTrigger.AllyAura, Effects = new[] { "phys_res_pct=25.9" } }
            };
            Assert.Equal(expected.Length, passives.Count);
            for (int i = 0; i < expected.Length; i++)
            {
                SkillDefV3 def = passives[i];
                string label = "第 " + (i + 1) + " 条（" + expected[i].Id + "）";
                Assert.Equal(expected[i].Id, def.SkillId);
                Assert.Equal(expected[i].Name, def.Name);
                Assert.Equal(expected[i].Slot, def.Slot);
                Assert.Equal(expected[i].Mode, def.PassiveMode);
                Assert.Equal(expected[i].Trigger, def.PassiveTrigger);
                Assert.Equal("W22", def.WuhunId);
                Assert.True(def.Enabled, label + " 必须 enabled");

                // S1 硬约束：写了 passive_effects ⇒ def_version 必须 ≥ 2（否则 lint 红 passive_def_version_too_low）。
                // 片 4a-2 搬库后随包库全量抬到 def_version=4（迁移器 TargetDefVersion）⇒ 这里锁**下限**
                // （意图就是「不得低于容器版本」，字面等于 2 的旧断言会与迁移互斥）。
                Assert.True(def.DefVersion >= PassiveDefParamRules.ContainerDefVersion,
                    label + " 的 def_version = " + def.DefVersion + "，低于容器版本 " + PassiveDefParamRules.ContainerDefVersion);
                // 状态型 trigger 不写顶层 icd（否则黄码 passive_icd_trigger_unsupported）；chance 缺省 100%
                Assert.Equal(0f, def.PassiveIcd);
                Assert.Equal(1f, def.PassiveChance);
                // W22 9 行的 condition 只有 radius=12（引擎缺省等价）⇒ 容器不写；scope_tag 9 行全空
                Assert.NotNull(def.PassiveCondition);
                Assert.Empty(def.PassiveCondition);
                Assert.Equal("", def.ScopeTag ?? "");
                // 非必定、随机池（与 CSV 行同口径：fixed_ring=0 / acquire_mode=random）
                Assert.Equal(SkillDefAcquireMode.Random, def.AcquireMode);
                Assert.Equal(0, def.FixedRing);

                Assert.NotNull(def.PassiveEffects);
                Assert.Equal(expected[i].Effects.Length, def.PassiveEffects.Count);
                for (int k = 0; k < expected[i].Effects.Length; k++)
                {
                    int eq = expected[i].Effects[k].IndexOf('=');
                    string key = expected[i].Effects[k].Substring(0, eq);
                    string want = expected[i].Effects[k].Substring(eq + 1);
                    Assert.True(def.PassiveEffects.ContainsKey(key), label + " 缺效果键 " + key);
                    Assert.Equal(want, def.PassiveEffects[key]);
                }
            }

            // [新增快照 · 2026-12-25 条件型被动扩充批] W22 新增 7 条条件被动（v4-only；逐条字面量锁）
            var expectedNew = new[]
            {
                new { Id = "W22_P10a", Name = "灵鼎闪身", Slot = 1, Mode = PassiveMode.Event, Trigger = PassiveTrigger.OnDodge, Key = "attack_speed_pct", Val = "33.75", HpPct = (string)null },
                new { Id = "W22_P11a", Name = "灵鼎影刺", Slot = 2, Mode = PassiveMode.Conditional, Trigger = PassiveTrigger.Backstab, Key = "crit_chance_pct", Val = "29.031", HpPct = (string)null },
                new { Id = "W22_P12a", Name = "灵鼎格挡", Slot = 2, Mode = PassiveMode.Event, Trigger = PassiveTrigger.OnBlock, Key = "armor_pct", Val = "57.608", HpPct = (string)null },
                new { Id = "W22_P13a", Name = "灵鼎猎杀", Slot = 3, Mode = PassiveMode.Event, Trigger = PassiveTrigger.OnKill, Key = "damage_pct", Val = "26.573", HpPct = (string)null },
                new { Id = "W22_P14a", Name = "灵鼎血勇", Slot = 4, Mode = PassiveMode.Conditional, Trigger = PassiveTrigger.HpBelow, Key = "lifesteal_pct", Val = "20.196", HpPct = "50" },
                new { Id = "W22_P15a", Name = "灵鼎砺骨", Slot = 5, Mode = PassiveMode.Event, Trigger = PassiveTrigger.OnHitTaken, Key = "phys_res_pct", Val = "33.724", HpPct = (string)null },
                new { Id = "W22_P16a", Name = "灵鼎附势", Slot = 5, Mode = PassiveMode.Event, Trigger = PassiveTrigger.OnHit, Key = "spirit_regen", Val = "11.414", HpPct = (string)null }
            };
            Assert.Equal(expectedNew.Length, allW22.Count - 9);
            for (int i = 0; i < expectedNew.Length; i++)
            {
                SkillDefV3 def = allW22[9 + i];
                Assert.Equal(expectedNew[i].Id, def.SkillId);
                Assert.Equal(expectedNew[i].Name, def.Name);
                Assert.Equal(expectedNew[i].Slot, def.Slot);
                Assert.Equal(expectedNew[i].Mode, def.PassiveMode);
                Assert.Equal(expectedNew[i].Trigger, def.PassiveTrigger);
                Assert.Equal("W22", def.WuhunId);
                Assert.Equal(1f, def.PassiveChance);
                Assert.Equal("", def.ScopeTag ?? "");
                Assert.Single(def.PassiveEffects);
                Assert.True(def.PassiveEffects.ContainsKey(expectedNew[i].Key), def.SkillId + " 缺效果键 " + expectedNew[i].Key);
                Assert.Equal(expectedNew[i].Val, def.PassiveEffects[expectedNew[i].Key]);
                if (expectedNew[i].HpPct == null) Assert.Empty(def.PassiveCondition);
                else Assert.Equal(expectedNew[i].HpPct, def.PassiveCondition["hp_pct"]);
            }
        }

        // ============================================================================================
        // ② 落库 1:1：效果值/描述与 CSV 旧行逐字节相等 + 行表未动（一断两留的「留」面）
        // ============================================================================================

        [Fact]
        public void Landing_EffectValuesByteEqualCsv_AndCsvRowsIntact()
        {
            List<PassiveSkillRowV2> csvRows = LoadPassiveCsv();
            Assert.Equal(504, csvRows.Count);   // 数据表零改动（不物理删行 ⇒ 四表指纹/Gate c 不变）

            var byId = csvRows.ToDictionary(r => r.SkillId, r => r, StringComparer.Ordinal);
            List<SkillDefV3> defs = LoadLibrary();

            // 【被动 504 批 B 片 2026-12-07】遍历域从 W22 9 条扩到**全库 504 条被动**：本用例的判据（效果键值逐字节、
            // 身份字段、condition 取值）对 495 条新被动同样成立且更有价值——它是「单条数值漂移」的唯一 xUnit 真网
            // （实测变异：把 W01_P01a 的 damage_pct 6→7，其余门全绿，只有本用例红）。
            int checkedCount = 0, v4OnlyCount = 0;
            foreach (SkillDefV3 def in defs.Where(d => d.Kind == SkillDefKind.Passive))
            {
                string oldId = def.SkillId.Substring(0, def.SkillId.Length - 1);   // 去 `a` 后缀 = CSV 旧行 id
                PassiveSkillRowV2 row;
                if (!byId.TryGetValue(oldId, out row))
                {
                    // [规格同步 · 2026-12-25 条件型被动扩充批] v4-only 被动（四表 CSV 红线冻结、无旧行）＝ 新增 480 条条件被动。
                    // 仅对「CSV 无旧行」放行（不放宽 504 条有旧行者的 1:1/放大判据）；仍要求翻译层可建行。
                    v4OnlyCount++;
                    PassiveSkillRowV2 ownRow;
                    string ownError;
                    Assert.True(PassiveDefRows.TryBuild(def, out ownRow, out ownError), def.SkillId + " v4-only 被动翻译失败：" + ownError);
                    Assert.Equal(def.PassiveEffects.Count, ownRow.Effects.Count);
                    continue;
                }
                checkedCount++;

                // 身份
                Assert.Equal(def.Name, row.NameBase);
                // [规格同步 · 2026-12-24 槽位重排] 旧不变量「v3 被动 def.Slot == 四表 CSV 的 slot 列」随重排作废：
                // CSV 是冻结快照（刻意不动），v3 是被重排的活源。改为锁两条新口径：
                //   ① 被动只许住 1~6 档（真身槽 7 禁占，尘拍板 v2.1）；② CSV 行槽位列仍合法（1~9，未被顺手改坏）。
                Assert.True(def.Slot >= 1 && def.Slot <= 6, def.SkillId + " 被动 slot 必须落在 1~6：实得 " + def.Slot);
                Assert.True(row.Slot >= 1 && row.Slot <= 9, "CSV 槽位列越界：" + oldId + " = " + row.Slot);
                Assert.Equal(def.PassiveMode, row.Mode);
                Assert.Equal(def.PassiveTrigger, row.Trigger);
                // scope_tag：V3 与 CSV 同源（空 ↔ 省键都归一成 ""）；W22 那 9 条 CSV 与 V3 都是空。
                Assert.Equal(PassiveScopeTags.Normalize(row.ScopeTag), PassiveScopeTags.Normalize(def.ScopeTag));
                if (def.WuhunId == "W22") Assert.Equal("", row.ScopeTag ?? "");

                // 效果：键集合相同（唯一登记换键：W22_P07a hp_regen→stamina_regen）+ 新值按组合拳放大口径同步。
                // [规格同步 · 2026-12-25 组合拳批] 原「每个值逐字节 == CSV 旧行」口径随数据翻面（四表 CSV 按红线冻结，
                // v3 活源被放大）⇒ 新锁：键集合相同；每个键的新值 != CSV 旧值且 |新值| > |旧值|（只放大不缩小）；
                // 全库 504 行 / 695 键 100% 命中（组合拳被动批改 504 行 695 键、全为放大）。
                var csvKeys = new HashSet<string>(row.Effects.Keys, StringComparer.Ordinal);
                Assert.Equal(csvKeys.Count, def.PassiveEffects.Count);
                KeyValuePair<string, string> swap;
                bool keySwapped = s_legacyKeySwap.TryGetValue(def.SkillId, out swap);
                foreach (string csvKey in csvKeys)
                {
                    // 换键登记只改键名（键数不变）：非同槽换键的键仍按「新值 != 旧值且 |新| > |旧|」放大口径校验；
                    // 换键本身按「换属性不换分」反解（数值可大可小 ⇒ 不套放大判据，耗分守恒由 integral/计价锁兜底）。
                    bool keyIsSwapped = keySwapped && string.Equals(csvKey, swap.Key, StringComparison.Ordinal);
                    string key = keyIsSwapped ? swap.Value : csvKey;
                    Assert.True(def.PassiveEffects.ContainsKey(key), def.SkillId + " 缺 CSV 里的效果键 " + key);
                    string oldRaw = row.Effects.GetRaw(csvKey);
                    string newRaw = def.PassiveEffects[key];
                    Assert.NotEqual(oldRaw, newRaw);
                    float oldV, newV;
                    Assert.True(SkillParamSyntax.TryParseNumber(oldRaw, out oldV), def.SkillId + "." + key + " 旧值不可解析：" + oldRaw);
                    Assert.True(SkillParamSyntax.TryParseNumber(newRaw, out newV), def.SkillId + "." + key + " 新值不可解析：" + newRaw);
                    if (!keyIsSwapped)
                    {
                        Assert.True(Math.Abs(newV) > Math.Abs(oldV),
                            def.SkillId + "." + key + " 新值未放大：旧 " + oldRaw + " → 新 " + newRaw);
                    }
                }

                // condition：CSV 与 V3 逐键同值（W22 那 9 条是「CSV 写 radius=12、V3 省键」，靠引擎缺省值等价；
                // 其余 495 条是「CSV 写什么 V3 就写什么」，含 radius=10/11/13/14 与 duration/hp_pct）。
                // 引擎缺省口径：chance 100 / duration 0 / icd 0 / radius：事件包 0、光环 12（PassiveEngine:1078-1082/1123）。
                PassiveSkillRowV2 v3Row;
                string error;
                Assert.True(PassiveDefRows.TryBuild(def, out v3Row, out error), def.SkillId + " 翻译失败：" + error);
                Assert.Equal(row.Condition.GetFloat("chance", 100f), v3Row.Condition.GetFloat("chance", 100f));
                Assert.Equal(100f, v3Row.Condition.GetFloat("chance", 100f));
                Assert.Equal(row.Condition.GetFloat("duration", 0f), v3Row.Condition.GetFloat("duration", 0f));
                Assert.Equal(row.Condition.GetFloat("icd", 0f), v3Row.Condition.GetFloat("icd", 0f));
                // radius：两侧取「各自缺省 12」后必须相等（W22 = 显式 12 vs 省键；其余 = 显式 12/10/11/13/14 双侧同值）
                Assert.Equal(row.Condition.GetFloat("radius", PassiveEngineRules.DefaultAuraRadius),
                    v3Row.Condition.GetFloat("radius", PassiveEngineRules.DefaultAuraRadius));
                if (def.WuhunId == "W22")
                    Assert.Equal(PassiveEngineRules.DefaultAuraRadius,
                        row.Condition.GetFloat("radius", PassiveEngineRules.DefaultAuraRadius));
            }
            Assert.Equal(504, checkedCount);   // CSV 有旧行的 504 条仍逐条过检（空集/漏收会在这里红）
            Assert.Equal(480, v4OnlyCount);    // v4-only 新增条件被动 480 条（无 CSV 旧行，走翻译层可建行校验）
            Assert.Equal(10, s_legacyKeySwap.Count);   // 换键登记**只许这 10 条**（W22_P07a + 批 B 的 9 处旧同档同键修补；禁泛化成白名单）
            SkillDefV3 w22p07 = defs.First(d => d.SkillId == "W22_P07a");
            Assert.Equal("stamina_regen", w22p07.PassiveEffects.Keys.Single());
            Assert.False(w22p07.PassiveEffects.ContainsKey("hp_regen"));
        }

        // ============================================================================================
        // ③ 一条消费链铁律：V3 行 vs CSV 行，34 槽逐槽相等（M4）
        // ============================================================================================

        [Fact]
        public void Landing_EngineEquivalence_V3VersusCsv_AllThirtyFourSlots()
        {
            List<PassiveSkillRowV2> csvRows = LoadPassiveCsv();
            var byId = csvRows.ToDictionary(r => r.SkillId, r => r, StringComparer.Ordinal);
            List<SkillDefV3> allW22 = LoadLibrary().Where(d => d.Kind == SkillDefKind.Passive && d.WuhunId == "W22").ToList();
            Assert.Equal(16, allW22.Count);
            // 本用例口径 = CSV 有旧行的原 9 条（新 7 条是 v4-only，无 CSV 行可对照，归快照锁与 Landing_EffectValuesByteEqualCsv）
            List<SkillDefV3> defs = allW22.Where(d => ExpectedIds.Contains(d.SkillId)).ToList();
            Assert.Equal(9, defs.Count);

            var ctx = new PassiveContext
            {
                SoulId = "W22",
                IsOutOfCombat = true,          // P06 走脱战事件包
                HasFriendlyAlliesInAura = true // P07-P09 走光环包
            };

            foreach (SkillDefV3 def in defs)
            {
                string oldId = def.SkillId.Substring(0, def.SkillId.Length - 1);
                PassiveSkillRowV2 csvRow = byId[oldId];
                PassiveSkillRowV2 v3Row;
                string error;
                Assert.True(PassiveDefRows.TryBuild(def, out v3Row, out error), def.SkillId + " 翻译失败：" + error);

                // 引擎输入面（翻译层字段搬运）口径同步：
                // [规格同步 · 2026-12-25 组合拳批] CSV 旧行按红线冻结，v3 行带组合拳新值 ⇒ 「两行 Effects.Raw 逐字节相等」作废；
                // 改为锁「翻译层零失真」：v3Row.Effects 的键集/逐键原值 == def.PassiveEffects（新值），
                // Mode/Trigger 仍与 CSV 行逐项相等，下方引擎段改为锁「两路输出已按新值分叉」（证明新值真到了引擎）。
                var defKeys = new HashSet<string>(def.PassiveEffects.Keys, StringComparer.Ordinal);
                Assert.Equal(csvRow.Effects.Count, v3Row.Effects.Count);
                Assert.Equal(defKeys.Count, v3Row.Effects.Count);
                foreach (string key in defKeys)
                {
                    Assert.True(v3Row.Effects.Has(key), def.SkillId + " 翻译层丢了效果键 " + key);
                    Assert.Equal(def.PassiveEffects[key], v3Row.Effects.GetRaw(key));
                }
                Assert.Equal(csvRow.Mode, v3Row.Mode);
                Assert.Equal(csvRow.Trigger, v3Row.Trigger);
                Assert.Equal(csvRow.Mode, def.PassiveMode);
                Assert.Equal(csvRow.Trigger, def.PassiveTrigger);
                Assert.Equal(csvRow.Condition.GetFloat("chance", 100f), v3Row.Condition.GetFloat("chance", 100f)); // 100 vs 100（CSV 无 chance 列 ⇒ 缺省 100）
                Assert.Equal(PassiveScopeTags.Normalize(csvRow.ScopeTag), v3Row.ScopeTag);

                var fromCsv = new[] { new PassiveSkillEntry(csvRow, 10f, 1) };
                var fromV3 = new[] { new PassiveSkillEntry(v3Row, 10f, 1) };

                switch (csvRow.Trigger)
                {
                    case PassiveTrigger.None:
                    case PassiveTrigger.OutOfCombat:
                    {
                        // permanent 走常驻汇总；out_of_combat 走脱战事件包（同一条 Build → 34 槽）
                        PassiveAggregateResult a = csvRow.Trigger == PassiveTrigger.None
                            ? PassiveEngine.Compute(fromCsv, ctx)
                            : PassiveEngine.EvaluateOutOfCombat(fromCsv, ctx).Effects;
                        PassiveAggregateResult b = csvRow.Trigger == PassiveTrigger.None
                            ? PassiveEngine.Compute(fromV3, ctx)
                            : PassiveEngine.EvaluateOutOfCombat(fromV3, ctx).Effects;
                        // [规格同步 · 2026-12-25 组合拳批] CSV 旧值 vs V3 新值 ⇒ 引擎结果必须已分叉（证明新值进了引擎）
                        AssertSlotsDiverge(a, b, def.SkillId + "（" + csvRow.Trigger + "）");
                        break;
                    }
                    case PassiveTrigger.AllyAura:
                    {
                        PassiveEventResult a = PassiveEngine.EvaluateAllyAura(fromCsv, ctx);
                        PassiveEventResult b = PassiveEngine.EvaluateAllyAura(fromV3, ctx);
                        Assert.True(a.Triggered && b.Triggered, def.SkillId + " 光环未触发，等价断言会变成空话");
                        // radius=12 缺省等价：CSV 显式写 radius=12、V3 不写容器 ⇒ 两边必须都是 12
                        Assert.Equal(PassiveEngineRules.DefaultAuraRadius, a.Radius);
                        Assert.Equal(a.Radius, b.Radius);
                        // [规格同步 · 2026-12-25 组合拳批] 同上：两路输出按新旧值分叉
                        AssertSlotsDiverge(a.Effects, b.Effects, def.SkillId + "（光环）");
                        break;
                    }
                    default:
                        Assert.Fail(def.SkillId + " 的 trigger 不在本片 9 条的范围内：" + csvRow.Trigger);
                        break;
                }
            }
        }

        private static void AssertSlotsEqual(PassiveAggregateResult a, PassiveAggregateResult b, string label)
        {
            for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
            {
                Assert.Equal(a.Get((PassiveSlot)i), b.Get((PassiveSlot)i));
            }
            Assert.Equal(a.AppliedResistCapPct, b.AppliedResistCapPct);
        }

        /// <summary>
        /// [规格同步 · 2026-12-25 组合拳批] 替代原 AssertSlotsEqual：CSV 旧行（冻结旧值）与 V3 行（组合拳新值）
        /// 走同一引擎后**必须**在至少一个槽上分叉（差异方向不再逐个断言——槽位映射公式属引擎面，
        /// 值是否放大已由上方 |新|&gt;|旧| 与快照锁死）。若哪天两路又完全相等，说明新值没进引擎（假绿拦截）。
        /// </summary>
        private static void AssertSlotsDiverge(PassiveAggregateResult a, PassiveAggregateResult b, string label)
        {
            bool diff = Math.Abs(a.AppliedResistCapPct - b.AppliedResistCapPct) > 1e-6f;
            for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
            {
                if (Math.Abs(a.Get((PassiveSlot)i) - b.Get((PassiveSlot)i)) > 1e-6f) { diff = true; break; }
            }
            Assert.True(diff, label + "：CSV 旧值与 V3 新值经引擎输出完全一致（组合拳新值未生效？）");
        }

        // ============================================================================================
        // ③b 入池链端到端：真实内置库 1010 条 → SkillCustomGrantRegistry.Build（S2 通道）
        // ============================================================================================

        [Fact]
        public void Landing_RealLibraryThroughPoolBuild_NinePassivesAccepted()
        {
            // 离线唯一能跑到“落池门”的地方：F2/F3 只跑 lint，入池门（lint 红 ⇒ 拒收 /
            // 效果型被动走 PassiveRows+PassiveEntries / 不进 Entries）在 SkillCustomGrantRegistry.Build。
            List<SkillDefV3> defs = LoadLibrary();
            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(defs);

            // [规格同步 · 2026-12-25 条件型被动扩充批] 被动 504 → 984（+480）全部被收下。
            Assert.Equal(984, built.PassiveRows.Count);
            Assert.Equal(984, built.PassiveEntries.Count);
            // W22 的 9 条原被动 + 7 条新增条件被动（P10a~P16a）仍在接受面。
            Assert.Equal(ExpectedIds.Concat(ExpectedNewIds).ToArray(),
                built.PassiveEntries.Select(e => e.SkillId).Where(x => x.StartsWith("W22_P", StringComparison.Ordinal)).OrderBy(x => x, StringComparer.Ordinal).ToArray());
            Assert.DoesNotContain(built.Diagnostics, d => d.Contains("W22_P") && !d.Contains("W22_A"));

            // 被动**不得**混进主动条目集（那个集合会填宿主 s_customSkillIds ⇒ 假告警三处）
            // 【被动 504 批 2026-12-07】被动 id 账从「W22 那 9 条」扩到**全部 504 条**（原本只查 9 条会漏掉 495 条的混入风险）
            var passiveIds = new HashSet<string>(built.PassiveEntries.Select(e => e.SkillId), StringComparer.Ordinal);
            Assert.Equal(984, passiveIds.Count);
            Assert.DoesNotContain(built.Entries, e => passiveIds.Contains(e.SkillId));
            Assert.DoesNotContain(built.Plans, r => passiveIds.Contains(r.SkillId));

            // 主动面零变化：1010 − 504 = 506 条全进（与被动 504 批落库前的 506 条逐位一致）
            Assert.Equal(578, built.Entries.Count);
            Assert.Equal(578, built.Plans.Count);
            Assert.Equal(0, built.SkippedCount);
            Assert.Empty(built.Diagnostics);
        }

        // ============================================================================================
        // ④ 一断两留：池侧过滤的宿主落点源码锁 + 谓词单消费者锁
        // ============================================================================================

        [Fact]
        public void PoolSideFilter_LockedInHost()
        {
            string host = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            string ensureBody = SourceLockKit.ExtractMethodBody(host, "public static void EnsureLoaded()");

            // ① 池装配循环里按「被动 + 退役 id」跳过（判据单源，不写第二份清单）
            Assert.Contains("SkillBaselineRetirementRules.IsRetiredPassiveSkill(cd.SkillId)", ensureBody);
            Assert.Contains("string.Equals(cd.Type, SkillIdFormat.TypePassive, StringComparison.Ordinal)", ensureBody);
            int poolClear = ensureBody.IndexOf("Pool.Clear();", StringComparison.Ordinal);
            int filterAt = ensureBody.IndexOf("IsRetiredPassiveSkill(", StringComparison.Ordinal);
            Assert.True(poolClear >= 0 && filterAt > poolClear,
                "被动退役过滤必须落在 Pool 装配（Pool.Clear 之后），实际 poolClear=" + poolClear + " filterAt=" + filterAt);

            // ② 行表必须留（老档已学 CSV 被动靠它解析；过滤 = 被动静默消失）
            Assert.Contains("PassiveRuntime.RegisterDefinitions(passiveRows);", ensureBody);
            // ③ 显示目录必须留（角色页名称/描述/Resolve 回查）
            Assert.Contains("Catalog = SkillCatalog.CreateFromV2Rows(activeRows, passiveRows", ensureBody);
            // ④ 任何一处都不许出现「按行批量过滤被动」的变体（那是 504 批的事，本片不做）
            Assert.DoesNotContain("FilterRetiredPassiveRows(passiveRows", host);
            Assert.DoesNotContain("IsRetiredPassiveSkill(passiveRow", host);
            Assert.DoesNotContain("IsRetiredPassiveSkill(row.SkillId)", host);
        }

        [Fact]
        public void PoolSidePredicate_HasSingleHostConsumer()
        {
            // 判据单源：`IsRetiredPassiveSkill(` 只允许出现在定义文件 + SkillSystem 各一处（禁第二套清单/第二处过滤）。
            var consumers = new List<string>();
            foreach (string path in SourceFiles())
            {
                string code = SourceLockKit.StripComments(File.ReadAllText(path));
                if (code.IndexOf("IsRetiredPassiveSkill(", StringComparison.Ordinal) < 0) continue;
                consumers.Add(RelPath(path));
            }
            consumers.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "src/Core/SkillBaselineRetirementRules.cs", "src/SkillSystem.cs" }, consumers.ToArray());

            // 定义文件内部：谓词 1 处声明 + 纯函数 1 处调用（不多不少）。
            string rules = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillBaselineRetirementRules.cs"));
            Assert.Equal(2, CountOf(rules, "IsRetiredPassiveSkill("));
            // 宿主内部：恰好 1 处消费。
            string host = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            Assert.Equal(1, CountOf(host, "IsRetiredPassiveSkill("));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static List<SkillDefV3> LoadLibrary()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            return new List<SkillDefV3>(result.Defs);
        }

        private static List<PassiveSkillRowV2> LoadPassiveCsv()
        {
            string path = Path.Combine(RepoRoot(), "data", PassiveFile);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            List<PassiveSkillRowV2> rows = SkillCsvV2Parser.ParsePassiveCsv(text, PassiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path);
        }

        private static IEnumerable<string> SourceFiles()
        {
            string root = Path.Combine(RepoRoot(), "src");
            Assert.True(Directory.Exists(root), "找不到源码目录：" + root);
            return Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories);
        }

        private static string RelPath(string full)
        {
            string root = RepoRoot() + Path.DirectorySeparatorChar;
            return full.StartsWith(root, StringComparison.Ordinal)
                ? full.Substring(root.Length).Replace('\\', '/')
                : full.Replace('\\', '/');
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                int i = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (i < 0) return count;
                count++;
                at = i + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
