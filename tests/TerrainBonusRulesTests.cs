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
    /// B 波 拍板波 · B1（尘 2026-12-07 拍板 #1/#2）：矿/石特攻 `empower.terrain_mult` + `DamageTerrain` 作用域闸。
    /// 规格 = `b-wave-spec.md` R2 §1.1–§1.8（T1–T8 / 9 落点 / 6 变异）。
    ///
    /// 覆盖五层：
    ///   ① Core 纯规则：<see cref="TerrainBonusRules"/> 的消毒真值表 / 类别门 / 倍率解析（T2/T3/T5/T7）；
    ///   ② 窗口快照：spec→state 贯通（开窗冻结、Ignore 不重写、WithRemaining 不丢字段）；
    ///   ③ **扣次铁律**（本片最硬一条）：`W15_A01b` 是纯次数窗，地形命中必须**逐条扣次**，
    ///      不扣就在挖矿场景永久挂窗白送常驻双倍；本组直跑 `SkillEmpowerRuntime` 真账本；
    ///   ④ 数据面：库内 3 条定义（`terrain_mult=2` ×2、`mask=12` ×1）+ `mask` 语义（只碎岩矿不伐木）；
    ///   ⑤ 宿主源码锁：两个 `Damage` 前缀 / 作用域早退 1 处 / 限定 `TryConsume` 1 处 / 整分量 `Modify` /
    ///      `DamageTerrain` 包 `Enter` 恰 1 处且全仓调用点仍 2。
    ///
    /// 口径提醒（规格 §1.6）：**端内行为后果**（真镐击矿脉变双倍、震击不再剃林子）归端内回归单；
    /// 本文件证明的是「Core 纯规则真值 + 数据契约 + 宿主接线形状」，不假装端内已验。
    /// </summary>
    // 测试隔离（被动入池波 S4 顺带修，2026-12-07；非本类业务改动）：同 `EmpowerHitRadiusTests`——
    // ① Dispose 的 `SkillEmpowerRuntime.ClearAll()` 是跨类共享静态账本 ⇒ 归 `StaticRuntimeState`
    //   （小集合探针实测：与 `EmpowerHitRadiusTests` 同跑 5/8 假红，`Consume_*` 被对面清账本）；
    // ② 删除 Dispose 里多余的 `L.UseEnglish = false`（本类从不置 true；留着就变成 StaticRuntimeState 外的写方，
    //   实测把 `CharSheetRulesTests.EnglishLocale_*` 扇成假红）。
    [Collection("StaticRuntimeState")]
    public sealed class TerrainBonusRulesTests : IDisposable
    {
        public void Dispose()
        {
            SkillEmpowerRuntime.ClearAll();
        }

        // ============================================================================================
        // 一、Sanitize：值域真值表（T7：NaN/≤0 ⇒ 1，>3 ⇒ 3）
        // ============================================================================================

        [Theory]
        [InlineData(1f, 1f)]
        [InlineData(1.5f, 1.5f)]
        [InlineData(2f, 2f)]
        [InlineData(2.25f, 2.25f)]
        [InlineData(3f, 3f)]
        [InlineData(3.0001f, 3f)]
        [InlineData(9f, 3f)]
        [InlineData(float.MaxValue, 3f)]
        [InlineData(0f, 1f)]
        [InlineData(-1f, 1f)]
        [InlineData(float.MinValue, 1f)]
        [InlineData(0.5f, 1f)]
        [InlineData(float.NaN, 1f)]
        [InlineData(float.PositiveInfinity, 1f)]
        [InlineData(float.NegativeInfinity, 1f)]
        public void Sanitize_TruthTable(float requested, float expected)
        {
            Assert.Equal(expected, TerrainBonusRules.Sanitize(requested));
        }

        [Fact]
        public void Constants_AreTheSingleSourceForBounds()
        {
            Assert.Equal(1f, TerrainBonusRules.MinTerrainMult);
            Assert.Equal(3f, TerrainBonusRules.MaxTerrainMult);
            // 1 = 关（逐位旧行为），绝不允许「乘以 0 把伤害清零」的语义漂移
            Assert.Equal(TerrainBonusRules.MinTerrainMult, TerrainBonusRules.Sanitize(0f));
        }

        // ============================================================================================
        // 二、类别门：只认岩 / 矿（T3：树 / 原木 / 可破坏物一律 ×1）
        // ============================================================================================

        [Theory]
        [InlineData(SkillTerrainMask.RockBig, true)]
        [InlineData(SkillTerrainMask.Rock, true)]
        [InlineData(SkillTerrainMask.Tree, false)]
        [InlineData(SkillTerrainMask.Log, false)]
        [InlineData(SkillTerrainMask.Destructible, false)]
        [InlineData(SkillTerrainMask.None, false)]
        [InlineData(SkillTerrainMask.All, false)]
        public void ClassIsRock_OnlyRockAndOre(SkillTerrainMask category, bool expected)
        {
            Assert.Equal(expected, TerrainBonusRules.ClassIsRock(category));
        }

        // ============================================================================================
        // 三、Resolve：单条窗口态的倍率（四条前置任一不成立 ⇒ 1）
        // ============================================================================================

        [Theory]
        [InlineData(SkillTerrainMask.RockBig, 2f)]   // T1：矿脉
        [InlineData(SkillTerrainMask.Rock, 2f)]      // T2：单体石
        [InlineData(SkillTerrainMask.Tree, 1f)]      // T3：树
        [InlineData(SkillTerrainMask.Log, 1f)]
        [InlineData(SkillTerrainMask.Destructible, 1f)]
        [InlineData(SkillTerrainMask.All, 1f)]       // 组合掩码不是「具体类别」⇒ 方向保守
        public void Resolve_CategoryGate(SkillTerrainMask category, float expected)
        {
            var state = State("CUST_B1_R", 2f);
            Assert.Equal(expected, TerrainBonusRules.Resolve(state, true, 20f, category));
        }

        [Fact]
        public void Resolve_UnarmedState_IsOne()
        {
            Assert.Equal(1f, TerrainBonusRules.Resolve(SkillEmpowerState.None, true, 20f, SkillTerrainMask.RockBig));
            Assert.Equal(1f, SkillEmpowerState.None.TerrainMult);
        }

        [Fact]
        public void Resolve_WeaponNotQualified_IsOne()
        {
            var state = State("CUST_B1_R", 2f);
            Assert.Equal(1f, TerrainBonusRules.Resolve(state, false, 20f, SkillTerrainMask.RockBig));
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-5f)]
        public void Resolve_NoPickaxeComponent_IsOne(float pickaxe)
        {
            // T5：斧头砍石 / 空手敲石 —— 这一击没有镐分量 ⇒ 本乘区不参与
            var state = State("CUST_B1_R", 2f);
            Assert.Equal(1f, TerrainBonusRules.Resolve(state, true, pickaxe, SkillTerrainMask.RockBig));
        }

        [Fact]
        public void Resolve_DeclaredOne_IsOne()
        {
            var state = State("CUST_B1_R", 1f);
            Assert.Equal(1f, TerrainBonusRules.Resolve(state, true, 20f, SkillTerrainMask.RockBig));
        }

        [Fact]
        public void Resolve_HandBuiltStateAboveCap_IsClampedToThree()
        {
            // 防御：手工构造的 state 绕过 SkillEmpowerRules.Resolve（NaN/9 漏进来）时不得毁掉 HitData
            var over = State("CUST_B1_R", 9f);
            Assert.Equal(3f, TerrainBonusRules.Resolve(over, true, 20f, SkillTerrainMask.RockBig));

            var nan = State("CUST_B1_R", float.NaN);
            Assert.Equal(1f, TerrainBonusRules.Resolve(nan, true, 20f, SkillTerrainMask.RockBig));
        }

        // ============================================================================================
        // 四、SkillEmpowerRules.Resolve：承载 + 消毒 + 不置脏（与 hit_radius 同一条纪律）
        // ============================================================================================

        [Fact]
        public void Spec_MissingTerrainMult_IsOne()
        {
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3());
            Assert.Equal(1f, spec.TerrainMult);
            Assert.False(spec.Dirty);
        }

        [Fact]
        public void Spec_NullConfig_TerrainMultIsOne()
        {
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(null);
            Assert.Equal(1f, spec.TerrainMult);
            Assert.False(spec.Enabled);
        }

        [Theory]
        [InlineData(1f, 1f)]
        [InlineData(1.75f, 1.75f)]
        [InlineData(2f, 2f)]
        [InlineData(3f, 3f)]
        [InlineData(9f, 3f)]           // 超上限 ⇒ 钳（不置脏）
        [InlineData(0f, 1f)]           // ≤0 ⇒ 关
        [InlineData(-2f, 1f)]
        public void Spec_TerrainMult_IsSanitized_AndNeverDirty(float declared, float expected)
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 8f, TerrainMult = declared };
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(cfg);
            Assert.Equal(expected, spec.TerrainMult);
            // 倍率写坏不该让整条赋能不能武装（与 hit_radius 同理：它不是窗口契约）
            Assert.False(spec.Dirty);
            Assert.True(spec.Openable);
        }

        [Fact]
        public void Spec_NaNInfTerrainMult_IsOne_NotDirty()
        {
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 8f, TerrainMult = bad };
                SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(cfg);
                Assert.Equal(1f, spec.TerrainMult);
                Assert.False(spec.Dirty);
            }
        }

        // ============================================================================================
        // 五、窗口快照：开窗冻结 / Ignore 不重写 / 扣次快照不丢字段
        // ============================================================================================

        [Fact]
        public void OnTrigger_FreezesTerrainMult()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 10f, TerrainMult = 2f };
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(cfg);
            SkillEmpowerState state = SkillEmpowerRules.OnTrigger(
                SkillEmpowerState.None, false, spec, 5f, "CUST_B1_S", 1, SkillDefWeaponFilter.Any, TestPlan());
            Assert.Equal(2f, state.TerrainMult);
        }

        [Fact]
        public void OnTrigger_IgnoreMode_KeepsPreviousTerrainMult()
        {
            SkillEmpowerState prev = State("CUST_B1_S", 2f);
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time, WindowTime = 10f, Repeat = SkillDefRepeatMode.Ignore, TerrainMult = 3f
            });
            SkillEmpowerState next = SkillEmpowerRules.OnTrigger(
                prev, true, spec, 1f, "CUST_B1_S", 1, SkillDefWeaponFilter.Any, TestPlan());
            Assert.Equal(2f, next.TerrainMult);   // Ignore = 原窗口原样不动（含倍率快照）
        }

        [Fact]
        public void Consume_WithRemaining_KeepsTerrainMult()
        {
            Assert.True(SkillEmpowerRuntime.Arm(
                7, "CUST_B1_S", 1, CountConfig(3, 2f), TestPlan(), SkillDefWeaponFilter.Any, 0f));
            SkillEmpowerState used;
            Assert.True(SkillEmpowerRuntime.TryConsume(7, "CUST_B1_S", 1f, out used));
            Assert.Equal(2f, used.TerrainMult);    // 扣前快照带倍率

            SkillEmpowerState peeked;
            Assert.True(SkillEmpowerRuntime.TryPeek(7, "CUST_B1_S", 1f, out peeked));
            Assert.Equal(2f, peeked.TerrainMult);  // WithRemaining 重构造不得丢倍率
            Assert.Equal(2, peeked.Remaining);
        }

        // ============================================================================================
        // 六、扣次铁律（规格 §1.3「扣次裁决」）——本片最硬的行为承诺
        // ============================================================================================

        [Fact]
        public void Consume_CountWindow_DecrementsAndExpiresAfterN()
        {
            // W15_A01b 形态：count=3 纯次数窗 + terrain_mult=2
            Assert.True(SkillEmpowerRuntime.Arm(
                101, "CUST_B1_COUNT", 1, CountConfig(3, 2f), TestPlan(), PickaxeFilter(), 0f));

            for (int i = 1; i <= 3; i++)
            {
                int consumed;
                float mult = TerrainBonusRules.ConsumeForTerrainHit(
                    101, i, SkillPickaxes, 0, 20f, SkillTerrainMask.RockBig, out consumed);
                Assert.Equal(2f, mult);            // 三次命中都吃双倍
                Assert.Equal(1, consumed);         // 每次扣 1
            }

            // 第 4 次：窗口已用尽 ⇒ 不再乘、不再扣
            int consumed4;
            Assert.Equal(1f, TerrainBonusRules.ConsumeForTerrainHit(
                101, 4f, SkillPickaxes, 0, 20f, SkillTerrainMask.RockBig, out consumed4));
            Assert.Equal(0, consumed4);
            Assert.Equal(0, SkillEmpowerRuntime.SnapshotActive(101, 4f, new List<SkillEmpowerState>()));
        }

        [Fact]
        public void Consume_TimeWindow_NeverDecrements()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 8f, TerrainMult = 2f };
            Assert.True(SkillEmpowerRuntime.Arm(102, "CUST_B1_TIME", 1, cfg, TestPlan(), PickaxeFilter(), 0f));

            // 纯时间窗（W15_A01a 形态）：连打 5 次仍活跃，Remaining 概念不参与
            for (int i = 1; i <= 5; i++)
            {
                int consumed;
                Assert.Equal(2f, TerrainBonusRules.ConsumeForTerrainHit(
                    102, i, SkillPickaxes, 0, 20f, SkillTerrainMask.RockBig, out consumed));
            }
            var buf = new List<SkillEmpowerState>();
            Assert.Equal(1, SkillEmpowerRuntime.SnapshotActive(102, 6f, buf));
            Assert.False(buf[0].CountLimited);
        }

        [Fact]
        public void Consume_MultiplierIsOne_ConsumesNothing()
        {
            // 倍率 = 1（未声明）的窗口没出力 ⇒ 不扣次（否则就是白扣玩家一次）
            Assert.True(SkillEmpowerRuntime.Arm(
                103, "CUST_B1_ONE", 1, CountConfig(3, 1f), TestPlan(), PickaxeFilter(), 0f));
            int consumed;
            Assert.Equal(1f, TerrainBonusRules.ConsumeForTerrainHit(
                103, 1f, SkillPickaxes, 0, 20f, SkillTerrainMask.RockBig, out consumed));
            Assert.Equal(0, consumed);

            SkillEmpowerState peeked;
            Assert.True(SkillEmpowerRuntime.TryPeek(103, "CUST_B1_ONE", 1f, out peeked));
            Assert.Equal(3, peeked.Remaining);
        }

        [Theory]
        [InlineData(SkillTerrainMask.Tree)]
        [InlineData(SkillTerrainMask.Log)]
        [InlineData(SkillTerrainMask.Destructible)]
        public void Consume_NonRockCategory_NoMultiplyNoConsume(SkillTerrainMask category)
        {
            // T3/T8：砍树、原木、可破坏物 —— 不乘也不扣
            Assert.True(SkillEmpowerRuntime.Arm(
                104, "CUST_B1_CAT", 1, CountConfig(3, 2f), TestPlan(), PickaxeFilter(), 0f));
            int consumed;
            Assert.Equal(1f, TerrainBonusRules.ConsumeForTerrainHit(
                104, 1f, SkillPickaxes, 0, 20f, category, out consumed));
            Assert.Equal(0, consumed);

            SkillEmpowerState peeked;
            Assert.True(SkillEmpowerRuntime.TryPeek(104, "CUST_B1_CAT", 1f, out peeked));
            Assert.Equal(3, peeked.Remaining);
        }

        [Fact]
        public void Consume_NoPickaxeComponent_NoMultiplyNoConsume()
        {
            // T5：斧头砍石（有 m_skill=Axes、有伤害、但没有镐分量）⇒ 窗口不动
            Assert.True(SkillEmpowerRuntime.Arm(
                105, "CUST_B1_AXE", 1, CountConfig(3, 2f), TestPlan(), PickaxeFilter(), 0f));
            int consumed;
            Assert.Equal(1f, TerrainBonusRules.ConsumeForTerrainHit(
                105, 1f, SkillEmpowerRules.WeaponSkillAxes, 0, 0f, SkillTerrainMask.RockBig, out consumed));
            Assert.Equal(0, consumed);
        }

        [Fact]
        public void Consume_WeaponFilterMismatch_NoMultiplyNoConsume()
        {
            // 定义写了 skill_types=swords 的赋能：镐击不该吃它（WeaponQualifies 是单源判定）
            int mask;
            string error;
            Assert.True(SkillWeaponFilterRules.TryParseSkillTypes("swords", out mask, out error), error);
            var filter = new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, mask);
            Assert.True(SkillEmpowerRuntime.Arm(
                106, "CUST_B1_SWORD", 1, CountConfig(3, 2f), TestPlan(), filter, 0f));

            int consumed;
            Assert.Equal(1f, TerrainBonusRules.ConsumeForTerrainHit(
                106, 1f, SkillPickaxes, 0, 20f, SkillTerrainMask.RockBig, out consumed));
            Assert.Equal(0, consumed);
        }

        [Fact]
        public void Consume_TwoWindows_NotCompounded_MaxWins_BothCharged()
        {
            // 两条合格窗口（×2 与 ×3）：乘区取最大 3（不复合 ⇒ 不是 6），但**两条都扣次**
            // （否则被压过的那条纯次数窗又变成永久挂窗）
            Assert.True(SkillEmpowerRuntime.Arm(
                107, "CUST_B1_TWO_A", 1, CountConfig(3, 2f), TestPlan(), PickaxeFilter(), 0f));
            Assert.True(SkillEmpowerRuntime.Arm(
                107, "CUST_B1_TWO_B", 2, CountConfig(3, 3f), TestPlan(), PickaxeFilter(), 0f));

            int consumed;
            Assert.Equal(3f, TerrainBonusRules.ConsumeForTerrainHit(
                107, 1f, SkillPickaxes, 0, 20f, SkillTerrainMask.RockBig, out consumed));
            Assert.Equal(2, consumed);

            var buf = new List<SkillEmpowerState>();
            Assert.Equal(2, SkillEmpowerRuntime.SnapshotActive(107, 1f, buf));
            for (int i = 0; i < buf.Count; i++) Assert.Equal(2, buf[i].Remaining);
        }

        [Fact]
        public void Consume_OtherOwnerWindow_Untouched()
        {
            Assert.True(SkillEmpowerRuntime.Arm(
                108, "CUST_B1_OWN", 1, CountConfig(3, 2f), TestPlan(), PickaxeFilter(), 0f));
            int consumed;
            TerrainBonusRules.ConsumeForTerrainHit(109, 1f, SkillPickaxes, 0, 20f, SkillTerrainMask.RockBig, out consumed);
            Assert.Equal(0, consumed);

            SkillEmpowerState peeked;
            Assert.True(SkillEmpowerRuntime.TryPeek(108, "CUST_B1_OWN", 1f, out peeked));
            Assert.Equal(3, peeked.Remaining);
        }

        [Fact]
        public void Consume_ExpiredWindow_IsOne()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 2f, TerrainMult = 3f };
            Assert.True(SkillEmpowerRuntime.Arm(110, "CUST_B1_EXP", 1, cfg, TestPlan(), PickaxeFilter(), 0f));
            int consumed;
            Assert.Equal(1f, TerrainBonusRules.ConsumeForTerrainHit(
                110, 99f, SkillPickaxes, 0, 20f, SkillTerrainMask.RockBig, out consumed));
            Assert.Equal(0, consumed);
        }

        [Fact]
        public void Consume_EmptyLedger_IsOne()
        {
            int consumed;
            Assert.Equal(1f, TerrainBonusRules.ConsumeForTerrainHit(
                999, 1f, SkillPickaxes, 0, 20f, SkillTerrainMask.RockBig, out consumed));
            Assert.Equal(0, consumed);
        }

        // ============================================================================================
        // 七、序列化：terrain_mult 读写双向 + 缺键 = 1（旧定义安全）+ 规范化幂等
        // ============================================================================================

        [Fact]
        public void Json_WriterEmitsTerrainMult_InsideEmpowerBlockOnly()
        {
            string json = SkillDefV3Json.Serialize(JsonDef(2f));
            Assert.Contains("\"terrain_mult\":2", json, StringComparison.Ordinal);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.Equal(2f, back.Empower.TerrainMult);
            Assert.False(back.DeliveryParams.ContainsKey("terrain_mult"));
            for (int i = 0; i < back.Payloads.Count; i++)
            {
                Assert.False(back.Payloads[i].Params.ContainsKey("terrain_mult"));
            }
        }

        [Fact]
        public void Json_WriterAlwaysWritesDefaultOne()
        {
            string json = SkillDefV3Json.Serialize(JsonDef(1f));
            Assert.Contains("\"terrain_mult\":1", json, StringComparison.Ordinal);
        }

        [Fact]
        public void Json_MissingTerrainMultKey_ReadsAsOne_OldDefsSafe()
        {
            string json = SkillDefV3Json.Serialize(JsonDef(2f));
            string stripped = json.Replace("\"terrain_mult\":2,", string.Empty, StringComparison.Ordinal);
            Assert.NotEqual(json, stripped);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(stripped, out back, out error), error);
            Assert.Equal(1f, back.Empower.TerrainMult);   // 旧定义（无该键）= 未声明 = 逐位旧行为
            Assert.Contains("\"terrain_mult\":1", SkillDefV3Json.Serialize(back), StringComparison.Ordinal);
        }

        [Fact]
        public void Json_RoundTripIsIdempotent()
        {
            string once = SkillDefV3Json.Serialize(JsonDef(2.5f));
            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(once, out back, out error), error);
            Assert.Equal(once, SkillDefV3Json.Serialize(back), StringComparer.Ordinal);
        }

        [Fact]
        public void Json_NoEmpowerBlock_NoTerrainMultKey()
        {
            var def = JsonDef(2f);
            def.Empower = null;
            Assert.DoesNotContain("terrain_mult", SkillDefV3Json.Serialize(def), StringComparison.Ordinal);
        }

        // ============================================================================================
        // 八、lint：值域红（既有码）+ 跨形态黄（既有码）
        // ============================================================================================

        [Theory]
        [InlineData(1f)]
        [InlineData(1.5f)]
        [InlineData(2f)]
        [InlineData(3f)]
        public void Lint_InRangeTerrainMult_NoRangeRed(float mult)
        {
            var report = SkillDefV3Lint.LintSingle(LintDef(SkillDelivery.Empower, mult));
            Assert.DoesNotContain(report.Issues,
                i => i.Code == SkillDefV3Lint.RRangeViolation && i.Field == "empower.terrain_mult");
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(0.5f)]
        [InlineData(-1f)]
        [InlineData(3.01f)]
        [InlineData(9f)]
        public void Lint_OutOfRangeTerrainMult_RedReusingExistingCode(float mult)
        {
            var report = SkillDefV3Lint.LintSingle(LintDef(SkillDelivery.Empower, mult));
            Assert.Contains(report.Issues,
                i => i.Code == SkillDefV3Lint.RRangeViolation
                     && i.Field == "empower.terrain_mult"
                     && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void Lint_TerrainMultOnNonEmpowerDelivery_YellowByShape()
        {
            var report = SkillDefV3Lint.LintSingle(LintDef(SkillDelivery.Instant, 2f));
            Assert.Contains(report.Issues,
                i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape
                     && i.Field == "empower.terrain_mult"
                     && i.Severity == SkillDefLintSeverity.Yellow);
        }

        [Fact]
        public void Lint_TerrainMultDefaultOnNonEmpowerDelivery_NoYellow()
        {
            var report = SkillDefV3Lint.LintSingle(LintDef(SkillDelivery.Instant, 1f));
            Assert.DoesNotContain(report.Issues,
                i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape && i.Field == "empower.terrain_mult");
        }

        [Fact]
        public void Lint_TerrainMultOnEmpowerDelivery_NoByShapeYellow()
        {
            var report = SkillDefV3Lint.LintSingle(LintDef(SkillDelivery.Empower, 2f));
            Assert.DoesNotContain(report.Issues,
                i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape && i.Field == "empower.terrain_mult");
        }

        [Fact]
        public void Lint_DisabledDefinition_NoByShapeYellow()
        {
            var def = LintDef(SkillDelivery.Instant, 2f);
            def.Enabled = false;
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues,
                i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape && i.Field == "empower.terrain_mult");
        }

        // ============================================================================================
        // 九、数据面：库内 3 条定义（规格 §1.3「库内值」+ §1.5 影响面）
        // ============================================================================================

        [Fact]
        public void Library_W15A01ab_DeclareTerrainMultTwo()
        {
            SkillDefV3 a = Builtin("W15_A01a");
            Assert.NotNull(a.Empower);
            Assert.Equal(2f, a.Empower.TerrainMult);
            Assert.Equal(SkillDefWindowType.Time, a.Empower.WindowType);      // 时间窗 8s
            Assert.Equal(8f, a.Empower.WindowTime);

            SkillDefV3 b = Builtin("W15_A01b");
            Assert.NotNull(b.Empower);
            Assert.Equal(2f, b.Empower.TerrainMult);
            Assert.Equal(SkillDefWindowType.Count, b.Empower.WindowType);     // **纯次数窗**：扣次铁律的证物
            Assert.Equal(3, b.Empower.WindowCount);
            Assert.Equal(0f, b.Empower.WindowTime);

            // 两条都必须带 pickaxes 过滤（否则斧头砍矿也吃双倍）
            Assert.Equal("pickaxes", a.WeaponFilter != null ? a.WeaponFilter.SkillTypes : null);
            Assert.Equal("pickaxes", b.WeaponFilter != null ? b.WeaponFilter.SkillTypes : null);
        }

        [Fact]
        public void Library_OnlyTwoDefinitionsDeclareTerrainMult()
        {
            // 「误改其它 138 条 empower 定义」的哨兵：本片只该动这 2 条
            IReadOnlyList<SkillDefV3> defs = BuiltinDefs();
            var carriers = new List<string>();
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i].Empower != null && defs[i].Empower.TerrainMult != 1f) carriers.Add(defs[i].SkillId);
            }
            carriers.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "W15_A01a", "W15_A01b" }, carriers.ToArray());
        }

        [Fact]
        public void Library_W15A06a_ShattersRockOnly_NotTrees()
        {
            SkillDefV3 def = Builtin("W15_A06a");
            SkillDefPayloadV3 breakTerrain = null;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                if (def.Payloads[i].Kind == SkillPayloadKind.BreakTerrain) breakTerrain = def.Payloads[i];
            }
            Assert.NotNull(breakTerrain);

            string raw;
            Assert.True(breakTerrain.Params.TryGetValue("mask", out raw), "W15_A06a 的 break_terrain 必须写 mask（否则球内树/矿全吃）");
            SkillTerrainMask mask;
            Assert.True(SkillTerrainMaskRules.TryParse(raw, out mask), "mask 值不可解析：" + raw);
            Assert.Equal(SkillTerrainMask.RockBig | SkillTerrainMask.Rock, mask);   // 12 = 4|8
            Assert.True(SkillTerrainMaskRules.Allows(mask, SkillTerrainMask.RockBig));
            Assert.True(SkillTerrainMaskRules.Allows(mask, SkillTerrainMask.Rock));
            Assert.False(SkillTerrainMaskRules.Allows(mask, SkillTerrainMask.Tree), "T8：不许再顺手剃林子");
            Assert.False(SkillTerrainMaskRules.Allows(mask, SkillTerrainMask.Log));
            Assert.False(SkillTerrainMaskRules.Allows(mask, SkillTerrainMask.Destructible));
        }

        // ============================================================================================
        // 十、编辑器往返（Core 层读写单源；面板行归视觉片，本组只锁往返语义）
        // ============================================================================================

        [Fact]
        public void Editor_RoundTrip_TerrainMult()
        {
            var def = JsonDef(1f);
            Assert.Equal(1f, SkillForgeEditing.SkillForgeEmpowerEditor.GetTerrainMult(def));
            Assert.True(SkillForgeEditing.SkillForgeEmpowerEditor.SetTerrainMult(def, 2.5f));
            Assert.Equal(2.5f, SkillForgeEditing.SkillForgeEmpowerEditor.GetTerrainMult(def));

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(SkillDefV3Json.Serialize(def), out back, out error), error);
            Assert.Equal(2.5f, SkillForgeEditing.SkillForgeEmpowerEditor.GetTerrainMult(back));
        }

        [Fact]
        public void Editor_SetRejectsOutOfRange_AndKeepsOldValue()
        {
            var def = JsonDef(2f);
            var ed = typeof(SkillForgeEditing.SkillForgeEmpowerEditor);
            Assert.NotNull(ed);

            Assert.False(SkillForgeEditing.SkillForgeEmpowerEditor.SetTerrainMult(def, 0f));
            Assert.False(SkillForgeEditing.SkillForgeEmpowerEditor.SetTerrainMult(def, 0.5f));
            Assert.False(SkillForgeEditing.SkillForgeEmpowerEditor.SetTerrainMult(def, 3.5f));
            Assert.False(SkillForgeEditing.SkillForgeEmpowerEditor.SetTerrainMult(def, float.NaN));
            Assert.False(SkillForgeEditing.SkillForgeEmpowerEditor.SetTerrainMult(def, float.PositiveInfinity));
            Assert.Equal(2f, SkillForgeEditing.SkillForgeEmpowerEditor.GetTerrainMult(def));
        }

        [Fact]
        public void Editor_GetWithoutEmpowerBlock_IsOne()
        {
            var def = JsonDef(1f);
            def.Empower = null;
            Assert.Equal(1f, SkillForgeEditing.SkillForgeEmpowerEditor.GetTerrainMult(def));
        }

        [Fact]
        public void Editor_RowError_FlagsOutOfRange()
        {
            float parsed;
            Assert.Null(SkillForgeEditing.SkillForgeEmpowerEditor.TerrainMultRowError("2", out parsed));
            Assert.Equal(2f, parsed);

            Assert.NotNull(SkillForgeEditing.SkillForgeEmpowerEditor.TerrainMultRowError("9", out parsed));
            Assert.NotNull(SkillForgeEditing.SkillForgeEmpowerEditor.TerrainMultRowError("0", out parsed));
            Assert.NotNull(SkillForgeEditing.SkillForgeEmpowerEditor.TerrainMultRowError("abc", out parsed));
            Assert.NotNull(SkillForgeEditing.SkillForgeEmpowerEditor.TerrainMultRowError("", out parsed));
        }

        // ============================================================================================
        // 十一、宿主源码锁（先 StripComments：注释里出现同名串会假绿）
        // ============================================================================================

        [Fact]
        public void Lock01_Patch_HasBothDamagePrefixes_EachOnce()
        {
            string src = Code("src", "TerrainBonusPatch.cs");
            Assert.Equal(1, CountOf(src, "[HarmonyPatch(typeof(MineRock5), \"Damage\")]"));
            Assert.Equal(1, CountOf(src, "[HarmonyPatch(typeof(MineRock), \"Damage\")]"));
            // 只挂 Damage 前缀；DamageArea / RPC_Hit 一律不碰（倍率双计风险，规格 §1.8）
            Assert.DoesNotContain("DamageArea", src);
            Assert.DoesNotContain("RPC_Hit", src);
            Assert.DoesNotContain("RPC_Damage", src);
        }

        [Fact]
        public void Lock02_ScopeEarlyOut_ExactlyOnce()
        {
            string src = Code("src", "TerrainBonusPatch.cs");
            Assert.Equal(1, CountOf(src, "SkillHitScope.IsActive"));
            // 论据中文案里出现同名字符串不算（已 StripComments）；此处只允许那一条判据
            Assert.Contains("if (SkillHitScope.IsActive) return;", src, StringComparison.Ordinal);
            // W15 震碎早退（T6 第二道）
            Assert.Equal(1, CountOf(src, "WorldHookRuntime.IsW15Shattering"));
        }

        [Fact]
        public void Lock03_QualifiedTryConsume_SingleCallSite_InsideTerrainRules()
        {
            // 限定写法全仓恰 1 处，且就在地形判定里（`CollectCarryHits` 内部用的是未限定 `TryConsume(`）
            int total = 0;
            foreach (string file in SourceFiles(Code("src", "Core/SkillEmpowerRuntime.cs"), "src"))
            {
                total += CountOf(File.ReadAllText(file), "SkillEmpowerRuntime.TryConsume(");
            }
            Assert.Equal(1, total);

            string rules = Code("src", "Core/TerrainBonusRules.cs");
            string body = SourceLockKit.ExtractMethodBody(rules, "public static float ConsumeForTerrainHit(");
            Assert.Equal(1, CountOf(body, "SkillEmpowerRuntime.TryConsume("));
        }

        [Fact]
        public void Lock04_TerrainPath_DoesNotGoThroughCollectCarryHits()
        {
            // 地形不得走「携带载荷」路径：全仓 CollectCarryHits( 的**调用点**仍只有角色命中钩子 1 处
            int calls = 0;
            foreach (string file in SourceFiles(null, "src"))
            {
                string text = SourceLockKit.StripComments(File.ReadAllText(file));
                calls += CountOf(text, "CollectCarryHits(");
            }
            // 定义 1 处（SkillEmpowerRuntime 内部）+ 调用 1 处（CombatPatches）= 2
            Assert.Equal(2, calls);

            string rules = Code("src", "Core/TerrainBonusRules.cs");
            string body = SourceLockKit.ExtractMethodBody(rules, "public static float ConsumeForTerrainHit(");
            Assert.DoesNotContain("CollectCarryHits", body);
        }

        [Fact]
        public void Lock05_TerrainMultLiteral_OnReaderWriterLintAndMeta()
        {
            string json = Code("src", "Core/SkillDefV3Json.cs");
            string writer = SourceLockKit.ExtractMethodBody(json, "private static string Empower(SkillDefEmpowerV3 e)");
            Assert.Contains("\"terrain_mult\"", writer, StringComparison.Ordinal);

            string reader = SourceLockKit.ExtractMethodBody(json,
                "private static bool ReadEmpower(SkillDefV3 def, MiniJsonReader r, out string error)");
            Assert.Contains("\"terrain_mult\"", reader, StringComparison.Ordinal);
            Assert.Contains("e.TerrainMult = v;", reader, StringComparison.Ordinal);

            string lint = Code("src", "Core/SkillDefV3Lint.cs");
            Assert.Contains("private const string EmpowerTerrainMultKey = \"terrain_mult\";", lint, StringComparison.Ordinal);
            Assert.Contains("CheckRange(\"empower.terrain_mult\"", lint, StringComparison.Ordinal);

            string def = Code("src", "Core/SkillDefV3.cs");
            Assert.Contains("public float TerrainMult", def, StringComparison.Ordinal);
            Assert.Contains("new SkillDefFieldMeta(\"empower.terrain_mult\"", def, StringComparison.Ordinal);
            Assert.Contains("TerrainBonusRules.MaxTerrainMult", def, StringComparison.Ordinal);
        }

        [Fact]
        public void Lock06_DamageTerrain_WrapsScope_OnceAndCallSitesStayTwo()
        {
            string provider = Code("src", "SkillTargetProvider.cs");
            string body = SourceLockKit.ExtractMethodBody(provider,
                "public static int DamageTerrain(Player player, Vector3 center, float radius, float damage, string damageTypeRaw = null, SkillTerrainMask mask = SkillTerrainMask.All)");
            Assert.Equal(1, CountOf(body, "SkillHitScope.Enter("));
            Assert.Equal(1, CountOf(body, "using (SkillHitScope.Enter())"));
            // 整个 try/catch 与 return 都在作用域内（否则地形伤害仍可在域外触发赋能钩子）
            int enter = body.IndexOf("using (SkillHitScope.Enter())", StringComparison.Ordinal);
            int tryAt = body.IndexOf("try", StringComparison.Ordinal);
            int ret = body.LastIndexOf("return n;", StringComparison.Ordinal);
            Assert.True(enter > 0 && tryAt > enter, "try 必须在 using 作用域之内");
            Assert.True(ret > tryAt, "return n 必须在作用域内（先结算后出域）");

            // 全仓调用点仍为 2（ExecuteBreakTerrain / WorldHookRuntime）
            int calls = 0;
            foreach (string file in SourceFiles(null, "src"))
            {
                string text = SourceLockKit.StripComments(File.ReadAllText(file));
                calls += CountOf(text, "SkillTargetProvider.DamageTerrain(");
            }
            Assert.Equal(2, calls);
        }

        [Fact]
        public void Lock07_WholeComponentMultiply_NeverSingleComponent()
        {
            // 规格 §1.1：`HitData.DamageTypes.Modify(float)` 是原版自带的**整分量**乘法；
            // 只乘 m_pickaxe 会让「钝击/斩击占主的伤害」漏乘（变异 M-B1-2 的对应锁）。
            string src = Code("src", "TerrainBonusPatch.cs");
            string body = SourceLockKit.ExtractMethodBody(src, "internal static void Apply(HitData hit, SkillTerrainMask category)");
            Assert.Equal(1, CountOf(body, "hit.m_damage.Modify(mult)"));
            Assert.DoesNotContain("m_damage.m_pickaxe =", body);
            Assert.DoesNotContain("m_damage.Add(", body);
            // 只在倍率 > 1 时动 HitData（= 1 时一个字节都不改）
            Assert.Contains("if (mult > TerrainBonusRules.MinTerrainMult)", body, StringComparison.Ordinal);
        }

        [Fact]
        public void Lock08_TerrainRules_ArePureCore_NoUnityNoCatch()
        {
            string rules = Code("src", "Core/TerrainBonusRules.cs");
            Assert.DoesNotContain("UnityEngine", rules);
            Assert.DoesNotContain("Mathf.", rules);
            Assert.DoesNotContain("MonoBehaviour", rules);
            Assert.DoesNotContain("catch", rules);
            // 消毒转调单源：SkillEmpowerRules 不得另写一份 1/3 判断
            string empower = Code("src", "Core/SkillEmpowerRules.cs");
            Assert.Contains("TerrainBonusRules.Sanitize(config.TerrainMult)", empower, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        /// <summary>原版 `Skills.SkillType.Pickaxes = 12`（闭集真源见 `SkillWeaponFilterRules.SkillTypeNames` 注释）。</summary>
        private const int SkillPickaxes = 12;

        private static SkillPrimitivePlan s_plan;

        private static SkillPrimitivePlan TestPlan()
        {
            if (s_plan != null) return s_plan;
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_B1_PLAN",
                WuhunId = "W15",
                School = "强攻",
                Name = "B1 夹具",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Empower,
                DefVersion = 3
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 1,
                TerrainMult = 2f,
                AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage }
            };
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "夹具计划编译失败：" + error);
            s_plan = plan;
            return s_plan;
        }

        private static SkillDefEmpowerV3 CountConfig(int count, float terrainMult)
        {
            return new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = count,
                TerrainMult = terrainMult,
                AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage }
            };
        }

        private static WeaponFilterSpec PickaxeFilter()
        {
            int mask;
            string error;
            Assert.True(SkillWeaponFilterRules.TryParseSkillTypes("pickaxes", out mask, out error), error);
            return new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, mask);
        }

        /// <summary>开窗态直构（绕过 Resolve，专测 Resolve 的防御与字段透传）。</summary>
        private static SkillEmpowerState State(string skillId, float terrainMult)
        {
            return new SkillEmpowerState(
                true, skillId, 1, false, 0f, false, 0,
                new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0),
                null, 0f, 0, 0f, terrainMult, 0f);
        }

        private static SkillDefV3 JsonDef(float terrainMult)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_B1_JSON",
                WuhunId = "W15",
                School = "强攻",
                Name = "地形特攻序列化夹具",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Empower,
                DefVersion = 3
            };
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Either,
                WindowTime = 10f,
                Repeat = SkillDefRepeatMode.Refresh,
                TerrainMult = terrainMult,
                AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage }
            };
            return def;
        }

        private static SkillDefV3 LintDef(SkillDelivery delivery, float terrainMult)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_B1_LINT",
                WuhunId = "W15",
                School = "强攻",
                Name = "地形特攻 lint 夹具",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = delivery,
                DefVersion = 3
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 1,
                Repeat = SkillDefRepeatMode.Refresh,
                TerrainMult = terrainMult,
                AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage }
            };
            return def;
        }

        private static IReadOnlyList<SkillDefV3> BuiltinDefs([CallerFilePath] string testFile = "")
        {
            string root = RepoRoot(testFile);
            string path = Path.Combine(root, "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：" + result.Status + " / " + result.Error);
            return result.Defs;
        }

        private static SkillDefV3 Builtin(string skillId, [CallerFilePath] string testFile = "")
        {
            IReadOnlyList<SkillDefV3> defs = BuiltinDefs(testFile);
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("内置库里找不到定义：" + skillId);
            return null;
        }

        private static string RepoRoot(string testFile)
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
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                at += needle.Length;
            }
        }

        /// <summary>
        /// 仓库 `src/` 下的全部 .cs（递归）。`ownerOrNull` 只用于让调用点带上「至少读过一份源码」的前置断言，
        /// 防目录读空后循环 0 轮假绿。
        /// </summary>
        private static List<string> SourceFiles(string ownerOrNull, string folder, [CallerFilePath] string testFile = "")
        {
            if (ownerOrNull != null) Assert.False(string.IsNullOrEmpty(ownerOrNull));
            string root = RepoRoot(testFile);
            string dir = Path.Combine(root, folder);
            Assert.True(Directory.Exists(dir), "找不到源码目录：" + dir);
            var files = new List<string>(Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories));
            Assert.True(files.Count > 50, "源码目录读取异常：只找到 " + files.Count + " 个 .cs");
            return files;
        }

        /// <summary>读仓库源码并剥注释（注释里出现同名串会假绿/假红）。</summary>
        private static string Code(string folder, string file, [CallerFilePath] string testFile = "")
        {
            string root = RepoRoot(testFile);
            string full = Path.Combine(root, folder, file);
            Assert.True(File.Exists(full), "找不到源码：" + full);
            return SourceLockKit.StripComments(File.ReadAllText(full));
        }
    }
}
