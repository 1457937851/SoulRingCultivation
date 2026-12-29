using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 描述补全收尾批 · 批 A（§3 代码错位 / §4 target 层）
    //
    // 口径：断言全部按**运行期形态**（SkillBaselineFile.Load(v4) = 适配器重组出的 v3 定义）跑，
    // 因为 display_desc 的消费者（运行期/编辑器）看到的就是这一形态；计数一律**动态复算**（先例 262d8ed9）。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class DescCompletionBatchATests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static IReadOnlyList<SkillDefV3> LoadV4()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult r = SkillBaselineFile.Load(path);
            Assert.True(r.Ok, "v4 内置库载入失败：" + r.Status + " " + r.Error);
            return r.Defs;
        }

        private static SkillDefV3 Find(string id)
        {
            IReadOnlyList<SkillDefV3> defs = LoadV4();
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, id, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("库里找不到技能：" + id);
            return null;
        }

        private static List<SkillDefV3> AutoRows()
        {
            var rows = new List<SkillDefV3>();
            IReadOnlyList<SkillDefV3> defs = LoadV4();
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i].DescAuto) rows.Add(defs[i]);
            }
            return rows;
        }

        private static string Param(SkillDefV3 def, string key)
        {
            string v;
            return def.DeliveryParams != null && def.DeliveryParams.TryGetValue(key, out v) ? v : "";
        }

        private static float Num(string raw)
        {
            float f;
            return SkillParamSyntax.TryParseNumber(raw, out f) ? f : 0f;
        }

        private static int CountOccurrences(string haystack, string needle)
        {
            int n = 0, idx = 0;
            while (true)
            {
                int hit = haystack.IndexOf(needle, idx, StringComparison.Ordinal);
                if (hit < 0) return n;
                n++;
                idx = hit + needle.Length;
            }
        }

        // ---------------------------------------------------------------- §3.1 引导（ChannelHold 真源）

        [Fact]
        public void ChannelHold_ReadsDeliveryParams_NotLegacyChannelBlock()
        {
            // 适配器只把引导时长写进 delivery_params.duration（channel 块是 v3 归档残留，运行期形态恒 0）。
            SkillDefV3 w01 = Find("W01_A02a");
            Assert.Equal("6", Param(w01, "duration"));
            Assert.True(6f > 0f);
            string desc = SkillForgeDescription.Generate(w01);
            Assert.Contains("引导 6 秒", desc);
            Assert.Contains("每秒消耗 11 魂力", desc);   // 根 spirit_drain_per_sec
            // 模块组装化批 B5a：万剑归宗成引导×投射物 ⇒ 引导段结尾从「后释放」变「后发射投射物（飞行速度 24）」，
            // 并多一句环绕视觉（guide_orbit=1 ⇒ 引导期剑阵绕身）。断言改成结构真话，不是放宽。
            Assert.Contains("后发射投射物（飞行速度 24）", desc);
            Assert.Contains("引导期剑阵绕身", desc);
        }

        [Fact]
        public void ChannelHold_FallsBackToLegacyChannelBlock()
        {
            // 用户库 v3 归档可能只有 channel 块（无 delivery_params.duration）⇒ 回落仍要能说时长。
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            def.Delivery = SkillDelivery.ChannelHold;
            def.Channel.Duration = 4.5f;
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1";
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("引导 4.5 秒", desc);
        }

        [Fact]
        public void ChannelHold_ZeroDuration_RendersNothing()
        {
            // 10 处 v3 channel 块（W22_A01a~A10a）duration=0 ⇒ 不出「引导 0 秒」假话。
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            def.Delivery = SkillDelivery.ChannelHold;
            def.Channel.Duration = 0f;
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1";
            Assert.DoesNotContain("引导", SkillForgeDescription.Generate(def));
        }

        // ---------------------------------------------------------------- §3.3 duration=0 无限存续

        [Fact]
        public void Zone_ZeroDuration_SaysInfiniteInsteadOfZeroSeconds()
        {
            var zero = new List<string>();
            var bad = new List<string>();
            foreach (SkillDefV3 d in AutoRows())
            {
                if (d.Delivery != SkillDelivery.PersistentZone) continue;
                string duration = Param(d, "duration");
                if (!(SkillParamSyntax.TryParseNumber(duration, out float seconds) && seconds == 0f)) continue;
                zero.Add(d.SkillId);
                string desc = SkillForgeDescription.Generate(d);
                if (!desc.Contains("无限存续") || desc.Contains("持续 0 秒")) bad.Add(d.SkillId + " ⇒ " + desc);
            }
            // 复算值：v4 auto 领域行里 duration 严格 0 的 10 行 → 8 行
            // （D21 生命诀 B 方案：同组 4 条改 duration=10，其中 desc_auto=true 的 W01_A09b / W02_A08a 两类退出）
            Assert.Equal(8, zero.Count);
            Assert.True(bad.Count == 0, "duration=0 仍出假话：" + string.Join(" | ", bad));
        }

        [Fact]
        public void Zone_ZeroDuration_KeepsToggleCloseSentenceMerged()
        {
            // 剩余 8 行全是 toggle_origin=1 ⇒ 特判句与「再按一次」合句（无限存续 + 手动关），不重复两次「再按一次」。
            SkillDefV3 w04 = Find("W04_A02a");
            string desc = SkillForgeDescription.Generate(w04);
            Assert.Contains("无限存续", desc);
            Assert.DoesNotContain("持续 0 秒", desc);
            Assert.Equal(1, CountOccurrences(desc, "再按一次"));
        }

        // ---------------------------------------------------------------- §3.2 区域半径（运行期链 5f 地板）

        [Fact]
        public void Zone_Radius_MirrorsRuntimeChainWithFiveMeterFloor()
        {
            int total = 0, floor = 0;
            var missing = new List<string>();
            var wrong = new List<string>();
            foreach (SkillDefV3 d in AutoRows())
            {
                if (d.Delivery != SkillDelivery.PersistentZone) continue;
                total++;
                float expected;
                float deliveryRadius = Num(Param(d, "radius"));
                string targetRadiusRaw;
                d.TargetParams.TryGetValue("radius", out targetRadiusRaw);
                float targetRadius = Num(targetRadiusRaw);
                if (deliveryRadius > 0f) expected = deliveryRadius;
                else if (targetRadius > 0f) expected = targetRadius;
                else { expected = 5f; floor++; }

                string desc = SkillForgeDescription.Generate(d);
                if (!desc.Contains("半径")) { missing.Add(d.SkillId); continue; }
                // 只出一次半径（禁 zone 支与 target 层双句）
                if (CountOccurrences(desc, "半径") != 1) wrong.Add(d.SkillId + " 双句 ⇒ " + desc);
                string expectText = "半径 " + expected.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " 米";
                if (!desc.Contains(expectText)) wrong.Add(d.SkillId + " 期望「" + expectText + "」⇒ " + desc);
            }
            Assert.Equal(24, total);        // 复算值：v4 auto 领域行
            Assert.Equal(16, floor);        // 16 条 targeting=self 无任何半径键 ⇒ 运行期 5 米
            Assert.True(missing.Count == 0, "领域行漏半径：" + string.Join(", ", missing));
            Assert.True(wrong.Count == 0, "领域行半径错：" + string.Join(" | ", wrong));
        }

        // ---------------------------------------------------------------- §4 target 层（几何）

        private static readonly string[] TargetKeys = { "radius", "range", "length", "width", "center", "creature_filter" };

        private static bool HasTargetKey(SkillDefV3 def)
        {
            for (int i = 0; i < TargetKeys.Length; i++)
            {
                if (def.TargetParams != null && def.TargetParams.ContainsKey(TargetKeys[i])) return true;
            }
            return false;
        }

        [Fact]
        public void Targeting_EmpowerSuppressesGeometry()
        {
            // 审察 B3：empower 运行期只 Arm 窗口、不 ExecutePayloads，命中钩子不读 def 瞄准层
            // ⇒ 6 行 enemy_front_single/range30 的草稿残留渲染出来就是假话。
            var bad = new List<string>();
            int empower = 0;
            foreach (SkillDefV3 d in AutoRows())
            {
                if (d.Delivery != SkillDelivery.Empower) continue;
                empower++;
                string desc = SkillForgeDescription.Generate(d);
                if (desc.Contains("影响") || desc.Contains("射程")) bad.Add(d.SkillId);
            }
            Assert.Equal(95, empower);                     // 复算值：v4 auto 赋能行
            Assert.True(bad.Count == 0, "赋能行仍渲染瞄准几何：" + string.Join(", ", bad));

            // 6 行草稿残留逐条钉死（验收锚点）
            string[] residue = { "W07_A03a", "W07_A03b", "W08_A01a", "W08_A01b", "W08_A04a", "W08_A09a" };
            foreach (string id in residue)
            {
                SkillDefV3 d = Find(id);
                Assert.Equal(SkillTargeting.EnemyFrontSingle, d.Targeting);
                string desc = SkillForgeDescription.Generate(d);
                Assert.DoesNotContain("射程 30 米", desc);
                Assert.DoesNotContain("敌方单体", desc);
            }
        }

        [Fact]
        public void Targeting_GeometryRowsMatchRecomputedCount()
        {
            // 复算口径（177 = 180 带目标键行 − 6 赋能 + 3 zone 回填半径行）：
            //   非 zone 几何行 169（circle_self 81 + circle_point 48 + enemy_line 36 + world_terrain 4）
            //   + zone 行里带目标键的 8（3 circle_self 回填 + 5 circle_point 带射程）= 177。
            int nonZone = 0, zone = 0, frontSingle = 0;
            var missing = new List<string>();
            foreach (SkillDefV3 d in AutoRows())
            {
                string desc = SkillForgeDescription.Generate(d);
                bool hasKeys = HasTargetKey(d);
                if (d.Delivery == SkillDelivery.Empower) continue;
                if (d.Delivery == SkillDelivery.PersistentZone)
                {
                    if (!hasKeys) continue;
                    zone++;
                    // 区域跟随恢复批（zone-follow §6.3）：follow_caster 开的域锚点句改口「以施法者为中心」+ 多一句
                    // 「跟随施法者移动」（W01_A05a / W03_A08a / W05_A03a 三条 auto 行）；非跟随行仍走原锚点句集合。
                    if (ZoneFollowRules.IsFollowOn(d.DeliveryParams))
                    {
                        if (!desc.Contains("以施法者为中心") || !desc.Contains("跟随施法者移动"))
                            missing.Add(d.SkillId + "（zone 跟随锚点）");
                    }
                    else if (!(desc.Contains("以自身为中心") || desc.Contains("指定点") || desc.Contains("以目标为中心")))
                        missing.Add(d.SkillId + "（zone 锚点）");
                    continue;
                }
                if (d.Targeting == SkillTargeting.EnemyFrontSingle) frontSingle++;
                if (!hasKeys)
                {
                    if (desc.Contains("影响")) missing.Add(d.SkillId + "（无键却出句）");
                    continue;
                }
                nonZone++;
                if (!desc.Contains("影响")) missing.Add(d.SkillId + "（有键不出句）");
            }
            Assert.Equal(169, nonZone);
            Assert.Equal(8, zone);
            Assert.Equal(177, nonZone + zone);
            Assert.Equal(0, frontSingle);                  // front_single 非赋能 0 行（6 行全赋能）
            Assert.True(missing.Count == 0, "几何渲染错位：" + string.Join(" | ", missing));
        }

        [Fact]
        public void Targeting_FormsSayAllParameters()
        {
            // enemy_line：走廊长/宽/射程三件套全出（36 行同参）
            string line = SkillForgeDescription.Generate(Find("B01_A08a"));
            Assert.Contains("走廊", line);
            Assert.Contains("长 12 米", line);
            Assert.Contains("宽 2 米", line);
            Assert.Contains("射程 25 米", line);

            // creature_filter=friendly ⇒ 「友军」（42 行全 friendly）
            string friendly = SkillForgeDescription.Generate(Find("W10_A06a"));
            Assert.Contains("友军", friendly);
            Assert.Contains("半径 8 米", friendly);

            // center=target ⇒ 「以目标为中心」（4 行：W01_A12a/b、W02_A02a/b 天降类）
            string centered = SkillForgeDescription.Generate(Find("W01_A12a"));
            Assert.Contains("以目标为中心", centered);

            // circle_point：射程 + 半径（W01_A02a 半径 3/射程 25）
            string point = SkillForgeDescription.Generate(Find("W01_A02a"));
            Assert.Contains("射程 25 米", point);
            Assert.Contains("半径 3 米", point);

            // world_terrain：落点半径 + 射程
            string terrain = SkillForgeDescription.Generate(Find("W15_A06a"));
            Assert.Contains("落点半径 28 米", terrain);   // [规格同步 · 2026-12-25 组合拳批] W15_A06a target_params.radius 8→28
            Assert.Contains("射程 10 米", terrain);
        }

        [Fact]
        public void Targeting_CircleSelfKeepsEnemyWordingWhenNotFriendly()
        {
            // friendly 42 行之外还 39 行 circle_self 是对敌 ⇒ 不许把它们也说成「友军」。
            int enemy = 0;
            foreach (SkillDefV3 d in AutoRows())
            {
                if (d.Targeting != SkillTargeting.EnemyCircleSelf) continue;
                if (d.Delivery != SkillDelivery.Instant) continue;
                if (d.TargetParams.ContainsKey("creature_filter")) continue;
                string desc = SkillForgeDescription.Generate(d);
                // 只看**瞄准句**（「影响…」那一行）：光环 buff 的「半径 N 米内友军生效」是另一句真话，
                // 与本行「对敌」并不冲突（SHARED_WARCRY 就是「减速打敌人 + 光环给友军」双效果）。
                string aimLine = "";
                foreach (string line in desc.Split((char)10))
                {
                    if (line.StartsWith("影响", StringComparison.Ordinal)) { aimLine = line; break; }
                }
                Assert.True(aimLine.Length > 0, d.SkillId + " 缺瞄准句");
                Assert.Contains("敌人", aimLine);
                Assert.DoesNotContain("友军", aimLine);
                enemy++;
            }
            Assert.Equal(39, enemy);                        // 81 显式半径行 − 42 friendly
        }

        // ---------------------------------------------------------------- §4 weapon_filter（94 行挂 empower 句内）

        [Fact]
        public void WeaponFilter_HardGateInsideEmpowerSentence()
        {
            int gated = 0;
            var bad = new List<string>();
            foreach (SkillDefV3 d in AutoRows())
            {
                if (d.WeaponFilter == null) continue;
                gated++;
                if (d.Delivery != SkillDelivery.Empower) bad.Add(d.SkillId + "（非赋能却有过滤）");
                string desc = SkillForgeDescription.Generate(d);
                if (!desc.Contains("命中时触发")) bad.Add(d.SkillId + "（缺硬门句）");
                if (!desc.Contains("进入赋能状态")) bad.Add(d.SkillId + "（门句不在赋能句内）");
            }
            Assert.Equal(94, gated);                        // 14 melee + 6 bow + 72 unarmed + 2 pickaxes
            Assert.True(bad.Count == 0, "武器硬门错位：" + string.Join(", ", bad));

            // 缺省 weapon_filter（三条件全缺省 IsAny）在运行期仍排除徒手/无武器（KindMatches(Any)）⇒
            // 自动描述如实出「仅非徒手武器命中时触发」（旧「不出门句」会把运行期的非徒手门说成无限制）。
            // 自动行里唯一缺省武器门的赋能行 = W05_A05a（2026-12-22 自动描述四条登记不修项修复同步）。
            int defaultGated = 0;
            foreach (SkillDefV3 d in AutoRows())
            {
                if (d.Delivery != SkillDelivery.Empower || d.WeaponFilter != null) continue;
                defaultGated++;
                string desc = SkillForgeDescription.Generate(d);
                Assert.Contains("仅非徒手武器命中时触发", desc);
                Assert.DoesNotContain("仅徒手", desc);
            }
            Assert.Equal(1, defaultGated);
            string defaultGate = SkillForgeDescription.Generate(Find("W05_A05a"));
            Assert.Contains("进入赋能状态，接下来 20 次合格攻击有效，仅非徒手武器命中时触发", defaultGate);
            Assert.DoesNotContain("仅徒手或爪击", defaultGate);
        }

        [Fact]
        public void WeaponFilter_PickaxesAndUnarmedHaveChineseLabels()
        {
            // 全仓此前无 unarmed/pickaxes 中文标签（本批在 FieldLabels 新建单源函数）。
            Assert.Equal("徒手或爪击", SkillForgeFieldLabels.WeaponSkillType("unarmed"));
            Assert.Equal("镐类武器", SkillForgeFieldLabels.WeaponSkillType("pickaxes"));
            Assert.Equal("", SkillForgeFieldLabels.WeaponSkillTypes(""));
            Assert.Equal("剑、弓", SkillForgeFieldLabels.WeaponSkillTypes("swords,bows"));

            // 数据实证：2 行镐类、72 行徒手
            string pick = SkillForgeDescription.Generate(Find("W15_A01a"));
            Assert.Contains("镐类武器", pick);
            Assert.Contains("命中时触发", pick);
            string unarmed = SkillForgeDescription.Generate(Find("B01_A01a"));
            Assert.Contains("徒手或爪击", unarmed);

            // 近战/弓类两档文字来自既有 FieldLabels 语义（不新增第二套）
            Assert.Contains("近战武器", SkillForgeDescription.Generate(Find("W01_A11a")));
            Assert.Contains("弓类武器", SkillForgeDescription.Generate(Find("W07_A03a")));
        }

        [Fact]
        public void Zone_Radius_NeverDefaultsToTen()
        {
            // 审察 B2：10 米只是适配器对四种圆形瞄准形态的回填值；self 领域行写 10 就是假话。
            foreach (SkillDefV3 d in AutoRows())
            {
                if (d.Delivery != SkillDelivery.PersistentZone) continue;
                if (d.Targeting != SkillTargeting.Self) continue;
                Assert.DoesNotContain("半径 10 米", SkillForgeDescription.Generate(d));
            }
        }
    }
}
