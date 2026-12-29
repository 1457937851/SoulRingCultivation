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
    /// P0-3 元素转换**数据形状锁**（2026-12-08 数据批）。
    ///
    /// <para><b>为什么必须新开一组锁</b>：本批交付物全部是**数据内容**——「曾经是附伤的 empower.attack_payload 有没有真的退场」、
    /// 「payloads 里是不是真的换成了 apply_buff 的 pct/type 对」、「开关型有没有误写 duration」、「次数型有没有 attack_charges」。
    /// 既有门禁只管「定义能不能编译 / 是否合法」：把 attack_payload 加回去、把 duration 写死、把 attack_charges 删掉，
    /// 全量 xUnit 一条都不会红（沿用 `GapClearDataShapeTests` 的同一教训）。所以本文件把「拍板后的长相」逐条钉住。</para>
    ///
    /// <para>口径：读**随包内置库**（`CoreTableCatalog.BuiltinLibraryFiles[0]`）的 V3 定义原文，不读 C# 字面量。</para>
    /// </summary>
    public sealed class ElementConvertDataShapeTests
    {
        private const string PctWire = "damage_convert_pct";
        private const string TypeWire = "damage_convert_type";
        private const string PctValue = "70";
        /// <summary>标准分批 b（2026-12-10）：次数型 5 行（attack_charges=4）35 → 17.5（五五开）；其余行仍 35。</summary>
        private const string PctValueCharged = "35";

        // ---------------------------------------------------------------- 形状表（单一真源：本表就是交付清单）
        private sealed class Expected
        {
            public string Id;
            public int ElementCode;
            public string Shape;      // "toggle" / "time8" / "time15" / "count4"
            public string Duration;   // null = 不写 duration（跟开关）
            public string Charges;    // null = 不写 attack_charges
        }

        private static readonly Expected[] Shapes =
        {
            // ---- W04 元素之矛（冰霜 / 火焰 × 开关型 / 持续型），2×2 ----
            new Expected { Id = "W04_A09a", ElementCode = 2, Shape = "toggle" },
            new Expected { Id = "W04_A09b", ElementCode = 2, Shape = "time15", Duration = "15" },
            new Expected { Id = "W04_A09c", ElementCode = 1, Shape = "toggle" },
            new Expected { Id = "W04_A09d", ElementCode = 1, Shape = "time15", Duration = "15" },
            // ---- W05 元素战戟，同形 ----
            new Expected { Id = "W05_A09a", ElementCode = 2, Shape = "toggle" },
            new Expected { Id = "W05_A09b", ElementCode = 2, Shape = "time15", Duration = "15" },
            new Expected { Id = "W05_A09c", ElementCode = 1, Shape = "toggle" },
            new Expected { Id = "W05_A09d", ElementCode = 1, Shape = "time15", Duration = "15" },
            // ---- W01 剑：时间型 8 秒 / 次数型 4 次 ----
            new Expected { Id = "W01_A10a", ElementCode = 2, Shape = "time8", Duration = "8" },
            new Expected { Id = "W01_A10b", ElementCode = 2, Shape = "count4", Duration = "15", Charges = "4" },
            // ---- W02 斧：冰 / 火 各两条 ----
            new Expected { Id = "W02_A09a", ElementCode = 2, Shape = "time8", Duration = "8" },
            new Expected { Id = "W02_A09b", ElementCode = 2, Shape = "count4", Duration = "15", Charges = "4" },
            new Expected { Id = "W02_A10a", ElementCode = 1, Shape = "time8", Duration = "8" },
            new Expected { Id = "W02_A10b", ElementCode = 1, Shape = "count4", Duration = "15", Charges = "4" },
            // ---- W03 锤：冰 / 火 各两条 ----
            new Expected { Id = "W03_A10a", ElementCode = 2, Shape = "time8", Duration = "8" },
            new Expected { Id = "W03_A10b", ElementCode = 2, Shape = "count4", Duration = "15", Charges = "4" },
            new Expected { Id = "W03_A11a", ElementCode = 1, Shape = "time8", Duration = "8" },
            new Expected { Id = "W03_A11b", ElementCode = 1, Shape = "count4", Duration = "15", Charges = "4" },
        };

        public static IEnumerable<object[]> ShapeCases()
        {
            foreach (Expected e in Shapes) yield return new object[] { e.Id };
        }

        // ---------------------------------------------------------------- 1. 逐条：真转换形态
        [Theory]
        [MemberData(nameof(ShapeCases))]
        public void Skill_ConvertsWeaponDamage_InsteadOfAddingElementDamage(string skillId)
        {
            Expected expected = Find(skillId);
            SkillDefV3 def = FindDef(skillId);

            // ① empower 附伤必须**彻底退场**（这是本批的核心位移：从「每次命中额外附伤」改成「账本百分比」）
            // 片 4a-2 搬库：开关型行（W04_A09a/A09c、W05_A09a/A09c）的开关期承载搬到 zone 层
            // ⇒ 投送形态是 persistent_zone 而不是 instant（v4 无 toggle 层，B15 过渡）。
            if (expected.Duration == null)
            {
                Assert.Equal(SkillDelivery.PersistentZone, def.Delivery);
                string origin;
                Assert.True(def.DeliveryParams.TryGetValue(SkillParamRules.ToggleOriginParamKey, out origin) && origin == "1",
                    skillId + " 缺 toggle_origin=1（开关型身份丢了）");
            }
            else
            {
                Assert.Equal(SkillDelivery.Instant, def.Delivery);
            }
            Assert.Null(def.Empower != null ? def.Empower.AttackPayload : null);
            Assert.True(def.WeaponFilter == null || def.WeaponFilter.Filter == SkillDefWeaponFilter.Any);

            // ② 唯一载荷 = 一对 apply_buff（pct + type），且 pct 是 35
            SkillDefPayloadV3 payload = Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.ApplyBuff, payload.Kind);
            Assert.Equal(PctWire, payload.Params["stat"]);
            // 标准分批 b：次数型（带 `attack_charges`）5 行被削到 17.5，其余（含开关型 zone）仍 35；
        // 同批这 5 行的 duration 也按五五开纪律 30 → 15（下方 Expected 表已同步）
            Assert.Equal(payload.Params.ContainsKey("attack_charges") ? PctValueCharged : PctValue, payload.Params["value"]);
            Assert.Equal(TypeWire, payload.Params["stat2"]);
            Assert.Equal(expected.ElementCode.ToString(), payload.Params["value2"]);

            // ③ 时长 / 次数口径
            string duration;
            bool hasDuration = payload.Params.TryGetValue("duration", out duration);
            if (expected.Duration == null)
            {
                // 开关型：载荷不写 duration ⇒ 跟随开关（开关技 + 自身 + 未写 = ∞，关断即摘）；
                // v4 的开关期由 zone 层承载（duration=0 无限 + toggle_origin 标记），载荷侧口径不变。
                Assert.False(hasDuration, skillId + " 是开关型，写死 duration 会变成「开 N 秒后自己掉」半截态");
                string zoneDuration;
                Assert.Equal("0", def.DeliveryParams.TryGetValue("duration", out zoneDuration) ? zoneDuration : null);
            }
            else
            {
                Assert.True(hasDuration, skillId + " 缺 duration（非开关技不写就会掉进 10 秒缺省）");
                Assert.Equal(expected.Duration, duration);
            }
            string charges;
            bool hasCharges = payload.Params.TryGetValue("attack_charges", out charges);
            if (expected.Charges == null)
            {
                Assert.False(hasCharges, skillId + " 不该有次数");
            }
            else
            {
                Assert.True(hasCharges, skillId + " 是次数型，缺 attack_charges 就退化成纯限时");
                Assert.Equal(expected.Charges, charges);
                // 次数型必须仍能被核销（TriggerOf 表内有消费点），否则 lint 黄 charges_without_consumer
                Assert.Equal(SkillChargeTrigger.OutgoingAttack, SkillChargeRules.TriggerOf(StatusStat.DamageConvertPct));
            }

            // ④ dmg_scale 归零：伤害块已全部退场，留着就是死数据
            Assert.Equal(0f, def.DmgScale, 3);
        }

        // ---------------------------------------------------------------- 2. 全库：附伤话术与惰性旗标归零
        [Fact]
        public void Library_HasNoElementConvertLeftovers()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            var bad = new List<string>();
            foreach (SkillDefV3 def in defs)
            {
                if (!IsElementConvertSkillId(def.SkillId)) continue;
                if (def.Empower != null && def.Empower.AttackPayload != null)
                {
                    bad.Add(def.SkillId + " 仍带 empower.attack_payload（= 附伤形态）");
                }
                foreach (SkillDefPayloadV3 p in def.Payloads)
                {
                    if (p.Kind == SkillPayloadKind.SetCooldownOrFlag)
                    {
                        bad.Add(def.SkillId + " 仍带惰性 set_cooldown_or_flag 块");
                    }
                }
                // 附伤话术（「额外附带 X% 元素伤害」）必须退场；转换话术（「转为 … 总伤不变」）必须到位。
                // 只查「额外附带」这个旧说法而不是禁「额外」二字：新文案里「不是额外附伤」正是在否定附伤，属正向措辞。
                if (def.DisplayDesc.Contains("额外附带"))
                {
                    bad.Add(def.SkillId + " 的 display_desc 仍是「额外附带」话术：" + def.DisplayDesc);
                }
                if (!def.DisplayDesc.Contains("转为") || !def.DisplayDesc.Contains("总伤不变"))
                {
                    bad.Add(def.SkillId + " 的 display_desc 没讲清转换与净增 0：" + def.DisplayDesc);
                }
                if (def.DisplayDesc.Contains("缺口") || def.DisplayDesc.Contains("待定") || def.DisplayDesc.Contains("占位"))
                {
                    bad.Add(def.SkillId + " 的 display_desc 仍留缺口话术：" + def.DisplayDesc);
                }
            }
            Assert.True(bad.Count == 0, string.Join(" / ", bad));

            // 四处惰性旗标彻底退场（全库 0 处）：留着就是「两条路径都以为对方在干活」
            string text = File.ReadAllText(LibraryPath(), Encoding.UTF8);
            foreach (string flag in new[] { "w04_convert_frost", "w04_convert_flame", "w05_convert_frost", "w05_convert_flame" })
            {
                Assert.Equal(0, CountOf(text, flag));
            }
        }

        // ---------------------------------------------------------------- 3. 全库：pct 与 type 必须成对
        [Fact]
        public void Library_EveryConvertPctHasPairedType()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            var bad = new List<string>();
            foreach (SkillDefV3 def in defs)
            {
                foreach (SkillDefPayloadV3 p in def.Payloads)
                {
                    if (p.Kind != SkillPayloadKind.ApplyBuff) continue;
                    string stat, stat2;
                    p.Params.TryGetValue("stat", out stat);
                    p.Params.TryGetValue("stat2", out stat2);
                    bool pctOnMain = string.Equals(stat, PctWire, StringComparison.Ordinal);
                    bool pctOnSecond = string.Equals(stat2, PctWire, StringComparison.Ordinal);
                    if (!pctOnMain && !pctOnSecond) continue;
                    // 同时按「成对」判：pct 在哪一边，type 就必须在另一边（否则运行时只剩半边 ⇒ 不转换，且 HUD 显示一条孤儿）
                    string other = pctOnMain ? stat2 : stat;
                    if (!string.Equals(other, TypeWire, StringComparison.Ordinal))
                    {
                        bad.Add(def.SkillId + " 的 " + PctWire + " 没有配对的 " + TypeWire);
                        continue;
                    }
                    // 元素编码必须是 1..4（越界 ⇒ 运行时拒绝转换）
                    string code = p.Params[pctOnMain ? "value2" : "value"];
                    float raw;
                    Assert.True(float.TryParse(code, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out raw), def.SkillId + " 的元素编码不是数：" + code);
                    if (ElementConvertRules.FromCode(raw) == ElementConvertElement.None)
                    {
                        bad.Add(def.SkillId + " 的元素编码越界：" + code);
                    }
                }
            }
            Assert.True(bad.Count == 0, string.Join(" / ", bad));
        }

        // ---------------------------------------------------------------- 4. 描述层：自动描述必须讲清「转成什么元素」与「总伤不变」
        [Fact]
        public void AutoDescription_StatesElementAndZeroNetGain()
        {
            // 这 18 条都是 desc_auto=true ⇒ 玩家看到的是生成串（不是 display_desc 字段），
            // 生成串必须说出目标元素（value2）且点明「总伤不变」，否则「转换」与「附伤」在文案上无法区分。
            var def = new SkillDefV3
            {
                SkillId = "W04_A09a",
                WuhunId = "W04",
                Name = "元素之矛",
                DescAuto = true,
                Delivery = SkillDelivery.Instant,
                Targeting = SkillTargeting.Self
            };
            def.Payloads.Add(new SkillDefPayloadV3
            {
                Kind = SkillPayloadKind.ApplyBuff,
                Params = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { "stat", PctWire },
                    { "value", PctValue },
                    { "stat2", TypeWire },
                    { "value2", "2" }
                }
            });

            string desc = SkillForgeDescription.Resolve(def);
            Assert.Contains("冰霜", desc);
            Assert.Contains("总伤不变", desc);
            Assert.DoesNotContain("damage_convert", desc);   // 内部线名不许漏给玩家

            // 元素编码越界 ⇒ 该句整句消失（与运行时「类型非法就不转」同一道门），且不把线名甩给玩家
            def.Payloads[0].Params = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "stat", PctWire },
                { "value", PctValue },
                { "value2", "9" }
            };
            string dirty = SkillForgeDescription.Resolve(def);
            Assert.DoesNotContain("转为", dirty);
            Assert.DoesNotContain("damage_convert", dirty);
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private static bool IsElementConvertSkillId(string skillId)
        {
            foreach (Expected e in Shapes)
            {
                if (string.Equals(e.Id, skillId, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static Expected Find(string expectedSkId)
        {
            foreach (Expected e in Shapes)
            {
                if (string.Equals(e.Id, expectedSkId, StringComparison.Ordinal)) return e;
            }
            Assert.Fail("形状表里没有这条技能：" + expectedSkId);
            return null;
        }

        private static SkillDefV3 FindDef(string skillId)
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("内置库找不到技能：" + skillId);
            return null;
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                at += needle.Length;
            }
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
