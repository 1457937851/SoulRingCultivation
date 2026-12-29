using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// W2b-7 / B9：`lifetime: whileChanneling` —— 实体存续绑施法者引导窗口。
    ///
    /// 锁六件事：
    ///   ① 解析：`lifetime` 值域 = 数值秒 | whileChanneling（**数字串优先、逐位不变**；token 时 Lifetime 恒 0）；
    ///   ② 键族：lifetime 离开数值集、进「数值或枚举」族（四口径互斥不破；语法层非法 token 红）；
    ///   ③ 消费形态：projectile + persistent_zone + dash_move:portal 三形态（其余形态仍不消费）；
    ///   ④ 纯规则真值表：绑窗口 × 有/无引导 × 引导结束 → 存续/到期；无引导回落缺省（**不永生**）；
    ///   ⑤ 接线源码锁：三形态各自「生成时定上限 + 每帧轮询同一判据」，且只认 `SkillProjectiles.IsCharging`
    ///      这**一条**既有单源（禁第二份「是否在引导」判定）；
    ///   ⑥ 边界：召唤物存续走 payload duration，不读本键（本波明确不接）。
    ///
    /// 过渡态已于 W2b-8a 销账：Entries 的 `lifetime_while_channeling`=None 条目已移除（运行时已实装、
    /// 且它不是独立 schema 字段 ⇒ 无可标表面）；lint 补上了「数值或枚举」分支 —— 词表外值出
    /// `lifetime_value_invalid` 红（在 SkillDefV3Lint.CheckParamValues），非弹道形态的数值 lifetime 出
    /// `lifetime_numeric_ignored` 黄（另见 SkillDefV3LintW2b8aTests）。
    /// </summary>
    public sealed class SkillEntityLifetimeTests
    {
        // ============================================================================================
        // ① 解析：token ↔ 数值互斥
        // ============================================================================================

        [Fact]
        public void Parse_WhileChannelingToken_SetsFlagAndZeroesLifetime()
        {
            var e = SkillProjectileExtras.Parse("speed=25;lifetime=whileChanneling");

            Assert.True(e.WhileChanneling, "token 必须置位 WhileChanneling");
            Assert.False(e.IsDefault, "声明了 whileChanneling 就不是缺省态");
            Assert.False(SkillProjectileExtras.Default.WhileChanneling);
            Assert.True(SkillProjectileExtras.Default.IsDefault);
        }

        [Theory]
        [InlineData("lifetime=whileChanneling")]
        [InlineData("lifetime= whileChanneling ")]
        [InlineData("lifetime=WHILECHANNELING")]
        [InlineData("lifetime=WhileChanneling")]
        public void Parse_WhileChannelingToken_IsCaseAndWhitespaceTolerant(string raw)
        {
            Assert.True(SkillProjectileExtras.Parse(raw).WhileChanneling, raw);
        }

        [Theory]
        [InlineData("lifetime=0")]
        [InlineData("lifetime=0.5")]
        [InlineData("lifetime=4")]
        [InlineData("lifetime=30")]
        [InlineData("lifetime=999")]
        [InlineData("lifetime=-4")]
        public void Parse_NumericLifetime_IsNoLongerConsumed(string raw)
        {
            // 退役批 R3a：数值 `lifetime` 路径已删 ⇒ 写数字既不是 token、也不再落任何字段。
            var e = SkillProjectileExtras.Parse(raw);

            Assert.False(e.WhileChanneling, "数字串绝不能被当成 whileChanneling");
            Assert.True(e.IsDefault, raw + " 数值 lifetime 不再让整包离开缺省态");
        }

        [Fact]
        public void Parse_MissingLifetime_StaysDefault()
        {
            Assert.False(SkillProjectileExtras.Parse("speed=25").WhileChanneling);
            Assert.False(SkillProjectileExtras.Parse("lifetime=0").WhileChanneling);
            Assert.False(SkillProjectileExtras.Parse("").WhileChanneling);
            Assert.False(SkillProjectileExtras.Parse(null).WhileChanneling);
            Assert.True(SkillProjectileExtras.Parse("speed=25").IsDefault);
        }

        [Theory]
        [InlineData("lifetime=abc")]
        [InlineData("lifetime=whileChannelingg")]
        [InlineData("lifetime=numeric")]
        [InlineData("lifetime=while_channeling")]
        public void Parse_GarbageLifetime_FallsToUnset_NotToWhileChanneling_AndNeverNaNs(string raw)
        {
            var e = SkillProjectileExtras.Parse(raw);

            // 容错：词表外值一律按「未设」处理（0/false），不崩、不 NaN、不误判成绑引导；
            // 报红归语法层与 lint（值域单源 TryParseEnumParamValue），运行期不承担裁决。
            Assert.False(e.WhileChanneling, raw);
            Assert.True(e.IsDefault, raw + " 词表外 lifetime 不应让整包离开缺省态");
        }

        [Fact]
        public void Parse_WhileChannelingDoesNotSwallowOtherKeys_AndSurvivesEmptyValueNeighbours()
        {
            // 容错扫描同源：`prefab=` 这类空值键不得让整串作废（07 refine#4 P0 的既有契约）
            var e = SkillProjectileExtras.Parse("speed=25;prefab=;lifetime=whileChanneling;spawn_height=9.8");

            Assert.True(e.WhileChanneling);
            Assert.True(e.SpawnHeight > 9.7f && e.SpawnHeight < 9.9f, "同串其它键必须照常生效");
        }

        [Fact]
        public void Parse_LightweightEntry_MatchesFullParse()
        {
            // zone/portal 只问「有没有声明 token」，走轻量入口；两者必须与整包解析同源同结论
            string[] cases =
            {
                "lifetime=whileChanneling",
                "speed=25;lifetime=whileChanneling;radius=3",
                "prefab=;lifetime= whileChanneling ",
                "lifetime=4",
                "lifetime=abc",
                "speed=25",
                "",
            };
            foreach (string raw in cases)
            {
                Assert.True(SkillProjectileExtras.DeclaresWhileChannelingLifetime(raw)
                            == SkillProjectileExtras.Parse(raw).WhileChanneling, "轻量入口与整包解析不一致：" + raw);
            }
            Assert.False(SkillProjectileExtras.DeclaresWhileChannelingLifetime(null));
            Assert.False(SkillProjectileExtras.DeclaresWhileChannelingLifetime("  "));
        }

        [Fact]
        public void JsonRoundTrip_KeepsWhileChannelingToken()
        {
            var def = DefWithLifetime("whileChanneling");
            string json = SkillDefV3Json.Serialize(def);

            Assert.Contains("whileChanneling", json);

            SkillDefV3 back;
            string error;
            bool ok = SkillDefV3Json.TryDeserialize(json, out back, out error);
            Assert.True(ok, "deserialize failed: [" + error + "] json=" + json);
            Assert.Equal("whileChanneling", back.DeliveryParams["lifetime"]);
            Assert.True(SkillProjectileExtras.Parse("lifetime=" + back.DeliveryParams["lifetime"]).WhileChanneling);
        }

        [Fact]
        public void DefWithWhileChannelingLifetime_CompilesForAllThreeShapes()
        {
            // 【字段齐备 ≠ 定义可入池】的同族锁：三种形态带 token 的定义必须真的能编译成计划，
            // 而不是只过了语法层就在降型/计划构建阶段被劈掉。
            SkillPrimitivePlan plan;
            string error;

            Assert.True(SkillDefV3Migrator.TryCompile(DefWithLifetime("whileChanneling"), out plan, out error), error);
            Assert.Equal(SkillDelivery.Projectile, plan.Delivery.Kind);
            Assert.Contains("lifetime=whileChanneling", plan.Delivery.RawParams);
            Assert.True(SkillProjectileExtras.Parse(plan.Delivery.RawParams).WhileChanneling);

            var zone = DefWithLifetime("whileChanneling");
            zone.Delivery = SkillDelivery.PersistentZone;
            zone.DeliveryParams.Remove("speed");
            zone.DeliveryParams["duration"] = "8";
            Assert.True(SkillDefV3Migrator.TryCompile(zone, out plan, out error), error);
            Assert.Equal(SkillDelivery.PersistentZone, plan.Delivery.Kind);
            Assert.True(SkillProjectileExtras.DeclaresWhileChannelingLifetime(plan.Delivery.RawParams));

            var portal = DefWithLifetime("whileChanneling");
            portal.Delivery = SkillDelivery.DashMove;
            portal.DeliveryParams.Remove("speed");
            portal.DeliveryParams["distance"] = "12";
            Assert.True(SkillDefV3Migrator.TryCompile(portal, out plan, out error), error);
            Assert.Equal(SkillDelivery.DashMove, plan.Delivery.Kind);
            Assert.True(SkillProjectileExtras.DeclaresWhileChannelingLifetime(plan.Delivery.RawParams));

            // 数值路径同样能编译（基线零变化）
            // 退役批 R3a：数值 lifetime 运行期已零消费（编译仍通过，键被忽略）。
            Assert.True(SkillDefV3Migrator.TryCompile(DefWithLifetime("6"), out plan, out error), error);
            Assert.False(SkillProjectileExtras.Parse(plan.Delivery.RawParams).WhileChanneling);
        }

        // ============================================================================================
        // ② 键族：离开数值集，进「数值或枚举」族（四口径互斥不破）
        // ============================================================================================

        [Fact]
        public void Lifetime_LeavesNumericFamily_JoinsEnumFamily()
        {
            Assert.False(SkillParamRules.IsNumericParamKey("lifetime"), "lifetime 已收枚举 token，不能再是数值键");
            Assert.True(SkillParamRules.IsEnumParamKey("lifetime"), "lifetime 归「数值或枚举」族（IsEnumParamKey）");
            Assert.False(SkillParamRules.IsFlagParamKey("lifetime"));
            Assert.False(SkillParamRules.IsSymbolicDeliveryKey("lifetime"));
            Assert.Empty(SkillParamRules.SelfCheck());   // 四口径互斥自检不因换族而破
        }

        [Fact]
        public void EnumParamValue_Lifetime_AcceptsNumbersAndToken_RejectsEverythingElse()
        {
            string allowed;
            Assert.True(SkillParamRules.TryParseEnumParamValue("lifetime", "12.5", out allowed));
            Assert.True(SkillParamRules.TryParseEnumParamValue("lifetime", "-4", out allowed));
            Assert.True(SkillParamRules.TryParseEnumParamValue("lifetime", "whileChanneling", out allowed));
            Assert.Contains("whileChanneling", allowed);

            // N2（W2b-9a）：允许值文案必须与接受域一致——负值语法层放行、运行时 clamp 到 0，
            // 故文案写「秒数（负值按 0 处理）」；禁再写「非负秒数」（行为上不成立）。
            string negativeAllowed;
            Assert.True(SkillParamRules.TryParseEnumParamValue("lifetime", "-4", out negativeAllowed));
            Assert.Contains("秒数（负值按 0 处理）", negativeAllowed);
            Assert.DoesNotContain("非负秒数", negativeAllowed);

            foreach (string bad in new[] { "abc", "while_channeling", "true", "forever" })
            {
                Assert.False(SkillParamRules.TryParseEnumParamValue("lifetime", bad, out allowed), bad + " 不该被放行");
                Assert.Contains("whileChanneling", allowed);   // 报错文案必须点名合法 token
            }
        }

        [Fact]
        public void SyntaxLayer_AcceptsNumberAndToken_RejectsGarbage()
        {
            SkillParamMap map;
            string error;

            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25;lifetime=whileChanneling", out map, out error), error);
            Assert.Equal("whileChanneling", map.GetRaw("lifetime"));

            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25;lifetime=6", out map, out error), error);
            Assert.Equal("6", map.GetRaw("lifetime"));

            // 旧口径不回退：负数仍是「数字」（语法层放行、运行期 clamp 到 0，与 07 完全一致）
            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25;lifetime=-4", out map, out error), error);

            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25;lifetime=abc", out map, out error), "词表外值必须语法层红");
            Assert.Contains("whileChanneling", error);
        }

        [Fact]
        public void SyntaxLayer_MixedCaseTokenExemptionIsNarrowToOneKey()
        {
            // 驼峰 token 的语法层豁免是**唯一条窄口**（其余键一个不开）
            Assert.True(SkillParamSyntax.AllowsMixedCaseEnumToken("lifetime", "whileChanneling"));
            Assert.True(SkillParamSyntax.AllowsMixedCaseEnumToken("lifetime", "WHILECHANNELING"));
            Assert.False(SkillParamSyntax.AllowsMixedCaseEnumToken("lifetime", "forever"));
            Assert.False(SkillParamSyntax.AllowsMixedCaseEnumToken("speed", "Fast"));
            Assert.False(SkillParamSyntax.AllowsMixedCaseEnumToken("stat", "Attack"));
            Assert.False(SkillParamSyntax.AllowsMixedCaseEnumToken(null, "whileChanneling"));
            Assert.False(SkillParamSyntax.AllowsMixedCaseEnumToken("lifetime", null));
        }

        [Fact]
        public void Lint_ValidTokenAndNumber_AreNotFalselyRed()
        {
            // 合法用法在 lint 侧不许假红（token 若被误当「数值键非数字」就会在这里炸）
            foreach (string value in new[] { "whileChanneling", "6", "-4" })
            {
                var report = SkillDefV3Lint.LintSingle(DefWithLifetime(value));
                Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueNotNumber);
                Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueEmpty);
            }
        }

        // ============================================================================================
        // ③ 消费形态：三形态 vs 其余（决策 B9 = projectile + persistent_zone + dash_move:portal）
        // ============================================================================================

        [Theory]
        [InlineData(SkillDelivery.Projectile, true)]
        [InlineData(SkillDelivery.PersistentZone, true)]
        [InlineData(SkillDelivery.DashMove, true)]
        [InlineData(SkillDelivery.ChainJump, false)]
        [InlineData(SkillDelivery.ChannelHold, false)]
        [InlineData(SkillDelivery.ReactiveWindow, false)]
        public void ConsumptionShape_DomainIsExactlyThreeShapes(SkillDelivery delivery, bool consumed)
        {
            Assert.Equal(consumed, SkillParamRules.IsDeliveryKeyConsumedByShape(delivery, "lifetime"));
        }

        [Fact]
        public void ConsumptionShape_OtherProjectileKeysStayProjectileOnly()
        {
            // 只扩 lifetime 这一个键：07 其余六键仍只在 projectile 有读者
            foreach (string key in new[] { "spawn_height", "fall", "gravity", "homing", "bounce", "hit_radius" })
            {
                Assert.False(SkillParamRules.IsDeliveryKeyConsumedByShape(SkillDelivery.PersistentZone, key), key);
                Assert.True(SkillParamRules.IsDeliveryKeyConsumedByShape(SkillDelivery.Projectile, key), key);
            }
        }

        [Fact]
        public void ConsumptionShape_LabelNamesAllThreeShapes()
        {
            string label = SkillParamRules.DeliveryKeyConsumedShapeLabel("lifetime");
            Assert.False(string.IsNullOrEmpty(label));
            // 文案单源 = SkillForgeFieldLabels：三个形态名以 " / " 连接（判据与
            // IsDeliveryKeyConsumedByShape 同一批形态，这里只锁「三个都出现」与分隔符形状）
            Assert.Equal(3, label.Split('/').Length);
            Assert.Contains(" / ", label);
            // 其余形态根本没有专属文案（共享键才返空串，专属键返对应形态）
            Assert.Equal("", SkillParamRules.DeliveryKeyConsumedShapeLabel("speed"));
        }

        // ============================================================================================
        // ④ 纯规则真值表：绑窗口 × 引导在/不在
        // ============================================================================================

        [Theory]
        [InlineData(true, true, false)]    // 绑了窗口 + 还在引导 → 继续存续
        [InlineData(true, false, true)]    // 绑了窗口 + 引导结束/打断 → 立刻到期
        [InlineData(false, true, false)]   // 没绑（回落缺省）→ 本判据不管它
        [InlineData(false, false, false)]  // 没绑也没引导 → 本判据不管它（照自己 TTL 走）
        public void ExpiredByChannel_TruthTable(bool boundToChannel, bool channelActive, bool expired)
        {
            Assert.Equal(expired, SkillChannelLifetimeRules.ExpiredByChannel(boundToChannel, channelActive));
        }

        [Fact]
        public void BoundSeconds_BoundIsCappedByMaxLifetime()
        {
            Assert.Equal(SkillProjectileExtras.MaxLifetime, SkillChannelLifetimeRules.BoundSeconds(true, 0f, 9f));
            Assert.Equal(SkillProjectileExtras.MaxLifetime, SkillChannelLifetimeRules.BoundSeconds(true, 4f, 9f));
            Assert.True(SkillProjectileExtras.MaxLifetime <= 30f, "保守帽不得放大到 30s 以上（预算同源）");
        }

        [Fact]
        public void BoundSeconds_UnboundKeepsLegacyNumbersBitIdentical()
        {
            // 数值 lifetime 原值直透（旧口径）；0 走形态缺省
            Assert.True(4f == SkillChannelLifetimeRules.BoundSeconds(false, 4f, 9f));
            Assert.True(0.5f == SkillChannelLifetimeRules.BoundSeconds(false, 0.5f, 9f));
            Assert.True(9f == SkillChannelLifetimeRules.BoundSeconds(false, 0f, 9f));
        }

        [Fact]
        public void BoundSeconds_NeverReturnsNonFinite()
        {
            // 防「非有限值直透 ⇒ 永不到期」：NaN/±Infinity 一律回落缺省
            Assert.True(9f == SkillChannelLifetimeRules.BoundSeconds(false, float.NaN, 9f));
            Assert.True(9f == SkillChannelLifetimeRules.BoundSeconds(false, float.PositiveInfinity, 9f));
            Assert.True(9f == SkillChannelLifetimeRules.BoundSeconds(false, float.NegativeInfinity, 9f));
            Assert.True(0f == SkillChannelLifetimeRules.BoundSeconds(false, float.NaN, float.PositiveInfinity));

            float[] probes =
            {
                SkillChannelLifetimeRules.BoundSeconds(true, float.NaN, float.NaN),
                SkillChannelLifetimeRules.BoundSeconds(false, float.PositiveInfinity, 9f),
                SkillChannelLifetimeRules.BoundSeconds(false, 4f, 9f),
            };
            foreach (float v in probes)
            {
                Assert.False(float.IsNaN(v));
                Assert.False(float.IsInfinity(v));
            }
        }

        // ============================================================================================
        // ⑤ 接线源码锁：三形态各「生成定上限 + 每帧轮询」，且只认一条既有单源
        // ============================================================================================

        [Fact]
        public void Wiring_Projectile_BindsAtSpawnAndPollsChannel()
        {
            string src = ReadSource("src", "SkillPrimitiveComponents.cs");
            int projAt = src.IndexOf("class DdPrimitiveProjectile", StringComparison.Ordinal);
            Assert.True(projAt > 0, "找不到 DdPrimitiveProjectile");

            string configure = SourceLockKit.ExtractMethodBody(src, "private void Configure(", projAt);
            // 生成瞬间快照：token 且此刻真有引导（无引导 ⇒ 回落旧缺省，绝不永生）
            Assert.Contains("_whileChanneling = e.WhileChanneling && SkillProjectiles.IsCharging;", configure);
            Assert.Contains("SkillChannelLifetimeRules.BoundSeconds(", configure);
            // 回落缺省 = 07 原表达式（射程/速度 + 0.35s），位级不变
            Assert.Contains("(_maxDistance / _speed) + 0.35f", configure);
            Assert.Contains("_expireAt = Time.time + lifeSeconds;", configure);
            Assert.DoesNotContain("e.Lifetime > 0f ? e.Lifetime", configure);   // 旧三元已收口到 Core 单源

            string update = UpdateBodyOf(src, projAt);
            Assert.Contains("SkillChannelLifetimeRules.ExpiredByChannel(_whileChanneling, SkillProjectiles.IsCharging)", update);
        }

        [Fact]
        public void Wiring_PersistentZone_ReadsTokenAndPollsChannel()
        {
            string src = ReadSource("src", "SkillPrimitiveComponents.cs");
            int zoneAt = src.IndexOf("class DdPersistentZone", StringComparison.Ordinal);
            Assert.True(zoneAt > 0, "找不到 DdPersistentZone");

            string spawn = SourceLockKit.ExtractMethodBody(src, "public static void Spawn(SkillExecutionContext ctx)", zoneAt);
            // 只认 token；生成瞬间无引导 ⇒ 回落 duration（zone 的时长键一直是 duration）
            Assert.Contains("SkillProjectileExtras.DeclaresWhileChannelingLifetime(d.RawParams)", spawn);
            Assert.Contains("&& SkillProjectiles.IsCharging;", spawn);

            string init = SourceLockKit.ExtractMethodBody(src, "private void Init(", zoneAt);
            Assert.Contains("_whileChanneling = whileChanneling;", init);
            // 片 4c-1（A7）：有限时长仍走 BoundSeconds（逐字不动）；duration=0 走 +∞ 哨兵（唯一落点）
            Assert.Contains("_expireAt = duration == 0f && !_whileChanneling", init);
            Assert.Contains("? float.PositiveInfinity", init);
            Assert.Contains(": now + SkillChannelLifetimeRules.BoundSeconds(_whileChanneling, 0f, duration);", init);

            string update = UpdateBodyOf(src, zoneAt);
            Assert.Contains("SkillChannelLifetimeRules.ExpiredByChannel(_whileChanneling, SkillProjectiles.IsCharging)", update);
        }

        [Fact]
        public void Wiring_Portal_ReadsTokenAtSpawnAndPrunesOnChannelEnd()
        {
            string src = ReadSource("src", "TraversalRuntime.cs");

            string exec = SourceLockKit.ExtractMethodBody(src, "private static bool ExecutePortal(SkillExecutionContext ctx)");
            Assert.Contains("SkillProjectileExtras.DeclaresWhileChannelingLifetime(ctx.Plan.Delivery.RawParams)", exec);
            Assert.Contains("&& SkillProjectiles.IsCharging;", exec);
            Assert.Contains("ctx.Element, whileChanneling)", exec);   // 传进 CreatePortal，不在执行口自己算 TTL

            string create = SourceLockKit.ExtractMethodBody(src, "private static DdPortal CreatePortal(");
            Assert.Contains("SkillChannelLifetimeRules.BoundSeconds(whileChanneling, 0f, plan.LifetimeSeconds)", create);
            Assert.Contains("WhileChanneling = whileChanneling", create);

            string prune = SourceLockKit.ExtractMethodBody(src, "private static void PrunePortals(float now)");
            Assert.Contains("SkillChannelLifetimeRules.ExpiredByChannel(p.WhileChanneling, SkillProjectiles.IsCharging)", prune);

            int portalAt = src.IndexOf("class DdPortal", StringComparison.Ordinal);
            Assert.True(portalAt > 0, "找不到 DdPortal");
            string portalClass = src.Substring(portalAt);
            Assert.Contains("public bool WhileChanneling;", portalClass);
        }

        [Fact]
        public void Wiring_ChannelPredicateHasExactlyOneSource()
        {
            // 「是否在引导」只有 SkillProjectiles.IsCharging 一条单源：实体侧不许自己读 s_channel / 另建判据
            foreach (string file in new[] { "SkillPrimitiveComponents.cs", "TraversalRuntime.cs" })
            {
                string src = ReadSource("src", file);
                Assert.DoesNotContain("s_channel", src);
                Assert.DoesNotContain("IsRooting", src);   // 别拿「锁移动」当「在引导」
            }

            string accessor = ReadSource("src", "SkillProjectiles.cs");
            Assert.Contains("public static bool IsCharging { get { return s_channel != null; } }", accessor);
        }

        // ============================================================================================
        // ⑥ 边界：召唤物不读 delivery lifetime（走 payload duration 域）
        // ============================================================================================

        [Fact]
        public void Boundary_SummonLifetimeStaysInPayloadDurationDomain()
        {
            string entityParams = ReadSource("src", "Core", "SkillEntityParams.cs");
            Assert.DoesNotContain("WhileChanneling", entityParams);
            Assert.DoesNotContain("whileChanneling", entityParams);
            // 召唤物存续的唯一口径仍在 EffectiveLifetime（本片不碰）
            Assert.Contains("EffectiveLifetime", entityParams);

            // 运行期 Extras 解析器只有一个消费者入口（zone/portal 只走轻量 token 入口，不整包解析）
            // **随动记录（2026-12-05 melee-empower-qi S2；S5a 2026-12-17 恢复）**：从 1 变 2 —— 第二处是
            // SpawnLaunched 解析**子计划**的投送参数（与父计划各自一份，都是 `d.RawParams`，同值全缺省）；
            // R3b-2b 曾删到 1，S5a 恢复 launch_projectile 运行期后回到 2。出现第三处就要重新审视这条锁。
            // zone/portal 不得整包解析的原本语义不变。
            string components = ReadSource("src", "SkillPrimitiveComponents.cs");
            Assert.Equal(2, CountOccurrences(components, "SkillProjectileExtras.Parse("));
        }

        // ============================================================================================
        // ⑦ 片 4c-1（A7）：duration=0 ⇒ 无限存续（+∞ 哨兵）
        // ============================================================================================

        [Fact]
        public void A7_InfiniteSentinel_NeverAutoExpires_OwnerDeathStillDespawns()
        {
            // 无限域的语义就是「+∞ 哨兵」，所以这里直接拿 Core 单源判据吃 +∞（哨兵入账本/探针后的真实输入）。
            // ① 永不自动到期：从 0 秒到约 317 年都不过期
            foreach (float now in new[] { 0f, 1f, 3600f, 1e6f, 1e9f })
            {
                Assert.False(DdEntityLifecycleRules.ShouldDespawn(now, float.PositiveInfinity, false),
                    "duration=0 域在 now=" + now + " 被自动到期了（哨兵失效）");
            }
            // ② owner 死亡通道仍在（无限存续不等于免死）
            Assert.True(DdEntityLifecycleRules.ShouldDespawn(1e6f, float.PositiveInfinity, true));
            // ③ 有限域旧口径一字不动（0.5s 地板域、whileChanneling 保守帽域仍按时刻到期）
            Assert.True(DdEntityLifecycleRules.ShouldDespawn(10f, 0.5f, false));
            Assert.True(DdEntityLifecycleRules.ShouldDespawn(31f, SkillProjectileExtras.MaxLifetime, false));
            // ④ 时钟脏（NaN）仍不销毁（旧口径）
            Assert.False(DdEntityLifecycleRules.ShouldDespawn(float.NaN, float.PositiveInfinity, false));
        }

        [Fact]
        public void A7_InfiniteExpireAt_SurvivesLedgerPruneAndProbeFormatting()
        {
            // 领域/实体两本账共用的容器（FieldSlotRegistry）对 +∞ 容忍：Prune 永不剪掉，探针也不吐脏字
            var registry = new FieldSlotRegistry<object>();
            registry.Register(new object(), float.PositiveInfinity);
            registry.Register(new object(), 5f);
            Assert.Equal(2, registry.Count);

            registry.Prune(1e6f, null);
            Assert.Equal(1, registry.Count);     // 有限项被剪，+∞ 项保活
            Assert.Equal("none", ProbeFormatRules.ExpireIn(float.PositiveInfinity, 1e6f));

            // 二次操作裁决：+∞ 永不当「已过期」（Recall/Detonate/Relocate 三操作在 09 片接回）
            var record = new DdEntityRecord
            {
                OwnerUid = 7L,
                Seq = 1,
                SkillId = "CUST_W3C1_INF",
                Kind = DdEntityKind.Zone,
                SpawnAt = 0f,
                ExpireAt = float.PositiveInfinity,
                Ops = DdEntityOpMask.Detonate | DdEntityOpMask.Recall
            };
            Assert.NotEqual(DdEntityOpVerdict.Expired,
                DdEntityOpRules.Evaluate(record, 7L, "CUST_W3C1_INF", DdEntityOp.Recall, 1e6f, 1f, true));
            Assert.Equal(DdEntityOpVerdict.Allowed,
                DdEntityOpRules.Evaluate(record, 7L, "CUST_W3C1_INF", DdEntityOp.Recall, 1e6f, 1f, true));
        }

        [Fact]
        public void A7_BuiltinDurationZeroZones_CompileToZeroDuration_AndAreExactlyEighteen()
        {
            // 「14 条 duration=0 域保活」链路实证：随包 v4 库 → 适配器 → 编译 → Delivery.Duration == 0
            // （D21 生命诀 B 方案：W01_A09b / W19_A09b / W02_A08a / W20_A08a 四条改 duration=10，18→14）
            // （荆棘领域改开关型 2026-12-21：W12_A09a max_duration=0 ⇒ 14→15）
            // （Spawn 层把「严格 0」原样传给 Init 的 +∞ 哨兵分支；值在这里断死，防有人偷偷钳成 0.5）。
            Assert.True(ForgeToV3Adapter.TryAdaptLibrary(ReadSource("data", "skill_baseline_v4.json"),
                out System.Collections.Generic.List<SkillDefV3> defs, out string error), error);

            var zeroDuration = new System.Collections.Generic.List<string>();
            foreach (SkillDefV3 def in defs)
            {
                if (def == null || def.Delivery != SkillDelivery.PersistentZone) continue;
                SkillPrimitivePlan plan;
                string compileError;
                Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out compileError),
                    def.SkillId + " 编译失败：" + compileError);
                Assert.NotNull(plan.Delivery);
                if (plan.Delivery.Duration != 0f) continue;
                zeroDuration.Add(def.SkillId);
            }

            zeroDuration.Sort(StringComparer.Ordinal);
            Assert.Equal(
                new[]
                {
                    "W03_A02a", "W03_A06a", "W03_A07a", "W04_A02a",
                    "W04_A04a", "W04_A09a", "W04_A09c", "W05_A02a", "W05_A09a", "W05_A09c",
                    "W12_A09a", "W16_A08a", "W21_A02a", "W21_A06a", "W21_A07a"
                }, zeroDuration);
        }

        [Fact]
        public void A7_SpawnKeepsZeroDistinctFromNegative_AndSentinelStaysOutOfBoundSeconds()
        {
            string src = ReadSource("src", "SkillPrimitiveComponents.cs");
            int zoneAt = src.IndexOf("class DdPersistentZone", StringComparison.Ordinal);
            string spawn = SourceLockKit.ExtractMethodBody(src, "public static void Spawn(SkillExecutionContext ctx)", zoneAt);
            // 严格 0 原样透传；负值/极小值仍吃 0.5s 地板（旧防护不动）
            Assert.Contains("float duration = d.Duration == 0f ? 0f : Mathf.Max(0.5f, d.Duration);", spawn);

            string init = SourceLockKit.ExtractMethodBody(src, "private void Init(", zoneAt);
            // 哨兵只在三元里落，绝不当 BoundSeconds 的入参（有限契约不能被 +∞ 污染）
            Assert.DoesNotContain("BoundSeconds(_whileChanneling, 0f, float.PositiveInfinity)", init);
            Assert.Equal(1, CountOccurrences(init, "float.PositiveInfinity"));
        }

        // --------------------------------------------------------------------------------------------
        // 助手
        // --------------------------------------------------------------------------------------------

        private static SkillDefV3 DefWithLifetime(string lifetimeValue)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_W2B7_LIFETIME",
                WuhunId = "W01",
                Name = "引导存续",
                School = "强攻",
                Enabled = true,
                DefVersion = 3,
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Projectile,
            };
            def.TargetParams["radius"] = "5";
            def.DeliveryParams["speed"] = "25";
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            if (lifetimeValue != null) def.DeliveryParams["lifetime"] = lifetimeValue;
            return def;
        }

        /// <summary>取某类区域内第一份 `void Update()` 方法体（同类文件里 Update 有多份，必须按类起点定位）。</summary>
        private static string UpdateBodyOf(string source, int classStart)
        {
            int at = source.IndexOf("void Update()", classStart, StringComparison.Ordinal);
            Assert.True(at > 0, "找不到 Update");
            return SourceLockKit.ExtractMethodBody(source, "void Update()", classStart);
        }

        private static int CountOccurrences(string text, string needle)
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

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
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
