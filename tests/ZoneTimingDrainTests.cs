using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 片 4c-1（2026-12-09，Q11/A8/B-new-4/B-new-1/B8）：持续区域三时机分派 + drain_pct 消费。
    //
    // 覆盖点：
    //   ① 缺键契约（A8/B-new-1）：缺键 ≠ 显式 on_cast；缺键只在 PerTick 阶段执行（旧行为「每跳全量」）；
    //   ② 三时机真值表（on_cast/per_tick/on_end × 三阶段）与未知值兜底（不吞块）；
    //   ③ drain_pct 数学 + hp 地板（SkillCostRules.MinHpRemain）+ 付不起 → 解散边界；
    //   ④ 解析层：drain 三键进 DeliveryPlan；缺省 0；脏值归零；缩放原值承接；
    //   ⑤ 陷阱 on_cast 仍由 FireTrap 结算（源码锁，B-new-4）；
    //   ⑥ 基线数据：43 条 drain 行、6 行 7 块缺 timing（C-new-1 计数）。
    // ============================================================================================
    public sealed class ZoneTimingDrainTests
    {
        // ---------------------------------------------------------------- ① 缺键契约

        [Fact]
        public void MissingTiming_RunsOnlyOnPerTick_NotOnCast()
        {
            // B-new-1：缺键 ≠ 显式 on_cast。误归一会让 W01_A05a 这类行从「每跳」静默变「施放一次」。
            Assert.True(SkillZoneTimingRules.ShouldRun(null, SkillPayloadTimingPhase.PerTick));
            Assert.False(SkillZoneTimingRules.ShouldRun(null, SkillPayloadTimingPhase.OnCast));
            Assert.False(SkillZoneTimingRules.ShouldRun(null, SkillPayloadTimingPhase.OnEnd));
            // 空串同缺键（解析层只认 null，但判据对空串也安全）
            Assert.True(SkillZoneTimingRules.ShouldRun("", SkillPayloadTimingPhase.PerTick));
            Assert.False(SkillZoneTimingRules.ShouldRun("", SkillPayloadTimingPhase.OnCast));
        }

        [Fact]
        public void PayloadPlan_KeepsMissingTimingAsNull_NotNormalizedToOnCast()
        {
            // 形状锁：解析层不得把缺键填成 "on_cast"（那正是 A8 要保的旧行为静默变脸的路）
            SkillDefV3 def = DefWithPayload("CUST_4C1_T1", SkillPayloadKind.Damage, ("scale", "1"));
            Assert.True(SkillDefV3Migrator.TryCompile(def, out SkillPrimitivePlan plan, out string error), error);
            Assert.Null(plan.Payloads[0].Timing);
            Assert.False(plan.Payloads[0].HasTiming);
        }

        // ---------------------------------------------------------------- ② 三时机真值表

        [Fact]
        public void TimingTruthTable_ThreePhases()
        {
            Assert.True(SkillZoneTimingRules.ShouldRun("on_cast", SkillPayloadTimingPhase.OnCast));
            Assert.False(SkillZoneTimingRules.ShouldRun("on_cast", SkillPayloadTimingPhase.PerTick));
            Assert.False(SkillZoneTimingRules.ShouldRun("on_cast", SkillPayloadTimingPhase.OnEnd));

            Assert.True(SkillZoneTimingRules.ShouldRun("per_tick", SkillPayloadTimingPhase.PerTick));
            Assert.False(SkillZoneTimingRules.ShouldRun("per_tick", SkillPayloadTimingPhase.OnCast));
            Assert.False(SkillZoneTimingRules.ShouldRun("per_tick", SkillPayloadTimingPhase.OnEnd));

            Assert.True(SkillZoneTimingRules.ShouldRun("on_end", SkillPayloadTimingPhase.OnEnd));
            Assert.False(SkillZoneTimingRules.ShouldRun("on_end", SkillPayloadTimingPhase.OnCast));
            Assert.False(SkillZoneTimingRules.ShouldRun("on_end", SkillPayloadTimingPhase.PerTick));
        }

        [Fact]
        public void TimingTruthTable_AllPhaseRunsEverything()
        {
            // All = 不过滤（既有全部调用点缺省；陷阱引爆 / 手动引爆走这一档）
            foreach (string timing in new[] { null, "", "on_cast", "per_tick", "on_end", "bogus" })
            {
                Assert.True(SkillZoneTimingRules.ShouldRun(timing, SkillPayloadTimingPhase.All));
            }
        }

        [Fact]
        public void UnknownTiming_FallsBackToPerTick_DoesNotDropTheBlock()
        {
            // 写侧 lint 已红；运行期兜底为「每跳」——宁可多跑，不静默吞块
            Assert.True(SkillZoneTimingRules.ShouldRun("bogus", SkillPayloadTimingPhase.PerTick));
            Assert.False(SkillZoneTimingRules.ShouldRun("bogus", SkillPayloadTimingPhase.OnCast));
            Assert.False(SkillZoneTimingRules.ShouldRun("bogus", SkillPayloadTimingPhase.OnEnd));
        }

        [Fact]
        public void HasAnyPayloadFor_ShortCircuitsEmptyPhase()
        {
            SkillDefV3 def = DefWithPayload("CUST_4C1_T2", SkillPayloadKind.Dot,
                ("scale", "1"), ("duration", "2"), ("interval", "1"));
            var p = def.Payloads[0];
            p.Timing = "per_tick";
            Assert.True(SkillDefV3Migrator.TryCompile(def, out SkillPrimitivePlan plan, out string error), error);

            Assert.True(SkillZoneTimingRules.HasAnyPayloadFor(plan.Payloads, SkillPayloadTimingPhase.PerTick));
            Assert.False(SkillZoneTimingRules.HasAnyPayloadFor(plan.Payloads, SkillPayloadTimingPhase.OnCast));
            Assert.False(SkillZoneTimingRules.HasAnyPayloadFor(plan.Payloads, SkillPayloadTimingPhase.OnEnd));
            // All 档恒可跑（它是「不过滤」，不是「有没有块」）
            Assert.True(SkillZoneTimingRules.HasAnyPayloadFor(plan.Payloads, SkillPayloadTimingPhase.All));
        }

        // ---------------------------------------------------------------- ③ drain_pct 数学

        [Fact]
        public void DrainPct_PerSecond_IsPercentOfMax()
        {
            Assert.Equal(3.275f, SkillZoneDrainRules.PerSecond(1f, 327.5f), 4);   // 1%/s × 327.5
            Assert.Equal(0.6f * 3.275f, SkillZoneDrainRules.PerSecond(0.6f, 327.5f), 4);
            Assert.Equal(5f, SkillZoneDrainRules.PerSecond(5f, 100f), 4);         // hp 5%/s × 100
        }

        [Fact]
        public void DrainPct_DirtyValues_AreZero()
        {
            Assert.Equal(0f, SkillZoneDrainRules.PerSecond(0f, 100f));
            Assert.Equal(0f, SkillZoneDrainRules.PerSecond(-1f, 100f));
            Assert.Equal(0f, SkillZoneDrainRules.PerSecond(float.NaN, 100f));
            Assert.Equal(0f, SkillZoneDrainRules.PerSecond(float.PositiveInfinity, 100f));
            Assert.Equal(0f, SkillZoneDrainRules.PerSecond(1f, 0f));
            Assert.Equal(0f, SkillZoneDrainRules.PerSecond(1f, -5f));
            Assert.Equal(0f, SkillZoneDrainRules.PerSecond(1f, float.NaN));
        }

        [Fact]
        public void DrainPct_HpKeepsMinHpRemain_AndDissolvesWhenUnaffordable()
        {
            // hp 维必须留 MinHpRemain（绝不扣死）——与施放扣血 / 开关 drain 同一份地板常量
            Assert.True(SkillZoneDrainRules.CanAfford(4f, 5f, SkillResourceKind.Hp));
            Assert.False(SkillZoneDrainRules.CanAfford(4f, 4.5f, SkillResourceKind.Hp));
            Assert.False(SkillZoneDrainRules.CanAfford(1f, SkillCostRules.MinHpRemain, SkillResourceKind.Hp));
            // 魂力/体力没有地板，够扣就行
            Assert.True(SkillZoneDrainRules.CanAfford(4f, 4f, SkillResourceKind.Spirit));
            Assert.False(SkillZoneDrainRules.CanAfford(4f, 3.9f, SkillResourceKind.Spirit));
            Assert.True(SkillZoneDrainRules.CanAfford(4f, 4f, SkillResourceKind.Stamina));
        }

        [Fact]
        public void DrainPct_SanitizeAndPresence()
        {
            Assert.Equal(0.6f, SkillZoneDrainRules.SanitizePct(0.6f), 4);
            Assert.Equal(0f, SkillZoneDrainRules.SanitizePct(-1f));
            Assert.Equal(0f, SkillZoneDrainRules.SanitizePct(float.NaN));
            Assert.False(SkillZoneDrainRules.HasAnyPct(0f, 0f, 0f));
            Assert.True(SkillZoneDrainRules.HasAnyPct(0f, 0.1f, 0f));
            Assert.True(SkillZoneDrainRules.HasAnyPct(0f, 0f, 0.1f));
        }

        // ---------------------------------------------------------------- ④ 解析层承接

        [Fact]
        public void Delivery_CarriesDrainPct_FromZoneKeys()
        {
            SkillPrimitivePlan plan = CompileZone("CUST_4C1_D1",
                ("zone", ""), ("drain_spirit_pct", "0.6"), ("drain_hp_pct", "5"), ("drain_stamina_pct", "3"));
            Assert.Equal(0.6f, plan.Delivery.DrainSpiritPct, 4);
            Assert.Equal(5f, plan.Delivery.DrainHpPct, 4);
            Assert.Equal(3f, plan.Delivery.DrainStaminaPct, 4);
        }

        [Fact]
        public void Delivery_DrainPctDefaultsToZero_AndLegacyDrainKeyStaysSyntaxOnly()
        {
            SkillPrimitivePlan noDrain = CompileZone("CUST_4C1_D2", ("zone", ""));
            Assert.Equal(0f, noDrain.Delivery.DrainSpiritPct);
            Assert.Equal(0f, noDrain.Delivery.DrainHpPct);
            Assert.Equal(0f, noDrain.Delivery.DrainStaminaPct);
            Assert.False(SkillZoneDrainRules.HasAnyPct(
                noDrain.Delivery.DrainSpiritPct, noDrain.Delivery.DrainHpPct, noDrain.Delivery.DrainStaminaPct));

            // legacy 退役批·R3b：定值扣租通道（`drain_per_sec`）机制已删（v4 零行）——
            // 键仍在语法白名单留口（旧库/CSV 需能编译），但**不再落进计划**，扣租只有 pct 三键一条路。
            SkillPrimitivePlan legacy = CompileZone("CUST_4C1_D3", ("zone", ""), ("drain_per_sec", "2"));
            Assert.Equal(0f, legacy.Delivery.DrainSpiritPct);
            Assert.Equal(0f, legacy.Delivery.DrainHpPct);
            Assert.Equal(0f, legacy.Delivery.DrainStaminaPct);
        }

        // ---------------------------------------------------------------- ⑤ 陷阱 / 源码锁

        [Fact]
        public void SourceLock_TrapOnCastSettledByFireTrap_NotBySpawn()
        {
            string zone = SourceLockKit.StripComments(ReadSource("src", "SkillPrimitiveComponents.cs"));
            string spawn = SourceLockKit.ExtractMethodBodyCode(zone, "private void SettleCastPayloads()");
            // 陷阱早退：它的 on_cast 块仍由 FireTrap 结算（B-new-4 唯一结算路径锁）
            Assert.Contains("if (_triggerOnEnter) return;", spawn);

            string fire = SourceLockKit.ExtractMethodBodyCode(zone, "private void FireTrap(IReadOnlyList<Character> victims)");
            Assert.Contains("SkillPayloadExecutor.ExecutePayloads(_ctx, victims, transform.position, 1f);", fire);
        }

        [Fact]
        public void SourceLock_ExecutorFiltersByTiming_WithAllDefault()
        {
            string executor = SourceLockKit.StripComments(ReadSource("src", "SkillPayloadExecutor.cs"));
            Assert.Contains("SkillPayloadTimingPhase timing = SkillPayloadTimingPhase.All", executor);
            Assert.Contains("if (!SkillZoneTimingRules.ShouldRun(p.Timing, timing)) continue;", executor);
        }

        [Fact]
        public void SourceLock_ZoneSettlesThreePhases()
        {
            string zone = SourceLockKit.StripComments(ReadSource("src", "SkillPrimitiveComponents.cs"));
            // Spawn 结算 on_cast（非陷阱）
            Assert.Contains("zone.SettleCastPayloads();", zone);
            // 自然跳走 PerTick
            Assert.Contains("private void PulseAll(SkillPayloadTimingPhase phase = SkillPayloadTimingPhase.PerTick)", zone);
            // 关域结算 on_end（到期 / 引爆 / 收回 / 陷阱次数用尽）
            Assert.Contains("private void SettleEndPayloads()", zone);
            Assert.Contains("SettleEndPayloads();", zone);
            // 每秒扣租段走新三通道判定
            Assert.Contains("ChargeDrainTick()", zone);
            Assert.Contains("HasAnyDrainChannel()", zone);
        }

        // ---------------------------------------------------------------- ⑥ 基线数据口径

        [Fact]
        public void Baseline_DrainRowsCount_AndMissingTimingCount()
        {
            Assert.True(SkillBaselineFile.TryParse(ReadSource("data", "skill_baseline_v4.json"),
                out List<SkillDefV3> defs, out string error), error);

            int drainRows = 0;
            int missingTimingRows = 0;
            int missingTimingBlocks = 0;
            foreach (SkillDefV3 def in defs)
            {
                if (def.Delivery != SkillDelivery.PersistentZone) continue;

                bool anyDrain = false;
                foreach (KeyValuePair<string, string> kv in def.DeliveryParams)
                {
                    if ((kv.Key == "drain_spirit_pct" || kv.Key == "drain_hp_pct" || kv.Key == "drain_stamina_pct")
                        && !string.IsNullOrEmpty(kv.Value) && kv.Value != "0")
                    {
                        anyDrain = true;
                    }
                }
                if (anyDrain) drainRows++;

                int missingHere = 0;
                foreach (SkillDefPayloadV3 p in def.Payloads)
                {
                    if (p != null && p.Timing == null) missingHere++;
                }
                if (missingHere > 0)
                {
                    missingTimingRows++;
                    missingTimingBlocks += missingHere;
                }
            }

            // [规格同步 · 2026-12-26 恢复持续扣魂] 尘拍板恢复组合拳 Step1 清掉的 41 条 drain（2→43）
            Assert.Equal(43, drainRows);
            // 全局缺省覆盖集：**6 行 7 块**（片 4a-1R 后回到 C-new-1 原始口径）。
            // 4a-1 时实测多出的一行一块 = W05_A02a 的 execute 块（声明式 no-op，无 timing 键）；
            // 处决并入 damage 块后该块**显式写键** timing=on_cast（规格 §15 B7）⇒ 不再落在缺键集里。
            Assert.Equal(6, missingTimingRows);
            Assert.Equal(7, missingTimingBlocks);
        }

        // ---------------------------------------------------------------- 小工具

        private static SkillPrimitivePlan CompileZone(string id, params (string k, string v)[] deliveryPairs)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = id,
                WuhunId = "W01",
                School = "强攻",
                Name = "区域",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.PersistentZone,
            };
            foreach (var kv in deliveryPairs)
            {
                if (kv.k == "zone") continue;
                def.DeliveryParams[kv.k] = kv.v;
            }
            // persistent_zone 必需 duration（写侧/解析层硬门）
            if (!def.DeliveryParams.ContainsKey("duration")) def.DeliveryParams["duration"] = "8";
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            p.Params["scale"] = "1";
            p.Params["type"] = "slash";
            def.Payloads.Add(p);
            Assert.True(SkillDefV3Migrator.TryCompile(def, out SkillPrimitivePlan plan, out string error), error);
            return plan;
        }

        private static SkillDefV3 DefWithPayload(string id, SkillPayloadKind kind, params (string k, string v)[] pairs)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = id,
                WuhunId = "W01",
                School = "强攻",
                Name = "区域",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
            };
            var p = new SkillDefPayloadV3 { Kind = kind };
            foreach (var kv in pairs) p.Params[kv.k] = kv.v;
            def.Payloads.Add(p);
            return def;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
