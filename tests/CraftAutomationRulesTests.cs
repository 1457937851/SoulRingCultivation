using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 制作系统波 D · S1（共享骨架）——纯规则 + 能力账本 + 「六条失效白拿」证据。
    //
    // 本片只验骨架（d-wave-spec §9 的 S0 行 + §0.3 裁决），**不验** D1-D7 任何能力行为：
    //   · 词表/映射：旗标 → 能力单源表、族归属（craft_workshop 只登记 4 条）；
    //   · 值域钳制：三个 cfg 数值键的钳制与默认回落（脏值方向保守：宁可不生效，绝不放大）；
    //   · 能力账本：登记/读侧/活性判据/容量三闸/清场；
    //   · **六条失效**：手动关 / 魂力耗尽 / 死亡 / 换魂 / 退世界 / 定义卸载 —— 每一条都只靠既有
    //     `SkillToggleRuntime` 清账，本波不写第二份消耗账（这是全片最关键的一条复用主张，必须可证伪）。
    //
    // 隔离：本文件与既有开关账本测试共用静态状态 ⇒ 并入统一串行域 StaticRuntimeState（同 ProbeWaveATests）。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class CraftAutomationRulesTests : IDisposable
    {
        private const int Owner = 4242;
        private const int OtherOwner = 4243;
        private const string SkillId = "W16_A01a";

        public void Dispose()
        {
            // 双向清场：能力账本 + 开关账本（两者都是跨类共享的静态表）
            CraftWorkshopLedger.ClearAll();
            SkillToggleRuntime.ClearAll();
            SkillToggleRuntime.ClearExitRecords();
        }

        // ============================================================================================
        // 一、旗标词表与族归属（单源表：宿主登记 / lint / 提示三处同读）
        // ============================================================================================

        [Fact]
        public void FlagMap_CoversAllSixFeatures_AndRoundTrips()
        {
            Assert.Equal(CraftFeature.None, ParseOrNone(null));
            Assert.Equal(CraftFeature.None, ParseOrNone(""));
            Assert.Equal(CraftFeature.None, ParseOrNone("   "));
            Assert.Equal(CraftFeature.None, ParseOrNone("w16_not_a_flag"));

            Assert.Equal(CraftFeature.NoStation, ParseOrNone("w16_no_bench"));
            Assert.Equal(CraftFeature.InstantCraft, ParseOrNone("w16_instant_craft"));
            Assert.Equal(CraftFeature.UpgradeCap, ParseOrNone("w16_upgrade_cap"));
            Assert.Equal(CraftFeature.SelfGearMax, ParseOrNone("w16_selfgear_max"));
            Assert.Equal(CraftFeature.DurabilityX2, ParseOrNone("w16_durability_x2"));
            Assert.Equal(CraftFeature.CraftCostScale, ParseOrNone("w16_craft_discount"));

            // 去首尾空白（旗标是自由文本，数据侧偶尔带空格；与 set_cooldown_or_flag 原文口径一致）
            Assert.Equal(CraftFeature.NoStation, ParseOrNone("  w16_no_bench \t"));
            // 大小写敏感（不做中文/大小写别名兼容：写错就是没人消费）
            Assert.Equal(CraftFeature.None, ParseOrNone("W16_NO_BENCH"));

            // 反写：能力 → 旗标 → 能力 必须闭环（六个值全覆盖）
            foreach (CraftFeature feature in Enum.GetValues(typeof(CraftFeature)))
            {
                if (feature == CraftFeature.None) continue;
                string wire = CraftAutomationRules.FlagOf(feature);
                Assert.False(string.IsNullOrEmpty(wire), "能力没有线名：" + feature);
                Assert.Equal(feature, ParseOrNone(wire));
                Assert.False(string.IsNullOrEmpty(CraftAutomationRules.DisplayNameOf(feature)), "能力没有中文名：" + feature);
            }
            Assert.Equal("", CraftAutomationRules.FlagOf(CraftFeature.None));
        }

        [Fact]
        public void FeatureFamily_CraftWorkshopOwnsExactlyFour()
        {
            // 规格 §0.4：craft_workshop 只登记 NoStation/InstantCraft/UpgradeCap/SelfGearMax；
            // 耐久倍率与制作省材归既有世界钩子（HandleW16），挂在本钩子上等于丢弃。
            Assert.True(CraftAutomationRules.IsCraftWorkshopFeature(CraftFeature.NoStation));
            Assert.True(CraftAutomationRules.IsCraftWorkshopFeature(CraftFeature.InstantCraft));
            Assert.True(CraftAutomationRules.IsCraftWorkshopFeature(CraftFeature.UpgradeCap));
            Assert.True(CraftAutomationRules.IsCraftWorkshopFeature(CraftFeature.SelfGearMax));
            Assert.False(CraftAutomationRules.IsCraftWorkshopFeature(CraftFeature.DurabilityX2));
            Assert.False(CraftAutomationRules.IsCraftWorkshopFeature(CraftFeature.CraftCostScale));
            Assert.False(CraftAutomationRules.IsCraftWorkshopFeature(CraftFeature.None));

            // 两张名单必须与判据一致（防「名单加了、判据忘了」）
            Assert.Equal(4, CraftAutomationRules.CraftWorkshopFlagNames.Count);
            Assert.Equal(4, CraftAutomationRules.CraftWorkshopFeatures.Count);
            for (int i = 0; i < CraftAutomationRules.CraftWorkshopFeatures.Count; i++)
            {
                CraftFeature feature = CraftAutomationRules.CraftWorkshopFeatures[i];
                Assert.True(CraftAutomationRules.IsCraftWorkshopFeature(feature), "名单与判据不一致：" + feature);
                Assert.Equal(CraftAutomationRules.FlagOf(feature), CraftAutomationRules.CraftWorkshopFlagNames[i]);
            }

            Assert.Equal(2, CraftAutomationRules.WorldHookFlagNames.Count);
            for (int i = 0; i < CraftAutomationRules.WorldHookFlagNames.Count; i++)
            {
                CraftFeature feature;
                Assert.True(CraftAutomationRules.TryParseFlag(CraftAutomationRules.WorldHookFlagNames[i], out feature));
                Assert.False(CraftAutomationRules.IsCraftWorkshopFeature(feature), "世界钩子族旗标被误判成制作工坊族：" + feature);
            }

            // 六个旗标恰好被两张名单瓜分（不重不漏）
            Assert.Equal(6, CraftAutomationRules.CraftWorkshopFlagNames.Count + CraftAutomationRules.WorldHookFlagNames.Count);
        }

        [Fact]
        public void HandlerVocabulary_HasCraftWorkshop_AsSixthValue()
        {
            // 词表侧。模块组装化批 B5b：战斗 4 值硬退役后词表由 10 → 6，craft_workshop 从第 10 位前移到第 6 位
            // （顺序口径不变：仍是「只追加在尾部」，退役只是把中间四个位次抽走）。
            Assert.Equal(6, SkillV2Enums.SpecialHandlerNames.Count);
            Assert.Equal("craft_workshop", SkillV2Enums.SpecialHandlerNames[5]);
            Assert.Contains("craft_workshop", SkillV2Enums.SpecialHandlerNames);
            Assert.EndsWith("craft_workshop", SkillV2Enums.SpecialHandlerWireList);

            SkillSpecialHandler parsed;
            Assert.True(SkillV2Enums.TryParseSpecialHandler("craft_workshop", out parsed));
            Assert.Equal(SkillSpecialHandler.CraftWorkshop, parsed);
            Assert.Equal("craft_workshop", SkillV2Enums.ToWire(SkillSpecialHandler.CraftWorkshop));

            // 枚举值必须自洽：每个真实钩子都有 wire 名、都能解析回来
            for (int i = 0; i < SkillV2Enums.SpecialHandlerNames.Count; i++)
            {
                string wire = SkillV2Enums.SpecialHandlerNames[i];
                SkillSpecialHandler h;
                Assert.True(SkillV2Enums.TryParseSpecialHandler(wire, out h), "词表项解析失败：" + wire);
                Assert.Equal(wire, SkillV2Enums.ToWire(h));
            }

            // 中文标签（编辑器下拉/卡片读它；空 = 玩家看到英文 wire）
            Assert.Equal("制作工坊", SkillForgeFieldLabels.SpecialHandler("craft_workshop"));
        }

        // ============================================================================================
        // 二、cfg 值域钳制（脏配置方向保守：绝不放大，落回默认）
        // ============================================================================================

        [Fact]
        public void Clamp_UpgradeBonus_IsZeroToThree()
        {
            Assert.Equal(0, CraftAutomationRules.ClampUpgradeBonus(-5));
            Assert.Equal(0, CraftAutomationRules.ClampUpgradeBonus(0));
            Assert.Equal(1, CraftAutomationRules.ClampUpgradeBonus(1));
            Assert.Equal(3, CraftAutomationRules.ClampUpgradeBonus(3));
            Assert.Equal(3, CraftAutomationRules.ClampUpgradeBonus(99));
            Assert.Equal(1, CraftAutomationRules.DefaultUpgradeBonus);
            Assert.Equal(0, CraftAutomationRules.MinUpgradeBonus);
            Assert.Equal(3, CraftAutomationRules.MaxUpgradeBonus);
        }

        [Fact]
        public void Clamp_DurabilityMultiplier_IsOneToThree_NaNFallsBack()
        {
            Assert.Equal(1f, CraftAutomationRules.ClampDurabilityMultiplier(0.3f), 3);      // 绝不小于 1（不削弱既有装备）
            Assert.Equal(1f, CraftAutomationRules.ClampDurabilityMultiplier(1f), 3);
            Assert.Equal(2f, CraftAutomationRules.ClampDurabilityMultiplier(2f), 3);
            Assert.Equal(3f, CraftAutomationRules.ClampDurabilityMultiplier(9f), 3);
            Assert.Equal(2f, CraftAutomationRules.ClampDurabilityMultiplier(float.NaN), 3);   // 脏值 → 默认 2
            Assert.Equal(2f, CraftAutomationRules.ClampDurabilityMultiplier(float.PositiveInfinity), 3);
            Assert.Equal(2f, CraftAutomationRules.DefaultDurabilityMultiplier, 3);
        }

        [Fact]
        public void Clamp_CostScale_IsTenthToOne_NaNFallsBack()
        {
            Assert.Equal(0.1f, CraftAutomationRules.ClampCostScale(0f), 3);      // 绝不免费
            Assert.Equal(0.1f, CraftAutomationRules.ClampCostScale(-3f), 3);
            Assert.Equal(0.5f, CraftAutomationRules.ClampCostScale(0.5f), 3);
            Assert.Equal(1f, CraftAutomationRules.ClampCostScale(1f), 3);
            Assert.Equal(1f, CraftAutomationRules.ClampCostScale(4f), 3);        // 绝不加价
            Assert.Equal(0.5f, CraftAutomationRules.ClampCostScale(float.NaN), 3);
            Assert.Equal(0.5f, CraftAutomationRules.DefaultCostScale, 3);
        }

        [Fact]
        public void ResolveFeatureValue_MapsEachFeatureToItsOwnCfg()
        {
            // 无参能力恒 1（"有这条能力"就是全部信息）
            Assert.Equal(1f, CraftAutomationRules.ResolveFeatureValue(CraftFeature.NoStation, 3, 2f, 0.5f), 3);
            Assert.Equal(1f, CraftAutomationRules.ResolveFeatureValue(CraftFeature.InstantCraft, 3, 2f, 0.5f), 3);
            Assert.Equal(1f, CraftAutomationRules.ResolveFeatureValue(CraftFeature.SelfGearMax, 3, 2f, 0.5f), 3);

            // 数值能力各取各的键，且都过钳制
            Assert.Equal(2f, CraftAutomationRules.ResolveFeatureValue(CraftFeature.UpgradeCap, 2, 2f, 0.5f), 3);
            Assert.Equal(3f, CraftAutomationRules.ResolveFeatureValue(CraftFeature.UpgradeCap, 77, 2f, 0.5f), 3);
            Assert.Equal(2.5f, CraftAutomationRules.ResolveFeatureValue(CraftFeature.DurabilityX2, 1, 2.5f, 0.5f), 3);
            Assert.Equal(1f, CraftAutomationRules.ResolveFeatureValue(CraftFeature.DurabilityX2, 1, 0f, 0.5f), 3);
            Assert.Equal(0.25f, CraftAutomationRules.ResolveFeatureValue(CraftFeature.CraftCostScale, 1, 2f, 0.25f), 3);
            Assert.Equal(1f, CraftAutomationRules.ResolveFeatureValue(CraftFeature.CraftCostScale, 1, 2f, 5f), 3);

            // 哨兵恒 0（不能因为「没有能力」被当成 1）
            Assert.Equal(0f, CraftAutomationRules.ResolveFeatureValue(CraftFeature.None, 1, 2f, 0.5f), 3);
        }

        // ============================================================================================
        // 三、能力账本（登记 / 读侧 / 活性判据 / 容量）
        // ============================================================================================

        [Fact]
        public void Ledger_RegisterThenRead_FollowsToggleState()
        {
            Assert.False(CraftWorkshopLedger.IsOn(Owner, CraftFeature.NoStation, 10f));   // 未登记

            Assert.True(SkillToggleRuntime.Enter(Owner, SkillId, 1, "W16", 10f));
            Assert.True(CraftWorkshopLedger.Register(Owner, CraftFeature.NoStation, SkillId, 1f, 10f));

            float value;
            string skillId;
            Assert.True(CraftWorkshopLedger.TryGet(Owner, CraftFeature.NoStation, 11f, out value, out skillId));
            Assert.Equal(1f, value, 3);
            Assert.Equal(SkillId, skillId);

            // 另一个能力没登记 ⇒ 读不到（键按能力分，不串）
            Assert.False(CraftWorkshopLedger.IsOn(Owner, CraftFeature.InstantCraft, 11f));
            // 另一个玩家没登记 ⇒ 读不到（键按 owner 分，不串 —— 联机口径 §0.6）
            Assert.False(CraftWorkshopLedger.IsOn(OtherOwner, CraftFeature.NoStation, 11f));

            // 重放刷新（同能力同技能再登记一次 = 覆盖，不叠加）
            Assert.True(CraftWorkshopLedger.Register(Owner, CraftFeature.NoStation, SkillId, 1f, 12f));
            Assert.Equal(1, CraftWorkshopLedger.CountForOwner(Owner));

            // 数值能力读回钳后的值（登记方负责传已钳值；这里验账本原样保存）
            Assert.True(SkillToggleRuntime.Enter(Owner, "W16_A06a", 2, "W16", 12f));
            Assert.True(CraftWorkshopLedger.Register(Owner, CraftFeature.UpgradeCap, "W16_A06a", 2f, 12f));
            Assert.True(CraftWorkshopLedger.TryGet(Owner, CraftFeature.UpgradeCap, 13f, out value, out skillId));
            Assert.Equal(2f, value, 3);
            Assert.Equal("W16_A06a", skillId);
        }

        [Fact]
        public void Ledger_RegisterRejects_DirtyInputs()
        {
            Assert.False(CraftWorkshopLedger.Register(Owner, CraftFeature.None, SkillId, 1f, 10f));      // 哨兵能力
            Assert.False(CraftWorkshopLedger.Register(Owner, CraftFeature.NoStation, null, 1f, 10f));    // 空 skillId
            Assert.False(CraftWorkshopLedger.Register(Owner, CraftFeature.NoStation, "", 1f, 10f));
            Assert.False(CraftWorkshopLedger.Register(Owner, CraftFeature.NoStation, SkillId, 1f, float.NaN));  // 脏时钟
            Assert.Equal(0, CraftWorkshopLedger.Count);

            // 脏数值不放大：NaN 记 0（读回 0，方向保守）
            Assert.True(SkillToggleRuntime.Enter(Owner, SkillId, 1, "W16", 10f));
            Assert.True(CraftWorkshopLedger.Register(Owner, CraftFeature.UpgradeCap, SkillId, float.NaN, 10f));
            float value;
            string skillId;
            Assert.True(CraftWorkshopLedger.TryGet(Owner, CraftFeature.UpgradeCap, 11f, out value, out skillId));
            Assert.Equal(0f, value, 3);
        }

        // ============================================================================================
        // 四、六条失效（能力活性全部挂在既有开关账本上 ⇒ 本波「白拿六条清理」）
        //    每条都写明对应的宿主调用点；Core 只证明「开关账本一摘，能力立刻失效」。
        // ============================================================================================

        /// <summary>公共前置：登记四种能力，并断言此刻四条都生效（后面每个用例都从这个真态出发）。</summary>
        private static void RegisterAllCraftFeatures(float now)
        {
            CraftWorkshopLedger.ClearAll();
            SkillToggleRuntime.ClearAll();
            Assert.True(SkillToggleRuntime.Enter(Owner, SkillId, 1, "W16", now));
            Assert.True(CraftWorkshopLedger.Register(Owner, CraftFeature.NoStation, SkillId, 1f, now));
            Assert.True(CraftWorkshopLedger.Register(Owner, CraftFeature.InstantCraft, SkillId, 1f, now));
            Assert.True(CraftWorkshopLedger.Register(Owner, CraftFeature.UpgradeCap, SkillId, 2f, now));
            Assert.True(CraftWorkshopLedger.Register(Owner, CraftFeature.SelfGearMax, SkillId, 1f, now));
            AssertAllOn(now + 1f);
        }

        private static void AssertAllOn(float now)
        {
            Assert.True(CraftWorkshopLedger.IsOn(Owner, CraftFeature.NoStation, now));
            Assert.True(CraftWorkshopLedger.IsOn(Owner, CraftFeature.InstantCraft, now));
            Assert.True(CraftWorkshopLedger.IsOn(Owner, CraftFeature.UpgradeCap, now));
            Assert.True(CraftWorkshopLedger.IsOn(Owner, CraftFeature.SelfGearMax, now));
        }

        private static void AssertAllOff(float now)
        {
            Assert.False(CraftWorkshopLedger.IsOn(Owner, CraftFeature.NoStation, now));
            Assert.False(CraftWorkshopLedger.IsOn(Owner, CraftFeature.InstantCraft, now));
            Assert.False(CraftWorkshopLedger.IsOn(Owner, CraftFeature.UpgradeCap, now));
            Assert.False(CraftWorkshopLedger.IsOn(Owner, CraftFeature.SelfGearMax, now));
            float value;
            string skillId;
            Assert.False(CraftWorkshopLedger.TryGet(Owner, CraftFeature.NoStation, now, out value, out skillId));
            Assert.Equal(0f, value, 3);
            Assert.Equal("", skillId);
        }

        /// <summary>① 手动关：宿主 SkillSystem.TryHandleToggleOff → SkillToggleRuntime.Exit（SkillSystem.cs:2825）。</summary>
        [Fact]
        public void Invalidation1_ManualOff()
        {
            RegisterAllCraftFeatures(100f);
            Assert.True(SkillToggleRuntime.Exit(Owner, SkillId));
            AssertAllOff(101f);
        }

        /// <summary>
        /// ② 魂力耗尽：ticker 先由 SkillToggleRules.ResolveTick 判出 Exhausted，再走 ForceExitToggle → Exit
        /// （SkillSystem.cs:2919-2923）。这里把「判出 Exhausted」也真跑一遍，避免只验后半段。
        /// </summary>
        [Fact]
        public void Invalidation2_DrainExhausted()
        {
            RegisterAllCraftFeatures(200f);

            var spec = new SkillToggleSpec { Enabled = true, DrainPerSec = 5f, DrainResource = SkillResourceKind.Spirit };
            float drainSeconds;
            SkillToggleExitReason verdict = SkillToggleRules.ResolveTick(spec, 200f, 201f, 230f, 0f, out drainSeconds);
            Assert.Equal(SkillToggleExitReason.Exhausted, verdict);
            Assert.Equal(0f, drainSeconds, 3);

            // 宿主：ForceExitToggle → Exit
            SkillToggleRuntime.Exit(Owner, SkillId);
            AssertAllOff(231f);
        }

        /// <summary>③ 死亡：ticker 首行 player.IsDead() ⇒ ForceExitToggles 逐条 Exit（SkillSystem.cs:2886-2889）。</summary>
        [Fact]
        public void Invalidation3_Death()
        {
            RegisterAllCraftFeatures(300f);
            Assert.True(SkillToggleRuntime.Exit(Owner, SkillId));
            AssertAllOff(301f);

            // 死后重开：重新施放会重新登记（不是「一死永久残废」）
            Assert.True(SkillToggleRuntime.Enter(Owner, SkillId, 1, "W16", 310f));
            Assert.True(CraftWorkshopLedger.Register(Owner, CraftFeature.NoStation, SkillId, 1f, 310f));
            Assert.True(CraftWorkshopLedger.IsOn(Owner, CraftFeature.NoStation, 311f));
        }

        /// <summary>④ 换魂：快照里的 SoulId 与当前不符 ⇒ ForceExitToggle → Exit（SkillSystem.cs:2895-2900）。</summary>
        [Fact]
        public void Invalidation4_SoulChanged()
        {
            RegisterAllCraftFeatures(400f);
            Assert.True(SkillToggleRuntime.Exit(Owner, SkillId));
            AssertAllOff(401f);
        }

        /// <summary>⑤ 退世界：SkillSpecialHooks.ResetOnExitWorld → NoteAllActiveExits(WorldExit) + ClearAll（SkillSystem.cs:3395-3396）。</summary>
        [Fact]
        public void Invalidation5_WorldExit()
        {
            RegisterAllCraftFeatures(500f);
            int cleared = SkillToggleRuntime.ClearAll();
            Assert.Equal(1, cleared);
            AssertAllOff(501f);

            // 宿主层第二道保险（SkillSpecialHooks 里同拍调 CraftWorkshopRuntime.ClearAll）也要清掉旧条目，
            // 否则下一局同名技能可能捡到上一局的数值。
            Assert.Equal(4, CraftWorkshopLedger.ClearAll());
            Assert.Equal(0, CraftWorkshopLedger.Count);
        }

        /// <summary>⑥ 定义卸载 / 定义库重载：SkillSystem.cs:1263 / :1369 → NoteAllActiveExits(DefinitionGone) + ClearAll。</summary>
        [Fact]
        public void Invalidation6_DefinitionUnloaded()
        {
            RegisterAllCraftFeatures(600f);
            int recorded = SkillToggleRuntime.NoteAllActiveExits(SkillToggleExitReason.DefinitionGone, 601f);
            Assert.Equal(1, recorded);
            SkillToggleRuntime.ClearAll();
            AssertAllOff(602f);

            // 退出原因留痕（探针 dd_togglestate 的数据源；与本账本无关但同一清场口，顺手钉住）
            var exits = new List<SkillToggleExitRecord>();
            Assert.Equal(1, SkillToggleRuntime.CopyLastExits(Owner, exits));
            Assert.Equal(SkillToggleExitReason.DefinitionGone, exits[0].Reason);
        }

        // ============================================================================================
        // 五、容量与清场（三闸：每玩家 8 / 全表 128 / 陈旧 600s）
        // ============================================================================================

        [Fact]
        public void Ledger_CapacityAndPrune()
        {
            Assert.Equal(8, CraftWorkshopLedger.MaxFeaturesPerOwner);
            Assert.Equal(128, CraftWorkshopLedger.MaxEntries);
            Assert.Equal(600f, CraftWorkshopLedger.MaxIdleSeconds, 3);

            CraftWorkshopLedger.ClearAll();
            SkillToggleRuntime.ClearAll();

            // 全表闸：craft_workshop 族 4 能力 × 33 玩家 = 132 > 128 ⇒ 前 32 名整满 128 条（4×32），
            // 第 33 名一条也进不来。单玩家闸（8）在只有 4 种族能力时永远够用 —— 那是刻意留的余量。
            int registered = 0;
            for (int owner = 1000; owner < 1033; owner++)
            {
                Assert.True(SkillToggleRuntime.Enter(owner, SkillId, 1, "W16", 10f));
                for (int i = 0; i < CraftAutomationRules.CraftWorkshopFeatures.Count; i++)
                {
                    if (CraftWorkshopLedger.Register(owner, CraftAutomationRules.CraftWorkshopFeatures[i], SkillId, 1f, 10f)) registered++;
                }
            }
            Assert.Equal(CraftWorkshopLedger.MaxEntries, registered);
            Assert.Equal(CraftWorkshopLedger.MaxEntries, CraftWorkshopLedger.Count);
            Assert.Equal(4, CraftWorkshopLedger.CountForOwner(1000));

            // 满表后新玩家一条也进不来（宁可不生效，也不悄悄淘汰活跃态）
            Assert.True(SkillToggleRuntime.Enter(2000, SkillId, 1, "W16", 10f));
            Assert.False(CraftWorkshopLedger.Register(2000, CraftFeature.NoStation, SkillId, 1f, 10f));

            // 陈旧回收：600s 之后整批作废（表回到空）
            Assert.Equal(CraftWorkshopLedger.MaxEntries, CraftWorkshopLedger.PruneIdle(10f + CraftWorkshopLedger.MaxIdleSeconds + 1f));
            Assert.Equal(0, CraftWorkshopLedger.Count);

            // 空表后再登记又能进（回收不是「一满永久锁死」）
            Assert.True(CraftWorkshopLedger.Register(2000, CraftFeature.NoStation, SkillId, 1f, 700f));
            Assert.Equal(1, CraftWorkshopLedger.CountForOwner(2000));
        }

        [Fact]
        public void Ledger_ClearOwner_OnlyTouchesThatOwner()
        {
            CraftWorkshopLedger.ClearAll();
            SkillToggleRuntime.ClearAll();

            Assert.True(SkillToggleRuntime.Enter(Owner, SkillId, 1, "W16", 10f));
            Assert.True(SkillToggleRuntime.Enter(OtherOwner, SkillId, 1, "W16", 10f));
            Assert.True(CraftWorkshopLedger.Register(Owner, CraftFeature.NoStation, SkillId, 1f, 10f));
            Assert.True(CraftWorkshopLedger.Register(OtherOwner, CraftFeature.NoStation, SkillId, 1f, 10f));

            Assert.Equal(1, CraftWorkshopLedger.ClearOwner(Owner));
            Assert.False(CraftWorkshopLedger.IsOn(Owner, CraftFeature.NoStation, 11f));
            Assert.True(CraftWorkshopLedger.IsOn(OtherOwner, CraftFeature.NoStation, 11f));
            Assert.Equal(0, CraftWorkshopLedger.ClearOwner(Owner));   // 幂等
        }

        private static CraftFeature ParseOrNone(string raw)
        {
            CraftFeature feature;
            return CraftAutomationRules.TryParseFlag(raw, out feature) ? feature : CraftFeature.None;
        }

        // ============================================================================================
        // 六、D1 无台制作真值表（S2；规格 §1.2 GWT + §1.6 锁）
        //   下面是**唯一**允许表达「能不能不看站造出来」的地方；宿主 P1/P2 只递事实，不写第二份判断。
        //   GWT 对照（规格 §1.2）：
        //     G1/G2 开关开 + 无站 + 有料 + 造新物件 ⇒ 放行（true）
        //     G3 材料不够 ⇒ **不由本函数管**（材料在 HaveRequirements 内单独执行，见签名锁）
        //     G4 DLC 未装 ⇒ 拒绝
        //     G5 开关关 ⇒ 拒绝（逐字节原版）
        //     G6 升级（qualityLevel>=2）⇒ 拒绝
        //     G7 建造 ⇒ 本函数根本不接收 Piece，建造门槛零涉及
        // ============================================================================================

        [Fact]
        public void NoStation_MaxQualityLevelIsOne()
        {
            // 「只放行造新物件」的数字单源：改这个常量等于改 G6，必须过审
            Assert.Equal(1, CraftAutomationRules.NoStationMaxQualityLevel);
        }

        [Fact]
        public void NoStation_AllowsNewItemCraft()
        {
            // G1/G2 正向：开关开 + 有站门槛 + 造新物件 + DLC 已装 + 配方已学
            Assert.True(CraftAutomationRules.CanCraftWithoutStation(
                featureOn: true, qualityLevel: 1, requiresStation: true, dlcInstalled: true, recipeKnown: true));
        }

        [Fact]
        public void NoStation_FeatureOff_Blocks()
        {
            // G5：开关关 ⇒ 逐字节原版（无站 = 列表空 + 按钮灰）
            Assert.False(CraftAutomationRules.CanCraftWithoutStation(
                featureOn: false, qualityLevel: 1, requiresStation: true, dlcInstalled: true, recipeKnown: true));
        }

        [Fact]
        public void NoStation_QualityAboveOne_Blocks()
        {
            // G6：升级仍需站（品质 2/3/5 一路拒绝）
            for (int quality = 2; quality <= 6; quality++)
            {
                Assert.False(CraftAutomationRules.CanCraftWithoutStation(
                    featureOn: true, qualityLevel: quality, requiresStation: true, dlcInstalled: true, recipeKnown: true));
            }

            // 品质 0/1 放行（0 只在异常传入时出现，方向仍宽松于原版：原版对 0 也同样只要站名对）
            Assert.True(CraftAutomationRules.CanCraftWithoutStation(true, 0, true, true, true));
            Assert.True(CraftAutomationRules.CanCraftWithoutStation(true, 1, true, true, true));
        }

        [Fact]
        public void NoStation_DlcMissing_Blocks()
        {
            // G4：DLC 门槛不放宽；DLCMan 不可用时调用方递 false ⇒ 同样拒绝
            Assert.False(CraftAutomationRules.CanCraftWithoutStation(
                featureOn: true, qualityLevel: 1, requiresStation: true, dlcInstalled: false, recipeKnown: true));
        }

        [Fact]
        public void NoStation_RecipeUnknown_Blocks()
        {
            // 没学会的配方不该被「免台」顺手变成可造（原版列表里本来就没有它）
            Assert.False(CraftAutomationRules.CanCraftWithoutStation(
                featureOn: true, qualityLevel: 1, requiresStation: true, dlcInstalled: true, recipeKnown: false));
        }

        [Fact]
        public void NoStation_NoStationRequired_DefersToVanilla()
        {
            // 没有站门槛 = 没有可放行的东西：本函数拒绝 ⇒ 宿主 return true 跑原版（结果与原版逐字节相同）。
            // 这一条挡的是「无条件放行会顺带改掉原版『专用站隐藏通用配方』分支」（规格 §1.3 声明的一处更窄落地）。
            Assert.False(CraftAutomationRules.CanCraftWithoutStation(
                featureOn: true, qualityLevel: 1, requiresStation: false, dlcInstalled: true, recipeKnown: true));
        }

        [Fact]
        public void NoStation_TruthTable_AllSixtyFourCombos()
        {
            // 穷举 4 个布尔 × 4 个品质档：判据只能是这一行式子，多一个「或者」就会在本用例里现身
            for (int mask = 0; mask < 16; mask++)
            {
                bool featureOn = (mask & 1) != 0;
                bool requiresStation = (mask & 2) != 0;
                bool dlcInstalled = (mask & 4) != 0;
                bool recipeKnown = (mask & 8) != 0;

                for (int quality = 0; quality <= 3; quality++)
                {
                    bool expected = featureOn && requiresStation && dlcInstalled && recipeKnown
                        && quality <= CraftAutomationRules.NoStationMaxQualityLevel;
                    bool actual = CraftAutomationRules.CanCraftWithoutStation(featureOn, quality, requiresStation, dlcInstalled, recipeKnown);
                    Assert.Equal(expected, actual);
                }
            }
        }

        [Fact]
        public void NoStation_PredicateTakesNoMaterialInput()
        {
            // 铁律「不放宽材料」的**机械**证据：判定根本收不到任何材料/背包信息 ⇒ 结构上无法放宽。
            // （材料门槛仍由原版 Player.HaveRequirements → HaveRequirementItems 执行，宿主只做查询。）
            var method = typeof(CraftAutomationRules).GetMethod("CanCraftWithoutStation");
            Assert.NotNull(method);
            var pars = method.GetParameters();
            Assert.Equal(5, pars.Length);
            Assert.Equal(
                new[] { "featureOn", "qualityLevel", "requiresStation", "dlcInstalled", "recipeKnown" },
                Array.ConvertAll(pars, p => p.Name));
            Assert.Equal(typeof(bool), method.ReturnType);
            Assert.Equal(typeof(bool), pars[0].ParameterType);
            Assert.Equal(typeof(int), pars[1].ParameterType);   // 品质档是唯一的整数输入
            Assert.Equal(typeof(bool), pars[2].ParameterType);
            Assert.Equal(typeof(bool), pars[3].ParameterType);
            Assert.Equal(typeof(bool), pars[4].ParameterType);
        }

        // ============================================================================================
        // 七、D2 天工造物：耐久倍率（S3）
        //   标记通道 = m_customData；判据 = 有耐久语义；脏值方向 = 宁可不翻倍，绝不放大（规格 §2.8 R1）。
        // ============================================================================================

        [Fact]
        public void Durability_EligibilityNeedsUseDurabilityAndPositiveMax()
        {
            // G2：食物 / 材料 / 装饰没有耐久语义 ⇒ 一律不合格（绝不写标记）
            Assert.False(CraftAutomationRules.IsDurabilityEligible(false, 100f));
            Assert.False(CraftAutomationRules.IsDurabilityEligible(false, 0f));
            Assert.False(CraftAutomationRules.IsDurabilityEligible(true, 0f));
            Assert.False(CraftAutomationRules.IsDurabilityEligible(true, -1f));
            Assert.False(CraftAutomationRules.IsDurabilityEligible(true, float.NaN));
            Assert.False(CraftAutomationRules.IsDurabilityEligible(true, float.PositiveInfinity));
            // 有耐久 + 上限为正 ⇒ 唯一合格形态
            Assert.True(CraftAutomationRules.IsDurabilityEligible(true, 1f));
            Assert.True(CraftAutomationRules.IsDurabilityEligible(true, 200f));
        }

        [Fact]
        public void Durability_MarkerRoundTripsInvariantly()
        {
            // 写读闭环：2 与 2.0 都写成 "2"（不随系统语言变；小数点是 `.`）
            Assert.Equal("2", CraftAutomationRules.FormatDurabilityMarker(2f));
            Assert.Equal("1.5", CraftAutomationRules.FormatDurabilityMarker(1.5f));
            Assert.Equal("1", CraftAutomationRules.FormatDurabilityMarker(1f));

            // 越界书写一律先钳再写（1..3；NaN ⇒ 默认 2）
            Assert.Equal("3", CraftAutomationRules.FormatDurabilityMarker(9f));
            Assert.Equal("1", CraftAutomationRules.FormatDurabilityMarker(0.2f));
            Assert.Equal("2", CraftAutomationRules.FormatDurabilityMarker(float.NaN));

            float multiplier;
            Assert.True(CraftAutomationRules.TryParseDurabilityMarker("1.5", out multiplier));
            Assert.Equal(1.5f, multiplier, 3);
            Assert.True(CraftAutomationRules.TryParseDurabilityMarker("2", out multiplier));
            Assert.Equal(2f, multiplier, 3);

            // 逗号小数（德语/法语系统里 `ToString()` 的产物）必须解析失败 ⇒ 读端按 1×（绝不误放大）
            Assert.False(CraftAutomationRules.TryParseDurabilityMarker("1,5", out multiplier));
            Assert.Equal(1f, multiplier, 3);
        }

        [Fact]
        public void Durability_MarkerDirtyValuesAreNeutralAndClamped()
        {
            float multiplier;
            // 解析不出 ⇒ false + 中性 1（不放大）
            Assert.False(CraftAutomationRules.TryParseDurabilityMarker(null, out multiplier));
            Assert.False(CraftAutomationRules.TryParseDurabilityMarker("", out multiplier));
            Assert.False(CraftAutomationRules.TryParseDurabilityMarker("   ", out multiplier));
            Assert.False(CraftAutomationRules.TryParseDurabilityMarker("abc", out multiplier));
            Assert.False(CraftAutomationRules.TryParseDurabilityMarker("NaN", out multiplier));
            Assert.False(CraftAutomationRules.TryParseDurabilityMarker("Infinity", out multiplier));
            Assert.Equal(1f, multiplier, 3);

            // 解析得出但越界 ⇒ 钳到 [1,3]（脏配置永不把耐久放大到无穷）
            Assert.True(CraftAutomationRules.TryParseDurabilityMarker("99", out multiplier));
            Assert.Equal(CraftAutomationRules.MaxDurabilityMultiplier, multiplier, 3);
            Assert.True(CraftAutomationRules.TryParseDurabilityMarker("0", out multiplier));
            Assert.Equal(CraftAutomationRules.MinDurabilityMultiplier, multiplier, 3);
            Assert.True(CraftAutomationRules.TryParseDurabilityMarker("-5", out multiplier));
            Assert.Equal(CraftAutomationRules.MinDurabilityMultiplier, multiplier, 3);
        }

        [Fact]
        public void Durability_MarkerReadFromCustomData()
        {
            float multiplier;
            // 没有该键 ⇒ false（且绝不因别的键而生效）
            var empty = new Dictionary<string, string>();
            Assert.False(CraftAutomationRules.TryReadDurabilityMarker(empty, out multiplier));
            var other = new Dictionary<string, string> { { "dd_soulbound", "1" } };
            Assert.False(CraftAutomationRules.TryReadDurabilityMarker(other, out multiplier));
            Assert.False(CraftAutomationRules.TryReadDurabilityMarker(null, out multiplier));

            // 正常标记：写进去的值等于读出来的值
            var marked = new Dictionary<string, string>
            {
                { CraftAutomationRules.DurabilityMarkerKey, CraftAutomationRules.FormatDurabilityMarker(2.5f) }
            };
            Assert.True(CraftAutomationRules.TryReadDurabilityMarker(marked, out multiplier));
            Assert.Equal(2.5f, multiplier, 3);
        }

        // ============================================================================================
        // 八、D3 省材建造：制作侧材料折算（S3）
        //   唯一算术点 = Piece.Requirement.GetAmount（宿主 P6）；本组只验 Core 公式与两张表分离。
        // ============================================================================================

        [Fact]
        public void CraftAmount_HalvesAndFloorsWithFloorOfOne()
        {
            // G1：原值 × 0.5 向下取整；G7：下限 1（永不零材白嫖）
            Assert.Equal(14, CraftAutomationRules.ResolveCraftAmount("Iron", 14, 1f, true, false));      // 系数 1 = 原价
            Assert.Equal(3, CraftAutomationRules.ResolveCraftAmount("Iron", 7, 0.5f, true, false));       // 3.5 → 3
            Assert.Equal(4, CraftAutomationRules.ResolveCraftAmount("Iron", 8, 0.5f, true, false));
            Assert.Equal(1, CraftAutomationRules.ResolveCraftAmount("Iron", 1, 0.5f, true, false));       // 0.5 → 0 ⇒ 抬到 1
            Assert.Equal(1, CraftAutomationRules.ResolveCraftAmount("Wood", 2, 0.5f, true, false));
            // 系数钳制：0.05 收到 0.1 ⇒ 10 × 0.1 = 1；2 收到 1 ⇒ 原价
            Assert.Equal(1, CraftAutomationRules.ResolveCraftAmount("Iron", 10, 0.05f, true, false));
            Assert.Equal(10, CraftAutomationRules.ResolveCraftAmount("Iron", 10, 2f, true, false));
            Assert.Equal(5, CraftAutomationRules.ResolveCraftAmount("Iron", 10, float.NaN, true, false));   // NaN ⇒ 系数落回默认 0.5 ⇒ 5
        }

        [Fact]
        public void CraftAmount_MetalIsAlsoHalved()
        {
            // A4 拍板：金属减半（这是技能卖点），与建造侧「木石白名单」无关
            Assert.True(CraftAutomationRules.CraftDiscountAllowsAny("Iron"));
            Assert.True(CraftAutomationRules.CraftDiscountAllowsAny("Copper"));
            Assert.True(CraftAutomationRules.CraftDiscountAllowsAny("Wood"));
            Assert.Equal(4, CraftAutomationRules.ResolveCraftAmount("Iron", 8, 0.5f, true, false));
            Assert.Equal(4, CraftAutomationRules.ResolveCraftAmount("Copper", 8, 0.5f, true, false));

            // 认不出材料名 ⇒ 不折（保守：宁可不少扣，也不误扣别的需求）
            Assert.False(CraftAutomationRules.CraftDiscountAllowsAny(null));
            Assert.False(CraftAutomationRules.CraftDiscountAllowsAny(""));
            Assert.Equal(8, CraftAutomationRules.ResolveCraftAmount("", 8, 0.5f, true, false));
        }

        [Fact]
        public void CraftAmount_UpgraderStationIsIdentity()
        {
            // G4：upgrader 站那条路径是原版 RNG 升级/破碎，不参与折扣
            Assert.Equal(8, CraftAutomationRules.ResolveCraftAmount("Iron", 8, 0.5f, true, true));
            // 非 upgrader 站（含普通工作台）照折
            Assert.Equal(4, CraftAutomationRules.ResolveCraftAmount("Iron", 8, 0.5f, true, false));
        }

        [Fact]
        public void CraftAmount_OutOfScopeIsIdentity()
        {
            // 建造 / 其它界面（不在制作 UI 计算内）⇒ 逐字节原版
            Assert.Equal(8, CraftAutomationRules.ResolveCraftAmount("Iron", 8, 0.5f, false, false));
            Assert.Equal(8, CraftAutomationRules.ResolveCraftAmount("Wood", 8, 0.5f, false, true));
            // 零需求保持零（绝不把「不参与」抬成 1）
            Assert.Equal(0, CraftAutomationRules.ResolveCraftAmount("Iron", 0, 0.5f, true, false));
            Assert.Equal(0, CraftAutomationRules.ResolveCraftAmount("Iron", -3, 0.5f, true, false));
        }

        [Fact]
        public void CraftDiscountTableIsSeparateFromBuildWhitelist()
        {
            // 两张表**必须**分开：合并的那一刻，建造侧「不折金属」的铁律就被顺手破坏了
            Assert.False(W16BuildAccounting.IsWoodOrStoneMaterial("Iron"));
            Assert.False(W16BuildAccounting.IsWoodOrStoneMaterial("Copper"));
            Assert.True(W16BuildAccounting.IsWoodOrStoneMaterial("Wood"));
            Assert.True(W16BuildAccounting.IsWoodOrStoneMaterial("Stone"));

            Assert.True(CraftAutomationRules.CraftDiscountAllowsAny("Iron"));
            Assert.True(CraftAutomationRules.CraftDiscountAllowsAny("Copper"));
            Assert.True(CraftAutomationRules.CraftDiscountAllowsAny("Wood"));
            Assert.True(CraftAutomationRules.CraftDiscountAllowsAny("Stone"));

            // 建造侧折算仍按白名单拒绝金属（本波一个字没动）
            Assert.Equal(8, W16BuildAccounting.ComputeActualCost("Iron", 8, true, 0.5f));
            Assert.Equal(4, W16BuildAccounting.ComputeActualCost("Wood", 8, true, 0.5f));
        }

        // ============================================================================================
        // 九、D4 夺天巧技：制作瞬间完成（S4）
        //   宿主 P9 把 `InventoryGui` 的四个时长字段置 0；本组只验 Core 的两个单源：缩放系数与字段清单。
        //   为什么字段清单也要测：宿主按清单反射读写 ⇒ 「漏一个字段」= 某一路制作仍有进度条，
        //   而这是零编译期信号的结构性遗漏（例：漏 `m_upgraderDurationPerLevel` ⇒ 升级仍要 8+num 秒）。
        // ============================================================================================

        [Fact]
        public void InstantCraft_ScaleOffIsOne()
        {
            // G4：开关关 ⇒ 1（恒等，逐字节原版）
            Assert.Equal(1f, CraftAutomationRules.InstantCraftScale(false), 5);
        }

        [Fact]
        public void InstantCraft_ScaleOnIsZero()
        {
            // G1/G2/G3：开关开 ⇒ 0（时长归零，下一次 update 内即完成；三条时长路径同一表达式）
            Assert.Equal(0f, CraftAutomationRules.InstantCraftScale(true), 5);
        }

        [Fact]
        public void InstantCraft_DurationSet_AllFourZeroed()
        {
            // 清单 = 实读的原版四个字段（`InventoryGui` 公有字段，全类只被一处表达式读）
            string[] expected =
            {
                "m_craftDuration", "m_multiCraftDuration", "m_upgraderDuration", "m_upgraderDurationPerLevel"
            };
            Assert.Equal(expected.Length, CraftAutomationRules.CraftDurationFieldNames.Count);
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Equal(expected[i], CraftAutomationRules.CraftDurationFieldNames[i]);
            }

            // 按清单整组缩放：四项全归零（防漏字段：数组长度与清单同源）
            float[] durations = { 2f, 6f, 8f, 1f };
            CraftAutomationRules.ApplyCraftDurationScale(durations, CraftAutomationRules.InstantCraftScale(true));
            for (int i = 0; i < durations.Length; i++) Assert.Equal(0f, durations[i], 5);

            // 系数 1 = 逐字节原值（G4 的机械形态）
            float[] originals = { 2f, 6f, 8f, 1f };
            CraftAutomationRules.ApplyCraftDurationScale(originals, CraftAutomationRules.InstantCraftScale(false));
            Assert.Equal(2f, originals[0], 5);
            Assert.Equal(6f, originals[1], 5);
            Assert.Equal(8f, originals[2], 5);
            Assert.Equal(1f, originals[3], 5);

            // 脏系数 / 负系数 / 空数组：一律不抛且方向保守（非有限 ⇒ 恒等；负 ⇒ 与 0 同义）
            float[] dirty = { 2f, 6f, 8f, 1f };
            CraftAutomationRules.ApplyCraftDurationScale(dirty, float.NaN);
            Assert.Equal(2f, dirty[0], 5);
            CraftAutomationRules.ApplyCraftDurationScale(dirty, float.PositiveInfinity);
            Assert.Equal(2f, dirty[0], 5);
            CraftAutomationRules.ApplyCraftDurationScale(dirty, -3f);
            Assert.Equal(0f, dirty[0], 5);
            CraftAutomationRules.ApplyCraftDurationScale(null, 0f);   // 不抛
        }

        // ============================================================================================
        // 十、D5 超限锻造：升级上限 +X（S4）
        //   两个纯公式：品质上限（`m_maxQuality`）与站等级放宽；宿主 P10/P11/P12 只递事实。
        //   A6 拍板：加成固定读 cfg（默认 1，钳 0..3），不随等级/环数成长。
        // ============================================================================================

        [Fact]
        public void EffectiveMaxQuality_AddsAndClamps()
        {
            Assert.Equal(2, CraftAutomationRules.EffectiveMaxQuality(1, 1));   // G1：品质 1 的剑上限 2
            Assert.Equal(5, CraftAutomationRules.EffectiveMaxQuality(4, 1));   // 主用例：4 → 5
            Assert.Equal(4, CraftAutomationRules.EffectiveMaxQuality(4, 0));   // G4：bonus 0 = 原值
            Assert.Equal(7, CraftAutomationRules.EffectiveMaxQuality(4, 3));   // 上限 +3
            Assert.Equal(4, CraftAutomationRules.EffectiveMaxQuality(4, -3));  // 负值 ⇒ 钳 0（绝不降上限）
            Assert.Equal(7, CraftAutomationRules.EffectiveMaxQuality(4, 99));  // 越界 ⇒ 钳 3
            Assert.Equal(3, CraftAutomationRules.EffectiveMaxQuality(2, 1));
        }

        [Fact]
        public void StationLevel_RelaxedByBonus()
        {
            // G2 主用例：站等级 4、原版要 5（品质 5 的剑）⇒ bonus 1 放宽到 4 ⇒ 允许
            Assert.True(CraftAutomationRules.StationLevelAllows(4, 5, 1));
            Assert.False(CraftAutomationRules.StationLevelAllows(3, 5, 1));    // 差两级 ⇒ 仍不允许
            Assert.False(CraftAutomationRules.StationLevelAllows(4, 5, 0));    // G4：bonus 0 ⇒ 与原版同构
            Assert.True(CraftAutomationRules.StationLevelAllows(5, 5, 0));
            Assert.True(CraftAutomationRules.StationLevelAllows(6, 6, 0));
            Assert.True(CraftAutomationRules.StationLevelAllows(4, 6, 3));    // 下限钳在 1：6-3=3
            Assert.False(CraftAutomationRules.StationLevelAllows(2, 6, 3));
            Assert.True(CraftAutomationRules.StationLevelAllows(1, 1, 0));    // 原版最低档
            Assert.False(CraftAutomationRules.StationLevelAllows(0, 1, 0));
        }

        [Fact]
        public void UpgradeBonus_ZeroIsIdentity()
        {
            // G4：加成 0（cfg = 0）⇒ 两条公式都与原版逐字节同构，宿主不必再写 if
            for (int sharedMax = 1; sharedMax <= 6; sharedMax++)
            {
                Assert.Equal(sharedMax, CraftAutomationRules.EffectiveMaxQuality(sharedMax, 0));
            }
            for (int required = 1; required <= 6; required++)
            {
                for (int level = 0; level <= 7; level++)
                {
                    Assert.Equal(level >= Math.Max(1, required),
                        CraftAutomationRules.StationLevelAllows(level, required, 0));
                }
            }

            // 数值通道 → 整数加成：只认整数，脏值一律 0（非法不抬）
            Assert.Equal(0, CraftAutomationRules.ToUpgradeBonus(0f));
            Assert.Equal(1, CraftAutomationRules.ToUpgradeBonus(1f));
            Assert.Equal(2, CraftAutomationRules.ToUpgradeBonus(1.999f));
            Assert.Equal(3, CraftAutomationRules.ToUpgradeBonus(9f));
            Assert.Equal(0, CraftAutomationRules.ToUpgradeBonus(float.PositiveInfinity));   // 非有限 ⇒ 0（不抬）
            Assert.Equal(0, CraftAutomationRules.ToUpgradeBonus(float.NaN));
            Assert.Equal(0, CraftAutomationRules.ToUpgradeBonus(-1f));
        }

        [Fact]
        public void EffectiveMaxQuality_NeverBelowOne()
        {
            // 原版合法值域是 >= 1（`m_maxQuality` 默认 1）：0 / 负值 / 未初始化都不能算出 0 或负上限
            Assert.Equal(1, CraftAutomationRules.EffectiveMaxQuality(0, 0));
            Assert.Equal(1, CraftAutomationRules.EffectiveMaxQuality(0, -2));
            Assert.Equal(1, CraftAutomationRules.EffectiveMaxQuality(-5, 0));
            Assert.Equal(1, CraftAutomationRules.EffectiveMaxQuality(-5, 3));
            // 0 + bonus 不被当作「可升级物品」：有效上限仍是 1（宿主 P11c 另有一道 `m_maxQuality >= 2` 闸）
            Assert.Equal(2, CraftAutomationRules.EffectiveMaxQuality(0, 2));
            Assert.Equal(1, CraftAutomationRules.EffectiveMaxQuality(int.MinValue, 0));
        }

        // ============================================================================================
        // 十一、D6 匠神附体：穿自制装备按最高级结算（S5′）
        //   两个纯公式：结算品质（只抬不降）与「自制且已装备」判据；宿主 P13 只递事实。
        //   A9 叠加口径：`EffectiveQuality` 直接读传入的 `sharedMax`（宿主递共享 prefab 当前值），
        //   **不再加任何 bonus** ⇒ 与 D5 的瞬态上限不叠乘、也不互相依赖。
        // ============================================================================================

        [Fact]
        public void EffectiveQuality_RaisesToOneMax()
        {
            // G1 主用例：开关开、品质 1 铁剑（maxQuality 4）⇒ 按品质 4 结算
            Assert.Equal(4, CraftAutomationRules.EffectiveQuality(1, 4, true));
            Assert.Equal(4, CraftAutomationRules.EffectiveQuality(2, 4, true));
            Assert.Equal(3, CraftAutomationRules.EffectiveQuality(1, 3, true));
            // 开关关 ⇒ 恒等（G5 的机械形态：判据 false 时不抬）
            Assert.Equal(1, CraftAutomationRules.EffectiveQuality(1, 4, false));
            Assert.Equal(2, CraftAutomationRules.EffectiveQuality(2, 4, false));
            // 上限 1 的物品（材料/食物/箭矢）⇒ 仍 1；上限 0/负 ⇒ 下限钳 1（原版合法值域）
            Assert.Equal(1, CraftAutomationRules.EffectiveQuality(1, 1, true));
            Assert.Equal(1, CraftAutomationRules.EffectiveQuality(1, 0, true));
            Assert.Equal(2, CraftAutomationRules.EffectiveQuality(2, -3, true));
        }

        [Fact]
        public void EffectiveQuality_NeverLowers()
        {
            // G5：已满级（itemQuality >= sharedMax）⇒ 数值不变；sharedMax 更小也绝不降
            Assert.Equal(4, CraftAutomationRules.EffectiveQuality(4, 4, true));
            Assert.Equal(5, CraftAutomationRules.EffectiveQuality(5, 4, true));
            Assert.Equal(3, CraftAutomationRules.EffectiveQuality(3, 1, true));
            Assert.Equal(1, CraftAutomationRules.EffectiveQuality(1, int.MinValue, true));
            // 叠加口径（A9）：重复结算幂等——应用一次与应用两次同值，且绝不额外 +1（不叠 D5 的瞬态上限）
            int once = CraftAutomationRules.EffectiveQuality(1, 4, true);
            Assert.Equal(4, once);
            Assert.Equal(once, CraftAutomationRules.EffectiveQuality(once, 4, true));
            Assert.Equal(4, CraftAutomationRules.EffectiveQuality(3, 4, true));
        }

        [Fact]
        public void SelfGear_FalseWhenNotMine()
        {
            // G4：别人造 / 掉落（crafterID != 我的 ID 或 crafterID == 0）不生效；开关关不生效
            Assert.False(CraftAutomationRules.IsSelfGearActive(true, 7L, 42L, true));    // 别人造的
            Assert.False(CraftAutomationRules.IsSelfGearActive(true, 0L, 42L, true));    // 掉落无制作者
            Assert.False(CraftAutomationRules.IsSelfGearActive(true, 0L, 0L, true));     // 两个 0 都拒
            Assert.False(CraftAutomationRules.IsSelfGearActive(true, 42L, 0L, true));    // 本人 ID 未就绪
            Assert.False(CraftAutomationRules.IsSelfGearActive(true, 42L, 42L, false));  // 开关关
            // 负 ID 不在契约内：只拒 0（公式按 crafterId != 0 && myId != 0 逐字落地，非 0 且相等即放行）
            Assert.True(CraftAutomationRules.IsSelfGearActive(true, -1L, -1L, true));
        }

        [Fact]
        public void SelfGear_FalseWhenUnequipped()
        {
            // G7：物品在背包未穿 ⇒ 不生效（装备判据是最早的必拒项）
            Assert.False(CraftAutomationRules.IsSelfGearActive(false, 42L, 42L, true));
            Assert.False(CraftAutomationRules.IsSelfGearActive(false, 7L, 42L, true));
            // 正例：本人造的 + 已装备 + 开关开 ⇒ 生效
            Assert.True(CraftAutomationRules.IsSelfGearActive(true, 42L, 42L, true));
        }
    }
}