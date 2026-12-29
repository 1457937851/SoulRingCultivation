using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// P2 小机制片 B ① · 瞄准（W08_A07a）：**赋能窗口的原版弹道追踪通道**（`empower.homing`）。
    ///
    /// 规格一句话：「接下来几次射击自动追踪目标」。落地口径：
    ///   · 赋能窗口的携带物从「只有 attack_payload」扩成「attack_payload 或 homing」——
    ///     两者都无才算空赋能（拒绝武装 + lint 红 `empower_no_payload`，判据单源 `SkillEmpowerSpec.HasCarrier`）；
    ///   · 速率上限单源 `SkillProjectileExtras.MaxHomingDegPerSec`，搜索半径单源 `SkillProjectileExtras.HomingSearchRadius`；
    ///   · 追踪**只读不扣次**：次数核销仍只在命中时走 `TryConsume`（唯一扣次点）。
    ///
    /// 行为后果（箭真的拐弯、几下打完关窗）归端内回归单；本文件证明的是「Core 纯规则真值 + 数据形状 + lint 不红」。
    ///
    /// 为什么进 `StaticRuntimeState` 集合：本类读写**进程级静态账本** `SkillEmpowerRuntime`（与同族测试互踩）。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class EmpowerHomingTests : IDisposable
    {
        public void Dispose()
        {
            SkillEmpowerRuntime.ClearAll();
            SkillEmpowerPayloadRegistry.Clear();
        }

        // ============================================================================================
        // 一、Resolve：追踪速率的消毒 / 钳位 / 不置脏（与 hit_radius 同一范式）
        // ============================================================================================

        [Fact]
        public void Resolve_NullConfig_HomingIsZero_NotOpenable()
        {
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(null);
            Assert.False(spec.Enabled);
            Assert.Equal(0f, spec.Homing);
            Assert.False(spec.HasCarrier);
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(30f, 30f)]
        [InlineData(180f, 180f)]
        [InlineData(720f, 720f)]
        [InlineData(9999f, SkillProjectileExtras.MaxHomingDegPerSec)]   // 超上限 ⇒ 钳到端点
        public void Resolve_HomingInRangeOrOverCap_IsClampedNotDirty(float input, float expect)
        {
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 4,
                Homing = input
            });
            Assert.True(spec.Openable);          // 半径/速率类字段写坏不该让整条赋能不能武装
            Assert.Equal(expect, spec.Homing);
            Assert.False(spec.Dirty);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        [InlineData(-0.001f)]
        public void Resolve_DirtyHoming_SanitizedToZero_NotDirty(float input)
        {
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time,
                WindowTime = 10f,
                Homing = input
            });
            Assert.True(spec.Openable);
            Assert.Equal(0f, spec.Homing);
            Assert.False(spec.Dirty);
            Assert.False(spec.HasCarrier);
        }

        // ============================================================================================
        // 二、Arm：只带追踪、没有 attack_payload 的窗口也要能武装（瞄准型的自然写法）
        // ============================================================================================

        [Fact]
        public void Arm_HomingOnlyWindow_ArmsWithoutAttackPayloadPlan()
        {
            SkillDefEmpowerV3 cfg = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 4,
                Homing = 180f
            };

            Assert.True(SkillEmpowerRuntime.Arm(901, "CUST_AIM", 7, cfg, null,
                SkillWeaponFilterRules.Resolve(null), 10f));
            Assert.Equal(1, SkillEmpowerRuntime.Count);

            SkillEmpowerState state;
            Assert.True(SkillEmpowerRuntime.TryPeek(901, "CUST_AIM", 10f, out state));
            Assert.Equal(180f, state.Homing);            // 开窗快照透传
            Assert.Null(state.AttackPayloadPlan);        // 没有载荷计划 = 自然的瞄准型写法
            Assert.Equal(4, state.Remaining);
        }

        [Fact]
        public void Arm_NoPayloadAndNoHoming_StillRejectsAndClearsOldState()
        {
            // 已有窗口（带追踪）→ 改成真空赋能 ⇒ 旧窗口必须被清掉（不得带着旧速率继续转）
            Assert.True(SkillEmpowerRuntime.Arm(902, "CUST_AIM", 1,
                new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 30f, Homing = 120f },
                null, SkillWeaponFilterRules.Resolve(null), 0f));
            Assert.Equal(1, SkillEmpowerRuntime.Count);

            Assert.False(SkillEmpowerRuntime.Arm(902, "CUST_AIM", 1,
                new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 30f },
                null, SkillWeaponFilterRules.Resolve(null), 1f));
            Assert.Equal(0, SkillEmpowerRuntime.Count);
        }

        // ============================================================================================
        // 三、ResolveProjectileHoming：只读查询（取最大 / 武器过滤 / 到期 / 不扣次）
        // ============================================================================================

        [Fact]
        public void ResolveProjectileHoming_NoWindow_ReturnsZero()
        {
            Assert.Equal(0f, SkillEmpowerRuntime.ResolveProjectileHoming(910, 0f,
                SkillEmpowerRules.WeaponSkillBows, 0));
        }

        [Fact]
        public void ResolveProjectileHoming_TakesMaxAmongQualifiedWindows()
        {
            // 弓限定 120°/s + 不限武器 60°/s：弓射 ⇒ 取最大 120；剑击 ⇒ 只有 60 那条合格
            SkillDefWeaponFilterV3 bowOnly = new SkillDefWeaponFilterV3 { Filter = SkillDefWeaponFilter.BowOnly };
            Assert.True(SkillEmpowerRuntime.Arm(911, "CUST_BOW", 1,
                new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 10f, Homing = 120f },
                null, SkillWeaponFilterRules.Resolve(bowOnly), 0f));
            Assert.True(SkillEmpowerRuntime.Arm(911, "CUST_ANY", 2,
                new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 10f, Homing = 60f },
                null, SkillWeaponFilterRules.Resolve(null), 0f));

            Assert.Equal(120f, SkillEmpowerRuntime.ResolveProjectileHoming(911, 1f,
                SkillEmpowerRules.WeaponSkillBows, 0));
            Assert.Equal(60f, SkillEmpowerRuntime.ResolveProjectileHoming(911, 1f,
                SkillEmpowerRules.WeaponSkillSwords, 0));
            // 别的玩家零串味
            Assert.Equal(0f, SkillEmpowerRuntime.ResolveProjectileHoming(912, 1f,
                SkillEmpowerRules.WeaponSkillBows, 0));
        }

        [Fact]
        public void ResolveProjectileHoming_ExpiredWindow_ReturnsZero()
        {
            Assert.True(SkillEmpowerRuntime.Arm(913, "CUST_EXP", 1,
                new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 5f, Homing = 200f },
                null, SkillEmpowerFilterAny(), 0f));

            Assert.Equal(200f, SkillEmpowerRuntime.ResolveProjectileHoming(913, 4.9f,
                SkillEmpowerRules.WeaponSkillBows, 0));
            Assert.Equal(0f, SkillEmpowerRuntime.ResolveProjectileHoming(913, 5.0f,
                SkillEmpowerRules.WeaponSkillBows, 0));
            Assert.Equal(0, SkillEmpowerRuntime.Count);   // 过期条目顺手回收
        }

        [Fact]
        public void ResolveProjectileHoming_DoesNotConsumeCharges_AndStopsWhenExhausted()
        {
            Assert.True(SkillEmpowerRuntime.Arm(914, "CUST_CNT", 1,
                new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Count, WindowCount = 2, Homing = 90f },
                null, SkillEmpowerFilterAny(), 0f));

            // 连查 3 次：次数一分不动（追踪是弹道标记，不是载荷结算）
            for (int i = 0; i < 3; i++)
            {
                Assert.Equal(90f, SkillEmpowerRuntime.ResolveProjectileHoming(914, 1f,
                    SkillEmpowerRules.WeaponSkillBows, 0));
            }
            SkillEmpowerState state;
            Assert.True(SkillEmpowerRuntime.TryPeek(914, "CUST_CNT", 1f, out state));
            Assert.Equal(2, state.Remaining);

            // 次数只由唯一扣次点（命中）核销；两次扣完后窗口不再活跃 ⇒ 追踪归零
            SkillEmpowerState used;
            Assert.True(SkillEmpowerRuntime.TryConsume(914, "CUST_CNT", 2f, out used));
            Assert.True(SkillEmpowerRuntime.TryConsume(914, "CUST_CNT", 3f, out used));
            Assert.Equal(0f, SkillEmpowerRuntime.ResolveProjectileHoming(914, 4f,
                SkillEmpowerRules.WeaponSkillBows, 0));
        }

        [Fact]
        public void ResolveProjectileHoming_DirtyNow_ReturnsZero()
        {
            Assert.True(SkillEmpowerRuntime.Arm(915, "CUST_NOW", 1,
                new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 10f, Homing = 100f },
                null, SkillEmpowerFilterAny(), 0f));
            Assert.Equal(0f, SkillEmpowerRuntime.ResolveProjectileHoming(915, float.NaN,
                SkillEmpowerRules.WeaponSkillBows, 0));
        }

        // ============================================================================================
        // 四、序列化：`empower.homing` 双向 + 缺键 = 0（旧定义安全）
        // ============================================================================================

        [Fact]
        public void Json_RoundTrip_PreservesHoming()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_JSON_HOMING",
                WuhunId = "W08",
                Name = "瞄准",
                Delivery = SkillDelivery.Empower,
                Empower = new SkillDefEmpowerV3
                {
                    WindowType = SkillDefWindowType.Count,
                    WindowCount = 4,
                    Homing = 180f
                }
            };

            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"homing\":180", json);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.NotNull(back.Empower);
            Assert.Equal(180f, back.Empower.Homing);
            Assert.Null(back.Empower.AttackPayload);   // 瞄准型：没有载荷也算合法局面
            Assert.Equal(json, SkillDefV3Json.Serialize(back));   // 规范化输出幂等
        }

        [Fact]
        public void Json_MissingHomingKey_DefaultsToZero()
        {
            const string json = "{\"skill_id\":\"CUST_JSON_OLD\",\"delivery\":\"empower\"," +
                                "\"empower\":{\"window_type\":\"time\",\"window_time\":10}}";
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out def, out error), error);
            Assert.NotNull(def.Empower);
            Assert.Equal(0f, def.Empower.Homing);
        }

        // ============================================================================================
        // 五、lint：只带追踪的窗口不算空赋能（红消失），其它投送形态写 homing 仍是黄
        // ============================================================================================

        [Fact]
        public void Lint_HomingOnlyEmpower_HasNoNoPayloadRed()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f, // C 平衡批 C3：主动定义须有代价（本用例只验 EMPOWER_NO_PAYLOAD 不触发，别让零代价红抢镜）
                SkillId = "CUST_LINT_AIM",
                WuhunId = "W08",
                Name = "瞄准",
                School = "辅助",
                Delivery = SkillDelivery.Empower,
                Targeting = SkillTargeting.Self,
                Payloads = new List<SkillDefPayloadV3>(),
                Empower = new SkillDefEmpowerV3
                {
                    WindowType = SkillDefWindowType.Count,
                    WindowCount = 4,
                    Homing = 180f
                }
            };

            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.REmpowerNoPayload);
            Assert.Equal(0, report.RedCount);
        }

        [Fact]
        public void Lint_EmpowerWithoutPayloadAndWithoutHoming_StillRed()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_LINT_EMPTY",
                WuhunId = "W08",
                Name = "空赋能",
                School = "辅助",
                Delivery = SkillDelivery.Empower,
                Targeting = SkillTargeting.Self,
                Payloads = new List<SkillDefPayloadV3>(),
                Empower = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Count, WindowCount = 4 }
            };

            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.REmpowerNoPayload
                && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void Lint_HomingOnNonEmpowerDelivery_IsYellowParamNotConsumed()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_LINT_CROSS",
                WuhunId = "W08",
                Name = "错位追踪",
                School = "辅助",
                Delivery = SkillDelivery.Instant,
                Targeting = SkillTargeting.Self,
                Payloads = new List<SkillDefPayloadV3>
                {
                    new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff, Params = { { "stat", "damage_pct" }, { "value", "10" } } }
                },
                Empower = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 5f, Homing = 180f }
            };

            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape
                && i.Field == "empower.homing");
        }

        // ============================================================================================
        // 六、数据形状锁： W08_A07a 已经转正（不是占位、追踪是真配置）
        // ============================================================================================

        [Fact]
        public void Data_W08A07a_IsHomingOnlyEmpowerWindow()
        {
            SkillDefV3 def = FindBuiltin("W08_A07a");
            Assert.NotNull(def);
            Assert.Equal(SkillDelivery.Empower, def.Delivery);

            Assert.NotNull(def.Empower);
            Assert.Null(def.Empower.AttackPayload);       // 占位伤害段已摘（不是「追踪 + 白送附伤」）
            Assert.Equal(SkillDefWindowType.Count, def.Empower.WindowType);
            Assert.Equal(4, def.Empower.WindowCount);
            Assert.Equal(0f, def.Empower.WindowTime);
            Assert.True(def.Empower.Homing > 0f, "empower.homing 必须 > 0（否则窗口没有携带物）");
            Assert.True(def.Empower.Homing <= SkillProjectileExtras.MaxHomingDegPerSec);
            Assert.False(def.DescAuto, "手写文案必须关掉自动描述覆盖");
            Assert.DoesNotContain("缺口占位", def.DisplayDesc ?? "");
            Assert.Contains("追踪", def.DisplayDesc ?? "");
            Assert.Empty(def.Payloads);                    // 主载荷为空是 empower 的自然写法
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private static WeaponFilterSpec SkillEmpowerFilterAny()
        {
            return SkillWeaponFilterRules.Resolve(null);
        }

        private static SkillDefV3 FindBuiltin(string skillId)
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：" + result.Error);
            for (int i = 0; i < result.Defs.Count; i++)
            {
                if (string.Equals(result.Defs[i].SkillId, skillId, StringComparison.Ordinal)) return result.Defs[i];
            }
            return null;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
