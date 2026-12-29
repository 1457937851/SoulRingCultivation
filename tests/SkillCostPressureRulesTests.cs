using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // C 平衡批「紧跟小批」①③（2026-12-14）行为锁
    //
    // ① 严·双必须红门谓词：红 ⇔ NOT( cd > 0 AND 有代价 )（缺一即红）。
    //    「有代价」= 一次性三资源任一 >0 | 持续扣（drain：根 spirit_drain_per_sec / 开关 enabled 的
    //    drain_per_sec / delivery_params 的 zone 三键 pct）| cost_item（prefab 非空 && count>0）。
    //    ★ channel.drain 倍率曲线**不算**代价（它只在 SpiritDrainPerSec>0 时被求值成乘积）。
    // ③ 面板「设了持续扣 ⇒ 一次性缺省 10 自动清 0（可撤销）」决定表 + 不可撤销性实证（两值同回）。
    // 另含：内置库（v4 全量）过新谓词零红的回归锁（防未来新增内置被整条拒载）。
    //
    // 本类不写进程级静态状态（L.UseEnglish 例外，挂 Collection 归一）。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class SkillCostPressureRulesTests
    {
        private static SkillDefV3 Active(string id = "CUST_CP")
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = id,
                WuhunId = "W01",
                School = "强攻",
                Name = "代价压力探针"
            };
        }

        private static bool Red(SkillDefV3 def)
        {
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            return report.Issues.Exists(i => i.Code == SkillDefV3Lint.RZeroCostNoPressure);
        }

        // ---------------------------------------------------------------- ① 双必须真值表

        [Fact]
        public void StrictGate_BothMustHold_OtherwiseRed()
        {
            // 都缺 ⇒ 红
            Assert.True(SkillCostPressureRules.IsZeroCostNoPressure(Active()));
            Assert.True(Red(Active()));

            // 只有 CD（0 耗 10s CD）⇒ 红
            SkillDefV3 cdOnly = Active();
            cdOnly.Cd = 10f;
            Assert.True(SkillCostPressureRules.IsZeroCostNoPressure(cdOnly));
            Assert.True(Red(cdOnly));

            // 只有消耗、没有 CD（10 魂力 0 CD 低耗速射）= 上一版漏的洞 ⇒ 红
            SkillDefV3 costOnly = Active();
            costOnly.CostSpirit = 10f;
            Assert.True(SkillCostPressureRules.IsZeroCostNoPressure(costOnly));
            Assert.True(Red(costOnly));

            // 两样都有 ⇒ 放行
            SkillDefV3 both = Active();
            both.Cd = 5f;
            both.CostSpirit = 10f;
            Assert.False(SkillCostPressureRules.IsZeroCostNoPressure(both));
            Assert.False(Red(both));
        }

        [Fact]
        public void StrictGate_AnyOneShotResourceOrItemCountsAsCost_WithCd()
        {
            foreach (string field in new[] { "spirit", "stamina", "hp" })
            {
                SkillDefV3 def = Active();
                def.Cd = 5f;
                if (field == "spirit") def.CostSpirit = 1f;
                else if (field == "stamina") def.CostStamina = 1f;
                else def.CostHp = 1f;
                Assert.False(Red(def), field + " 应算有代价");
            }

            // cost_item：prefab 非空 && count>0 ⇒ 算代价（仍需 CD）
            SkillDefV3 item = Active();
            item.Cd = 5f;
            item.CostItem = new SkillDefCostItemV3 { Prefab = "Wood", Count = 1 };
            Assert.False(Red(item));

            // 半截 cost_item（只有 prefab 没数量 / 只有数量没 prefab）⇒ 不算代价 ⇒ 红
            SkillDefV3 half1 = Active();
            half1.Cd = 5f;
            half1.CostItem = new SkillDefCostItemV3 { Prefab = "Wood", Count = 0 };
            Assert.True(Red(half1));
            SkillDefV3 half2 = Active();
            half2.Cd = 5f;
            half2.CostItem = new SkillDefCostItemV3 { Prefab = "", Count = 3 };
            Assert.True(Red(half2));
        }

        [Fact]
        public void StrictGate_OngoingDrainCounts_ButNeedsCdToo()
        {
            // 领域每秒扣血 pct（W05_A03a 同形）⇒ 算代价（但 cd 必须 >0）
            SkillDefV3 zone = Active();
            zone.DeliveryParams["drain_hp_pct"] = "5";
            Assert.True(SkillCostPressureRules.HasOngoingCost(zone));
            Assert.True(Red(zone), "只有 drain 没有 cd ⇒ 仍红");
            zone.Cd = 30f;
            Assert.False(Red(zone), "cd 30 + zone 扣血 ⇒ 放行（W05_A03a 内置同形）");

            // 根 spirit_drain_per_sec（引导扣量 / v4 trigger.drain_per_sec 经适配器落此处）
            SkillDefV3 root = Active();
            root.Cd = 21f;
            root.SpiritDrainPerSec = 11f;
            Assert.True(SkillCostPressureRules.HasOngoingCost(root));
            Assert.False(Red(root));
            root.SpiritDrainPerSec = 0f;
            Assert.True(Red(root));

            // 领域三键任一 >0 都算（spirit / stamina）
            foreach (string key in new[] { "drain_spirit_pct", "drain_hp_pct", "drain_stamina_pct" })
            {
                SkillDefV3 z = Active();
                z.Cd = 5f;
                z.DeliveryParams[key] = "1";
                Assert.False(Red(z), key + " 应算持续扣");
            }

            // 开关 upkeep：必须 Enabled=true 才算（Enabled=false 运行期不扣）
            SkillDefV3 toggleOff = Active();
            toggleOff.Cd = 5f;
            toggleOff.Toggle = new SkillDefToggleV3 { Enabled = false, DrainPerSec = 5f };
            Assert.False(SkillCostPressureRules.HasOngoingCost(toggleOff));
            Assert.True(Red(toggleOff), "开关未启用时 drain 不生效 ⇒ 不算代价");
            SkillDefV3 toggleOn = Active();
            toggleOn.Cd = 5f;
            toggleOn.Toggle = new SkillDefToggleV3 { Enabled = true, DrainPerSec = 5f };
            Assert.True(SkillCostPressureRules.HasOngoingCost(toggleOn));
            Assert.False(Red(toggleOn));
        }

        [Fact]
        public void StrictGate_ChannelDrainCurveAloneIsNotACost()
        {
            // channel.drain 是**扣量倍率曲线**（rate=0 ⇒ 倍数 1）：只在 SpiritDrainPerSec>0 时被乘积求值
            // ⇒ 单独写曲线不产生任何扣费，不能当代价（把它算代价 = 假豁免白嫖洞）。
            SkillDefV3 curveOnly = Active();
            curveOnly.Cd = 5f;
            curveOnly.Channel.Drain.Rate = 2f;
            Assert.False(SkillCostPressureRules.HasOngoingCost(curveOnly));
            Assert.True(Red(curveOnly), "只有 drain 倍率曲线不算代价");
        }

        [Fact]
        public void StrictGate_PassiveExempt_AndToggleShapeNotExempt()
        {
            // 被动不适用
            var passive = new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = "W04_P06a",
                WuhunId = "W04",
                School = "强攻",
                Name = "反击强化"
            };
            Assert.False(SkillCostPressureRules.IsZeroCostNoPressure(passive));
            Assert.False(Red(passive));

            // 开关技不豁免（沿用：ON 路径照样过冷却门与扣费）
            SkillDefV3 toggle = Active();
            toggle.Toggle = new SkillDefToggleV3 { MinOnSeconds = 1f };
            Assert.True(Red(toggle));
        }

        [Fact]
        public void StrictGate_MessageComesFromSingleSourceLocalizationKeys()
        {
            bool orig = L.UseEnglish;
            try
            {
                L.UseEnglish = false;
                SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(Active()).Issues
                    .Find(i => i.Code == SkillDefV3Lint.RZeroCostNoPressure);
                Assert.NotNull(issue);
                Assert.Equal(L.T("forge_zero_cost_no_pressure"), issue.Message);
                Assert.Equal(L.T("forge_zero_cost_no_pressure_hint"), issue.Suggestion);

                L.UseEnglish = true;
                SkillDefLintIssue en = SkillDefV3Lint.LintSingle(Active()).Issues
                    .Find(i => i.Code == SkillDefV3Lint.RZeroCostNoPressure);
                Assert.Equal(L.T("forge_zero_cost_no_pressure"), en.Message);
                Assert.NotEqual(issue.Message, en.Message);       // 真译文，中英非同文
                Assert.NotEqual(issue.Suggestion, en.Suggestion);
            }
            finally
            {
                L.UseEnglish = orig;
            }
        }

        // ---------------------------------------------------------------- 紧跟小批 F-2：非引导根 drain 红

        [Fact]
        public void F2_NonChannelSpiritDrain_IsRed_ChannelCarrierPasses()
        {
            // 手写 v3 JSON / 分享码：非引导投送 + 根 spirit_drain_per_sec>0 = 惰性假代价（运行期不扣）⇒ 红。
            // 镜像 FourCsvValidator 对内置 CSV 的同口径硬拦（非 channel_hold 直接 Fail）。
            SkillDefV3 fake = Active();
            fake.Cd = 5f;
            fake.SpiritDrainPerSec = 5f;
            SkillDefLintReport fakeReport = SkillDefV3Lint.LintSingle(fake);
            SkillDefLintIssue fakeIssue = fakeReport.Issues.Find(i => i.Code == SkillDefV3Lint.RNonChannelSpiritDrain);
            Assert.NotNull(fakeIssue);
            Assert.Equal(SkillDefLintSeverity.Red, fakeIssue.Severity);
            Assert.False(fakeReport.CanSave, "非引导假 drain 必须拦保存（红）");

            // 引导载体分支 ①：legacy delivery=channel_hold ⇒ 放行
            SkillDefV3 legacy = Active();
            legacy.Cd = 5f;
            legacy.Delivery = SkillDelivery.ChannelHold;
            legacy.SpiritDrainPerSec = 5f;
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(legacy).Issues,
                i => i.Code == SkillDefV3Lint.RNonChannelSpiritDrain);

            // ②：delivery=projectile + delivery_params.channel_hold="1"（v4 引导投射适配器产物）⇒ 放行
            SkillDefV3 carrier = Active();
            carrier.Cd = 5f;
            carrier.Delivery = SkillDelivery.Projectile;
            carrier.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey] = "1";
            carrier.SpiritDrainPerSec = 5f;
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(carrier).Issues,
                i => i.Code == SkillDefV3Lint.RNonChannelSpiritDrain);

            // ③：empower 不算引导载体（IsChannelRow 排除 empower）——即使带 channel_hold=1 也红
            SkillDefV3 empower = Active();
            empower.Cd = 5f;
            empower.Delivery = SkillDelivery.Empower;
            empower.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey] = "1";
            empower.SpiritDrainPerSec = 5f;
            Assert.Contains(SkillDefV3Lint.LintSingle(empower).Issues,
                i => i.Code == SkillDefV3Lint.RNonChannelSpiritDrain);
        }

        [Fact]
        public void F2_MessageComesFromSingleSourceLocalizationKeys()
        {
            bool orig = L.UseEnglish;
            try
            {
                SkillDefV3 def = Active();
                def.Cd = 5f;
                def.SpiritDrainPerSec = 5f;

                L.UseEnglish = false;
                SkillDefLintIssue zh = SkillDefV3Lint.LintSingle(def).Issues
                    .Find(i => i.Code == SkillDefV3Lint.RNonChannelSpiritDrain);
                Assert.NotNull(zh);
                Assert.Equal(L.T("forge_spirit_drain_non_channel"), zh.Message);
                Assert.Equal(L.T("forge_spirit_drain_non_channel_hint"), zh.Suggestion);

                L.UseEnglish = true;
                SkillDefLintIssue en = SkillDefV3Lint.LintSingle(def).Issues
                    .Find(i => i.Code == SkillDefV3Lint.RNonChannelSpiritDrain);
                Assert.NotNull(en);
                Assert.Equal(L.T("forge_spirit_drain_non_channel"), en.Message);
                Assert.NotEqual(zh.Message, en.Message);
                Assert.NotEqual(zh.Suggestion, en.Suggestion);
            }
            finally
            {
                L.UseEnglish = orig;
            }

            // 死键锁：两键都必须被 lint 源码引用
            string src = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            Assert.Contains("\"forge_spirit_drain_non_channel\"", src);
            Assert.Contains("\"forge_spirit_drain_non_channel_hint\"", src);
        }

        [Fact]
        public void F2_BuiltinLibrary_NonChannelSpiritDrain_NeverFires()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库必须可整份载入");
            Assert.Equal(1562, result.Defs.Count);

            var hits = new List<string>();
            var drainIds = new List<string>();
            foreach (SkillDefV3 def in result.Defs)
            {
                if (SkillDefV3Lint.LintSingle(def).Issues.Exists(i => i.Code == SkillDefV3Lint.RNonChannelSpiritDrain))
                    hits.Add(def.SkillId);
                if (def.SpiritDrainPerSec > 0f)
                {
                    drainIds.Add(def.SkillId);
                    Assert.True(SkillChannelCarrierRules.IsChannelRow(def.Delivery, def.DeliveryParams),
                        "内置带根 drain 的行必须全是引导载体：" + def.SkillId);
                }
            }
            Assert.Empty(hits);
            drainIds.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "W01_A02a", "W19_A02a" }, drainIds);
        }

        // ---------------------------------------------------------------- ★ 阻断级：内置库零红

        [Fact]
        public void BuiltinLibrary_StrictGate_NeverFires_AndTheOnlyNoOneshotRowIsW05_A03a()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库必须可整份载入");
            Assert.Equal(1562, result.Defs.Count);

            int active = 0;
            int reds = 0;
            var noOneShot = new List<string>();
            foreach (SkillDefV3 def in result.Defs)
            {
                Assert.False(SkillCostPressureRules.IsZeroCostNoPressure(def),
                    "内置库出现零代价压力红（会被整条拒载！）：" + def.SkillId);
                if (SkillDefV3Lint.LintSingle(def).Issues.Exists(i => i.Code == SkillDefV3Lint.RZeroCostNoPressure))
                    reds++;
                if (def.Kind != SkillDefKind.Active) continue;
                active++;
                if (!SkillCostPressureRules.HasOneShotCost(def) && !SkillCostPressureRules.HasCostItem(def))
                    noOneShot.Add(def.SkillId);
            }
            Assert.Equal(578, active);
            Assert.Equal(0, reds);
            // [规格同步 · 2026-12-25 组合拳批] Step1 把全部主动的 cd 与一次性代价立起来（W05_A03a cost_spirit 0→1、cd 30→1）
            // ⇒ 原「唯一无一次性代价行 W05_A03a（靠 zone drain 豁免）」不再存在，全库主动均有一次代价。
            Assert.Empty(noOneShot);
            SkillDefV3 w05 = null;
            for (int i = 0; i < result.Defs.Count; i++) if (result.Defs[i].SkillId == "W05_A03a") w05 = result.Defs[i];
            Assert.NotNull(w05);
            Assert.True(w05.Cd > 0f);
            // [规格同步 · 2026-12-26 恢复持续扣魂] 恢复 drain_hp_pct=5 ⇒ 重新有持续代价（zone drain）
            Assert.True(SkillCostPressureRules.HasOngoingCost(w05));
        }

        // ---------------------------------------------------------------- ③ 决定表

        private static SkillDefV3 DrainDef()
        {
            SkillDefV3 def = Active("CUST_DRAIN");
            def.Cd = 5f;
            def.CostSpirit = SkillCostPressureRules.WorkshopDefaultCostSpirit;   // 工坊缺省 10
            return def;
        }

        [Fact]
        public void DrainDefaults_NoDrain_DoesNothing()
        {
            SkillDefV3 def = DrainDef();
            Assert.Equal(SkillCostPressureRules.DrainOneShotDefaultsOutcome.None,
                SkillCostPressureRules.ApplyDrainOneShotDefaults(def, false, false));
            Assert.Equal(10f, def.CostSpirit, 3);
        }

        [Fact]
        public void DrainDefaults_DefaultsUntouched_ClearsSpiritToZero()
        {
            SkillDefV3 def = DrainDef();
            def.DeliveryParams["drain_hp_pct"] = "2";
            Assert.Equal(SkillCostPressureRules.DrainOneShotDefaultsOutcome.Cleared,
                SkillCostPressureRules.ApplyDrainOneShotDefaults(def, false, false));
            Assert.Equal(0f, def.CostSpirit, 3);
            Assert.Equal(0f, def.CostStamina, 3);
            Assert.Equal(0f, def.CostHp, 3);
            // 清完仍满足双必须（cd 5 + 持续扣）
            Assert.False(SkillCostPressureRules.IsZeroCostNoPressure(def));
        }

        [Fact]
        public void DrainDefaults_AuthorEditedOneShot_KeptWithHint()
        {
            SkillDefV3 def = DrainDef();
            def.DeliveryParams["drain_spirit_pct"] = "1";
            Assert.Equal(SkillCostPressureRules.DrainOneShotDefaultsOutcome.KeptExplicit,
                SkillCostPressureRules.ApplyDrainOneShotDefaults(def, true, false));
            Assert.Equal(10f, def.CostSpirit, 3);   // 不碰作者值
        }

        [Fact]
        public void DrainDefaults_ValueNoLongerWorkshopDefault_KeptWithHint()
        {
            SkillDefV3 def = DrainDef();
            def.CostSpirit = 20f;                   // 已非缺省（会话账丢失也不会误清）
            def.DeliveryParams["drain_spirit_pct"] = "1";
            Assert.Equal(SkillCostPressureRules.DrainOneShotDefaultsOutcome.KeptExplicit,
                SkillCostPressureRules.ApplyDrainOneShotDefaults(def, false, false));
            Assert.Equal(20f, def.CostSpirit, 3);

            def.CostSpirit = 0f;                    // 已经清过
            Assert.Equal(SkillCostPressureRules.DrainOneShotDefaultsOutcome.KeptExplicit,
                SkillCostPressureRules.ApplyDrainOneShotDefaults(def, false, false));
            Assert.Equal(0f, def.CostSpirit, 3);
        }

        [Fact]
        public void DrainDefaults_ItemCostExplicit_KeptWithHint()
        {
            SkillDefV3 def = DrainDef();
            def.CostItem = new SkillDefCostItemV3 { Prefab = "Wood", Count = 2 };
            def.SpiritDrainPerSec = 3f;
            Assert.Equal(SkillCostPressureRules.DrainOneShotDefaultsOutcome.KeptExplicit,
                SkillCostPressureRules.ApplyDrainOneShotDefaults(def, false, false));
            Assert.Equal(10f, def.CostSpirit, 3);
        }

        [Fact]
        public void DrainDefaults_AlreadyHandled_IsIdempotent()
        {
            SkillDefV3 def = DrainDef();
            def.DeliveryParams["drain_hp_pct"] = "2";
            Assert.Equal(SkillCostPressureRules.DrainOneShotDefaultsOutcome.Cleared,
                SkillCostPressureRules.ApplyDrainOneShotDefaults(def, false, false));
            // 同一次编辑再设 drain 字段：不再通知（AlreadyHandled），也不改值
            def.DeliveryParams["drain_stamina_pct"] = "1";
            Assert.Equal(SkillCostPressureRules.DrainOneShotDefaultsOutcome.AlreadyHandled,
                SkillCostPressureRules.ApplyDrainOneShotDefaults(def, false, true));
            Assert.Equal(0f, def.CostSpirit, 3);
        }

        [Fact]
        public void DrainDefaults_ClearedIsUndoable_BothValuesReturnTogether()
        {
            // 「可撤销 + 两值同回」实证：面板在 AfterEdit 之前改 def ⇒ 一条历史快照同时含
            // 「drain 新值 + 魂力清 0」，点撤销一步两者一起回到编辑前。
            SkillDefV3 def = DrainDef();
            var history = new SkillForgeHistory();
            history.Reset(def);                              // 载入模板时的基线快照
            def.DeliveryParams["drain_hp_pct"] = "2";        // 作者设持续扣
            var outcome = SkillCostPressureRules.ApplyDrainOneShotDefaults(def, false, false);
            Assert.Equal(SkillCostPressureRules.DrainOneShotDefaultsOutcome.Cleared, outcome);
            history.Record(def);                             // AfterEdit 记录写后态（含两处变更）
            Assert.Equal(0f, def.CostSpirit, 3);

            SkillDefV3 restored;
            Assert.True(history.Undo(out restored));
            Assert.Equal(10f, restored.CostSpirit, 3);                       // 魂力回到 10
            Assert.False(restored.DeliveryParams.ContainsKey("drain_hp_pct")); // 持续扣一起回退
        }

        [Fact]
        public void DrainDefaults_NoticeTexts_FromLocalization_AndZhNeEn()
        {
            bool orig = L.UseEnglish;
            try
            {
                L.UseEnglish = false;
                string clearedZh = SkillCostPressureRules.DrainOneShotDefaultsNotice(
                    SkillCostPressureRules.DrainOneShotDefaultsOutcome.Cleared);
                string keptZh = SkillCostPressureRules.DrainOneShotDefaultsNotice(
                    SkillCostPressureRules.DrainOneShotDefaultsOutcome.KeptExplicit);
                Assert.Equal(L.T("forge_drain_default_zero_notice"), clearedZh);
                Assert.Equal(L.T("forge_drain_default_keep_notice"), keptZh);
                Assert.Empty(SkillCostPressureRules.DrainOneShotDefaultsNotice(
                    SkillCostPressureRules.DrainOneShotDefaultsOutcome.None));
                Assert.Empty(SkillCostPressureRules.DrainOneShotDefaultsNotice(
                    SkillCostPressureRules.DrainOneShotDefaultsOutcome.AlreadyHandled));

                L.UseEnglish = true;
                string clearedEn = SkillCostPressureRules.DrainOneShotDefaultsNotice(
                    SkillCostPressureRules.DrainOneShotDefaultsOutcome.Cleared);
                Assert.NotEqual(clearedZh, clearedEn);        // 真译文
                Assert.NotEqual("forge_drain_default_zero_notice", clearedEn);
            }
            finally
            {
                L.UseEnglish = orig;
            }
        }

        // ---------------------------------------------------------------- 单源一致面

        [Fact]
        public void DrainFieldClassification_MatchesMetaTableWires()
        {
            Assert.True(SkillCostPressureRules.IsDrainMetaField(ForgeFieldMetaTable.LayerTrigger, "drain_per_sec"));
            foreach (string key in SkillCostPressureRules.ZoneDrainWires)
            {
                Assert.True(SkillCostPressureRules.IsDrainMetaField(ForgeFieldMetaTable.LayerDeliveryZone, key));
                // 三个键都真的是 forge-schema 的 delivery.zone 字段（单源不漂）
                ForgeFieldMeta meta = null;
                foreach (ForgeFieldMeta m in ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerDeliveryZone))
                {
                    if (m.Field == key) meta = m;
                }
                Assert.NotNull(meta);
            }
            Assert.True(SkillCostPressureRules.IsOneShotMetaField(ForgeFieldMetaTable.LayerCommon, "cost_spirit"));
            Assert.True(SkillCostPressureRules.IsOneShotMetaField(ForgeFieldMetaTable.LayerCommon, "cost_stamina"));
            Assert.True(SkillCostPressureRules.IsOneShotMetaField(ForgeFieldMetaTable.LayerCommon, "cost_hp"));
            Assert.False(SkillCostPressureRules.IsOneShotMetaField(ForgeFieldMetaTable.LayerCommon, "cd"));
            Assert.False(SkillCostPressureRules.IsDrainMetaField(ForgeFieldMetaTable.LayerCommon, "cost_spirit"));
        }

        [Fact]
        public void WorkshopDefaults_ConstantsMatchMetaTableDefs()
        {
            ForgeFieldMeta cd = null, spirit = null, stamina = null, hp = null;
            foreach (ForgeFieldMeta m in ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerCommon))
            {
                if (m.Field == "cd") cd = m;
                else if (m.Field == "cost_spirit") spirit = m;
                else if (m.Field == "cost_stamina") stamina = m;
                else if (m.Field == "cost_hp") hp = m;
            }
            Assert.NotNull(cd); Assert.NotNull(spirit); Assert.NotNull(stamina); Assert.NotNull(hp);
            Assert.Equal("5", cd.Default);
            Assert.Equal("10", spirit.Default);
            Assert.Equal("0", stamina.Default);
            Assert.Equal("0", hp.Default);
            Assert.Equal(5f, SkillCostPressureRules.WorkshopDefaultCd, 3);
            Assert.Equal(10f, SkillCostPressureRules.WorkshopDefaultCostSpirit, 3);
            Assert.Equal(0f, SkillCostPressureRules.WorkshopDefaultCostStamina, 3);
            Assert.Equal(0f, SkillCostPressureRules.WorkshopDefaultCostHp, 3);
        }

        // ---------------------------------------------------------------- D-45 值锁（落种前后当次积分）

        [Fact]
        public void D45_ConeSwitch_BudgetBeforeSeedVsAfterSeed()
        {
            // 切到「扇形」前（TargetParams 空 = 缺 range/angle）⇒ 按缺键生效值计费 10.4；
            // 落种后（angle=45 / range=8 = 免费档顶）⇒ 当次积分几何耗分 = 0（面板此后再刷新即对得上）。
            SkillDefV3 def = Active("CUST_CONE_PROBE");
            def.Cd = 5f;
            def.CostSpirit = 10f;
            def.Targeting = SkillTargeting.EnemyCone;
            def.TargetParams.Clear();
            Assert.Equal(10.4f, SkillForgeIntegralRules.TargetGeometryCost(def.TargetParams, def.Targeting), 3);

            bool changed = SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Targeting, "enemy_cone");
            Assert.True(changed);
            Assert.Equal("45", def.TargetParams["angle"]);
            Assert.Equal("8", def.TargetParams["range"]);
            Assert.Equal(0f, SkillForgeIntegralRules.TargetGeometryCost(def.TargetParams, def.Targeting), 3);
            Assert.Equal(0f, SkillForgeBudget.Estimate(def).GeometryCost, 3);
        }

        [Fact]
        public void D45_PanelSource_RefreshDescAndBudgetRunsAfterSeed()
        {
            // 面板层源码顺序锁：落种（RebuildParamDictFor）之后必须补 RefreshDescAndBudget（D-45 修法），
            // 且既有 R-s2a 顺序契约（AfterEdit → RebuildParamDictFor → RebuildLint）不被打破。
            string panel = ReadSource("src", "SkillForgePanel.cs");
            int rb = panel.IndexOf("SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Targeting", StringComparison.Ordinal);
            Assert.True(rb > 0);
            string afterRb = panel.Substring(rb);
            int refreshAt = afterRb.IndexOf("RefreshDescAndBudget();", StringComparison.Ordinal);
            Assert.True(refreshAt > 0, "RebuildParamDictFor 之后缺 RefreshDescAndBudget（D-45 回退）");
            Assert.True(refreshAt < 600, "RefreshDescAndBudget 必须紧跟落种（不能漂到别的函数里）");

            // 顶层控制行路径（OnControlWireSelected）同样在落种后补刷
            int onWire = panel.IndexOf("private static void OnControlWireSelected", StringComparison.Ordinal);
            int wireEnd = panel.IndexOf("private static void OnControlCommit", onWire, StringComparison.Ordinal);
            string body = panel.Substring(onWire, wireEnd - onWire);
            Assert.Contains("RefreshDescAndBudget();", body);
        }

        [Fact]
        public void DrainDefaults_PanelWiring_AppliesBeforeAfterEdit_AndMergesNotice()
        {
            // 面板 ③ 接线锁：drain 字段提交时（AttachMetaInputCommit 的 onEndEdit 回调）——
            //   ① 调决定表单源 ApplyDrainOneShotDefaults（且在 AfterEdit 之前改 def ⇒ 一条快照含两处变更）；
            //   ② 幂等账（s_sessionDrainDefaultsHandled）与「作者手改过」账（s_sessionOneShotAuthorEdited）都有置位点；
            //   ③ 通知文案走单源 DrainOneShotDefaultsNotice 并经 MergeLintAndNotice 合入 lint 区；
            //   ④ 新编辑会话（ResetEditorForDefinition）把两账清零。
            string panel = ReadSource("src", "SkillForgePanel.cs");
            int commit = panel.IndexOf("private static void AttachMetaInputCommit", StringComparison.Ordinal);
            Assert.True(commit > 0);
            int applyAt = panel.IndexOf("SkillCostPressureRules.ApplyDrainOneShotDefaults(", commit, StringComparison.Ordinal);
            Assert.True(applyAt > commit, "meta 提交回调缺自动清零接线");
            int afterEditAt = panel.IndexOf("AfterEdit(def, null);", applyAt, StringComparison.Ordinal);
            Assert.True(afterEditAt > applyAt, "自动清零必须在 AfterEdit（快照）之前改 def");
            int noticeAt = panel.IndexOf("SkillCostPressureRules.DrainOneShotDefaultsNotice(", commit, StringComparison.Ordinal);
            Assert.True(noticeAt > afterEditAt, "缺通知文案接线");
            Assert.True(panel.IndexOf("MergeLintAndNotice(drainLintText, drainNotice)", noticeAt, StringComparison.Ordinal) > 0);
            Assert.True(panel.IndexOf("s_sessionDrainDefaultsHandled = true;", commit, StringComparison.Ordinal) > 0);
            Assert.True(panel.IndexOf("s_sessionOneShotAuthorEdited = true;", commit, StringComparison.Ordinal) > 0);

            int reset = panel.IndexOf("private static void ResetEditorForDefinition", StringComparison.Ordinal);
            Assert.True(reset > 0);
            int resetEnd = panel.IndexOf("private static void OnSelectModule", reset, StringComparison.Ordinal);
            string resetBody = panel.Substring(reset, resetEnd - reset);
            Assert.Contains("s_sessionOneShotAuthorEdited = false;", resetBody);
            Assert.Contains("s_sessionDrainDefaultsHandled = false;", resetBody);
        }

        [Fact]
        public void F1_ImportPath_ClearsBothSessionFlags_BeforeAfterEdit()
        {
            // 紧跟小批 F-1：分享码导入 = 开新编辑会话，复位段必须清两会话账（镜像 ResetEditorForDefinition），
            // 且清零在 AfterEdit（首条历史快照）之前；否则上一会话旧账会抑制 ③ 自动清零/通知。
            string panel = ReadSource("src", "SkillForgePanel.cs");
            int importAt = panel.IndexOf("private static void OnConfirmShareImport()", StringComparison.Ordinal);
            Assert.True(importAt > 0);
            int importEnd = panel.IndexOf("private static string ProbeImportBoundsHint()", importAt, StringComparison.Ordinal);
            Assert.True(importEnd > importAt);
            string body = panel.Substring(importAt, importEnd - importAt);

            int clearAuthor = body.IndexOf("s_sessionOneShotAuthorEdited = false;", StringComparison.Ordinal);
            int clearHandled = body.IndexOf("s_sessionDrainDefaultsHandled = false;", StringComparison.Ordinal);
            int afterEdit = body.IndexOf("AfterEdit(def, null);", StringComparison.Ordinal);
            Assert.True(clearAuthor >= 0, "导入复位段缺 s_sessionOneShotAuthorEdited 清零（F-1）");
            Assert.True(clearHandled >= 0, "导入复位段缺 s_sessionDrainDefaultsHandled 清零（F-1）");
            Assert.True(afterEdit > clearAuthor && afterEdit > clearHandled,
                "两账清零必须在 AfterEdit（新会话首条快照）之前");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path);
        }
    }
}
