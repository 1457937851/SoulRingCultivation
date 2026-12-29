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
    /// 28 单（收口片 C34 / C36 / C41）：**投送参数的形态归属与值域上限** xUnit 契约。
    ///
    /// 背景（`98b-recheck-c53ef31.md` + `28-retro-closeout-expansion.md` 第 7/9/12 项 + F3 方案 A 裁决）：
    ///  1. **C34**：`destination_mode` / `distance_mode` 在 `IsDeliveryKeyAllowed` 里恒 true（落 `default`），
    ///     `IsDeliveryKeyConsumedByShape` 也不含 ⇒ 写成 projectile 的 `destination_mode=to_caster` 永远不生效且无人告知。
    ///  2. **C36**：`hits` / `count` 属共享数值集，形态错配零提示。F3 实测后裁决：
    ///     `count` 的判据落 **`special_handler` 维度**（读 count 的钩子单源 `IsDeliveryCountConsumedBy`，
    ///     本文件不抄名单），
    ///     落种侧一并改保留键（通用引导不落）；`hits` 只有 `multi_hit` 读（`DdPrimitiveMultiHit._subHits`）。
    ///  3. **C41**：`spread_deg` 修前只走 `CheckPositive` ⇒ 可以写 3600°，对照 07 各键都有上限常量。
    ///
    /// 本文件锁六件事：
    ///  ① C34 位移两键：只有 `dash_move` 消费（函数级 + lint 黄），且**只黄不红**（历史定义不因新校验静默消失）；
    ///  ② C36 `hits`：只有 `multi_hit` 消费，其它形态写 → 黄（文案「多段命中」）；
    ///  ③ C36 `count`：`channel_hold` + 不读 count 的钩子（或无钩子）→ 黄（键在、没人读）；
    ///     配读 count 的钩子（名单见 `IsDeliveryCountConsumedBy`）→ 绿；其它形态不判；
    ///  ④ C36 落种：新建 `channel_hold` 不落 `count`，改按保留键处置，且与 lint 判据同源（源码锁）；
    ///  ⑤ C41：`spread_deg` 上限锁（原 `MaxSpreadDeg` 180°）——R4a 键真删后翻面为「键不在白名单 + 写了必红」负锁；
    ///  ⑥ 基线零变化：505 行 CSV + 14 模板不因新黄/新红翻面。
    /// </summary>
    public sealed class SkillDeliveryShapeAttributionTests
    {
        private const string ActiveFile = "active_skill_defs.csv";

        // ============================================================================================
        // ① C34：08 位移语义两键只被 dash_move 消费
        // ============================================================================================

        [Fact]
        public void C34_DisplacementKeys_ConsumedOnlyByDashMove()
        {
            string[] keys = { SkillDisplacementRules.DistanceModeKey, SkillDisplacementRules.DestinationModeKey };
            foreach (string key in keys)
            {
                Assert.True(SkillParamRules.IsDeliveryKeyConsumedByShape(SkillDelivery.DashMove, key), key + " 在 dash_move 上应被消费");
                Assert.False(SkillParamRules.IsDeliveryKeyConsumedByShape(SkillDelivery.Projectile, key), key + " 在 projectile 上没有读者");
                Assert.False(SkillParamRules.IsDeliveryKeyConsumedByShape(SkillDelivery.ChannelHold, key), key + " 在 channel_hold 上没有读者");
                Assert.False(SkillParamRules.IsDeliveryKeyConsumedByShape(SkillDelivery.PersistentZone, key), key + " 在 persistent_zone 上没有读者");

                // 消费形态人话单源：与编辑器形态标签同词（防「两处各写一份中文」）
                Assert.Equal("冲刺位移", SkillParamRules.DeliveryKeyConsumedShapeLabel(key));
                Assert.Equal(SkillForgeFieldLabels.Delivery("dash_move"), SkillParamRules.DeliveryKeyConsumedShapeLabel(key));
            }
        }

        [Fact]
        public void C34_ProjectileWithDisplacementKeys_IsYellowWithHumanText()
        {
            var def = DefForLint(SkillDelivery.Projectile,
                "speed", "25",
                SkillDisplacementRules.DestinationModeKey, "to_caster",
                SkillDisplacementRules.DistanceModeKey, "fixed");
            var report = SkillDefV3Lint.LintSingle(def);

            var issues = report.Issues.Where(i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape).ToList();
            Assert.Equal(2, issues.Count);
            foreach (var issue in issues)
            {
                Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
                Assert.Equal("delivery_params", issue.Field);
                Assert.Contains("冲刺位移", issue.Message);     // 消费形态人话
                Assert.Contains("投射物", issue.Message);       // 当前形态人话
                Assert.Contains("忽略", issue.Message);         // 「运行时会忽略它」
                Assert.Contains("删掉", issue.Suggestion);
            }
            Assert.Contains("目的地模式", issues[0].Message + issues[1].Message);
            Assert.Contains("距离语义", issues[0].Message + issues[1].Message);
        }

        [Fact]
        public void C34_OnDashMove_NoYellow()
        {
            var def = DefForLint(SkillDelivery.DashMove,
                "distance", "12",
                SkillDisplacementRules.DestinationModeKey, "to_caster",
                SkillDisplacementRules.DistanceModeKey, "aim_point");
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape);
        }

        [Fact]
        public void C34_KeysStayGrammaticallyAccepted_YellowNotRedByDesign()
        {
            // 刻意口径：软形态归属只报黄，不进硬白名单（IsDeliveryKeyAllowed）——
            // 硬拒会让 CSV 回流/手写定义**整条技能编译失败**，运行时只写一条 LogWarning 便静默消失；
            // 而 C34 的目标是「让静默变可见」，不是把旧定义打死。这条断言就是把该口径钉住：
            // 哪天有人把两键塞进 IsDeliveryKeyAllowed（变成红），这里立刻红。
            SkillParamMap map;
            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25;destination_mode=to_caster;distance_mode=fixed", out map, out string error), error);

            // 值域仍然照枚举词表硬校验（这是既有行为，与本单无关，防止「放行」被误解成「不校验」）
            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25;destination_mode=no_such_mode", out _, out _));
        }

        // ============================================================================================
        // ② C36：hits 只被 multi_hit 消费
        // ============================================================================================

        [Fact]
        public void C36_Hits_RemovedFromDeliveryParamWhitelist()
        {
            // legacy 退役批 R3b-2a：`hits` 唯一读者是 multi_hit（DdPrimitiveMultiHit._subHits），
            // multi_hit 机制删除 ⇒ `hits` 键随删（v4/v3/CSV 零处写 hits，无语法留口必要）。
            // 写 `hits` 任何形态都应在语法层硬拒（不再报「写了没人读」的黄）。
            SkillParamMap map;
            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25;hits=3", out map, out string error));
            Assert.Contains("hits", error);
        }

        // ============================================================================================
        // ③ C36：count 判据落 special_handler 维度（F3 方案 A）
        // ============================================================================================

        [Fact]
        public void C36_Count_ChannelHoldWithoutCountReaderHandler_IsYellow()
        {
            // 反断言（R2-E1-r2/O-1 扩判据集的守卫）：判据扩到多钩子后，「不读 count 的钩子」仍必须黄。
            // 无钩子（None）与两类不读 count 的钩子都钉住 —— 防「为了修假黄把判据改宽到没人黄」的回归。
            var handlers = new[]
            {
                SkillSpecialHandler.None,
                SkillSpecialHandler.ValheimWorldHook,
                SkillSpecialHandler.SpawnObstacle,
            };
            foreach (SkillSpecialHandler handler in handlers)
            {
                var def = DefForLint(SkillDelivery.ChannelHold, "duration", "4", "count", "6");
                def.SpecialHandler = handler;
                var issue = SkillDefV3Lint.LintSingle(def).Issues
                    .FirstOrDefault(i => i.Code == SkillDefV3Lint.YChannelCountNotConsumed);

                Assert.NotNull(issue);
                Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
                Assert.Equal("delivery_params", issue.Field);
                Assert.Contains("引导施放", issue.Message);     // 当前形态人话
                // R2-E1-r3/M-3：黄文案的钩子名单由判据函数自动推导（文案不自带第二份名单）。
                // 模块组装化批 B5b 之后「读 count」的钩子只剩召唤食物 ⇒ 名单必须只剩它，
                // 且**不得**再出现已退役的环绕齐射 / 位移跨越（否则玩家会去找写不进来的钩子）。
                Assert.Contains("召唤食物", issue.Message);
                Assert.DoesNotContain("环绕齐射", issue.Message);
                Assert.DoesNotContain("位移跨越", issue.Message);
                Assert.Contains("忽略", issue.Message);
                Assert.Contains("删掉", issue.Suggestion);

                Assert.False(SkillParamRules.IsDeliveryCountConsumedBy(SkillDelivery.ChannelHold, handler),
                    "handler=" + handler + " 不读 count ⇒ 单源判据必须为 false");
            }
        }

        [Fact]
        public void C36_Count_ChannelHoldWithFoodHandler_IsGreen()
        {
            // O-1 实质边界（R2-E1-r2 修假黄）：食物（成批产量）在钩子分支里读 Delivery.Count（SoulFoodRules.cs:754）。
            // 模块组装化批 B5b：位移（traversal）与环绕（orbit）两臂已随枚举硬退役从判据集里摘掉
            // —— 那两类现在由 channel_hold × projectile 的 interval 表达，count 归投射物家族管。
            var handlers = new[] { SkillSpecialHandler.ConjureFood };
            foreach (SkillSpecialHandler handler in handlers)
            {
                var def = DefForLint(SkillDelivery.ChannelHold, "duration", "4", "count", "6");
                def.SpecialHandler = handler;
                var report = SkillDefV3Lint.LintSingle(def);

                Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YChannelCountNotConsumed);
                Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape);
                Assert.True(SkillParamRules.IsDeliveryCountConsumedBy(SkillDelivery.ChannelHold, handler),
                    "handler=" + handler + " 读 count ⇒ 单源判据必须为 true");
            }
        }

        [Fact]
        public void C36_Count_ChannelHoldWithFoodHandler_KeepsCountGreen_AndRetiredOrbitIsGone()
        {
            // 万剑归宗旧口径（channel_hold + orbit_weapon_volley）已随 B5b 硬退役 ⇒ 该钩子再也写不进定义；
            // 这里改成两条正反锁：
            //   ① 唯一还读 count 的钩子（conjure_food）继续绿；
            //   ② CSV 里挂着 orbit 的老行经墓碑映射成 none，channel_hold+none 仍判黄（不会因为退役被假绿）。
            var def = DefForLint(SkillDelivery.ChannelHold, "duration", "4", "count", "6");
            def.SpecialHandler = SkillSpecialHandler.ConjureFood;
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YChannelCountNotConsumed);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape);

            SkillSpecialHandler ignored;
            Assert.False(SkillV2Enums.TryParseSpecialHandler("orbit_weapon_volley", out ignored));
            Assert.False(SkillParamRules.IsDeliveryCountConsumedBy(SkillDelivery.ChannelHold, SkillSpecialHandler.None));
        }

        [Fact]
        public void C36_Count_OnOtherShapes_IsNotJudged()
        {
            // 判据落在钩子维度而非形态维度：count 在 chain_jump（跳数）/ dash_move（传送门数）
            // 上都真有读者，写这些形态绝不许出现「引导 count」那条黄。
            // （R4a：multi_hit 形态已真删，原例的取证改由 chain_jump / dash_move 承担。）

            var chainJump = DefForLint(SkillDelivery.ChainJump, "count", "3", "distance", "8");
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(chainJump).Issues,
                i => i.Code == SkillDefV3Lint.YChannelCountNotConsumed);

            var dash = DefForLint(SkillDelivery.DashMove, "distance", "12", "count", "2", "mode", "portal");
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(dash).Issues,
                i => i.Code == SkillDefV3Lint.YChannelCountNotConsumed);

            // 单源判定函数本身：「channel_hold + 不读 count 的钩子」才是 false（读 count 的钩子归下面专测）
            Assert.False(SkillParamRules.IsDeliveryCountConsumedBy(SkillDelivery.ChannelHold, SkillSpecialHandler.None));
            // 模块组装化批 B5b：orbit / traversal 两臂已摘，conjure_food 是唯一还读 count 的钩子
            Assert.True(SkillParamRules.IsDeliveryCountConsumedBy(SkillDelivery.ChannelHold, SkillSpecialHandler.ConjureFood));
            Assert.True(SkillParamRules.IsDeliveryCountConsumedBy(SkillDelivery.DashMove, SkillSpecialHandler.None));
        }

        // ============================================================================================
        // ④ C36 落种：新建 channel_hold 出厂不带 count（保留键），判据与 lint 同源
        // ============================================================================================

        [Fact]
        public void C36_ChannelHold_MissingCountSeed_ButCarryOverAndAddable()
        {
            var seeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "channel_hold");
            Assert.False(seeds.ContainsKey("count"), "新建引导卡不许出厂自带 count（只有配 orbit 钩子才有用）");
            Assert.Contains("count", SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Delivery, "channel_hold"));
            Assert.Contains("count", SkillForgeEditing.SeedParamKeys(SkillForgeCardKind.Delivery, "channel_hold"));

            // 其它形态不受牵连：chain_jump 的必需键 count 仍旧落种（R2-0 单源表）
            Assert.Equal("3", SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "chain_jump")["count"]);
            Assert.DoesNotContain("count", SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Delivery, "chain_jump"));

            // 玩家自己写的 count 在重切引导时保留（不静默删用户键）
            var def = new SkillDefV3 { Delivery = SkillDelivery.ChannelHold };
            def.DeliveryParams["count"] = "8";
            SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "channel_hold");
            Assert.Equal("8", def.DeliveryParams["count"]);
        }

        [Fact]
        public void C36_CountOwnership_SingleSource_NoSecondList()
        {
            // 「谁读 count」只允许一个定义点：SkillParamRules.IsDeliveryCountConsumedBy；
            // lint 与编辑器落种都只是调用方（禁「落种口径一套、lint 口径另一套」）。
            string enums = ReadSource("src", "Core", "SkillV2Enums.cs");
            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            string editing = ReadSource("src", "Core", "SkillForgeEditing.cs");

            Assert.Equal(1, CountOf(enums, "public static bool IsDeliveryCountConsumedBy("));
            Assert.True(CountOf(lint, "IsDeliveryCountConsumedBy(") >= 1, "lint 必须调单源判据");
            Assert.True(CountOf(editing, "IsDeliveryCountConsumedBy(") >= 1, "落种侧必须调同一个单源判据");

            // 引导落种分支不许再手写 count 种子（旧 R1c 种子 = lint 黄随新卡出厂的根源）
            int at = editing.IndexOf("case \"channel_hold\":", StringComparison.Ordinal);
            Assert.True(at > 0, "找不到 channel_hold 落种分支");
            int end = editing.IndexOf("break;", at, StringComparison.Ordinal);
            Assert.True(end > at, "channel_hold 分支边界定位失败");
            Assert.DoesNotContain("map[\"count\"]", editing.Substring(at, end - at));
        }

        // ============================================================================================
        // ⑤ C41 `spread_deg` 上限 —— R4a 已随键真删整段退役
        // ============================================================================================
        // 原 C41 锁（MinSpreadDeg/MaxSpreadDeg 上限 180° 的语法层 + lint 双面取证）随 `spread_deg`
        // 键在 R4a 真删而失效：键已不在语法白名单，写它必然被白名单硬拒，不再有「上限」概念。
        // 负锁见 ⑥ 之前的 `SpreadDeg_IsNoLongerAWhitelistedKey`。

        [Fact]
        public void SpreadDeg_IsNoLongerAWhitelistedKey()
        {
            Assert.DoesNotContain("spread_deg", SkillParamRules.DeliveryParamKeys);
            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25;spread_deg=30", out _, out string error));
            Assert.Contains("spread_deg", error);
        }

        // ============================================================================================
        // ⑥ 基线零变化：505 行 CSV + 14 模板
        // ============================================================================================

        [Fact]
        public void Baseline_505Rows_NoNewYellowOrRed()
        {
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);
            foreach (var row in rows)
            {
                AssertClean(SkillDefV3Migrator.FromActiveRowV2(row), row.SkillId);
            }
        }

        [Fact]
        public void Baseline_Templates14_NoNewYellowOrRed()
        {
            var archetypes = SkillDefV3TemplateSeeds.BuildArchetypes();
            Assert.Equal(14, archetypes.Count);
            foreach (var template in archetypes)
            {
                if (template.Definition == null) continue;
                AssertClean(template.Definition, template.Id);
            }
        }

        private static void AssertClean(SkillDefV3 def, string who)
        {
            var report = SkillDefV3Lint.LintSingle(def);
            // C36 count 错配：基线 channel_hold 两行（W01_A02 带 orbit / W02_A09 不写 count）都零命中
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YChannelCountNotConsumed);
            // C36 hits / C34 位移两键：基线零处写这些键
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape
                                                     && (i.Message.Contains("命中次数")
                                                         || i.Message.Contains("目的地模式")
                                                         || i.Message.Contains("距离语义")));
            // C41 上限：基线最大 40°（模板 9 投射物齐射）
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueRange
                                                     && i.Message.Contains("散布角"));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefV3 DefForLint(SkillDelivery delivery, params string[] keyValues)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_28_LINT",
                WuhunId = "W01",
                Name = "形态归属校验",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = delivery,
            };
            def.TargetParams["radius"] = "5";
            for (int i = 0; i + 1 < keyValues.Length; i += 2) def.DeliveryParams[keyValues[i]] = keyValues[i + 1];
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            def.Payloads.Add(payload);
            return def;
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            string path = Path.Combine(RepoRoot(), "data", ActiveFile);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(text, ActiveFile, errors);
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
