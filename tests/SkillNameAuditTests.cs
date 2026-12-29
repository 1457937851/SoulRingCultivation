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
    /// M5-09 辅助武魂审计 + 名实对齐波扩全 56 武魂红线：最初只锁 W15/W16/W17 的改名清单，
    /// 现已扩到 56 武魂全表，确保 name_base / display_desc / effect_text 与 CSV 真源的实际效果负载
    /// 一致（名匹配效果）。红线（M5-09 口径推广）：不加盾不叫「护盾」、无反伤不叫「荆棘」、
    /// 不免费不叫「免费建造」、无加速不叫「加速」、无数据支撑不写「30% 效率」、
    /// 无潜行通道不叫「潜行」、无击退不叫「击退」、不破甲不叫「破甲/穿透」、无闪避机制不叫「闪避」；
    /// school ∈ {控制, 治疗, 防御} 必须有效果支撑（判据见 spec §3.4）。
    /// </summary>
    public sealed class SkillNameAuditTests
    {
        private const string ActiveFile = "active_skill_defs.csv";
        private const string PassiveFile = "passive_skill_defs.csv";
        private const string PresentationFile = "skill_presentation.csv";

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static byte[] ReadDataFile(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return File.ReadAllBytes(path);
        }

        private static string Decode(byte[] bytes)
        {
            return new UTF8Encoding(false).GetString(bytes);
        }

        private static List<ActiveSkillRowV2> ParseActiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(Decode(ReadDataFile(ActiveFile)), ActiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static List<PassiveSkillRowV2> ParsePassiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePassiveCsv(Decode(ReadDataFile(PassiveFile)), PassiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static List<SkillPresentationRowV2> ParsePresentationRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePresentationCsv(Decode(ReadDataFile(PresentationFile)), PresentationFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static ActiveSkillRowV2 ActiveById(List<ActiveSkillRowV2> rows, string skillId)
        {
            foreach (var r in rows) if (r.SkillId == skillId) return r;
            Assert.Fail("找不到主动技：" + skillId);
            return null;
        }

        private static PassiveSkillRowV2 PassiveById(List<PassiveSkillRowV2> rows, string skillId)
        {
            foreach (var r in rows) if (r.SkillId == skillId) return r;
            Assert.Fail("找不到被动技：" + skillId);
            return null;
        }

        private static SkillPresentationRowV2 PresById(List<SkillPresentationRowV2> rows, string skillId)
        {
            foreach (var r in rows) if (r.SkillId == skillId) return r;
            Assert.Fail("找不到表现行：" + skillId);
            return null;
        }

        [Fact]
        public void ActiveCsv_M509Renames_MatchActualEffects()
        {
            var rows = ParseActiveRows();

            // 物理抗性 +18/8s：无护盾、无反伤 → 岩肤 / 藤甲
            Assert.Equal("岩肤", ActiveById(rows, "W15_A09").NameBase);
            Assert.Equal("岩肤", ActiveById(rows, "W16_A08").NameBase);
            Assert.Equal("藤甲", ActiveById(rows, "W17_A08").NameBase);

            // 实际耐力回复 +15/20s：无挖掘/采集加速 → 耐力回涌 / 体力回涌
            Assert.Equal("耐力回涌", ActiveById(rows, "W15_A05").NameBase);
            Assert.Equal("体力回涌", ActiveById(rows, "W17_A03").NameBase);

            // 描述删去未实现效果，且保留已实现口径
            Assert.DoesNotContain("免费放出", ActiveById(rows, "W16_A01").DisplayDesc);
            Assert.DoesNotContain("采集效率", ActiveById(rows, "W17_A01").DisplayDesc);
            Assert.Contains("采集增产", ActiveById(rows, "W17_A01").DisplayDesc);
            Assert.DoesNotContain("30%", ActiveById(rows, "W17_A07").DisplayDesc);
            Assert.DoesNotContain("反手打回去", ActiveById(rows, "W17_A08").DisplayDesc);
        }

        // ============================================================================================
        // 技能名实对齐波（单1）：红线闸门扩全 56 武魂
        //
        // M5-09 只覆盖 W15/W16/W17 四个辅助武魂的改名清单；本段把同一口径推广到全表：
        // 不加盾不叫「护盾」、无反伤不叫「荆棘」、无潜行通道不叫「潜行」、无击退不叫「击退」、
        // 不破甲不叫「破甲/穿透」、无闪避机制不叫「闪避」、school∈{控制,治疗,防御} 必须有效果支撑。
        // 判据与 docs/参数契约 §流派 同源，改数据时这组断言必须指向真实违规，禁止为过测放宽。
        // ============================================================================================

        /// <summary>控制类减益词表（`vuln` 只增伤不算控制 → 归伤害流）。</summary>
        private static readonly HashSet<string> ControlDebuffStats = new HashSet<string>(StringComparer.Ordinal)
        {
            "slow", "stun", "taunt", "root", "attack_slow"
        };

        /// <summary>治疗类效果块：治疗 / 净化 / 伤害分摊。</summary>
        private static readonly HashSet<string> HealPayloadWires = new HashSet<string>(StringComparer.Ordinal)
        {
            "heal_resource", "cleanse", "ally_damage_share"
        };

        /// <summary>治疗类增益槽位（吸血）。</summary>
        private static readonly HashSet<string> HealBuffStats = new HashSet<string>(StringComparer.Ordinal)
        {
            "lifesteal_pct"
        };

        /// <summary>
        /// 防御类增益槽位：护盾 / 各类抗性 / 反伤 / 格挡 / 死志护印（致死豁免，含「减伤」语义）。
        /// </summary>
        private static readonly HashSet<string> DefenseBuffStats = new HashSet<string>(StringComparer.Ordinal)
        {
            "shield_hp", "phys_res_pct", "elem_res_pct", "res_all_pct",
            "fire_res_pct", "frost_res_pct", "lightning_res_pct", "poison_res_pct",
            "reflect_pct", "block_value", "block_reduce_pct", "parry", "counter_attack",
            "death_ward"
        };

        /// <summary>该行是否带某个减益 stat（`apply_debuff:stat=`）。</summary>
        private static bool ActiveHasDebuffStat(ActiveSkillRowV2 row, HashSet<string> stats)
        {
            for (int i = 0; i < row.Payloads.Count; i++)
            {
                var p = row.Payloads[i];
                if (!string.Equals(p.WireName, "apply_debuff", StringComparison.Ordinal)) continue;
                if (stats.Contains(p.Params.GetRaw("stat") ?? "")) return true;
            }
            return false;
        }

        /// <summary>该行是否带某个增益 stat（`apply_buff:stat=` 或副属性 `stat2=`）。</summary>
        private static bool ActiveHasBuffStat(ActiveSkillRowV2 row, HashSet<string> stats)
        {
            for (int i = 0; i < row.Payloads.Count; i++)
            {
                var p = row.Payloads[i];
                if (!string.Equals(p.WireName, "apply_buff", StringComparison.Ordinal)) continue;
                if (stats.Contains(p.Params.GetRaw("stat") ?? "")) return true;
                if (stats.Contains(p.Params.GetRaw("stat2") ?? "")) return true;
            }
            return false;
        }

        /// <summary>伤害块里是否有指定伤害类型（`damage:type=` / `dot:type=` 任一段）。</summary>
        private static bool ActiveHasDamageType(ActiveSkillRowV2 row, string type)
        {
            for (int i = 0; i < row.Payloads.Count; i++)
            {
                var p = row.Payloads[i];
                bool isDamage = string.Equals(p.WireName, "damage", StringComparison.Ordinal)
                    || string.Equals(p.WireName, "dot", StringComparison.Ordinal);
                if (!isDamage) continue;
                if (string.Equals(p.Params.GetRaw("type") ?? "", type, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        [Fact]
        public void CSVs_CoverAll56Wuhun()
        {
            // 红线闸门的前提：两张技能表都覆盖 56 个武魂，漏表等于漏审。
            var act = ParseActiveRows();
            var pas = ParsePassiveRows();
            var aw = new HashSet<string>(StringComparer.Ordinal);
            var pw = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < act.Count; i++) aw.Add(act[i].WuhunId);
            for (int i = 0; i < pas.Count; i++) pw.Add(pas[i].WuhunId);
            Assert.Equal(56, aw.Count);
            Assert.Equal(56, pw.Count);
        }

        [Fact]
        public void ActiveCsv_ShieldNames_CarryRealShieldPayload()
        {
            var rows = ParseActiveRows();
            int scanned = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].NameBase.IndexOf("护盾", StringComparison.Ordinal) < 0) continue;
                scanned++;
                Assert.True(ActiveHasBuffStat(rows[i], new HashSet<string>(StringComparer.Ordinal) { "shield_hp" }),
                    "名字带「护盾」但 payload 不给护盾（shield_hp）：" + rows[i].SkillId + " " + rows[i].NameBase);
            }
            Assert.True(scanned >= 11, "护盾名族扫描行数异常：" + scanned);
        }

        [Fact]
        public void ActiveCsv_ThornsNames_CarryRealReflectPayload()
        {
            var rows = ParseActiveRows();
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].NameBase.IndexOf("荆棘", StringComparison.Ordinal) < 0) continue;
                Assert.True(ActiveHasBuffStat(rows[i], new HashSet<string>(StringComparer.Ordinal) { "reflect_pct" }),
                    "名字带「荆棘」但 payload 不给反伤（reflect_pct）：" + rows[i].SkillId + " " + rows[i].NameBase);
            }
        }

        [Fact]
        public void ActiveCsv_StealthClaimName_IsRetired()
        {
            // 全仓唯一「脱仇恨」通道 = dash_move 的 mode=burrow_ambush
            // （TraversalRuntime.SetThreatDropped 只在该分支被调用；shadow_dash 是短闪不是潜行）。
            // A5（§1.6 第2条）：本波改名后该名零命中，原「名字带潜行 → 必须 dash_move+burrow_ambush」
            // 的条件判据在零命中行上等于不设防（回潮不会被抓），故升级为 **断言零出现**。
            // 退役明细：B21_A03 血雾潜行→血雾领域、B26_A04 灰羽潜行→灰羽炎击、
            // B18_A07 雪影潜行→雪影突进、B23_A04 骨浪潜行→骨浪突进。
            // 若将来真做潜行通道并要重新启用该名，须把本条改回条件判据。
            var rows = ParseActiveRows();
            for (int i = 0; i < rows.Count; i++)
            {
                Assert.True(rows[i].NameBase.IndexOf("潜行", StringComparison.Ordinal) < 0,
                    "主动名字含已退役宣称「潜行」（全仓零脱仇恨消费通道）：" + rows[i].SkillId + " " + rows[i].NameBase);
            }
        }

        [Fact]
        public void ActiveCsv_KnockbackClaimName_IsRetired()
        {
            // A5（§1.6 第2条）：主动「击退」名已退役，锁定零出现。
            // 【订正】原注释「名字承诺的效果没有端内消费点」是事实错误：payload 的 `knockback=`
            // 确有真人消费点——AoE 多目标命中构造 src/SkillPayloadExecutor.cs:400-403
            // `hit.m_pushForce = 10f * p.KnockbackMul`（W03_A02 雷霆重击 knockback=4 正在用）。
            // 真实理由有两条：
            //   ① 通道随投送形态漂移——标记引爆路径（SkillPayloadExecutor.cs:1265-1275 第二处 new HitData()）
            //      不带击退，同一数值在不同投送形态下表现不一致（记债⑤），编辑器能填但不保证生效；
            //   ② 本波被改名的两条技能（B07_A07 击退→铁背震慑、B25_A02 骸震击退→骸震炎爆）自身
            //      payload 无 knockback 参数，名字与效果不符。
            // 将来若给技能加 knockback 参数并要重新启用「击退」名，须把本条改回条件判据
            // （名字带击退 → payload 必须有 knockback）。
            // 被动侧「击退」不同：knockback_pct 是真通道且 8 行合法名在用，条件判据保留
            // （见 PassiveCsv_KnockbackNames_HaveSupport）。
            var rows = ParseActiveRows();
            for (int i = 0; i < rows.Count; i++)
            {
                Assert.True(rows[i].NameBase.IndexOf("击退", StringComparison.Ordinal) < 0,
                    "主动名字含已退役宣称「击退」（本波改名两技能自身无 knockback 参数，且该通道随投送形态漂移）：" + rows[i].SkillId + " " + rows[i].NameBase);
            }
        }

        [Fact]
        public void ActiveCsv_ArmorBreakNames_CarryVulnOrPierce()
        {
            var rows = ParseActiveRows();
            for (int i = 0; i < rows.Count; i++)
            {
                string name = rows[i].NameBase;
                bool claimsBreak = name.IndexOf("破甲", StringComparison.Ordinal) >= 0;
                bool claimsPierce = name.IndexOf("穿透", StringComparison.Ordinal) >= 0;
                if (!claimsBreak && !claimsPierce) continue;
                bool hasVuln = ActiveHasDebuffStat(rows[i], new HashSet<string>(StringComparer.Ordinal) { "vuln" });
                // 「穿透」可由穿刺伤害类型本身支撑（穿透箭 = 穿刺箭）；「破甲」必须真降防（vuln）。
                bool ok = claimsBreak
                    ? hasVuln
                    : (hasVuln || ActiveHasDamageType(rows[i], "pierce"));
                Assert.True(ok, "名字带「破甲/穿透」但无破甲/穿刺支撑：" + rows[i].SkillId + " " + name);
            }
        }

        [Fact]
        public void ActiveCsv_RetiredClaimNames_MustNotReturn()
        {
            // 裁决修正轮（§1.5 第5条）：三条历史名字承诺的是全仓没通道（或与 payload 矛盾）的效果，
            // 改名后只留下红线防回退（红线风格与 M5-09 一致：不加盾不叫护盾 → 无通道不叫该名）。
            //  ① 「团队加速」=移速语义，但 W13_A07/B04_A09 实为团队加伤（damage_pct=15）；
            //     团队移速通道存在（apply_buff:stat=move_speed_pct + allies 瞄准），真要用这名字必须有对应 payload。
            //  ② 「精神控制」=控制语义（slow/stun/taunt/root/attack_slow），S06_A09 实为纯穿刺伤害。
            //  ③ 「建造加速」=建造速度语义，全仓**无任何**建造速度 stat（SkillV2Enums 的 buff stat 词表里
            //     只有 build_cost_scale_pct = 省材折扣，没有 build_speed*），因此这名字永远无支撑 = 不得出现。
            var rows = ParseActiveRows();
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.NameBase.IndexOf("团队加速", StringComparison.Ordinal) >= 0)
                {
                    bool teamMove = ActiveHasBuffStat(row, new HashSet<string>(StringComparer.Ordinal) { "move_speed_pct" })
                        && row.Targeting == SkillTargeting.AlliesRadius;
                    Assert.True(teamMove, "名字带「团队加速」但无团队移速支撑（allies_radius + move_speed_pct）：" + row.SkillId);
                }
                if (row.NameBase.IndexOf("精神控制", StringComparison.Ordinal) >= 0)
                {
                    Assert.True(ActiveHasDebuffStat(row, ControlDebuffStats),
                        "名字带「精神控制」但无控制类减益（slow/stun/taunt/root/attack_slow）：" + row.SkillId);
                }
                if (row.NameBase.IndexOf("建造加速", StringComparison.Ordinal) >= 0)
                {
                    Assert.Fail("名字带「建造加速」但全仓无建造速度通道（build_cost_scale_pct 是省材折扣，不是加速）：" + row.SkillId);
                }
            }
        }

        [Fact]
        public void ActiveCsv_DodgeNames_CarryDisplacement()
        {
            var rows = ParseActiveRows();
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].NameBase.IndexOf("闪避", StringComparison.Ordinal) < 0) continue;
                Assert.Equal(SkillDelivery.DashMove, rows[i].Delivery);
            }
        }

        [Fact]
        public void PassiveCsv_RetiredClaimNames_AreGone()
        {
            // 被动侧无载体可补：破甲/穿透/穿鳞/穿躯（无降防）、潜行（无脱仇恨通道）一律不得作为名字。
            // （「荆棘」不列：被动反伤走 on_hit_taken 的 damage_pct，名字仍属风味可保留；本表当前也无该名。）
            // A5（§1.6 第2条）：「闪避」从「有 move_speed_pct 就允许」的条件判据升级为**零出现**
            // ——被动侧没有任何闪避/格挡机制，只有移速+耐力，零命中行上条件判据不设防。
            var rows = ParsePassiveRows();
            var banned = new[] { "破甲", "穿透", "穿鳞", "穿躯", "潜行", "闪避" };
            for (int i = 0; i < rows.Count; i++)
            {
                for (int j = 0; j < banned.Length; j++)
                {
                    Assert.True(rows[i].NameBase.IndexOf(banned[j], StringComparison.Ordinal) < 0,
                        "被动名字含已退役宣称「" + banned[j] + "」：" + rows[i].SkillId + " " + rows[i].NameBase);
                }
            }
        }

        [Fact]
        public void PassiveCsv_KnockbackNames_HaveSupport()
        {
            // 主动侧「击退」已零出现（见 ActiveCsv_KnockbackClaimName_IsRetired）；被动侧不同：
            // knockback_pct 是真通道、8 行合法名在用，故保留条件判据（真咬分支，不得降级为零出现）。
            var rows = ParsePassiveRows();
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.NameBase.IndexOf("击退", StringComparison.Ordinal) >= 0)
                {
                    Assert.True(row.Effects.Has("knockback_pct"),
                        "被动名字带「击退」但无 knockback_pct：" + row.SkillId + " " + row.NameBase);
                }
            }
        }

        [Fact]
        public void ActiveCsv_SchoolClaims_HaveEffectSupport()
        {
            // §流派判据：控制=控制类减益、治疗=治疗/净化/分摊/吸血、防御=护盾/抗性/反伤/格挡。
            // 声称这三流却没有任何支撑效果的行 = 错标，必须改成实际效果所属流派。
            var rows = ParseActiveRows();
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.School == "控制")
                {
                    Assert.True(ActiveHasDebuffStat(row, ControlDebuffStats),
                        "流派=控制 但无控制类减益（slow/stun/taunt/root/attack_slow）：" + row.SkillId + " " + row.NameBase);
                }
                else if (row.School == "治疗")
                {
                    bool ok = false;
                    for (int j = 0; j < row.Payloads.Count; j++)
                    {
                        if (HealPayloadWires.Contains(row.Payloads[j].WireName)) ok = true;
                    }
                    if (!ok) ok = ActiveHasBuffStat(row, HealBuffStats);
                    Assert.True(ok,
                        "流派=治疗 但无治疗/净化/分摊/吸血支撑：" + row.SkillId + " " + row.NameBase);
                }
                else if (row.School == "防御")
                {
                    Assert.True(ActiveHasBuffStat(row, DefenseBuffStats),
                        "流派=防御 但无护盾/抗性/反伤/格挡支撑：" + row.SkillId + " " + row.NameBase);
                }
            }
        }

        [Fact]
        public void PassiveCsv_B05FrostDragon_AllFrostResistance()
        {
            // 霜龙（B05）：wuhun.csv form_kit=drake_whelp、active_skill_defs 全 type=frost，被动侧不得再留火主题。
            // P07 的 scope_tag 不只是文案：PassiveRuntime.ExecuteTrueBodyPulse 拿它当领域脉冲的元素
            // （fire/frost/lightning/poison 直接转 primaryType+element），写成 fire 就会真的喷火焰伤害。
            var rows = ParsePassiveRows();

            var p01 = PassiveById(rows, "B05_P01");
            Assert.False(p01.Effects.Has("fire_res_pct"), "B05_P01 仍写 fire_res_pct（霜龙被动全套冰抗）");
            Assert.True(p01.Effects.Has("frost_res_pct"), "B05_P01 缺 frost_res_pct");
            Assert.Equal(10f, p01.Effects.GetFloat("frost_res_pct", 0f));
            Assert.Contains("冰霜抗性", p01.DisplayDesc);
            Assert.DoesNotContain("火焰", p01.DisplayDesc);
            Assert.DoesNotContain("灼", p01.DisplayDesc);

            var p07 = PassiveById(rows, "B05_P07");
            Assert.False(p07.Effects.Has("fire_res_pct"), "B05_P07 仍写 fire_res_pct");
            Assert.Equal(6f, p07.Effects.GetFloat("frost_res_pct", 0f));   // 值 6 不变，只换元素键
            Assert.Equal(3f, p07.Effects.GetFloat("hp_max_pct", 0f));      // 同条目另一维不得抹掉
            Assert.Equal(PassiveScopeTags.Frost, p07.ScopeTag);
            Assert.Contains("冰霜抗性", p07.DisplayDesc);
            Assert.DoesNotContain("火焰", p07.DisplayDesc);

            // 逐行洗一遍 B05 全部被动：wire 与措辞两轴都不许再有火主题
            foreach (var row in rows)
            {
                if (row.WuhunId != "B05") continue;
                Assert.False(row.Effects.Has("fire_res_pct"), "B05 被动仍带火抗键：" + row.SkillId);
                Assert.False(string.Equals(row.ScopeTag, PassiveScopeTags.Fire, StringComparison.Ordinal),
                    "B05 被动仍是 fire 流派：" + row.SkillId);
                Assert.DoesNotContain("火焰", row.DisplayDesc);
                Assert.DoesNotContain("烈焰", row.DisplayDesc);
                Assert.DoesNotContain("灼", row.DisplayDesc);
            }
        }

        [Fact]
        public void ActiveCsv_B05FrostDragon_AllFrostResistance()
        {
            // T-b05 续微修：主动侧同族同步。A09「龙鳞」原先写 fire_res_pct /「火焰抗性」，
            // 是霜龙全套冰抗在主动表里的唯一火残留；现键与措辞都走冰霜，值 18 / 时长 8 不动。
            // 技能名「龙鳞」元素中性，保留不改（不随元素改名）。
            var rows = ParseActiveRows();

            var a09 = ActiveById(rows, "B05_A09");
            Assert.False(ActiveHasBuffStat(a09, new HashSet<string>(StringComparer.Ordinal) { "fire_res_pct" }),
                "B05_A09 仍写 fire_res_pct（霜龙主动全套冰抗）");
            Assert.True(ActiveHasBuffStat(a09, new HashSet<string>(StringComparer.Ordinal) { "frost_res_pct" }),
                "B05_A09 缺 frost_res_pct");

            bool sawResBuff = false;
            for (int i = 0; i < a09.Payloads.Count; i++)
            {
                var p = a09.Payloads[i];
                if (!string.Equals(p.WireName, "apply_buff", StringComparison.Ordinal)) continue;
                if (!string.Equals(p.Params.GetRaw("stat") ?? "", "frost_res_pct", StringComparison.Ordinal)) continue;
                sawResBuff = true;
                Assert.Equal("18", p.Params.GetRaw("value"));      // 换元素键不动数值
                Assert.Equal("8", p.Params.GetRaw("duration"));    // 换元素键不动时长
            }
            Assert.True(sawResBuff, "B05_A09 的 apply_buff 里没有 frost_res_pct 段");

            Assert.Contains("冰霜抗性", a09.DisplayDesc);
            Assert.DoesNotContain("火焰", a09.DisplayDesc);
            Assert.DoesNotContain("灼", a09.DisplayDesc);

            // 逐行洗一遍 B05 全部主动：payload 键与措辞两轴都不许再有火主题
            int scanned = 0;
            foreach (var row in rows)
            {
                if (row.WuhunId != "B05") continue;
                scanned++;
                Assert.False(ActiveHasBuffStat(row, new HashSet<string>(StringComparer.Ordinal) { "fire_res_pct" }),
                    "B05 主动仍带火抗键：" + row.SkillId);
                Assert.DoesNotContain("火焰", row.DisplayDesc);
                Assert.DoesNotContain("烈焰", row.DisplayDesc);
                Assert.DoesNotContain("灼", row.DisplayDesc);
            }
            Assert.True(scanned >= 9, "B05 主动扫描行数异常（防扫描空转）：" + scanned);
        }

        [Fact]
        public void PresentationCsv_EmbeddedNames_MatchDefsNames()
        {
            // effect_text 是 display_desc 的兜底与编舞日志消费源：内嵌「名」必须与 defs 的 name_base 逐行一致，
            // 否则改名/改效果后玩家看到的还是旧名字（技能名实对齐波修掉的 5 条存量漂移就是这一类）。
            // 【2026-12-24 器武魂音效批】新增 19 条 v4-only 表现行（13 条 W 槽 10~12/槽 10 + 6 条 SHARED_*，
            // 主被动 CSV 无行）不走「「名」」口径：其 effect_text 逐字取 v4 对应技能首变体的 display_desc
            // （仅将换行符扁平化为「；」）。
            // [表现表描述同步批 · 2026-12-25] 组合拳批改了 v4 描述后，17 条 v4-only 表现行 effect_text 已按新
            // v4 display_desc 对齐（另 2 条原本相等）；临时「差异集 == 登记清单」白名单已撤，恢复 19 行逐字相等锁。
            var act = ParseActiveRows();
            var pas = ParsePassiveRows();
            var pres = ParsePresentationRows();
            var byId = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < act.Count; i++) byId[act[i].SkillId] = act[i].NameBase;
            for (int i = 0; i < pas.Count; i++) byId[pas[i].SkillId] = pas[i].NameBase;

            var extraIds = new HashSet<string>(RealPresentationExtraIds.Derive(), StringComparer.Ordinal);
            Assert.Equal(FourCsvValidator.ExpectedExtraPresentationCount, extraIds.Count);
            SkillBaselineLoadResult v4 = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            Assert.Equal(SkillBaselineLoadStatus.Loaded, v4.Status);
            var v4DescByBase = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (SkillDefV3 def in v4.Defs)
            {
                if (def.Kind != SkillDefKind.Active) continue;
                IReadOnlyList<string> keys = SkillIdFormat.PresentationKeyCandidates(def.SkillId);
                if (keys.Count == 0) continue;
                string baseId = keys[keys.Count - 1];
                if (!v4DescByBase.ContainsKey(baseId)) v4DescByBase[baseId] = (def.DisplayDesc ?? "").Replace("\r", "").Replace("\n", "；");
            }

            int extraSeen = 0;
            for (int i = 0; i < pres.Count; i++)
            {
                var row = pres[i];
                if (extraIds.Contains(row.SkillId))
                {
                    extraSeen++;
                    string expectDesc;
                    Assert.True(v4DescByBase.TryGetValue(row.SkillId, out expectDesc), "v4 内置库找不到该 v4-only 基 ID 首变体：" + row.SkillId);
                    Assert.Equal(expectDesc, row.EffectText);
                    continue;
                }
                string name;
                Assert.True(byId.TryGetValue(row.SkillId, out name), "表现行没有对应的技能定义：" + row.SkillId);
                int l = row.EffectText.IndexOf('「');
                int r = row.EffectText.IndexOf('」');
                Assert.True(l >= 0 && r > l, "表现行缺内嵌「名」：" + row.SkillId);
                Assert.Equal(name, row.EffectText.Substring(l + 1, r - l - 1));
            }
            Assert.Equal(extraIds.Count, extraSeen);
        }

        [Fact]
        public void ActiveCsv_RealignWaveRenames_MatchActualEffects()
        {
            // 本波改名清单锁定（旧名 → 新名方向，防回退）：名字贴实际效果。
            var rows = ParseActiveRows();
            Assert.Equal("铁背震慑", ActiveById(rows, "B07_A07").NameBase);   // 钝击+眩晕1.5s，无击退
            Assert.Equal("骸震炎爆", ActiveById(rows, "B25_A02").NameBase);   // 身周火焰爆发
            Assert.Equal("血雾领域", ActiveById(rows, "B21_A03").NameBase);   // persistent_zone + 持续伤害
            Assert.Equal("灰羽炎击", ActiveById(rows, "B26_A04").NameBase);   // 单体火焰
            Assert.Equal("雪影突进", ActiveById(rows, "B18_A07").NameBase);   // dash + 冰霜
            Assert.Equal("骨浪突进", ActiveById(rows, "B23_A04").NameBase);   // dash + 剧毒
            Assert.Equal("幽影短闪", ActiveById(rows, "B14_A02").NameBase);   // shadow_dash 无敌短闪，非潜行
            Assert.Equal("古木硬化", ActiveById(rows, "S02_A05").NameBase);   // 仅抗性，无反伤通道

            // 裁决修正轮追加改名 4 条（名字不得承诺无通道的效果）：
            //  W13_A07 / B04_A09 原「团队加速」实为团队加伤（damage_pct=15）→ 各自武魂主题名，避免跨表混淆
            //  W16_A06 原「建造加速」实为省材折扣（build_cost_scale_pct），全仓无建造速度通道
            //  S06_A09 原「精神控制」实为纯穿刺伤害，无任何控制减益
            //  另：W12_A04「荆棘反伤」→「荆棘甲」与 A03 区分
            Assert.Equal("灵风战意", ActiveById(rows, "W13_A07").NameBase);
            Assert.Equal("鹿群激昂", ActiveById(rows, "B04_A09").NameBase);
            Assert.Equal("巧工省料", ActiveById(rows, "W16_A06").NameBase);
            Assert.Equal("蜂针贯刺", ActiveById(rows, "S06_A09").NameBase);
            Assert.Equal("荆棘甲", ActiveById(rows, "W12_A04").NameBase);
            // 团队加伤名的 payload 支撑：友军 damage_pct=15/15s，desc 写的是伤害不是移速
            foreach (string id in new[] { "W13_A07", "B04_A09" })
            {
                var row = ActiveById(rows, id);
                Assert.Equal(SkillTargeting.AlliesRadius, row.Targeting);
                Assert.True(ActiveHasBuffStat(row, new HashSet<string>(StringComparer.Ordinal) { "damage_pct" }),
                    id + " 应带团队 damage_pct 支撑");
                Assert.Contains("友军伤害提升 15", row.DisplayDesc);
            }
        }

        [Fact]
        public void PassiveCsv_RealignWaveRenames_MatchActualEffects()
        {
            var rows = ParsePassiveRows();
            // 破甲族 6 条：effects=damage_pct+stagger_pct，无降防 → 重击主题
            Assert.Equal("斧刃重击", PassiveById(rows, "W02_P03").NameBase);
            Assert.Equal("锤势重击", PassiveById(rows, "W03_P05").NameBase);
            Assert.Equal("枪芒重击", PassiveById(rows, "W04_P03").NameBase);
            Assert.Equal("弩矢重击", PassiveById(rows, "W08_P02").NameBase);
            Assert.Equal("巨斧重击", PassiveById(rows, "W20_P03").NameBase);
            Assert.Equal("巨锤重击", PassiveById(rows, "W21_P06").NameBase);
            // A1（§1.6 第2条）：desc 残留「破甲之余」同步清理——这 6 条 effects 只有
            // damage_pct + stagger_pct，零降防通道，desc 不得再承诺破甲/穿透，改说削韧。
            foreach (string id in new[] { "W02_P03", "W03_P05", "W04_P03", "W08_P02", "W20_P03", "W21_P06" })
            {
                var armorBreak = PassiveById(rows, id);
                Assert.DoesNotContain("破甲", armorBreak.DisplayDesc);
                Assert.DoesNotContain("穿透", armorBreak.DisplayDesc);
                Assert.Contains("削韧", armorBreak.DisplayDesc);
            }
            // 纯伤 3 条：无穿甲
            Assert.Equal("重剑锋芒", PassiveById(rows, "W19_P03").NameBase);
            Assert.Equal("骨齿锐咬", PassiveById(rows, "B23_P03").NameBase);
            Assert.Equal("烬刺蓄势", PassiveById(rows, "B28_P02").NameBase);
            // 闪避族 15 条：effects=移速+耐力，无闪避机制
            var dodgeFamily = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "W04_P04", "枪步轻身" }, { "W06_P04", "暗刃疾步" }, { "W07_P06", "游猎疾步" },
                { "W13_P04", "腾跃轻身" }, { "B01_P05", "疾步轻身" }, { "B04_P02", "轻灵跃步" },
                { "B06_P05", "潮行轻身" }, { "B12_P04", "血翼疾行" }, { "B13_P01", "蝠影轻掠" },
                { "B14_P02", "幽魂轻身" }, { "B14_P04", "阴风疾步" }, { "B16_P05", "缚丝疾步" },
                { "S06_P04", "蜂翼疾步" }, { "B18_P05", "雪影轻身" }, { "B23_P05", "鳞滑疾行" }
            };
            foreach (var kv in dodgeFamily)
            {
                Assert.Equal(kv.Value, PassiveById(rows, kv.Key).NameBase);
            }

            // 裁决修正轮：B18_P03「霜爪裂风」scope=slash → frost（本波芬里整池改冰霜的连坐修复）
            var p03 = PassiveById(rows, "B18_P03");
            Assert.Equal("frost", p03.ScopeTag);
            Assert.Contains("冰霜", p03.DisplayDesc);
            Assert.DoesNotContain("斩击", p03.DisplayDesc);
        }

        [Fact]
        public void ActiveCsv_RealignWaveEffectDeltas_MatchDisplayDesc()
        {
            // 补效果行的 desc 与 payload 同源（玩家看到的就是实际数值）。
            var rows = ParseActiveRows();

            // 缴械：补 attack_slow 25%/1.5s
            Assert.Contains("攻速降低 25%", ActiveById(rows, "W05_A05").DisplayDesc);
            // 破甲弩：补 vuln 20%/6s（该项原本无任何减益，可干净追加）
            Assert.Contains("受到的伤害提高 20%", ActiveById(rows, "W08_A03").DisplayDesc);
            // 破盾（W03_A03/W21_A03）：裁决修正轮——名字承诺「破盾」优先于原来的减速，
            // 在 `apply_debuff` 无 `stat2` 副属性通道（schema 单减益限制，见 SkillV2Enums.cs:643-647；
            // stat2 只在 apply_buff 侧 SkillPrimitivePlan.cs:1351-1370 解析）的前提下
            // 只能二选一，故 **slow → vuln=20/6s**（先例 W01_A03 破甲刺），desc 与 payload 同步、零减速残词。
            // 同一 kind 不得重复声明 = 一个技能最多带一个减益，所以这里锁「恰好 1 个 apply_debuff 且必须是 vuln」。
            foreach (string id in new[] { "W03_A03", "W21_A03" })
            {
                var row = ActiveById(rows, id);
                int debuffs = 0;
                string debuffStat = null;
                for (int i = 0; i < row.Payloads.Count; i++)
                {
                    var p = row.Payloads[i];
                    if (!string.Equals(p.WireName, "apply_debuff", StringComparison.Ordinal)) continue;
                    debuffs++;
                    debuffStat = p.Params.GetRaw("stat");
                    Assert.Equal("20", p.Params.GetRaw("value"));
                    Assert.Equal("6", p.Params.GetRaw("duration"));
                }
                Assert.Equal(1, debuffs);
                Assert.Equal("vuln", debuffStat);
                Assert.Contains("受到的伤害提高 20%", row.DisplayDesc);
                Assert.DoesNotContain("移速", row.DisplayDesc);
            }
            // 荆棘反伤：补 reflect_pct 20%/8s
            Assert.Contains("反伤", ActiveById(rows, "W12_A03").DisplayDesc);
            // 荆棘甲（原「荆棘反伤」，裁决轮改名与 A03 区分）：stat2 双挂保留（抗性 + 反伤）
            Assert.Contains("反弹 20%", ActiveById(rows, "W12_A04").DisplayDesc);
            Assert.Contains("物理抗性提升 18%", ActiveById(rows, "W12_A04").DisplayDesc);
            // 灼烧：补 5 秒火焰持续伤害
            Assert.Contains("5 秒火焰持续伤害", ActiveById(rows, "S05_A07").DisplayDesc);
            // 闪电链：chain_jump count=5
            Assert.Equal(SkillDelivery.ChainJump, ActiveById(rows, "S01_A05").Delivery);
            Assert.Contains("5 个目标", ActiveById(rows, "S01_A05").DisplayDesc);
            // 地刺：改 aoe 形状
            Assert.Equal(SkillTargeting.EnemyCirclePoint, ActiveById(rows, "W15_A03").Targeting);
            // 盾冲 / 冲撞族 / 护盾冲锋：补 dash_move distance=6
            foreach (string id in new[] { "W18_A06", "W11_A02", "B04_A01", "B07_A02", "S01_A01", "W12_A05" })
            {
                Assert.Equal(SkillDelivery.DashMove, ActiveById(rows, id).Delivery);
                Assert.Equal("6", ActiveById(rows, id).DeliveryParams.GetRaw("distance"));
            }
            // 护盾族：shield_hp=60/12s
            foreach (string id in new[]
            {
                "W08_A08", "W10_A06", "W12_A05", "B02_A06", "B07_A05", "B09_A07",
                "B15_A07", "B21_A06", "B22_A07", "S02_A02", "S06_A04", "W11_A04"
            })
            {
                Assert.Contains("60 点护盾", ActiveById(rows, id).DisplayDesc);
            }
            // B18 芬里整池：斩击 → 冰霜（damage + dot 同步）
            // N5（§1.6 第2条）：补「至少一个带 type 的 payload」守卫，与毒系 anyType 写法统一——
            // 否则某行 payload 全无 type 时循环体空转、断言静默通过（假绿）。
            foreach (string id in new[] { "B18_A01", "B18_A02", "B18_A03", "B18_A04", "B18_A05", "B18_A07" })
            {
                var row = ActiveById(rows, id);
                bool anyType = false;
                for (int i = 0; i < row.Payloads.Count; i++)
                {
                    var p = row.Payloads[i];
                    if (!p.Params.Has("type")) continue;
                    anyType = true;
                    Assert.Equal("frost", p.Params.GetRaw("type"));
                }
                Assert.True(anyType, id + " 应带伤害类型");
            }
            // 毒系 6 条：穿刺/钝击 → 剧毒
            foreach (string id in new[] { "B16_A02", "B16_A07", "S06_A02", "S06_A05", "S03_A02", "S03_A07" })
            {
                var row = ActiveById(rows, id);
                bool anyType = false;
                for (int i = 0; i < row.Payloads.Count; i++)
                {
                    var p = row.Payloads[i];
                    if (!p.Params.Has("type")) continue;
                    anyType = true;
                    Assert.Equal("poison", p.Params.GetRaw("type"));
                }
                Assert.True(anyType, id + " 应带伤害类型");
            }
            // 矮人铁雷：payload 是穿刺，desc 不再写钝击
            Assert.DoesNotContain("钝击", ActiveById(rows, "B22_A04").DisplayDesc);
            Assert.Contains("穿刺", ActiveById(rows, "B22_A04").DisplayDesc);
            // 天工造物（W16_A01）：工程护盾确有实现（WorldHookRuntime→W16BuildRuntime.RepairNearbyAndShield），
            // desc 补上数值口径，与常量同源（SkillWorldHookRules.EngineerShieldHpRatio=0.10 / HpFloor=10 / 上限 400；
            // W16BuildPatches.EngineerShieldSeconds=10）。
            Assert.Contains("最大生命 10%", ActiveById(rows, "W16_A01").DisplayDesc);
            Assert.Contains("持续 10 秒", ActiveById(rows, "W16_A01").DisplayDesc);
            // N3（§1.6 第2条）：保底/上限两个数值一并锁住（常量真源
            // SkillWorldHookRules.cs:788 EngineerShieldHpFloor=10f、:791 MaxEngineerShieldHp=400f），
            // 只锁比例不锁区间的话，desc 写了「最少 500 点」这类错值也不会被抓。
            Assert.Contains("最少 10 点", ActiveById(rows, "W16_A01").DisplayDesc);
            Assert.Contains("最多 400 点", ActiveById(rows, "W16_A01").DisplayDesc);
        }

        [Fact]
        public void PassiveCsv_M509Renames_MatchActualEffects()
        {
            var rows = ParsePassiveRows();

            Assert.Equal("铁肩负重", PassiveById(rows, "W16_P02").NameBase);   // 实际负重 +30
            Assert.Equal("矿囊加固", PassiveById(rows, "W15_P04").NameBase);   // 实际削韧 +负重
            Assert.Equal("省力搬运", PassiveById(rows, "W16_P04").NameBase);   // 实际省耐 +负重
            Assert.Equal("省力搬运", PassiveById(rows, "W17_P03").NameBase);   // 实际省耐 +负重
        }

        [Fact]
        public void PresentationCsv_M509EffectText_SyncsRenamedNames()
        {
            var rows = ParsePresentationRows();

            var expected = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "W15_A05", "耐力回涌" }, { "W15_A09", "岩肤" }, { "W16_A08", "岩肤" },
                { "W17_A03", "体力回涌" }, { "W17_A08", "藤甲" },
                { "W15_P04", "矿囊加固" }, { "W16_P02", "铁肩负重" },
                { "W16_P04", "省力搬运" }, { "W17_P03", "省力搬运" }
            };
            foreach (var kv in expected)
            {
                Assert.Contains("「" + kv.Value + "」", PresById(rows, kv.Key).EffectText);
            }
        }

        [Fact]
        public void PresentationCsv_RealignWaveDrifts_FollowDefs()
        {
            // effect_text 是 display_desc 的兜底与编舞日志消费源；抗性/效果口径必须与 defs 同源，
            // 不能凭意象写一个 defs 没有的抗性。
            var pres = ParsePresentationRows();
            // B05_P07 真身龙形：霜龙冰抗全套（T-b05）后 defs 是 frost_res_pct=6（冰霜抗性）
            // → effect_text 必须冰抗口径；此前是反向漂移（defs 写火、文本写冰），现两边统一到冰。
            string b05 = PresById(pres, "B05_P07").EffectText;
            Assert.Contains("冰霜抗性", b05);
            Assert.DoesNotContain("灼伤", b05);
            Assert.DoesNotContain("发烫", b05);
            Assert.DoesNotContain("冻伤", b05);
            Assert.DoesNotContain("发冷", b05);
            // 裁决修正轮改名 4 条 + 荆棘甲：内嵌名同步（与 defs 一致），且不再残留旧名
            foreach (var kv in new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "W13_A07", "灵风战意" }, { "B04_A09", "鹿群激昂" },
                { "W16_A06", "巧工省料" }, { "S06_A09", "蜂针贯刺" },
                { "W12_A04", "荆棘甲" }
            })
            {
                string text = PresById(pres, kv.Key).EffectText;
                Assert.Contains("「" + kv.Value + "」", text);
                Assert.DoesNotContain("团队加速", text);
                Assert.DoesNotContain("建造加速", text);
                Assert.DoesNotContain("精神控制", text);
            }
        }

        [Fact]
        public void PresentationCsv_RealignWaveDashRows_LoseWeaponAnimKeepDefDisplacement()
        {
            // P1（§1.6 第2条）：6 条新 dash 行（盾冲/头盔冲撞/鹿角冲撞/铁背冲撞/雷角冲撞/护盾冲锋）。
            //
            // 【表现层归零波补完 2026-12-07 翻牌】旧断言锁的是「presentation 的 anim_spec 带 dash:6，
            // 保证 UI 的『（带位移）』徽标」（`PresentationResourceCatalog.HasDisplacement` 只认 anim_spec 里的
            // dash:/back: 关键字）。本次决策把全表武器攻击动画归零 ⇒ 这 6 行的 anim_spec 一律变成 `none`，
            // dash: 标注随之消失 ⇒ 旧断言在新数据下必红。**这不是置信度放宽，是判据换宿主**：
            // ① 首先，投送层早已负责真实位移（delivery=dash_move 走 TraversalRuntime/SkillDashSweep，
            //    编排层 `PlayTriggers` 在 dash_move 分支里 dashForward 恒传 0）——anim_spec 的 dash:6 从来不驱动位移，
            //    只当徽标标记；
            // ② 其次，位移真源在 defs 侧，已由 `ActiveCsv_RealignWaveEffectDeltas_MatchDisplayDesc` 单独锁住。
            // 故本锁改为两半：表现行必须是 `none`（归零不许回退）+ defs 侧位移标注必须仍在（真位移不许丢）。
            // 代价：UI 面板的「（带位移）」徽标对这 6 行不再显示（已计入归零波报告偏差项）。
            var pres = ParsePresentationRows();
            var defs = ParseActiveRows();
            foreach (string id in new[] { "W18_A06", "W11_A02", "W12_A05", "B04_A01", "B07_A02", "S01_A01" })
            {
                var row = PresById(pres, id);
                Assert.Equal("none", row.AnimSpec);
                Assert.False(PresentationResourceCatalog.HasDisplacement(row.AnimSpec),
                    "归零成 none 后不该再命中位移徽标判据：" + id + " = " + row.AnimSpec);

                // 位移真源（不可回退）：defs 侧仍是 dash_move + 6 米
                Assert.Equal(SkillDelivery.DashMove, ActiveById(defs, id).Delivery);
                Assert.Equal("6", ActiveById(defs, id).DeliveryParams.GetRaw("distance"));
            }
        }

        [Fact]
        public void AliasMap_M509OldNames_ResolveToNewNames()
        {
            var map = new SkillAliasMap();
            // 与 SkillSystem.RegisterNameAliases 同清单（锁定 old→new 归一方向）
            map.AddNameAlias("W15", "挖掘加速", "耐力回涌");
            map.AddNameAlias("W15", "护盾", "岩肤");
            map.AddNameAlias("W15", "矿脉感知", "负重如山");
            map.AddNameAlias("W16", "护盾", "岩肤");
            map.AddNameAlias("W16", "免费建造", "省材建造");
            map.AddNameAlias("W17", "采集加速", "体力回涌");
            map.AddNameAlias("W17", "荆棘", "藤甲");
            map.AddNameAlias("W15", "矿脉感知强化", "矿囊加固");
            map.AddNameAlias("W15", "矿脉破甲", "矿脉削韧");
            map.AddNameAlias("W16", "拆解回收", "铁肩负重");
            map.AddNameAlias("W16", "采集效率", "省力搬运");
            map.AddNameAlias("W17", "采集效率", "省力搬运");

            var cases = new (string Wuhun, string Old, string New)[]
            {
                ("W15", "挖掘加速", "耐力回涌"), ("W15", "护盾", "岩肤"), ("W16", "护盾", "岩肤"),
                ("W15", "矿脉感知", "负重如山"), ("W16", "免费建造", "省材建造"),
                ("W17", "采集加速", "体力回涌"), ("W17", "荆棘", "藤甲"),
                ("W15", "矿脉感知强化", "矿囊加固"), ("W15", "矿脉破甲", "矿脉削韧"), ("W16", "拆解回收", "铁肩负重"),
                ("W16", "采集效率", "省力搬运"), ("W17", "采集效率", "省力搬运")
            };
            foreach (var c in cases)
            {
                Assert.True(map.TryResolveNameAlias(c.Wuhun, null, c.Old, out var resolved), "别名未命中：" + c.Old);
                Assert.Equal(c.New, resolved);
            }
        }

        // ---------------- 名实对齐波（2026-12-01 单1：37 条改名）别名锁 ----------------
        // 背景：单1 把 37 条技能的 name_base 改成与实际 payload 相符的新名（13 主动 + 24 被动）。
        // 旧存档里存的是旧名，别名表不做归一 ⇒ ①面板/施放走 EffectTextOf 时拿不到描述（掉进槽位回落）
        // ②下次授予会把同一技能当成“没学过”再发一次（BuildLearnedKeys 只认 Name/AliasName）。
        // 所以 36 条旧名必须能归一到新名；而 W12_A04「荆棘反伤」恰恰**不能**登记（见下方负向断言）。
        // T-b05（霜龙冰抗全套）追加 1 条 B05「龙血炽热→龙血寒凝」，共 37 条。

        [Fact]
        public void AliasMap_RealignWaveOldNames_ResolveToNewNames()
        {
            var map = new SkillAliasMap();
            // 与 SkillSystem.RegisterNameAliases 同清单（锁定 old→new 归一方向）
            foreach (var a in RealignWaveAliases)
            {
                map.AddNameAlias(a.Wuhun, a.Old, a.New);
            }

            foreach (var a in RealignWaveAliases)
            {
                Assert.True(map.TryResolveNameAlias(a.Wuhun, null, a.Old, out var resolved),
                    "别名未命中：" + a.Wuhun + " " + a.Old);
                Assert.Equal(a.New, resolved);
            }

            // 同名不同武魂：`团队加速` 同时是 W13_A07 与 B04_A09 的旧名，两条新名不同（灵风战意 / 鹿群激昂）。
            // 按武魂作用域分别登记 ⇒ 各自归一，绝不互相串味（造全局映射就会把两条武魂的技能揉成一条）。
            Assert.True(map.TryResolveNameAlias("W13", null, "团队加速", out var w13));
            Assert.Equal("灵风战意", w13);
            Assert.True(map.TryResolveNameAlias("B04", null, "团队加速", out var b04));
            Assert.Equal("鹿群激昂", b04);

            // W12_A04 旧名「荆棘反伤」故意不登记：该名仍是同武魂 W12_A03 的正式名（§1.5-4 拆名保 A03）。
            // 一旦登记，旧档里 A03 的「荆棘反伤」会被归一成 A04 的「荆棘甲」——描述与去重双双串到另一条技能。
            Assert.False(map.TryResolveNameAlias("W12", null, "荆棘反伤", out _),
                "「荆棘反伤」不得登记别名（它仍是 W12_A03 的正式名）");
        }

        [Fact]
        public void RegisterNameAliases_SourceList_CoversRealignWaveAndForbidsThornReflectAlias()
        {
            var triples = ParseHostNameAliases();

            // M5-09 十二条 + 名实对齐波三十七条（单1 的三十六条 + T-b05 霜龙一条）= 四十九条
            // （多/少一条都是清单漂移）
            Assert.Equal(M509Aliases.Length + RealignWaveAliases.Length, triples.Count);

            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in triples) set.Add(t.Wuhun + "|" + t.Old + "|" + t.New);

            foreach (var a in M509Aliases)
            {
                Assert.True(set.Contains(a.Wuhun + "|" + a.Old + "|" + a.New),
                    "M5-09 别名在宿主里丢了：" + a.Wuhun + " " + a.Old + "→" + a.New);
            }
            foreach (var a in RealignWaveAliases)
            {
                Assert.True(set.Contains(a.Wuhun + "|" + a.Old + "|" + a.New),
                    "本波别名在宿主里丢了：" + a.Wuhun + " " + a.Old + "→" + a.New);
            }

            // 禁止登记「荆棘反伤→荆棘甲」（正名与别名不许倒挂）
            foreach (var t in triples)
            {
                Assert.False(t.Old == "荆棘反伤",
                    "禁止把仍在用的正式名「荆棘反伤」登记成别名（W12_A03 会串到 W12_A04）");
                Assert.NotEqual(t.Old, t.New);
                Assert.False(string.IsNullOrEmpty(t.Wuhun), "别名必须带武魂作用域：" + t.Old);
            }

            // 同一 (武魂, 旧名) 不得映射到两个不同新名（歧义表直接静默取最后一个）
            var byKey = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var t in triples)
            {
                string key = t.Wuhun + "|" + t.Old;
                string existing;
                if (byKey.TryGetValue(key, out existing))
                {
                    Assert.Equal(existing, t.New);
                }
                byKey[key] = t.New;
            }
        }

        [Fact]
        public void RegisterNameAliases_OldNamesAreRetiredAndTargetsExist()
        {
            // 别名表必须与 CSV 真源对得上：旧名已经从该武魂池里退休（否则错归一），新名真实存在（否则目标名写错）。
            var poolNames = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var row in ParseActiveRows()) AddName(poolNames, row.WuhunId, row.NameBase);
            foreach (var row in ParsePassiveRows()) AddName(poolNames, row.WuhunId, row.NameBase);

            foreach (var t in ParseHostNameAliases())
            {
                HashSet<string> names;
                Assert.True(poolNames.TryGetValue(t.Wuhun, out names), "别名指向的武魂不在四张表里：" + t.Wuhun);
                Assert.False(names.Contains(t.Old),
                    "旧名仍是「" + t.Wuhun + "」的存活正式名，登记别名会错归一：" + t.Old);
                Assert.True(names.Contains(t.New),
                    "别名目标名不是「" + t.Wuhun + "」的任何现行技能名：" + t.Old + "→" + t.New);
            }
        }

        // ---------------- 单2 微修：dd_learnbyname 旧名归一 + 去重按 Id 锁 ----------------
        // 缺陷背景（Spec 轴裁决）：LearnSpecific 原来 ①按精确 Name 查池 ②按 (Name, WuhunId) 精确串去重。
        // 于是旧档/旧文档里的旧名（48 条别名里的任一条）学不到（池里只有新名 ⇒ 返回 null 静默失败），
        // 去重也拦不住“同一技能两种名字”：旧档存旧名时按新名再调一次会再授予一条同 id 技能。
        // 修法 = 查池前先 Aliases.TryResolveNameAlias 归一，去重改走 SkillLearnedGate（id 优先、名字/别名兜底）。
        // 【feat/learn-v3 同步】本单把「去重 → 构造条目 → 槽位 → 落盘」抽成私有 GrantNamedSkill（CSV 命中与 v3 内置库
        // 兜底两条查找面共用一份，禁第二份收尾）⇒ 去重那两行物理上讲移到了 helper 里。断言强度不变：
        // 仍然断言「已学门单源在」，只是靶面改成「LearnSpecific + GrantNamedSkill 两段合起来」，并额外收紧成**恰 1 处**
        // （比原先「在 LearnSpecific 里」更强：两段各写一份同样会被这条拦下）。
        [Fact]
        public void LearnSpecific_SourceNormalizesOldNameAndDedupesById()
        {
            string code = ExtractMethodBodyCode("SkillSystem.cs", "public static LearnedSkill LearnSpecific(");
            // 收尾两行已抽到 helper（本单）：去重靶面 = 两段合并，语义仍是「按名直授的去重只此一处」
            string grant = ExtractMethodBodyCode("SkillSystem.cs", "private static LearnedSkill GrantNamedSkill(");
            string dedup = code + "\n" + grant;

            // ① 归一调用必须在（删掉/注释掉都算回退）：剥注释后只剩可执行代码，注释里的伪调用骗不过这条
            Assert.Contains("Aliases.TryResolveNameAlias(wuhunId, null, name, out", code);
            // ② 池查找用归一后的名字 wantName，而不是原始 name
            Assert.Contains("Name == wantName", code);
            Assert.DoesNotContain("Name == name)", code);
            // ③ 去重走已学门单源（skill_id 优先 + 名字/旧名兜底），不再纯 Name 精确比较，且全链**恰 1 处**
            const string gate = "IsLearnedEntry(BuildLearnedKeys(learned)";
            int at = dedup.IndexOf(gate, StringComparison.Ordinal);
            Assert.True(at >= 0, "去重没走已学门单源：" + gate);
            Assert.True(dedup.IndexOf(gate, at + 1, StringComparison.Ordinal) < 0, "去重写了第二份：" + gate);
            Assert.DoesNotContain("learned[i].Name == name", dedup);
        }

        /// <summary>
        /// 源码锁辅助：抽方法体并剥掉注释与字符串字面量，只留可执行代码。
        /// 花括号配对与跳过规则单源在 tests/SourceLockKit.cs（本方法只管读文件 + 定位 src 路径）。
        /// </summary>
        private static string ExtractMethodBodyCode(string fileName, string signatureMarker)
        {
            string path = Path.Combine(RepoRoot(), "src", fileName);
            Assert.True(File.Exists(path), "找不到宿主源码：" + path);
            string source = File.ReadAllText(path).Replace("\r\n", "\n");
            return SourceLockKit.ExtractMethodBodyCode(source, signatureMarker);
        }

        private static void AddName(Dictionary<string, HashSet<string>> pool, string wuhun, string name)
        {
            HashSet<string> set;
            if (!pool.TryGetValue(wuhun, out set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                pool[wuhun] = set;
            }
            set.Add(name);
        }

        /// <summary>
        /// 源码锁：直接从 <c>src/SkillSystem.cs</c> 扫 `Aliases.AddNameAlias("武魂", "旧名", "新名")` 三元组。
        /// 为何不抄一份清单就算：抄的那份自己也会漂（M5-09 就是这么放过 56 武魂的）；只有读宿主源码才能抓到
        /// “测试写了、宿主没写”和“宿主多写了一条禁映射”。全仓 AddNameAlias 调用只存在 RegisterNameAliases 一处。
        /// </summary>
        private static List<(string Wuhun, string Old, string New)> ParseHostNameAliases()
        {
            string path = Path.Combine(RepoRoot(), "src", "SkillSystem.cs");
            Assert.True(File.Exists(path), "找不到宿主源码：" + path);
            string source = File.ReadAllText(path).Replace("\r\n", "\n");

            var list = new List<(string Wuhun, string Old, string New)>();
            const string marker = "Aliases.AddNameAlias(";
            int at = 0;
            while (true)
            {
                int hit = source.IndexOf(marker, at, StringComparison.Ordinal);
                if (hit < 0) break;
                int close = source.IndexOf(')', hit);
                Assert.True(close > hit, "AddNameAlias 调用没有闭合括号");
                string args = source.Substring(hit + marker.Length, close - hit - marker.Length);

                var parts = new List<string>();
                int scan = 0;
                while (scan < args.Length)
                {
                    int q1 = args.IndexOf('"', scan);
                    if (q1 < 0) break;
                    int q2 = args.IndexOf('"', q1 + 1);
                    Assert.True(q2 > q1, "AddNameAlias 实参引号不闭合：" + args);
                    parts.Add(args.Substring(q1 + 1, q2 - q1 - 1));
                    scan = q2 + 1;
                }
                Assert.Equal(3, parts.Count);
                list.Add((parts[0], parts[1], parts[2]));
                at = close;
            }
            return list;
        }

        // 与 SkillSystem.RegisterNameAliases 的两段清单逐条对应（M5-09 十二条 / 名实对齐波三十六条）
        private static readonly (string Wuhun, string Old, string New)[] M509Aliases =
        {
            ("W15", "挖掘加速", "耐力回涌"), ("W15", "护盾", "岩肤"), ("W15", "矿脉感知", "负重如山"),
            ("W16", "护盾", "岩肤"), ("W16", "免费建造", "省材建造"),
            ("W17", "采集加速", "体力回涌"), ("W17", "荆棘", "藤甲"),
            ("W15", "矿脉感知强化", "矿囊加固"), ("W15", "矿脉破甲", "矿脉削韧"),
            ("W16", "拆解回收", "铁肩负重"), ("W16", "采集效率", "省力搬运"), ("W17", "采集效率", "省力搬运")
        };

        /// <summary>
        /// 名实对齐波 36 条（单1 的 37 条改名 − W12_A04「荆棘反伤→荆棘甲」）
        /// + T-b05 霜龙冰抗全套追加 1 条（B05_P01 龙血炽热→龙血寒凝）= 37 条。
        /// </summary>
        private static readonly (string Wuhun, string Old, string New)[] RealignWaveAliases =
        {
            ("W13", "团队加速", "灵风战意"), ("W16", "建造加速", "巧工省料"), ("B04", "团队加速", "鹿群激昂"),
            ("B07", "击退", "铁背震慑"), ("B14", "幽影潜行", "幽影短闪"), ("B18", "雪影潜行", "雪影突进"),
            ("B21", "血雾潜行", "血雾领域"), ("B23", "骨浪潜行", "骨浪突进"), ("B25", "骸震击退", "骸震炎爆"),
            ("B26", "灰羽潜行", "灰羽炎击"), ("S02", "荆棘", "古木硬化"), ("S06", "精神控制", "蜂针贯刺"),
            ("W02", "破甲", "斧刃重击"), ("W03", "破甲成长", "锤势重击"), ("W04", "破甲成长", "枪芒重击"),
            ("W04", "闪避成长", "枪步轻身"), ("W06", "闪避成长", "暗刃疾步"), ("W07", "闪避成长", "游猎疾步"),
            ("W08", "破甲成长", "弩矢重击"), ("W13", "闪避成长", "腾跃轻身"), ("W19", "护甲穿透", "重剑锋芒"),
            ("W20", "破甲", "巨斧重击"), ("W21", "破甲成长", "巨锤重击"), ("B01", "闪避成长", "疾步轻身"),
            ("B04", "轻灵闪避", "轻灵跃步"), ("B06", "闪避成长", "潮行轻身"), ("B12", "闪避成长", "血翼疾行"),
            ("B13", "蝠影闪避", "蝠影轻掠"), ("B14", "幽魂闪避", "幽魂轻身"), ("B14", "闪避成长", "阴风疾步"),
            ("B16", "闪避成长", "缚丝疾步"), ("S06", "闪避成长", "蜂翼疾步"), ("B18", "雪影游走", "雪影轻身"),
            ("B23", "骨齿穿鳞", "骨齿锐咬"), ("B23", "鳞滑闪身", "鳞滑疾行"), ("B28", "烬刺穿躯", "烬刺蓄势"),
            // T-b05 霜龙：P01 名与实际效果对齐后追加的旧名归一
            ("B05", "龙血炽热", "龙血寒凝")
        };
    }
}
