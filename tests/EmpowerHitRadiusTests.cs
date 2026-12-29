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
    /// 机制补齐波 · 批 1 · M4（P0-6）empower 载荷命中半径 / 多目标（规格 R4 §4.1–§4.8）。
    ///
    /// 覆盖四层：
    ///   ① Core 纯规则：`SkillEmpowerRules.Resolve` 消毒/钳位、spec→state 开窗快照透传、目标集合并集去重；
    ///   ② 序列化：`hit_radius` 读写双向 + 缺键 = 0（旧定义安全）+ 规范化输出幂等；
    ///   ③ lint：值域红走既有 `range_violation`（不新增码）、跨形态黄走既有 `param_not_consumed_by_shape`；
    ///   ④ 宿主源码锁：球查唯一 1 处、并集原目标优先、次数仍一命中一扣、零半径逐位旧路径。
    ///
    /// 口径提醒（规格 §4.2 / §4.6）：**行为后果**（三只怪同时掉血、友军不吃、次数只扣 1）归端内回归单；
    /// 本文件证明的是「Core 纯规则真值 + 宿主接线形状」，不假装端内已验。
    /// </summary>
    // 测试隔离（被动入池波 S4 顺带修，2026-12-07；非本类业务改动）：
    //   ① 本类 Dispose 调 `SkillEmpowerRuntime.ClearAll()`（**跨类共享静态账本**）⇒ 必须与同族串行：
    //      实测 `EmpowerHitRadiusTests|TerrainBonusRulesTests` 小集合探针 5/8 假红（`Consume_MultiplierIsOne` /
    //      `Consume_NonRockCategory`：对面 Dispose 把本类刚种的账本清掉），归 `StaticRuntimeState`。
    //   ② 原 Dispose 里那行 `L.UseEnglish = false` 已删：本类从不把语言置 true，这行是**多余防御**，
    //      却让本类成了 StaticRuntimeState 外的全局本地化**写方** —— 它会随机把 `CharSheetRulesTests.EnglishLocale_*`
    //      的英文断言扇回中文（实测全量 1/5 假红）。一个类只能属一个集合，两族全局静态不可兼得时，
    //      去掉冗余写方 = 不消耗集合槽就能关掉靶面（口径同 docs/参数契约.md「LocaleState 本地化读写方互踩」；该集合已于 2026-12-11 并入 StaticRuntimeState）。
    [Collection("StaticRuntimeState")]
    public sealed class EmpowerHitRadiusTests : IDisposable
    {
        public void Dispose()
        {
            SkillEmpowerRuntime.ClearAll();
        }

        // ============================================================================================
        // 一、Resolve：消毒 / 钳位 / 不置脏
        // ============================================================================================

        [Fact]
        public void Resolve_MissingHitRadius_IsZero()
        {
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Either,
                WindowTime = 10f
            });
            Assert.True(spec.Openable);
            Assert.Equal(0f, spec.HitRadius);
            Assert.False(SkillEmpowerTargetRules.IsSplashActive(spec.HitRadius));
        }

        [Fact]
        public void Resolve_NullConfig_HitRadiusIsZero()
        {
            var spec = SkillEmpowerRules.Resolve(null);
            Assert.False(spec.Enabled);
            Assert.Equal(0f, spec.HitRadius);
        }

        [Theory]
        [InlineData(0.5f)]
        [InlineData(4f)]
        [InlineData(7.99f)]
        [InlineData(8f)]
        public void Resolve_InRangeHitRadius_PassesThrough(float radius)
        {
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3 { HitRadius = radius });
            Assert.Equal(radius, spec.HitRadius);
            Assert.Equal(0f, spec.WindowTime);   // 半径不影响窗口口径
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        [InlineData(-0.001f)]
        [InlineData(-1f)]
        [InlineData(-100f)]
        public void Resolve_NonFiniteOrNegativeRadius_IsZero_NotDirty(float radius)
        {
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 3,
                HitRadius = radius
            });
            Assert.Equal(0f, spec.HitRadius);   // 消毒为「未声明」
            Assert.False(spec.Dirty);           // 半径不是窗口契约 ⇒ 不连坐拒绝武装
            Assert.True(spec.Openable);
            Assert.Equal(3, spec.WindowCount);  // 窗口字段一字未动
        }

        [Theory]
        [InlineData(8.0001f)]
        [InlineData(12f)]
        [InlineData(1000f)]
        public void Resolve_OverMaxRadius_IsClampedToMax_NotDirty(float radius)
        {
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3 { HitRadius = radius });
            Assert.Equal(SkillEmpowerRules.HitRadiusMax, spec.HitRadius);
            Assert.False(spec.Dirty);
            Assert.True(spec.Openable);
        }

        [Fact]
        public void Resolve_HitRadiusMax_IsTheSingleConstant()
        {
            Assert.Equal(8f, SkillEmpowerRules.HitRadiusMax);
        }

        // ============================================================================================
        // 二、开窗快照：spec → state 全链透传（OnTrigger / 扣次 / 扩展与忽略语义）
        // ============================================================================================

        [Fact]
        public void None_HasZeroRadius_SoLegacyStatesAreNeutral()
        {
            Assert.Equal(0f, SkillEmpowerState.None.HitRadius);
            Assert.False(SkillEmpowerTargetRules.IsSplashActive(SkillEmpowerState.None.HitRadius));
        }

        [Fact]
        public void OnTrigger_FreezesRadiusFromSpec()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 10f, HitRadius = 4f };
            var spec = SkillEmpowerRules.Resolve(cfg);
            SkillEmpowerState state = SkillEmpowerRules.OnTrigger(
                SkillEmpowerState.None, false, spec, 1f, "CUST_R4", 2, SkillDefWeaponFilter.Any, TestPlan());
            Assert.True(state.IsDefined);
            Assert.Equal(4f, state.HitRadius);

            // 重施（刷新语义）按新定义重开窗：半径随定义走
            var changed = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time, WindowTime = 10f, HitRadius = 7f
            });
            SkillEmpowerState refreshed = SkillEmpowerRules.OnTrigger(
                state, true, changed, 2f, "CUST_R4", 2, SkillDefWeaponFilter.Any, TestPlan());
            Assert.Equal(7f, refreshed.HitRadius);
        }

        [Fact]
        public void OnTrigger_IgnoreMode_KeepsPreviousRadius()
        {
            var cfg = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time, WindowTime = 10f,
                Repeat = SkillDefRepeatMode.Ignore, HitRadius = 4f
            };
            SkillEmpowerState first = SkillEmpowerRules.OnTrigger(
                SkillEmpowerState.None, false, SkillEmpowerRules.Resolve(cfg), 1f, "CUST_IGN", 1,
                SkillDefWeaponFilter.Any, TestPlan());

            var wider = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time, WindowTime = 10f,
                Repeat = SkillDefRepeatMode.Ignore, HitRadius = 8f
            };
            SkillEmpowerState second = SkillEmpowerRules.OnTrigger(
                first, true, SkillEmpowerRules.Resolve(wider), 2f, "CUST_IGN", 1, SkillDefWeaponFilter.Any, TestPlan());
            Assert.Equal(4f, second.HitRadius);   // Ignore = 原样不动（含半径快照）
        }

        [Fact]
        public void ArmThenConsume_RadiusSurvivesRemainingDecrement()
        {
            const int owner = 9401;
            var cfg = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count, WindowCount = 3, HitRadius = 5f
            };
            Assert.True(SkillEmpowerRuntime.Arm(owner, "CUST_R5", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));

            var carry = new List<SkillEmpowerState>();
            Assert.Equal(1, SkillEmpowerRuntime.CollectCarryHits(owner, 0f, 1, 0, carry));
            Assert.Equal(5f, carry[0].HitRadius);   // 扣次快照也带半径

            SkillEmpowerState peeked;
            Assert.True(SkillEmpowerRuntime.TryPeek(owner, "CUST_R5", 0f, out peeked));
            Assert.Equal(2, peeked.Remaining);
            Assert.Equal(5f, peeked.HitRadius);     // WithRemaining 重构造不得丢半径
        }

        // ============================================================================================
        // 三、次数口径：一次命中事件只扣 1（不按目标数扣）
        // ============================================================================================

        [Fact]
        public void Charge_OneHitEventConsumesExactlyOne_RegardlessOfTargetCount()
        {
            const int owner = 9402;
            var cfg = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count, WindowCount = 3, HitRadius = 4f
            };
            Assert.True(SkillEmpowerRuntime.Arm(owner, "CUST_CHG", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));

            // 结构性事实：CollectCarryHits 的入参里**没有目标集合** ⇒ 命中点周围有多少只怪都不影响扣次。
            var carry = new List<SkillEmpowerState>();
            for (int hit = 1; hit <= 2; hit++)
            {
                Assert.Equal(1, SkillEmpowerRuntime.CollectCarryHits(owner, 0f, 1, 0, carry));
                Assert.Equal(4f, carry[0].HitRadius);
                SkillEmpowerState peeked;
                Assert.True(SkillEmpowerRuntime.TryPeek(owner, "CUST_CHG", 0f, out peeked));
                Assert.Equal(3 - hit, peeked.Remaining);
            }

            // 第 3 次命中：扣到 0 **当次仍算携带**（本次快照照给），此后条目按不活跃回收
            Assert.Equal(1, SkillEmpowerRuntime.CollectCarryHits(owner, 0f, 1, 0, carry));
            SkillEmpowerState after; 
            Assert.False(SkillEmpowerRuntime.TryPeek(owner, "CUST_CHG", 0f, out after));

            // 第 4 次命中：窗口用尽 ⇒ 不再携带
            Assert.Equal(0, SkillEmpowerRuntime.CollectCarryHits(owner, 0f, 1, 0, carry));
        }

        [Fact]
        public void Charge_TimeOnlyWindowWithRadius_DoesNotConsumeCount()
        {
            const int owner = 9403;
            var cfg = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time, WindowTime = 10f, HitRadius = 4f
            };
            Assert.True(SkillEmpowerRuntime.Arm(owner, "CUST_TIME", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));

            var carry = new List<SkillEmpowerState>();
            for (int i = 0; i < 3; i++)
            {
                Assert.Equal(1, SkillEmpowerRuntime.CollectCarryHits(owner, i, 1, 0, carry));
            }
            SkillEmpowerState peeked;
            Assert.True(SkillEmpowerRuntime.TryPeek(owner, "CUST_TIME", 3f, out peeked));
            Assert.Equal(0, peeked.Remaining);      // 纯时间窗不扣次（CountLimited=false ⇒ Remaining 无意义）
            Assert.False(peeked.CountLimited);
            Assert.Equal(4f, peeked.HitRadius);
        }

        // ============================================================================================
        // 四、目标集合纯规则：并集去重 / 原目标优先 / 空集回落
        // ============================================================================================

        [Fact]
        public void IsSplashActive_ZeroAndDegenerate_IsFalse()
        {
            Assert.False(SkillEmpowerTargetRules.IsSplashActive(0f));
            Assert.False(SkillEmpowerTargetRules.IsSplashActive(-1f));
            Assert.False(SkillEmpowerTargetRules.IsSplashActive(float.NaN));
            Assert.False(SkillEmpowerTargetRules.IsSplashActive(float.PositiveInfinity));
            Assert.False(SkillEmpowerTargetRules.IsSplashActive(float.NegativeInfinity));
        }

        [Theory]
        [InlineData(0.01f)]
        [InlineData(1f)]
        [InlineData(4f)]
        [InlineData(8f)]
        public void IsSplashActive_Positive_IsTrue(float radius)
        {
            Assert.True(SkillEmpowerTargetRules.IsSplashActive(radius));
        }

        [Fact]
        public void Union_PrimaryFirst_KeepsOriginalOrderThenAppendsNew()
        {
            var a = new object();
            var b = new object();
            var c = new object();
            var buffer = new List<object>();

            int n = SkillEmpowerTargetRules.UnionPrimaryFirst(new[] { a, b }, new[] { b, c }, buffer);

            Assert.Equal(3, n);
            Assert.Same(a, buffer[0]);   // 原目标优先（顺序稳定）
            Assert.Same(b, buffer[1]);
            Assert.Same(c, buffer[2]);   // 球查里重复的 b 不重复执行
        }

        [Fact]
        public void Union_EmptyExtra_FallsBackToOriginalTarget()
        {
            var a = new object();
            var buffer = new List<object>();
            Assert.Equal(1, SkillEmpowerTargetRules.UnionPrimaryFirst(new[] { a }, Array.Empty<object>(), buffer));
            Assert.Same(a, buffer[0]);   // 球查为空 ⇒ 原目标必须还在（审察 M9）
        }

        [Fact]
        public void Union_NullExtra_FallsBackToOriginalTarget()
        {
            var a = new object();
            var buffer = new List<object>();
            Assert.Equal(1, SkillEmpowerTargetRules.UnionPrimaryFirst(new[] { a }, null, buffer));
            Assert.Same(a, buffer[0]);
        }

        [Fact]
        public void Union_NullOrEmptyPrimary_UsesExtraOnly()
        {
            var c = new object();
            var buffer = new List<object>();
            Assert.Equal(1, SkillEmpowerTargetRules.UnionPrimaryFirst(null, new[] { c }, buffer));
            Assert.Same(c, buffer[0]);

            Assert.Equal(0, SkillEmpowerTargetRules.UnionPrimaryFirst(Array.Empty<object>(), Array.Empty<object>(), buffer));
            Assert.Empty(buffer);
        }

        [Fact]
        public void Union_DedupesWithinSameList_AndSkipsNulls()
        {
            var a = new object();
            var buffer = new List<object>();
            int n = SkillEmpowerTargetRules.UnionPrimaryFirst(
                new object[] { a, a, null }, new object[] { a, null }, buffer);
            Assert.Equal(1, n);
            Assert.Same(a, buffer[0]);
        }

        [Fact]
        public void Union_ReferenceEquality_IgnoresEqualsOverride()
        {
            // 目标身份 = 实例本身：即便类型重写 Equals（值相等也算相等），两个不同实例都必须在集合里。
            var x = new AlwaysEqual();
            var y = new AlwaysEqual();
            Assert.True(x.Equals(y));   // 夹具前提：Equals 恒真

            var buffer = new List<object>();
            Assert.Equal(2, SkillEmpowerTargetRules.UnionPrimaryFirst(new object[] { x }, new object[] { y }, buffer));
            Assert.Same(x, buffer[0]);
            Assert.Same(y, buffer[1]);
        }

        [Fact]
        public void Union_ReusedBuffer_IsClearedEachCall()
        {
            var a = new object();
            var b = new object();
            var buffer = new List<object> { new object() };
            Assert.Equal(1, SkillEmpowerTargetRules.UnionPrimaryFirst(new[] { a }, null, buffer));
            Assert.Same(a, buffer[0]);
            Assert.Equal(1, SkillEmpowerTargetRules.UnionPrimaryFirst(new[] { b }, null, buffer));
            Assert.Same(b, buffer[0]);
        }

        [Fact]
        public void Union_NullBuffer_ReturnsZeroWithoutThrowing()
        {
            Assert.Equal(0, SkillEmpowerTargetRules.UnionPrimaryFirst(new[] { new object() }, null, null));
        }

        // ============================================================================================
        // 五、序列化：hit_radius 读写双向 + 缺键 = 0 + 规范化幂等
        // ============================================================================================

        [Fact]
        public void Json_WriterEmitsHitRadius_InsideEmpowerBlockOnly()
        {
            SkillDefV3 def = EmpowerJsonDef(4.5f);
            string json = SkillDefV3Json.Serialize(def);

            Assert.Contains("\"hit_radius\":4.5", json, StringComparison.Ordinal);

            // 键域隔离：empower 块的结构键，绝不落进参数域（params / delivery_params 里没有它）
            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.Equal(4.5f, back.Empower.HitRadius);
            Assert.False(back.DeliveryParams.ContainsKey("hit_radius"));
            for (int i = 0; i < back.Payloads.Count; i++)
            {
                Assert.False(back.Payloads[i].Params.ContainsKey("hit_radius"));
            }
        }

        [Fact]
        public void Json_RoundTrip_IsCanonicalAndIdempotent()
        {
            SkillDefV3 def = EmpowerJsonDef(6f);
            string once = SkillDefV3Json.Serialize(def);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(once, out back, out error), error);
            string twice = SkillDefV3Json.Serialize(back);
            Assert.Equal(once, twice);          // 规范化输出幂等（逐字节）
            Assert.Equal(6f, back.Empower.HitRadius);
        }

        [Fact]
        public void Json_MissingHitRadiusKey_ReadsAsZero_OldDefsSafe()
        {
            SkillDefV3 def = EmpowerJsonDef(4f);
            string json = SkillDefV3Json.Serialize(def);
            string stripped = json.Replace("\"hit_radius\":4,", string.Empty, StringComparison.Ordinal);
            Assert.NotEqual(json, stripped);    // 前提：确实删掉了（否则本用例空转）

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(stripped, out back, out error), error);
            Assert.Equal(0f, back.Empower.HitRadius);   // 旧定义（无该键）= 未声明 = 逐位旧行为

            Assert.Contains("\"hit_radius\":0", SkillDefV3Json.Serialize(back), StringComparison.Ordinal);
        }

        [Fact]
        public void Json_ZeroRadius_IsWrittenAsZero_AndStaysNeutral()
        {
            SkillDefV3 def = EmpowerJsonDef(0f);
            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"hit_radius\":0", json, StringComparison.Ordinal);

            var spec = SkillEmpowerRules.Resolve(def.Empower);
            Assert.Equal(0f, spec.HitRadius);
            Assert.False(SkillEmpowerTargetRules.IsSplashActive(spec.HitRadius));
        }

        // ============================================================================================
        // 六、lint：值域红（既有码）+ 跨形态黄（既有码）
        // ============================================================================================

        [Theory]
        [InlineData(0f)]
        [InlineData(4f)]
        [InlineData(8f)]
        public void Lint_InRangeHitRadius_NoRangeRed(float radius)
        {
            var def = LintDef(SkillDelivery.Empower, radius);
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues,
                i => i.Code == SkillDefV3Lint.RRangeViolation && i.Field == "empower.hit_radius");
        }

        [Theory]
        [InlineData(8.01f)]
        [InlineData(12f)]
        [InlineData(-0.5f)]
        [InlineData(-100f)]
        public void Lint_OutOfRangeHitRadius_RedReusingExistingCode(float radius)
        {
            var def = LintDef(SkillDelivery.Empower, radius);
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues,
                i => i.Code == SkillDefV3Lint.RRangeViolation
                     && i.Field == "empower.hit_radius"
                     && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void Lint_HitRadiusOnNonEmpowerDelivery_YellowByShape()
        {
            var def = LintDef(SkillDelivery.Instant, 4f);
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues,
                i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape
                     && i.Field == "empower.hit_radius"
                     && i.Severity == SkillDefLintSeverity.Yellow);
        }

        [Fact]
        public void Lint_HitRadiusOnNonEmpowerDelivery_ZeroRadius_NoYellow()
        {
            var def = LintDef(SkillDelivery.Instant, 0f);
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues,
                i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape && i.Field == "empower.hit_radius");
        }

        [Fact]
        public void Lint_HitRadiusOnEmpowerDelivery_NoByShapeYellow()
        {
            var def = LintDef(SkillDelivery.Empower, 4f);
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues,
                i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape && i.Field == "empower.hit_radius");
        }

        [Fact]
        public void Lint_DisabledDefinition_HitRadiusRulesSilent()
        {
            // 消费端黄（跨形态）按既有口径 gate 在 Enabled：关着的定义是死配置，不哨人。
            // 值域红则**永远**出（与 window_time/window_count 同一条既有纪律：静态值域检查不看开关），
            // 所以本用例只锁黄，不假装红也静默。
            var def = LintDef(SkillDelivery.Instant, 12f);
            def.Enabled = false;
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues,
                i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape && i.Field == "empower.hit_radius");
        }

        // ============================================================================================
        // 七、零漂移：基线 505 行零 empower ⇒ 半径恒 0（逐位旧行为）
        // ============================================================================================

        [Fact]
        public void BaselineCsv_AllDefinitions_ResolveToZeroRadius()
        {
            List<SkillDefV3> defs = LoadBaselineDefs();
            Assert.NotEmpty(defs);
            for (int i = 0; i < defs.Count; i++)
            {
                SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(defs[i].Empower);
                Assert.Equal(0f, spec.HitRadius);
                Assert.False(SkillEmpowerTargetRules.IsSplashActive(spec.HitRadius));
            }
        }

        [Fact]
        public void BaselineCsv_NoEmpowerBlock_SoNothingArms()
        {
            List<SkillDefV3> defs = LoadBaselineDefs();
            for (int i = 0; i < defs.Count; i++)
            {
                Assert.Null(defs[i].Empower);
            }
        }

        // ============================================================================================
        // 八、宿主源码锁（先 StripComments：注释里出现同名串会假绿）
        // ============================================================================================

        [Fact]
        public void Lock01_HitRadiusLiteral_OnReaderWriterLint()
        {
            string json = Code("src", "Core/SkillDefV3Json.cs");
            string writer = SourceLockKit.ExtractMethodBody(json, "private static string Empower(SkillDefEmpowerV3 e)");
            Assert.Contains("\"hit_radius\"", writer, StringComparison.Ordinal);

            string reader = SourceLockKit.ExtractMethodBody(json,
                "private static bool ReadEmpower(SkillDefV3 def, MiniJsonReader r, out string error)");
            Assert.Contains("\"hit_radius\"", reader, StringComparison.Ordinal);
            Assert.Contains("e.HitRadius = v;", reader, StringComparison.Ordinal);

            string lint = Code("src", "Core/SkillDefV3Lint.cs");
            Assert.Contains("private const string EmpowerHitRadiusKey = \"hit_radius\";", lint, StringComparison.Ordinal);
            Assert.Contains("CheckRange(\"empower.hit_radius\"", lint, StringComparison.Ordinal);
        }

        [Fact]
        public void Lock02_HitRadiusProperty_OnSpecStateDefinitionAndHost()
        {
            string def = Code("src", "Core/SkillDefV3.cs");
            Assert.Contains("public float HitRadius", def, StringComparison.Ordinal);
            Assert.Contains("new SkillDefFieldMeta(\"empower.hit_radius\"", def, StringComparison.Ordinal);
            Assert.Contains("SkillEmpowerRules.HitRadiusMax", def, StringComparison.Ordinal);

            string rules = Code("src", "Core/SkillEmpowerRules.cs");
            Assert.Equal(2, CountOf(rules, "public readonly float HitRadius;"));   // Spec + State
            Assert.Contains("HitRadius = hitRadius;", rules, StringComparison.Ordinal);
            Assert.Contains("spec.HitRadius", rules, StringComparison.Ordinal);     // OnTrigger 开窗冻结
            Assert.Contains("public const float HitRadiusMax = 8f;", rules, StringComparison.Ordinal);

            string host = Code("src", "CombatPatches.cs");
            Assert.Contains("used.HitRadius", host, StringComparison.Ordinal);
        }

        [Fact]
        public void Lock03_Union_PrimaryFirst_DedupeWiringInHost()
        {
            // 合并适配（melee-qi-s1 × M4）：签名锚改前缀式——合并后 ExecuteAttackPayload 带
            // HitData hit / ref int launchesThisHit 两位（S3 事实入口），全签名锚会失配；
            // 前缀锚与 SkillRingQualityRulesTests 的 M1-b 锁同先例，体内全部行为断言原样保留。
            string src = Code("src", "CombatPatches.cs");
            string body = SourceLockKit.ExtractMethodBody(src,
                "private static void ExecuteAttackPayload(");

            int addTarget = body.IndexOf("s_targets.Add(target);", StringComparison.Ordinal);
            int branch = body.IndexOf("SkillEmpowerTargetRules.IsSplashActive(used.HitRadius)", StringComparison.Ordinal);
            int query = body.IndexOf("SkillTargetProvider.QuerySphereCharacters(", StringComparison.Ordinal);
            int union = body.IndexOf(
                "SkillEmpowerTargetRules.UnionPrimaryFirst(s_targets, sphere.EnemyCharacters, s_union)",
                StringComparison.Ordinal);

            Assert.True(addTarget > 0, "原目标必须先入集合（并集的左侧）");
            Assert.True(branch > addTarget, "半径分支必须在原目标入集合之后");
            Assert.True(query > branch, "球查必须在半径分支之内");
            Assert.True(union > query, "并集必须在球查之后");

            Assert.Contains("payloadTargets = s_targets", body, StringComparison.Ordinal);   // 零半径/球查空回落
            Assert.Contains("payloadTargets = s_union", body, StringComparison.Ordinal);
            Assert.Contains("ExecutePayloads(ctx, payloadTargets,", body, StringComparison.Ordinal);
            Assert.Equal(1, CountOf(body, "QuerySphereCharacters("));
            Assert.Equal(1, CountOf(body, "UnionPrimaryFirst("));

            // 只取敌对（球查 `EnemyCharacters`），绝不把友军/中立/驯服一起送上载荷
            Assert.Contains("sphere.EnemyCharacters", body, StringComparison.Ordinal);
            Assert.DoesNotContain("sphere.Characters", body, StringComparison.Ordinal);
            Assert.DoesNotContain("sphere.FriendlyCharacters", body, StringComparison.Ordinal);
        }

        [Fact]
        public void Lock04_SphereQuery_ReusedSingleSource_StillExcludesTamed()
        {
            string src = Code("src", "CombatPatches.cs");
            // 【弹射链片适配（2026-12-07）】锚点从「全文件恰 1 处球查」改为「本段（载荷目标集合）恰 1 处」：
            // 弹射链新增了**自己那一处**球查（`ExecuteBouncePayloads`，同一个单源 `SkillTargetProvider`，
            // 由 `EmpowerBounceTests.Lock02` 单独锁 1 处 + 只取 `EnemyCharacters`）。本用例原本要防的是
            // 「在 hit_radius 的消费段里另写一份半径判定」——这个意图一字未改，只是把作用域收到本段。
            string execBody = SourceLockKit.ExtractMethodBody(src, "private static void ExecuteAttackPayload(");
            Assert.Equal(1, CountOf(execBody, "SkillTargetProvider.QuerySphereCharacters("));

            // 复用既有选敌单源（不新写第二份半径判定）：球查本体仍按敌/友口径、不把驯服放进 enemies
            string provider = Code("src", "SkillTargetProvider.cs");
            string body = SourceLockKit.ExtractMethodBody(provider,
                "public static SkillTargetSelection QuerySphereCharacters(Player caster, Vector3 center, float radius)");
            Assert.Contains("DdVec3.HorizontalDistance(centerDd, cand.Position) > radius", body, StringComparison.Ordinal);
            Assert.Contains("if (!cand.IsEnemy && !cand.IsFriendlyNonPvp) continue;", body, StringComparison.Ordinal);
            Assert.DoesNotContain("IsTamed", body, StringComparison.Ordinal);
        }

        [Fact]
        public void Lock05_ChargeConsumption_StaysOncePerHitEvent()
        {
            string src = Code("src", "CombatPatches.cs");
            int at = src.IndexOf("public static class PatchCombatEmpowerHit", StringComparison.Ordinal);
            Assert.True(at > 0, "找不到 empower 命中钩子类");
            string patchClass = src.Substring(at);

            string postfix = SourceLockKit.ExtractMethodBody(patchClass,
                "static void Postfix(Character __instance, HitData hit, bool __runOriginal)");
            Assert.Equal(1, CountOf(postfix, "SkillEmpowerRuntime.CollectCarryHits("));   // 唯一扣次入口
            Assert.Equal(1, CountOf(postfix, "ExecuteAttackPayload("));                    // 一命中一次载荷

            string exec = SourceLockKit.ExtractMethodBody(patchClass,
                "private static void ExecuteAttackPayload(");
            Assert.DoesNotContain("TryConsume", exec);
            Assert.DoesNotContain("Remaining", exec);
            Assert.DoesNotContain("CollectCarryHits", exec);   // 多目标不得在载荷侧再扣次
        }

        [Fact]
        public void Lock06_ZeroRadius_KeepsExactLegacyPath()
        {
            string src = Code("src", "CombatPatches.cs");
            string body = SourceLockKit.ExtractMethodBody(src,
                "private static void ExecuteAttackPayload(");

            // 零半径判据只有一处（纯规则），宿主不另写 `radius > 0`
            Assert.Contains("SkillEmpowerTargetRules.IsSplashActive(used.HitRadius)", body, StringComparison.Ordinal);
            Assert.DoesNotContain("HitRadius > 0", body, StringComparison.Ordinal);

            // 缺省集合 = 原目标（逐位旧行为）；球查只在分支内
            Assert.Equal(1, CountOf(body, "IReadOnlyList<Character> payloadTargets = s_targets;"));
        }

        [Fact]
        public void Lock07_RadiusIsStructuralKey_NeverThroughParams()
        {
            string host = Code("src", "CombatPatches.cs");
            string body = SourceLockKit.ExtractMethodBody(host,
                "private static void ExecuteAttackPayload(");
            Assert.DoesNotContain("DeliveryParams", body);
            Assert.DoesNotContain("Params[", body);

            // 载荷域的同名键是**另一条链**（投射物命中判定球），两者从不共用字典
            string extras = Code("src", "Core/SkillProjectileExtras.cs");
            Assert.Contains("public const string KeyHitRadius = \"hit_radius\";", extras, StringComparison.Ordinal);
        }

        [Fact]
        public void Lock08_TargetRules_ArePureCore_NoUnityNoCatch()
        {
            string rules = Code("src", "Core/SkillEmpowerTargetRules.cs");
            Assert.DoesNotContain("UnityEngine", rules);
            Assert.DoesNotContain("Mathf.", rules);
            Assert.DoesNotContain("MonoBehaviour", rules);
            Assert.DoesNotContain("catch", rules);
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private sealed class AlwaysEqual
        {
            public override bool Equals(object obj) { return obj is AlwaysEqual; }
            public override int GetHashCode() { return 1; }
        }

        /// <summary>主计划单例（Arm 只存引用；断言用 Same 验证快照语义）。</summary>
        private static SkillPrimitivePlan s_plan;

        private static SkillPrimitivePlan TestPlan()
        {
            if (s_plan != null) return s_plan;
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_M4_PLAN",
                WuhunId = "W01",
                School = "强攻",
                Name = "M4 夹具",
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
                AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage }
            };
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "夹具计划编译失败：" + error);
            s_plan = plan;
            return s_plan;
        }

        private static SkillDefV3 EmpowerJsonDef(float radius)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_M4_JSON",
                WuhunId = "W01",
                School = "强攻",
                Name = "半径序列化夹具",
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
                HitRadius = radius,
                AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage }
            };
            return def;
        }

        private static SkillDefV3 LintDef(SkillDelivery delivery, float radius)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_M4_LINT",
                WuhunId = "W01",
                School = "强攻",
                Name = "半径 lint 夹具",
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
                HitRadius = radius,
                AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage }
            };
            return def;
        }

        /// <summary>现网 505 行基线定义（CSV → V2 行 → V3 定义）：零 empower ⇒ 半径恒 0 的证据面。</summary>
        private static List<SkillDefV3> LoadBaselineDefs([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            string root = Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
            string full = Path.Combine(root, "data", "active_skill_defs.csv");
            Assert.True(File.Exists(full), "找不到基线表：" + full);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(full));

            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(text, "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            var defs = new List<SkillDefV3>(rows.Count);
            for (int i = 0; i < rows.Count; i++) defs.Add(SkillDefV3Migrator.FromActiveRowV2(rows[i]));
            return defs;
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

        /// <summary>读仓库源码并剥注释（注释里出现同名串会假绿/假红）。</summary>
        private static string Code(string folder, string file, [CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            string root = Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
            string full = Path.Combine(root, folder, file);
            Assert.True(File.Exists(full), "找不到源码：" + full);
            return SourceLockKit.StripComments(File.ReadAllText(full));
        }
    }
}
