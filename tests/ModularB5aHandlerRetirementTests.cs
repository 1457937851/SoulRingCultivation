using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 模块组装化批 B5a：源库 9 行改 + 往返锁 + 数据白名单（spec-modular-combat-2026-12-11 R2 §7.1）
    //
    // 施工面（v3 源库 9 行 → 官方 migrate 重生成 v4）：
    //   ① 万剑归宗 2 行（W01_A02a / W19_A02a）：legacy「无载体引导」⇒ 引导×投射物
    //      （delivery=projectile + channel_hold=1 + guide_orbit=1 + count=1 + speed=24 + interval=0.5 +
    //        damage scale 1.76/2 + drain_per_sec=11），删 special_handler=orbit_weapon_volley；
    //   ② 生命链接 2 行（W12_A05a / W22_A10a）删 handler（ally_damage_share 效果块本就在，W17_A08a 生产反证）；
    //   ③ traversal 5 行（W04_A01a / W05_A04a / W06_A05a / W18_A08a / SHARED_CASTLE）删 handler
    //      （批 B4 已把形态搬 DashMove：delivery=dash_move + delivery_params.distance/mode 原样保留）。
    //
    // 锁面：
    //   A 9 行锚点表（逐行字段，禁「只改一部分」）
    //   B 全库 handler 普查（战斗 3 值归零；保留 6 值计数不动；death_ward_seal 库内 0 使用）
    //   C 适配器↔迁移器往返（v4 → v3 出料：9 行 handler 空、载体/参数不被吞）
    //   D 万剑结构真源（引导 6 秒 / 扣魂 11 / 13 发总弹数 / 伤害 1.76 与 2 / 环绕视觉绑定）
    //   E 生命链接载荷逐位不动（删 handler 不碰载荷）
    //   F 负控：保留 6 值特殊机制行仍在（防「一把删光全部 handler」假绿）
    // 本类只读内置库/冻结件/源码，不碰进程级静态账本 ⇒ 不挂 [Collection]。
    // ============================================================================================
    public sealed class ModularB5aHandlerRetirementTests
    {
        // ---------------------------------------------------------------- 夹具

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static IReadOnlyList<SkillDefV3> ShippedV4()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult r = SkillBaselineFile.Load(path);
            Assert.True(r.Ok, "v4 内置库载入失败：" + r.Status + " " + r.Error);
            return r.Defs;
        }

        private static IReadOnlyList<SkillDefV3> AdaptedFromV4()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            List<SkillDefV3> defs;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptLibrary(File.ReadAllText(path), out defs, out error), error);
            return defs;
        }

        private static SkillDefV3 Find(IReadOnlyList<SkillDefV3> defs, string id)
        {
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, id, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("库里找不到技能：" + id);
            return null;
        }

        private static string Param(SkillDefV3 def, string key)
        {
            if (def == null || def.DeliveryParams == null) return null;
            string v;
            return def.DeliveryParams.TryGetValue(key, out v) ? v : null;
        }

        /// <summary>本批 9 行（数据白名单：id 集逐条来自施工 scope，禁在别处再抄一份）。</summary>
        private static readonly string[] s_b5aRows =
        {
            "SHARED_CASTLE", "W01_A02a", "W04_A01a", "W05_A04a", "W06_A05a", "W12_A05a",
            "W18_A08a", "W19_A02a", "W22_A10a"
        };

        // ---------------------------------------------------------------- A. 9 行锚点表

        [Fact]
        public void A_NineRows_AnchorTable()
        {
            IReadOnlyList<SkillDefV3> defs = ShippedV4();

            // 逐行锚点：trigger / delivery / handler 空 / 关键投送参数。表即施工真源（行号会漂，值不会）。
            var expect = new Dictionary<string, Action<SkillDefV3>>(StringComparer.Ordinal)
            {
                ["W01_A02a"] = d =>
                {
                    AssertChannelTrigger(d, 6f, 11f);
                    Assert.Equal(SkillDelivery.Projectile, d.Delivery);
                    AssertChannelProjectile(d, "3.3");   // [规格同步 · 2026-12-25 组合拳批] payload scale 1.76→3.3
                },
                ["W19_A02a"] = d =>
                {
                    AssertChannelTrigger(d, 6f, 11f);
                    Assert.Equal(SkillDelivery.Projectile, d.Delivery);
                    AssertChannelProjectile(d, "3.3");   // [规格同步 · 2026-12-25 组合拳批] payload scale 2→3.3
                },
                ["W12_A05a"] = d =>
                {
                    Assert.Equal(SkillDelivery.Instant, d.Delivery);
                    Assert.Equal("0.35", d.Payloads[0].Params["ratio"]);
                    Assert.Equal("14", d.Payloads[0].Params["radius"]);
                },
                ["W22_A10a"] = d =>
                {
                    Assert.Equal(SkillDelivery.Instant, d.Delivery);
                    Assert.Equal("0.3", d.Payloads[0].Params["ratio"]);
                    Assert.Equal("12", d.Payloads[0].Params["radius"]);
                },
                ["W04_A01a"] = d => AssertDashForm(d, "16", "charge"),
                ["W05_A04a"] = d => AssertDashForm(d, "12", "shadow_dash"),
                ["W06_A05a"] = d => AssertDashForm(d, "14", "shadow_dash"),
                ["W18_A08a"] = d => AssertDashForm(d, "16", "ally_guard"),
                ["SHARED_CASTLE"] = d => AssertDashForm(d, "24", "swap"),
            };

            Assert.Equal(s_b5aRows.Length, expect.Count);
            foreach (string id in s_b5aRows)
            {
                SkillDefV3 def = Find(defs, id);
                // handler 硬退役（数据面）：三值（orbit/ally/traversal）一律 None
                Assert.Equal(SkillSpecialHandler.None, def.SpecialHandler);
                expect[id](def);
            }
        }

        /// <summary>
        /// 触发层在**出料形态**（SkillDefV3）上的等价位：v4 的 trigger.kind/duration/drain_per_sec 经适配器落成
        /// `delivery_params.channel_hold=1` + `delivery_params.duration` + 根 `spirit_drain_per_sec`（SkillDefV3 无 Trigger 字段）。
        /// </summary>
        private static void AssertChannelTrigger(SkillDefV3 def, float duration, float drain)
        {
            Assert.Equal("1", Param(def, SkillChannelCarrierRules.ChannelHoldParamKey));
            Assert.Equal(duration.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture), Param(def, "duration"));
            Assert.Equal(drain, def.SpiritDrainPerSec, 3);
        }

        /// <summary>万剑归宗结构真源：引导×投射物 + 尘拍平衡值（count1/speed24/interval0.5/guide_orbit）。</summary>
        private static void AssertChannelProjectile(SkillDefV3 def, string damageScale)
        {
            Assert.Equal("1", Param(def, SkillChannelCarrierRules.ChannelHoldParamKey));
            Assert.Equal("1", Param(def, SkillChannelCarrierRules.GuideOrbitParamKey));
            Assert.Equal("24", Param(def, "speed"));
            Assert.Equal("0.5", Param(def, "interval"));
            Assert.Equal("6", Param(def, "duration"));
            Assert.Equal("0", Param(def, "lock_move"));                       // 尘拍：引导期可移动
            Assert.Null(Param(def, "count"));                                 // count=1 是缺省 ⇒ 稀疏省键
            Assert.Null(Param(def, SkillChannelCarrierRules.OrbitFacingParamKey)); // down 是缺省 ⇒ 稀疏省键

            // 伤害块不动（实测值 1.76 / 2）
            Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.Damage, def.Payloads[0].Kind);
            Assert.Equal(damageScale, def.Payloads[0].Params["scale"]);
            Assert.Equal("slash", def.Payloads[0].Params["type"]);

            // 总弹数 floor(6/0.5)+1 = 13（含终段）——与积分引擎同一函数（单源）
            Assert.Equal(13f, SkillForgeIntegralRules.ChannelVolleyCount(def), 3);
        }

        private static void AssertDashForm(SkillDefV3 def, string distance, string mode)
        {
            Assert.Equal(SkillDelivery.DashMove, def.Delivery);
            Assert.Equal(distance, Param(def, TraversalRules.DistanceParamKey));
            Assert.Equal(mode, Param(def, TraversalRules.ModeParamKey));
        }

        // ---------------------------------------------------------------- B. 全库 handler 普查

        [Fact]
        public void B_LibraryHandlerCensus_CombatRetiredRetainedIntact()
        {
            IReadOnlyList<SkillDefV3> defs = ShippedV4();
            var counts = new Dictionary<SkillSpecialHandler, int>();
            for (int i = 0; i < defs.Count; i++)
            {
                SkillSpecialHandler h = defs[i].SpecialHandler;
                int n;
                counts.TryGetValue(h, out n);
                counts[h] = n + 1;
            }

            // 模块组装化批 B5b：战斗 4 值已**硬退役**（枚举成员摘除）⇒ 这里改成从词表侧反证：
            // ① 真实钩子名只剩 6 个、② 枚举只剩 7 个成员（含 None）、③ 4 个退役 wire 名解析必须失败。
            Assert.Equal(6, SkillV2Enums.SpecialHandlerNames.Count);
            Assert.Equal(7, Enum.GetValues(typeof(SkillSpecialHandler)).Length);
            // 退役批 R4b：生产侧墓碑容忍表已摘空（RetiredSpecialHandlerNames = 0），但这个负控的**台账**
            // 换成拒收台账（SkillLegacyRejectRules.RetiredHandlerValues），否则会退化成空循环、变成假绿。
            Assert.Empty(SkillV2Enums.RetiredSpecialHandlerNames);
            Assert.Equal(4, SkillLegacyRejectRules.RetiredHandlerValues.Count);
            foreach (string retired in SkillLegacyRejectRules.RetiredHandlerValues)
            {
                SkillSpecialHandler ignored;
                Assert.False(SkillV2Enums.TryParseSpecialHandler(retired, out ignored),
                    "退役 wire 名不该还能解析：" + retired);
            }
            // 库内这 4 个值的使用量仍为 0（词表侧已不可能出现；此断言守住「数据没有偷偷回挂」）
            for (int i = 0; i < defs.Count; i++)
            {
                string wire = SkillV2Enums.ToWire(defs[i].SpecialHandler);
                for (int j = 0; j < SkillLegacyRejectRules.RetiredHandlerValues.Count; j++)
                {
                    Assert.False(string.Equals(SkillLegacyRejectRules.RetiredHandlerValues[j], wire, StringComparison.Ordinal),
                        defs[i].SkillId + " 仍挂着退役钩子 " + wire);
                }
            }

            // 保留 6 值（不开放特殊机制）计数逐位不变：world_hook 9 / craft 4 / conjure 5 / spawn 1 / foot 2 / air 1
            Assert.Equal(9, CountOf(counts, SkillSpecialHandler.ValheimWorldHook));
            Assert.Equal(4, CountOf(counts, SkillSpecialHandler.CraftWorkshop));
            Assert.Equal(5, CountOf(counts, SkillSpecialHandler.ConjureFood));
            Assert.Equal(1, CountOf(counts, SkillSpecialHandler.SpawnObstacle));
            Assert.Equal(2, CountOf(counts, SkillSpecialHandler.FootPlatform));
            Assert.Equal(1, CountOf(counts, SkillSpecialHandler.AirJump));

            // 1060 = 1082 − 22（保留 6 值 22 行）⇒ 其余一律 None
            Assert.Equal(1540, CountOf(counts, SkillSpecialHandler.None));
        }

        private static int CountOf(Dictionary<SkillSpecialHandler, int> counts, SkillSpecialHandler h)
        {
            int n;
            return counts.TryGetValue(h, out n) ? n : 0;
        }

        // ---------------------------------------------------------------- C. 适配器↔迁移器往返（9 行）

        [Fact]
        public void C_RoundTrip_NineRows_HandlerAndCarrierSurvive()
        {
            IReadOnlyList<SkillDefV3> adapted = AdaptedFromV4();
            Assert.Equal(1562, adapted.Count);

            foreach (string id in s_b5aRows)
            {
                SkillDefV3 def = Find(adapted, id);
                Assert.Equal(SkillSpecialHandler.None, def.SpecialHandler);
            }

            // 万剑两行：载体与六个参数一个都不能被适配器吞掉
            foreach (string id in new[] { "W01_A02a", "W19_A02a" })
            {
                SkillDefV3 def = Find(adapted, id);
                Assert.Equal(SkillDelivery.Projectile, def.Delivery);
                Assert.Equal("1", Param(def, SkillChannelCarrierRules.ChannelHoldParamKey));
                Assert.Equal("1", Param(def, SkillChannelCarrierRules.GuideOrbitParamKey));
                Assert.Equal("24", Param(def, "speed"));
                Assert.Equal("0.5", Param(def, "interval"));
                Assert.Equal("6", Param(def, "duration"));
                Assert.Equal("0", Param(def, "lock_move"));
                Assert.Equal(11f, def.SpiritDrainPerSec, 3);
            }

            // 生命链接两行：载体仍是 instant（效果块自己跑，不靠 handler）
            foreach (string id in new[] { "W12_A05a", "W22_A10a" })
            {
                SkillDefV3 def = Find(adapted, id);
                Assert.Equal(SkillDelivery.Instant, def.Delivery);
                Assert.Equal(SkillPayloadKind.AllyDamageShare, def.Payloads[0].Kind);
            }

            // traversal 五行：dash 形态（distance + mode）原样穿过往返
            AssertDashForm(Find(adapted, "W04_A01a"), "16", "charge");
            AssertDashForm(Find(adapted, "W05_A04a"), "12", "shadow_dash");
            AssertDashForm(Find(adapted, "W06_A05a"), "14", "shadow_dash");
            AssertDashForm(Find(adapted, "W18_A08a"), "16", "ally_guard");
            AssertDashForm(Find(adapted, "SHARED_CASTLE"), "24", "swap");
        }

        // ---------------------------------------------------------------- D. 万剑归宗：不保旧行为等价（允许失效重做）

        [Fact]
        public void D_WanJian_StructuralTruth_LegacyHandlerGone()
        {
            IReadOnlyList<SkillDefV3> defs = ShippedV4();
            foreach (string id in new[] { "W01_A02a", "W19_A02a" })
            {
                SkillDefV3 def = Find(defs, id);
                // legacy 专属通道（DdChargedSwords / DdSwordProjectile）不再有数据入口
                Assert.Equal(SkillSpecialHandler.None, def.SpecialHandler);
                // 通用模块：引导在触发层（channel_hold 标记 + duration）、载体在投送层（无专用子类/专用飞剑弹）
                Assert.Equal("1", Param(def, SkillChannelCarrierRules.ChannelHoldParamKey));
                Assert.Equal(SkillDelivery.Projectile, def.Delivery);
                // 13 发总弹数（尘拍）+ 每秒 11 魂力（6 秒 = 66 魂，旧 180 的差额是拍板接受的失效重做）
                Assert.Equal(13f, SkillForgeIntegralRules.ChannelVolleyCount(def), 3);
                Assert.Equal(11f, def.SpiritDrainPerSec, 3);
                Assert.Equal(66f, 6f * def.SpiritDrainPerSec, 0);
            }
        }

        // ---------------------------------------------------------------- E. 生命链接：删 handler 不碰载荷

        [Fact]
        public void E_LifeLink_PayloadsByteIdenticalToPreRetirement()
        {
            // 等价性的生产反证 = W17_A08a（纯模块 ally_damage_share 无 handler）；本锁只钉「载荷没被顺手动」。
            IReadOnlyList<SkillDefV3> defs = ShippedV4();
            SkillDefV3 w17 = Find(defs, "W17_A08a");
            Assert.Equal(SkillSpecialHandler.None, w17.SpecialHandler);
            Assert.Equal(SkillPayloadKind.AllyDamageShare, w17.Payloads[0].Kind);

            var expect = new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["W12_A05a"] = new[] { "0.35", "14", "10" },   // ratio / radius / duration
                ["W22_A10a"] = new[] { "0.3", "12", "0" },     // W22 无 duration 键（缺省）
            };
            foreach (var pair in expect)
            {
                SkillDefV3 def = Find(defs, pair.Key);
                Assert.Single(def.Payloads);
                SkillDefPayloadV3 p = def.Payloads[0];
                Assert.Equal(SkillPayloadKind.AllyDamageShare, p.Kind);
                Assert.Equal(pair.Value[0], p.Params["ratio"]);
                Assert.Equal(pair.Value[1], p.Params["radius"]);
                if (pair.Value[2] == "0") Assert.False(p.Params.ContainsKey("duration"));
                else Assert.Equal(pair.Value[2], p.Params["duration"]);
            }
        }

        // ---------------------------------------------------------------- F. 负控：保留 6 值仍挂着 handler

        [Fact]
        public void F_NegativeControl_RetainedSpecialMechanismsKeepTheirHandler()
        {
            IReadOnlyList<SkillDefV3> defs = ShippedV4();
            Assert.Equal(SkillSpecialHandler.FootPlatform, Find(defs, "W13_A01a").SpecialHandler);
            Assert.Equal(SkillSpecialHandler.FootPlatform, Find(defs, "W13_A04a").SpecialHandler);
            // 至少有一条 world_hook 行留着（防「把 SpecialHandler 字段整体写成 None」的假绿）
            Assert.True(defs.Any(d => d.SpecialHandler == SkillSpecialHandler.ValheimWorldHook),
                "全库 valheim_world_hook 行全没了：handler 退役被做成了「删光全部 handler」");
        }
    }
}
