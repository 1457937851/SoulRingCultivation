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
    /// 28 单第 13 项（C24 残余）+ 第 8 项（C35）：**形态专属键的归属与 lint 视野** xUnit 契约。
    ///
    /// 背景（`98b-recheck-c53ef31.md` C24/C35 节）：
    ///  1. **C24 残余**：`SkillDefV3Lint.CheckDeliveryShapeConsumption` 走
    ///     `SkillParamRules.IsDeliveryKeyConsumedByShape`，而它当时只认 `weapon_scale` + `ProjectileOnlyParamKeys`
    ///     （07 弹道包 8 键）⇒ `DeliveryExclusiveParamKeys` 那 9 个形态专属键写错形态**全无黄**（静默忽略）。
    ///  2. **C35**：形态归属是「名单 + `IsDeliveryKeyAllowed` + `DeliveryKeyOwner`」三份手工同步副本，
    ///     测试只**遍历名单**，新增专属键漏改名单/漏改 switch 都不会红。
    ///
    /// 本文件锁五件事：
    ///  ① C24：9 键逐键判「只有归属形态消费」（函数级）；其它形态写 → lint 黄且文案有人话；
    ///  ② C35 单源化：`DeliveryExclusiveParamKeys` 由 `s_deliveryExclusiveOwners` 一张表推导，
    ///     硬白名单 / 归属 / 软归属 / 消费形态人话四处逐键一致（**双向**：名单有键必四处有、名单外键必不受限）；
    ///  ③ 键数冻结：当前刻意 17 键（新增专属键必须显式改本表 + 语法白名单，防「悄悄多一个没人管」）；
    ///  ④ 反向锁：名单外的语法白名单键（含 `hits`/`count`/位移两键）**不得**被硬白名单拒（只黄不红的历史口径）；
    ///  ⑤ 源码锁：两个判据函数体内不得再出现 `case "键名"` 副本（防有人回头补第二份 switch）。
    /// </summary>
    public sealed class DeliveryExclusiveOwnershipTests
    {
        /// <summary>
        /// 刻意冻结的 17 键（与 docs/参数契约.md §5.6「形态专属键归属与 flag 键族」的归属表同口径；
        /// 该文档仍停在 9 键口径，滞后一项已登记在 C 波 S1 报告挂账里，不属本片改动面）。
        /// melee-qi（2026-12-05）：9 → 13，新增「挥砍释放」的窗口四键（键名单源 SkillSwingLaunchRules，
        /// 本表只引用常量、不另抄键名 —— 与生产代码同一份字面量）。
        /// C 波 S1（2026-12-08）：13 → 14，新增「盾反眩晕」`block_stun`（键名单源 SkillReactiveRules.BlockStunKey）。
        /// 片 4c-1（2026-12-09，Q19 乙/B18）：18 → 17，**摘除** `inverse_target_scale`
        /// （反比缩放整条退役：运行期零消费、写侧不再落种；该键仍在语法白名单里留口让旧定义能编译）。
        /// 片 B6-a（2026-12-09，乙案）：17 → **16**，**摘除** `block_stun`（盾反眩晕改由载荷
        /// `apply_debuff{stun}` 表达，delivery_params 键运行期零消费；循 inverse_target_scale 先例留语法白名单）。
        /// 新增的 `reactive_window` / `hit_timing` 是**跨载体共用**的受击修饰键（instant/projectile/
        /// persistent_zone 都能带）⇒ **非专属**，不进本表、不增冻结数。
        /// legacy 退役批 R4a：12 → **11**，**摘除** `spread_deg`（CSV 3 行改写 + 语法白名单 + 归属表同批真删）。
        /// </summary>
        private static readonly string[] ExpectedExclusiveKeys =
        {
            "trigger_on_enter", "tick_interval", "pattern",
            "splash_radius", "pierce",
            "follow_caster", "drain_per_sec",
            // 片 4a-2（B-2/B16）：zone drain 三键 + toggle 迁移标记键（14 → 18 → 17 → 16）
            "drain_spirit_pct", "drain_hp_pct", "drain_stamina_pct", SkillParamRules.ToggleOriginParamKey
        };

        // ============================================================================================
        // ① C24：9 键逐键判「只有归属形态消费」
        // ============================================================================================

        [Fact]
        public void C24_EveryExclusiveKey_IsConsumedByItsOwnerOnly()
        {
            foreach (string key in SkillParamRules.DeliveryExclusiveParamKeys)
            {
                SkillDelivery owner;
                Assert.True(SkillParamRules.TryGetDeliveryExclusiveOwner(key, out owner), key + " 不在形态归属表里");
                foreach (SkillDelivery delivery in AllDeliveries())
                {
                    bool consumed = SkillParamRules.IsDeliveryKeyConsumedByShape(delivery, key);
                    Assert.Equal(delivery == owner, consumed);
                }
            }
        }

        [Fact]
        public void C24_EachExclusiveKey_OnWrongShape_IsYellowWithHumanText()
        {
            // 每个专属键各写一条错配（C24 验收：9 键逐键至少一条）
            foreach (string key in ExpectedExclusiveKeys)
            {
                SkillDelivery owner;
                Assert.True(SkillParamRules.TryGetDeliveryExclusiveOwner(key, out owner));
                SkillDelivery wrong = WrongShapeFor(owner);

                var def = DefForLint(wrong, key, SampleValueFor(key));
                var issue = SkillDefV3Lint.LintSingle(def).Issues
                    .FirstOrDefault(i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape && i.Message.Contains("只在"));

                Assert.NotNull(issue);
                Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
                Assert.Equal("delivery_params", issue.Field);
                // 消费形态人话与当前形态人话都来自 SkillForgeFieldLabels（禁两处各写一份中文）
                Assert.Contains(SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(owner)), issue.Message);
                Assert.Contains(SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(wrong)), issue.Message);
                Assert.Contains("忽略", issue.Message);
                Assert.Contains("删掉", issue.Suggestion);
                // 消费形态人话单源：与编辑器形态标签逐字一致（C24 扩了 9 键，这条锁一起扩）
                Assert.Equal(SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(owner)),
                    SkillParamRules.DeliveryKeyConsumedShapeLabel(key));
            }
        }

        [Fact]
        public void C24_OnOwningShape_NoYellow()
        {
            // 归属形态上写同一个键不许黄（防「修 C24 改出一片假黄」）
            foreach (string key in ExpectedExclusiveKeys)
            {
                SkillDelivery owner;
                Assert.True(SkillParamRules.TryGetDeliveryExclusiveOwner(key, out owner));
                var def = DefForLint(owner, key, SampleValueFor(key));
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                    i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape && i.Message.Contains("只在"));
            }
        }

        [Fact]
        public void C24_SyntaxLayerStillHardRejects_YellowIsSafetyNet()
        {
            // 口径说明（别误读 C24）：形态专属键在**语法层就是硬拒**的（IsDeliveryKeyAllowed 同一张表），
            // CSV/导入走 TryParseDeliveryParams 时写错形态整条定义直接报错，用不到黄。
            // 黄是**绕过语法的那几条路**的安全网：编辑器切主枚举/手搓 SkillDefV3/模板种子里键与形态不匹配 ——
            // 以前那类定义 lint 全绿、试放时静默失效，现在必黄。
            SkillParamMap map;
            string error;
            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.ChannelHold,
                "duration=4;pattern=linear", out map, out error));
            Assert.Contains("pattern", error);

            // 绕过语法层直接构造（编辑器/模板路径）：lint 黄必须抱下来
            var def = DefForLint(SkillDelivery.ChannelHold, "pattern", "linear");
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape && i.Message.Contains("忽略"));
        }

        // ============================================================================================
        // ② C35 单源化：名单 ↔ 四处判据逐键一致（双向）
        // ============================================================================================

        [Fact]
        public void C35_ListAndAllJudgements_AgreeKeyByKey()
        {
            // 方向 A：名单里的每个键，四处判据必须都认得它
            foreach (string key in SkillParamRules.DeliveryExclusiveParamKeys)
            {
                Assert.Contains(key, SkillParamRules.DeliveryParamKeys); // 语法白名单必须收（否则整键不可写）

                SkillDelivery owner;
                Assert.True(SkillParamRules.TryGetDeliveryExclusiveOwner(key, out owner), key + "：归属表查不到");
                Assert.Equal(owner, SkillParamRules.DeliveryKeyOwner(key));
                Assert.True(SkillParamRules.IsDeliveryKeyAllowed(owner, key), key + "：归属形态本身必须放行");
                Assert.True(SkillParamRules.IsDeliveryKeyConsumedByShape(owner, key), key + "：归属形态必须判消费");
                Assert.Equal(SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(owner)),
                    SkillParamRules.DeliveryKeyConsumedShapeLabel(key));
                Assert.False(string.IsNullOrEmpty(SkillParamRules.DeliveryKeyConsumedShapeLabel(key)), key + "：消费者人话不能为空");
            }

            // 方向 B：名单外的语法白名单键，硬白名单不得拒它、归属必须抛异常（只黄不红的历史口径）
            var exclusive = new HashSet<string>(SkillParamRules.DeliveryExclusiveParamKeys, StringComparer.Ordinal);
            foreach (string key in SkillParamRules.DeliveryParamKeys)
            {
                if (exclusive.Contains(key)) continue;
                foreach (SkillDelivery delivery in AllDeliveries())
                {
                    Assert.True(SkillParamRules.IsDeliveryKeyAllowed(delivery, key),
                        key + " 不在形态专属名单里，硬白名单不该拒它（delivery=" + delivery + "）");
                }
                Assert.Throws<ArgumentOutOfRangeException>(() => SkillParamRules.DeliveryKeyOwner(key));
            }
        }

        [Fact]
        public void SyntaxWhitelist_HasNoDuplicateKeys()
        {
            // 片 4c-1（④b 施工实打实踩到）：退役键收口时手改白名单数组把一行键抄重了 ⇒ 校验层不报错
            //（重复项无害），但 AI 外放包 vocabulary.md 会多出重复行、SkillSchemaExporterTests 才红。
            // 这里前置一条：三张键白名单都不得有重复项（单源表派生出的专属键名单同样）。
            var dupProblems = new List<string>();
            foreach (var pair in new[]
                     {
                         Tuple.Create("DeliveryParamKeys", SkillParamRules.DeliveryParamKeys),
                         Tuple.Create("TargetParamKeys", SkillParamRules.TargetParamKeys),
                         Tuple.Create("PayloadParamKeys", SkillParamRules.PayloadParamKeys),
                         Tuple.Create("DeliveryExclusiveParamKeys", SkillParamRules.DeliveryExclusiveParamKeys)
                     })
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (string key in pair.Item2)
                {
                    if (!seen.Add(key)) dupProblems.Add(pair.Item1 + ":" + key);
                }
            }
            Assert.True(dupProblems.Count == 0, "白名单出现重复键：" + string.Join(", ", dupProblems));
        }

        [Fact]
        public void C35_ExclusiveKeySetIsFrozen()
        {
            // melee-qi：9 → 13（挥砍窗口四键）；C 波 S1：13 → 14（block_stun）；
            // 片 4a-2：14 → 18（drain_spirit_pct / drain_hp_pct / drain_stamina_pct / toggle_origin）；
            // 片 4c-1（Q19 乙）：18 → 17（inverse_target_scale 退役摘除）；
            // 片 B6-a（乙案）：17 → 16（block_stun 退役摘表——眩晕改走载荷 apply_debuff{stun}，
            //   受击新键 reactive_window/hit_timing 跨载体共用，**不算专属**）。
            // 冻结的口径不变：新增专属键必须同时改本表与语法白名单。
            // R4a：12 → 11（摘 spread_deg）
            Assert.Equal(11, SkillParamRules.DeliveryExclusiveParamKeys.Count);
            var actual = new HashSet<string>(SkillParamRules.DeliveryExclusiveParamKeys, StringComparer.Ordinal);
            var expected = new HashSet<string>(ExpectedExclusiveKeys, StringComparer.Ordinal);
            Assert.True(expected.SetEquals(actual),
                "形态专属键集合漂了：多 " + string.Join(",", actual.Except(expected))
                + "；少 " + string.Join(",", expected.Except(actual)));
        }

        // ============================================================================================
        // ③ 源码锁：判据只有一处真源（禁第二份 switch / 第三份白名单）
        // ============================================================================================

        [Fact]
        public void C35_NoSecondSwitchForOwnership_SourceLock()
        {
            string enums = ReadSource("src", "Core", "SkillV2Enums.cs");

            // 单源表只定义一次、恰好 9 条
            Assert.Equal(1, CountOf(enums, "private static readonly DeliveryExclusiveOwner[] s_deliveryExclusiveOwners"));
            Assert.Equal(ExpectedExclusiveKeys.Length, CountOf(enums, "new DeliveryExclusiveOwner("));
            Assert.Equal(1, CountOf(enums, "public static bool TryGetDeliveryExclusiveOwner("));
            Assert.Equal(1, CountOf(enums, "public static readonly IReadOnlyList<string> DeliveryExclusiveParamKeys"));

            // 两个判据函数体内不得再出现 case "键名" 副本（C35 的反向锁）
            foreach (string signature in new[]
                     {
                         "public static bool IsDeliveryKeyAllowed(SkillDelivery delivery, string key)",
                         "public static SkillDelivery DeliveryKeyOwner(string key)",
                         "public static bool IsDeliveryKeyConsumedByShape(SkillDelivery delivery, string key)"
                     })
            {
                string body = MethodBody(enums, signature);
                Assert.DoesNotContain("case \"", body);
                foreach (string key in ExpectedExclusiveKeys)
                {
                    Assert.DoesNotContain("\"" + key + "\"", body);
                }
            }
        }

        [Fact]
        public void C35_LintUsesTheSingleSource_NoOwnWhitelist()
        {
            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            Assert.True(CountOf(lint, "IsDeliveryKeyConsumedByShape(") >= 1, "lint 必须调单源消费判定");
            // C24 红线：lint 不许另建第三份「键→形态」白名单。可验的部分：
            // 这 6 个键在 lint 里没有其它正当用途（若有，说明又有地方把「归属」抄了一份）。
            // `spread_deg` / `splash_radius` 故意不在本表：它们在 lint 另有值域上限（C41）与半径告警用途，
            // 但它们的**形态归属**仍只走单源（上一条 C35_ListAndAllJudgements_AgreeKeyByKey 已逐键锁）。
            // `block_stun`（C 波 S1/C10）同理不在本表：lint 的 `block_stun_over_cap` 要读它的**取值**，
            // 但形态归属仍只走 `IsDeliveryKeyConsumedByShape`（判据本身不认键名）。
            // `inverse_target_scale`（片 4c-1 / Q19 乙已退役）也不在本表：它已不归任何形态，
            // 但仍锁住「lint 不得因为旧键而重建一份归属表」。
            foreach (string key in new[]
                     {
                         "trigger_on_enter", "tick_interval", "pierce",
                         "inverse_target_scale", "follow_caster", "drain_per_sec"
                     })
            {
                Assert.DoesNotContain("\"" + key + "\"", lint);
            }
        }

        [Fact]
        public void C24_Baseline505AndTemplates14_NoExclusiveKeyOnWrongShape()
        {
            // 缺省=旧行为：扩到 9 键后，存量 505 行 CSV 与 14 模板不得出现任何新的
            // 「形态不消费」黄（包括本项扩进来的 9 键家族）。
            var exclusive = new HashSet<string>(SkillParamRules.DeliveryExclusiveParamKeys, StringComparer.Ordinal);
            var offenders = new List<string>();
            foreach (var row in LoadActiveRows())
            {
                var def = SkillDefV3Migrator.FromActiveRowV2(row);
                if (def.DeliveryParams == null) continue;
                foreach (var kv in def.DeliveryParams)
                {
                    if (!exclusive.Contains(kv.Key)) continue;
                    if (SkillParamRules.IsDeliveryKeyConsumedByShape(def.Delivery, kv.Key)) continue;
                    offenders.Add(row.SkillId + ":" + def.Delivery + ":" + kv.Key);
                }
            }
            Assert.True(offenders.Count == 0, "基线 CSV 出现形态不消费的专属键：" + string.Join(", ", offenders));

            var archetypes = SkillDefV3TemplateSeeds.BuildArchetypes();
            Assert.Equal(14, archetypes.Count);
            foreach (var template in archetypes)
            {
                if (template.Definition == null) continue;
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(template.Definition).Issues,
                    i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape && i.Message.Contains("只在"));
            }
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static IEnumerable<SkillDelivery> AllDeliveries()
        {
            return (SkillDelivery[])Enum.GetValues(typeof(SkillDelivery));
        }

        private static SkillDelivery WrongShapeFor(SkillDelivery owner)
        {
            if (owner == SkillDelivery.Projectile) return SkillDelivery.ChannelHold;
            if (owner == SkillDelivery.PersistentZone) return SkillDelivery.Projectile;
            // swing_launch 专属（窗口四键）与 reactive_window 专属（block_stun）都拿 projectile 当错配形态
            return SkillDelivery.Projectile;
        }

        private static string SampleValueFor(string key)
        {
            switch (key)
            {
                case "pattern": return "linear";
                case "splash_radius": return "2";
                case "tick_interval": return "1.5";
                case "drain_per_sec": return "5";
                // 片 4a-2：zone drain 百分比三键（数值）与 toggle 迁移标记键（flag，"1"）
                case "drain_spirit_pct": return "0.6";
                case "drain_hp_pct": return "5";
                case "drain_stamina_pct": return "3";
                case SkillParamRules.ToggleOriginParamKey: return "1";
                default: return "1"; // pierce / trigger_on_enter / follow_caster 均为 0/1 开关
            }
        }

        private static SkillDefV3 DefForLint(SkillDelivery delivery, string key, string value)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_28_EXCLUSIVE",
                WuhunId = "W01",
                Name = "形态专属键归属",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = delivery,
            };
            def.TargetParams["radius"] = "5";
            // 各形态的必需键（只为了让 lint 少报无关红，不影响形态专属键的黄）
            if (delivery == SkillDelivery.Projectile) def.DeliveryParams["speed"] = "25";
            if (delivery == SkillDelivery.ChannelHold) def.DeliveryParams["duration"] = "4";
            if (delivery == SkillDelivery.PersistentZone) def.DeliveryParams["duration"] = "6";
            def.DeliveryParams[key] = value;

            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            def.Payloads.Add(payload);
            return def;
        }

        /// <summary>取方法体（签名行之后到第一个 8 空格缩进的 `}`）。</summary>
        private static string MethodBody(string source, string signature)
        {
            int at = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "找不到方法签名：" + signature);
            int end = source.IndexOf("\n        }", at, StringComparison.Ordinal);
            Assert.True(end > at, "方法体边界定位失败：" + signature);
            return source.Substring(at, end - at);
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            string path = Path.Combine(RepoRoot(), "data", "active_skill_defs.csv");
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(text, "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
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
    }
}
