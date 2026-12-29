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
    /// legacy 退役批 · R1b（主动 A11 重建 + §4.2 余下主动改写）落定锁。
    ///
    /// 三处 A11 重建（尘拍甲案，spec §4.3/§4.4/§4.6；行为差/成长漂移/转负均已签字）：
    ///   · W07_A08a 医域 → **甲瞬时治疗**：amount 15→60、radius 4 保留、zone_duration 8 删；
    ///     targeting 重构 `enemy_circle_self` + `target_params{radius:4, creature_filter:friendly}`（保 AoE 不坍缩），
    ///     payload radius 4 与 target_params radius 4 **双落点同值**；
    ///   · W08_A01a/b 重弩 → **flat 15 折进 scale +0.30**（2.79→3.09 / 1.89→2.19，flat 键删；成长漂移与剩余转负签字）；
    ///   · W03_A05a / W21_A05a 守魄 → **甲静态 ×1.3**（shield_hp 40→52 / damage_taken_pct 20→26，crowd 双键删，
    ///     W03 = W21 同值；单敌/Boss +30%、满帽 AoE −19% 签字）。
    ///
    /// §4.2 余下主动改写的**键面退役**（inverse_target_scale / pattern / follow_caster / refresh / payload radius
    /// 搬家 / crowd 双键 / flat / mark）在 v3 源库与 v4 随包库**双侧**都必须是零残留（负锁：禁有人把键写回来）。
    /// 其中 W07_A08a 的 `heal_resource.radius=4` 是**拍板保留的唯一例外**（双落点同值，A11-1b 方案 a）。
    /// </summary>
    public sealed class LegacyRetireR1bDataLocksTests
    {
        /// <summary>§4.2 键面退役清单（delivery_params / payload params 两处都查）。</summary>
        private static readonly string[] RetiredKeys =
        {
            // 区域跟随恢复批（zone-follow）：`follow_caster` 恢复现役（10 条内置域技能），从本退役清单摘除。
            "inverse_target_scale", "pattern", "refresh",
            "crowd_scale_pct", "crowd_max_pct", "flat", "mark",
        };

        /// <summary>payload radius 已搬 target_params 的 3 行（值必须原样留在 target_params）。</summary>
        private static readonly string[] RadiusMovedIds = { "W10_A07a", "W22_A06a", "SHARED_CLEANSE" };

        // ================================================================ A11 三重建

        [Fact]
        public void A11_W07A08a_InstantFriendlyCircleHeal()
        {
            SkillDefV3 v4 = FindV4("W07_A08a");
            Assert.Equal(SkillKindExpected, v4.Kind);
            Assert.Equal(SkillDelivery.Empower, v4.Delivery);
            Assert.NotNull(v4.Empower);
            Assert.NotNull(v4.Empower.AttackPayload);

            SkillDefPayloadV3 heal = v4.Empower.AttackPayload;
            Assert.Equal(SkillPayloadKind.HealResource, heal.Kind);
            Assert.Equal("hp", heal.Params["resource"]);
            Assert.Equal("120", heal.Params["amount"]);                      // A11 甲：amount 15→60；[规格同步 · 2026-12-25 组合拳批] Step2 60→120
            Assert.Equal("4", heal.Params["radius"]);                        // 双落点①（payload heal AoE）
            Assert.False(heal.Params.ContainsKey(SkillEntityParamKeys.ZoneDuration), "8 秒医域已退役");

            // 双落点②：圈选重构（enemy_circle_self 圆心恒自身；圆域读 radius 非 range）
            Assert.Equal(SkillTargeting.EnemyCircleSelf, v4.Targeting);
            Assert.Equal("4", v4.TargetParams["radius"]);
            Assert.Equal("friendly", v4.TargetParams["creature_filter"]);
            Assert.False(v4.TargetParams.ContainsKey("range"), "圆域读 radius，range 键须退役");
            Assert.False(v4.TargetParams.ContainsKey("center"), "_self 形态圆心固定自身，center 不可编辑");

            // 窗口语义不动（下一次攻击命中）
            Assert.Equal(SkillDefWindowType.Count, v4.Empower.WindowType);
            Assert.Equal(1, v4.Empower.WindowCount);

            // 手写文案必须与载荷一数一字对应（禁残留「医域/8 秒/每秒 15」语义）
            Assert.False(v4.DescAuto);
            string desc = v4.DisplayDesc ?? "";
            Assert.Contains("120", desc);   // [规格同步 · 2026-12-25 组合拳批] 描述同步 60→120
            Assert.Contains("4 米", desc);
            Assert.DoesNotContain("回复领域", desc);
            Assert.DoesNotContain("8 秒", desc);
            Assert.DoesNotContain("每秒", desc);
        }

        [Fact]
        public void A11_W08_FlatFoldedIntoScale_AndFlatKeyGone()
        {
            // [规格同步 · 2026-12-22 负分调值] A11 折算后 3.09 / 2.19 在本批再削到 1.61 / 0.80（乙组赋能 scale）
            var expect = new Dictionary<string, string> { { "W08_A01a", "1.61" }, { "W08_A01b", "0.80" } };
            foreach (var kv in expect)
            {
                SkillDefV3 v4 = FindV4(kv.Key);
                SkillDefPayloadV3 dmg = v4.Empower.AttackPayload;
                Assert.Equal(SkillPayloadKind.Damage, dmg.Kind);
                Assert.Equal("pierce", dmg.Params["type"]);                  // 伤害类型不动
                Assert.Equal(kv.Value, dmg.Params["scale"]);                 // A11 甲：+0.30 折算
                Assert.False(dmg.Params.ContainsKey("flat"), kv.Key + " 的 flat 15 已折进 scale，禁回添");
                // 窗口次数不动（A01a 3 次 / A01b 6 次 ⇒ 预算触发次数不变）
                Assert.Equal(kv.Key == "W08_A01a" ? 3 : 6, v4.Empower.WindowCount);
                // auto 行：生成器随参数改动（flat 句消失、倍率跟随）
                Assert.True(v4.DescAuto);
                string generated = SkillForgeDescription.Generate(v4);
                // [规格同步 · 2026-12-22 负分调值] 生成器按 FmtNum("0.##") 渲染（0.80 → "0.8"），
                // 断言改成「原始串解析成数值后再按同一格式」比对（语义不变：生成串必须印出该倍率）。
                string shown = float.Parse(kv.Value, System.Globalization.CultureInfo.InvariantCulture)
                    .ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                Assert.Contains(shown + "×", generated);
                Assert.DoesNotContain("额外固定伤害", generated);
            }
        }

        [Fact]
        public void A11_ShoupoStaticX13_W03EqualsW21()
        {
            foreach (string id in new[] { "W03_A05a", "W21_A05a" })
            {
                SkillDefV3 v4 = FindV4(id);
                Assert.Equal(SkillTargeting.Self, v4.Targeting);
                Assert.Equal(2, v4.Payloads.Count);
                // W03 与 W21 同值（同族同值，A11-3b 拍板）
                AssertBuff(v4.Payloads[0], "shield_hp", "104", "10");   // [规格同步 · 2026-12-25 组合拳批] Step2 52→104
                AssertBuff(v4.Payloads[1], "damage_taken_pct", "26", "10");

                Assert.False(v4.DescAuto);
                string desc = v4.DisplayDesc ?? "";
                Assert.Contains("104", desc);   // [规格同步 · 2026-12-25 组合拳批] 描述同步 52→104
                Assert.Contains("26", desc);
                Assert.DoesNotContain("15%", desc);      // 人群缩放口径退役
                Assert.DoesNotContain("60%", desc);
                Assert.DoesNotContain("每有一个敌人", desc);
            }
        }

        [Fact]
        public void A11_W06A03a_MarkKeyRetired_DotShapeKept()
        {
            SkillDefV3 v4 = FindV4("W06_A03a");
            SkillDefPayloadV3 dot = v4.Empower.AttackPayload;
            Assert.Equal(SkillPayloadKind.ApplyDebuff, dot.Kind);
            Assert.Equal("dot", dot.Params["stat"]);
            // A5 保留族：max_stacks / scale 不动（23/261 行活官方语义）
            Assert.Equal("5", dot.Params["max_stacks"]);
            Assert.Equal("0.5", dot.Params["scale"]);
            Assert.Equal("1", dot.Params["duration"]);
            // §4.5：mark 键退役（标记层账本 + 阈值引爆；未配引爆伤害 ⇒ 无伤害损失）
            Assert.False(dot.Params.ContainsKey("mark"), "§4.5 已退役 mark 键");
        }

        // ================================================================ §4.2 键面退役（双侧零残留）

        [Fact]
        public void A42_RetiredKeyFace_ZeroInBothLibraries()
        {
            List<SkillDefV3> v3 = LoadV3();
            List<SkillDefV3> v4 = LoadV4();
            Assert.Equal(1562, v3.Count);
            Assert.Equal(1562, v4.Count);

            foreach (var lib in new[] { (name: "v3 源库", defs: v3), (name: "v4 随包库", defs: v4) })
            {
                var leftovers = new List<string>();
                foreach (SkillDefV3 def in lib.defs)
                {
                    foreach (string key in RetiredKeys)
                    {
                        if (def.DeliveryParams != null && def.DeliveryParams.ContainsKey(key)) leftovers.Add(def.SkillId + " delivery_params." + key);
                        foreach (SkillDefPayloadV3 p in AllPayloads(def))
                        {
                            if (p.Params != null && p.Params.ContainsKey(key)) leftovers.Add(def.SkillId + " payloads." + key);
                        }
                    }
                }
                Assert.True(leftovers.Count == 0,
                    lib.name + " 仍有 legacy 键残留（" + leftovers.Count + " 处）：" + string.Join(", ", leftovers.Take(20)));
            }
        }

        [Fact]
        public void A42_HealCleansePayloadRadius_MovedToTargetParams()
        {
            var expectRadius = new Dictionary<string, string>
            {
                // [规格同步 · 2026-12-25 组合拳批] Step2：SHARED_CLEANSE target_params.radius 10→30
                { "W10_A07a", "8" }, { "W22_A06a", "12" }, { "SHARED_CLEANSE", "30" }
            };
            foreach (var kv in expectRadius)
            {
                SkillDefV3 v4 = FindV4(kv.Key);
                // 单归宿：值在 target_params.radius（计价面 / 运行期圈选），payload 键退役
                Assert.Equal(kv.Value, v4.TargetParams["radius"]);
                SkillDefPayloadV3 p = v4.Payloads[0];
                Assert.True(p.Kind == SkillPayloadKind.HealResource || p.Kind == SkillPayloadKind.Cleanse);
                Assert.False(p.Params.ContainsKey("radius"), kv.Key + " 的 payload radius 应已搬 target_params");
            }

            // W07_A08a 是拍板保留的**唯一例外**（双落点同值 4，防 heal AoE 坍缩为只治施法者）
            var stillHaving = new List<string>();
            foreach (SkillDefV3 def in LoadV4())
            {
                foreach (SkillDefPayloadV3 p in AllPayloads(def))
                {
                    if (p.Kind == SkillPayloadKind.HealResource && p.Params.ContainsKey("radius")) stillHaving.Add(def.SkillId);
                }
            }
            Assert.Equal(new[] { "W07_A08a" }, stillHaving.ToArray());
            SkillDefV3 w07 = FindV4("W07_A08a");
            Assert.Equal(w07.TargetParams["radius"], w07.Empower.AttackPayload.Params["radius"]);   // 双落点同值
        }

        [Fact]
        public void A42_UntouchedRows_KeepTheirValues_AfterSourceRewrite()
        {
            // 这 19 行的 legacy 键只在**源库**删（v4 侧本就由迁移器折算/丢弃）⇒ 随包库的数值面必须逐位不动。
            // [规格同步 · 2026-12-25 组合拳批] 本组 11 行的 scale 经 Step2 放大（保持各自 type 与同族同值关系）：
            //   W01_A02a/W19_A02a 1.76/2→3.3；W04_A06a 1.12→5.932；W10_A01a-d 3.68→5.695；W10_A05a-d 2.08→7.719。
            // [规格同步 · 2026-12-26 击杀节奏重设] W04_A06a 敏攻 slot6 K1.8×1.31→2.36；W10_A01a-d 强攻 slot1→5.07；W10_A05a-d slot5→3.5
            AssertPayloadScale("W01_A02a", "3.3", "slash");
            AssertPayloadScale("W19_A02a", "3.3", "slash");
            AssertPayloadScale("W04_A06a", "2.36", "pierce");
            AssertPayloadScale("W10_A01a", "5.07", "fire");
            AssertPayloadScale("W10_A01b", "5.07", "frost");
            AssertPayloadScale("W10_A01c", "5.07", "lightning");
            AssertPayloadScale("W10_A01d", "5.07", "poison");
            AssertPayloadScale("W10_A05a", "3.5", "fire");
            AssertPayloadScale("W10_A05b", "3.5", "frost");
            AssertPayloadScale("W10_A05c", "3.5", "lightning");
            AssertPayloadScale("W10_A05d", "3.5", "poison");

            // 投射物造型（pattern 删除后由 shape/shape_kind 承接，适配器回投影为 v3 符号键 weapon_prefab）
            SkillDefV3 w04 = FindV4("W04_A06a");
            Assert.Equal(SkillDelivery.Projectile, w04.Delivery);
            Assert.Equal("6", w04.DeliveryParams["count"]);
            Assert.Equal("spear_wolf_fang", w04.DeliveryParams["weapon_prefab"]);
            Assert.Equal("1.5", w04.DeliveryParams["splash_radius"]);
            Assert.Equal("20", w04.DeliveryParams["spawn_height"]);

            // 持续域行（follow_caster / refresh 删除后）：域半径/存续/扣魂折算全不动
            SkillDefV3 w01 = FindV4("W01_A05a");
            Assert.Equal(SkillDelivery.PersistentZone, w01.Delivery);
            Assert.Equal("15", w01.DeliveryParams["duration"]);
            // [规格同步 · 2026-12-26 恢复持续扣魂] 恢复 delivery_params.drain_per_sec=5 ⇒ 落 drain_spirit_pct=1.5
            Assert.Equal("1.5", w01.DeliveryParams["drain_spirit_pct"]);
            SkillDefV3 w11 = FindV4("W11_A04a");
            // 适配器把 zone 半径回投影到 v3 的 target_params（v3 侧区域半径本就住那里）
            Assert.Equal("2", w11.TargetParams["radius"]);
            Assert.Equal("12", w11.DeliveryParams["duration"]);
            Assert.Equal("120", w11.Payloads[0].Params["value"]);   // [规格同步 · 2026-12-25 组合拳批] Step2 60→120
            Assert.Equal("shield_hp", w11.Payloads[0].Params["stat"]);
            SkillDefV3 w12 = FindV4("W12_A03a");
            Assert.Equal("120", w12.Payloads[0].Params["value"]);   // [规格同步 · 2026-12-25 组合拳批] Step2 60→120
            SkillDefV3 w21 = FindV4("W21_A08a");
            // [规格同步 · 2026-12-26 恢复持续扣魂] 恢复 toggle.drain_per_sec=3 ⇒ 落 drain_spirit_pct=0.9
            Assert.Equal("0.9", w21.DeliveryParams["drain_spirit_pct"]);
            // 烟幕行：第二块机制旗标不动
            SkillDefV3 w06 = FindV4("W06_A06a");
            Assert.Equal("dd_smoke_conceal", w06.Payloads[1].Params["flag"]);
        }

        // ================================================================ empower 交互（「打谁」不变）

        /// <summary>
        /// W07 把 targeting 改成 `enemy_circle_self` 后，**攻击目标选择不能被它改写** —— 赋能命中链的
        /// 唯一目标来源是「武器实际命中的那个目标」（ExecuteAttackPayload 里 `s_targets.Add(target)`），
        /// 钩子层不做任何按 plan.Targeting 的重新选敌。本锁用源码断言钉住这条事实：
        /// 若有人日后在 empower 命中链里补一次 SelectTargets，就说明「打谁」真的会随 targeting 变，红。
        /// </summary>
        [Fact]
        public void Empower_AttackTargets_AreNotReselectedByPlanTargeting()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            Assert.Contains("s_targets.Add(target);", combat, StringComparison.Ordinal);
            Assert.DoesNotContain("SelectTargets", combat);              // 赋能链零选区调用
            Assert.Contains("IsSplashActive(used.HitRadius)", combat);   // 唯一补选入口仍是 hit_radius 球查

            // 施法者兜底必回：仍以「targeting 不是 allies_radius」为唯一的免兜底条件（W07 现在是 _circle_self ⇒ 兜底生效）
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Contains("ctx.Plan.Targeting.Kind != SkillTargeting.AlliesRadius", executor, StringComparison.Ordinal);
        }

        // ================================================================ 被动不变负锁（R1a 态保持）

        [Fact]
        public void NegativeLock_Passive504_ConditionFaceUntouched()
        {
            List<SkillDefV3> v4 = LoadV4();
            List<SkillDefV3> passives = v4.Where(d => d.Kind == SkillDefKind.Passive).ToList();
            Assert.Equal(984, passives.Count);
            Assert.Equal(578, v4.Count(d => d.Kind == SkillDefKind.Active));

            // [规格同步 · 2026-12-25 条件型被动扩充批] 条件面 = 原 hp_pct 4 行 + 新增 hp_below 52 行（全部唯一键 hp_pct）= 56 行，逐 id 锁钉
            var withCondition = passives
                .Where(d => d.PassiveCondition != null && d.PassiveCondition.Count > 0)
                .Select(d => d.SkillId)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
            var expect = new[]
            {
                "B01_P13a", "B02_P01a", "B03_P14a", "B04_P14a", "B05_P14a", "B06_P14a", "B07_P13a", "B08_P13a",
                "B09_P14a", "B10_P14a", "B11_P13a", "B12_P14a", "B13_P14a", "B14_P14a", "B15_P14a", "B16_P14a",
                "B17_P13a", "B18_P13a", "B19_P14a", "B20_P13a", "B21_P14a", "B22_P14a", "B23_P14a", "B24_P13a",
                "B25_P01a", "B26_P14a", "B27_P13a", "B28_P13a", "S01_P14a", "S02_P13a", "S03_P13a", "S04_P14a",
                "S05_P14a", "S06_P14a", "S07_P14a", "S08_P13a", "W01_P14a", "W02_P04a", "W03_P14a", "W04_P14a",
                "W05_P14a", "W06_P13a", "W07_P14a", "W08_P14a", "W10_P14a", "W11_P13a", "W12_P13a", "W13_P14a",
                "W15_P14a", "W16_P14a", "W17_P14a", "W18_P13a", "W19_P14a", "W20_P04a", "W21_P14a", "W22_P14a"
            };
            Assert.Equal(expect.OrderBy(x => x, StringComparer.Ordinal).ToArray(), withCondition);
        }

        // ================================================================ 辅助

        private const SkillDefKind SkillKindExpected = SkillDefKind.Active;

        private static void AssertBuff(SkillDefPayloadV3 p, string stat, string value, string duration)
        {
            Assert.Equal(SkillPayloadKind.ApplyBuff, p.Kind);
            Assert.Equal(stat, p.Params["stat"]);
            Assert.Equal(value, p.Params["value"]);
            Assert.Equal(duration, p.Params["duration"]);
        }

        private static void AssertPayloadScale(string skillId, string scale, string type)
        {
            SkillDefV3 def = FindV4(skillId);
            SkillDefPayloadV3 p = AllPayloads(def).First(b => b.Kind == SkillPayloadKind.Damage);
            Assert.Equal(scale, p.Params["scale"]);
            Assert.Equal(type, p.Params["type"]);
        }

        /// <summary>根 payloads + empower.attack_payload（容器铁律：empower 技的载荷不在根）。</summary>
        private static IEnumerable<SkillDefPayloadV3> AllPayloads(SkillDefV3 def)
        {
            if (def.Payloads != null)
            {
                foreach (SkillDefPayloadV3 p in def.Payloads) if (p != null) yield return p;
            }
            if (def.Empower != null && def.Empower.AttackPayload != null) yield return def.Empower.AttackPayload;
        }

        private static SkillDefV3 FindV4(string skillId)
        {
            SkillDefV3 def = LoadV4().FirstOrDefault(d => string.Equals(d.SkillId, skillId, StringComparison.Ordinal));
            Assert.NotNull(def);
            return def;
        }

        private static List<SkillDefV3> LoadV4()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            return new List<SkillDefV3>(result.Defs);
        }

        private static List<SkillDefV3> LoadV3()
        {
            string path = Path.Combine(RepoRoot(), "dev", "migration", "skill_baseline_v3.json");
            Assert.True(File.Exists(path), "找不到 v3 源库：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            List<SkillDefV3> defs;
            string error;
            Assert.True(SkillForgeLibraryCodec.TryParse(text, out defs, out error), path + "：" + error);
            return defs;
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
    }
}
