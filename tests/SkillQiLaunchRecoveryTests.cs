using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// S5a（2026-12-17）：恢复 `launch_projectile` 运行期整簇 + 工坊 empower×projectile 写侧后的**新行为锁**。
    ///
    /// 锁三层：
    ///   ① 回归面（老代码取回后必须成真的行为）：4 条内置剑气技能的载荷计划编译出「载体 + 子伤害计划」；
    ///      auto 方向解析走动作映射表；赋能窗口语义（时间型不扣次 / 次数型扣次 / either 先到期为准）；
    ///   ② 源码接线（宿主层 Unity 跑不了 xUnit，只能锁形状）：执行器分支、运行期单入口、月牙造型判定、
    ///      子计划换 Plan、贴脸硬闸、工坊写侧逆合成/逆分解；
    ///   ③ 负锁：swing_launch 仍封存（枚举 9 值、无 dd_swinglaunch/dd_attackfact 注册、18 个 swing 文案键
    ///      不复活、退役禁令表仍 15 条）；四表/v4/v3/冻结件 md5 红线不变。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillQiLaunchRecoveryTests
    {
        // ============================================================================================
        // ① 回归面：4 条内置剑气技能 ⇒ 载体 + 子伤害计划（规则层）
        // ============================================================================================

        [Fact]
        public void BuiltinFourCrescentSkills_CompileCarrierAndLaunchChildDamagePlan()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            Assert.Equal(1562, defs.Count);

            string[] ids = { "W01_A01a", "W01_A01b", "W19_A01a", "W19_A01b" };
            foreach (string id in ids)
            {
                SkillDefV3 def = FindDef(defs, id);
                Assert.NotNull(def);
                Assert.Equal(SkillDelivery.Empower, def.Delivery);
                Assert.NotNull(def.Empower);
                Assert.NotNull(def.Empower.AttackPayload);
                Assert.Equal(SkillPayloadKind.LaunchProjectile, def.Empower.AttackPayload.Kind);
                Assert.Equal(SkillLaunchParams.DirectionAuto,
                    def.Empower.AttackPayload.Params[SkillLaunchParams.DirectionKey]);

                SkillEmpowerPayloadRegistry.Clear();
                var diagnostics = new List<string>();
                int applied = SkillEmpowerPayloadRegistry.Register(new[] { def }, diagnostics);
                Assert.True(applied == 1, id + " 赋能载荷旁表注册失败：" + string.Join(" | ", diagnostics));
                Assert.Equal(1, SkillEmpowerPayloadRegistry.Count);
                Assert.Equal(1, SkillEmpowerPayloadRegistry.LaunchChildCount);

                SkillPrimitivePlan carrier = SkillEmpowerPayloadRegistry.PlanOf(id);
                Assert.NotNull(carrier);
                Assert.Single(carrier.Payloads);
                Assert.Equal(SkillPayloadKind.LaunchProjectile, carrier.Payloads[0].Kind);

                // 子伤害计划 = 弹体命中时真正执行的那份（单 Damage 块）⇒ 剑气命中会结算伤害而不是空转
                SkillPrimitivePlan child;
                Assert.True(SkillEmpowerPayloadRegistry.TryGetLaunchChild(id, out child), id + " 缺 launch 子伤害计划");
                Assert.NotNull(child);
                Assert.Single(child.Payloads);
                Assert.Equal(SkillPayloadKind.Damage, child.Payloads[0].Kind);
                Assert.Equal(SkillDelivery.Projectile, child.Delivery.Kind);
                Assert.DoesNotContain(child.Payloads, p => p.Kind == SkillPayloadKind.LaunchProjectile);

                SkillLaunchParams launch = SkillLaunchParams.Parse(
                    SkillParamMap.FromDictionary(def.Empower.AttackPayload.Params,
                        RawOf(def.Empower.AttackPayload.Params)));
                Assert.False(launch.Dirty);
                Assert.Equal(SkillLaunchParams.DefaultSpeed, child.Delivery.Speed, 3);
                Assert.Equal(SkillLaunchParams.DefaultDistance, child.Delivery.Distance, 3);
                Assert.Equal(SkillLaunchParams.DefaultRadius, child.Delivery.Radius, 3);
                Assert.True(child.Delivery.Pierce);

                // 伤害参数从 launch 块抄来（缺省：scale=1 / type=slash）
                string rawScale;
                float expectScale = def.Empower.AttackPayload.Params.TryGetValue("scale", out rawScale)
                    ? float.Parse(rawScale, CultureInfo.InvariantCulture)
                    : SkillLaunchPlanRules.DefaultDamageScale;
                Assert.Equal(expectScale, child.Payloads[0].Scale, 3);
                Assert.True(child.Payloads[0].HasDamageType);
                Assert.Equal(SkillDamageType.Slash, child.Payloads[0].DamageType);
            }
            SkillEmpowerPayloadRegistry.Clear();
        }

        [Fact]
        public void AutoDirection_UsesMeleeQiMapRules()
        {
            string source;
            // 标准剑：横斩/横斩/竖劈；中键直刺
            Assert.Equal(SkillQiGeometryRules.CodeH,
                MeleeQiMapRules.ResolveWithCapture("swing_longsword", 3, 0, 0, null, 0f, out source));
            Assert.Equal(MeleeQiMapRules.SourceChainNamed, source);
            Assert.Equal(SkillQiGeometryRules.CodeV,
                MeleeQiMapRules.ResolveWithCapture("swing_longsword", 3, 0, 2, null, 0f, out source));
            Assert.Equal(SkillQiGeometryRules.CodeT,
                MeleeQiMapRules.ResolveWithCapture("sword_secondary", 1, 0, 0, null, 0f, out source));
            // 捕获名（实际播出的 trigger）优先于计数重建；超 1.5s 窗即失效
            Assert.Equal(SkillQiGeometryRules.CodeX,
                MeleeQiMapRules.ResolveWithCapture("dual_knives", 2, 0, 0, "dual_knives_secondary", 0.5f, out source));
            Assert.Equal(MeleeQiMapRules.SourceCapture, source);
            Assert.Equal(SkillQiGeometryRules.CodeH,
                MeleeQiMapRules.ResolveWithCapture("no_such_weapon", 4, 0, 0, null, 0f, out source));
            Assert.Equal(MeleeQiMapRules.SourceFallback, source);
        }

        [Fact]
        public void EmpowerWindow_EitherType_WhicheverExpiresFirst_BlocksLaunch()
        {
            int owner = 9401;
            SkillEmpowerRuntime.ClearAll();
            // 次数先到：T=5 N=2 ⇒ 两次命中后即便未到 5s 也停止携带（不发剑气）
            var countFirst = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Either,
                WindowTime = 5f,
                WindowCount = 2,
                Repeat = SkillDefRepeatMode.Refresh
            };
            Assert.True(SkillEmpowerRuntime.Arm(owner, "QI_EITHER_COUNT", 1, countFirst,
                TestPlan(), new WeaponFilterSpec(), 100f));
            var carry = new List<SkillEmpowerState>();
            Assert.Equal(1, SkillEmpowerRuntime.CollectCarryHits(owner, 100.5f, SkillEmpowerRules.WeaponSkillSwords, 0, carry));
            Assert.Equal(1, SkillEmpowerRuntime.CollectCarryHits(owner, 101.0f, SkillEmpowerRules.WeaponSkillSwords, 0, carry));
            Assert.Equal(0, SkillEmpowerRuntime.CollectCarryHits(owner, 101.5f, SkillEmpowerRules.WeaponSkillSwords, 0, carry));

            // 时间先到：T=2 N=5 ⇒ 命中一次后到 2.1s 停止携带
            var timeFirst = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Either,
                WindowTime = 2f,
                WindowCount = 5,
                Repeat = SkillDefRepeatMode.Refresh
            };
            Assert.True(SkillEmpowerRuntime.Arm(owner, "QI_EITHER_TIME", 2, timeFirst,
                TestPlan(), new WeaponFilterSpec(), 200f));
            Assert.Equal(1, SkillEmpowerRuntime.CollectCarryHits(owner, 200.5f, SkillEmpowerRules.WeaponSkillSwords, 0, carry));
            Assert.Equal(0, SkillEmpowerRuntime.CollectCarryHits(owner, 202.1f, SkillEmpowerRules.WeaponSkillSwords, 0, carry));
            Assert.Equal(0, SkillEmpowerRuntime.Count);
        }

        // ============================================================================================
        // ② 源码接线锁
        // ============================================================================================

        [Fact]
        public void SourceLock_LaunchRuntimeCluster_IsWiredEndToEnd()
        {
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Contains("case SkillPayloadKind.LaunchProjectile:", executor);
            Assert.Contains("SkillLaunchProjectileRuntime.Execute(ctx, p);", executor);
            Assert.Contains("SkillLaunchProjectileRuntime.ClearCache();", executor);

            string runtime = ReadSource("src", "SkillLaunchProjectileRuntime.cs");
            Assert.Contains("public static int Execute(SkillExecutionContext ctx, PayloadPlan payload)", runtime);
            Assert.Contains("MeleeQiMapRules.IsRangedHitExcluded(ctx.HitWasRanged)", runtime);
            Assert.Contains("SkillQiGeometryRules.ResolveShots(", runtime);
            Assert.Contains("SkillQiGeometryRules.ResolveSweepStart(", runtime);
            Assert.Contains("DdPrimitiveProjectile.SpawnLaunched(", runtime);
            Assert.Contains("SkillEmpowerPayloadRegistry.TryGetLaunchChild(", runtime);
            Assert.Contains("MeleeActionTracker.TryReadLive(", runtime);
            // S5b（2026-12-17）：挥砍触发的 Attack.Stop 钩子已恢复并把本击 Attack 实例放进 ctx ⇒ 实例级入口恢复
            // （缺省 null 的调用点仍走 TryReadLive）。
            Assert.Contains("ctx.AttackInstance != null", runtime);
            Assert.Contains("MeleeActionTracker.TryReadInstance(", runtime);

            string components = ReadSource("src", "SkillPrimitiveComponents.cs");
            Assert.Contains("public static bool SpawnLaunched(", components);
            Assert.Contains("bool isCrescent = shot != null && shot.Crescent;", components);
            Assert.DoesNotContain("bool isCrescent = false;", components);
            Assert.Contains("comp._executePlan = shot.ChildPlan;", components);
            Assert.Contains("_ctx.Plan = _executePlan;", components);
            Assert.Contains("SkillQiGeometryRules.ShouldSkipByMinDistance(", components);

            string empower = ReadSource("src", "Core", "SkillEmpowerRules.cs");
            Assert.Contains("s_launchChildren", empower);
            Assert.Contains("TryGetLaunchChild(", empower);
            Assert.Contains("TryCompileLaunchChildPlan(", empower);
            Assert.Contains("SkillLaunchPlanRules.TryCompileChildPlan(", empower);
            Assert.Contains("empower.AttackPayload.Kind == SkillPayloadKind.LaunchProjectile", empower);

            string hooks = ReadSource("src", "CombatPatches.cs");
            Assert.Contains("class PatchCombatEmpowerHit", hooks);
            Assert.Contains("SkillEmpowerRuntime.CollectCarryHits(", hooks);
            Assert.Contains("ExecuteAttackPayload(", hooks);
            Assert.Contains("LaunchesThisHit = launchesThisHit", hooks);
            Assert.Contains("launchesThisHit = ctx.LaunchesThisHit;", hooks);

            string plugin = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("MeleeActionTracker.Tick();", plugin);
            Assert.Contains("MeleeActionTracker.ResetOnExitWorld();", plugin);
        }

        [Fact]
        public void SourceLock_WorkshopWriteSide_EmpowerProjectile_IsEnabled()
        {
            string map = ReadSource("src", "Core", "ForgePanelLayerMap.cs");
            Assert.Contains("public static bool TryComposeEmpowerLaunch(", map);
            Assert.Contains("public static bool TryDecomposeEmpowerLaunch(", map);
            Assert.Contains("public static string LaunchKeyOfProjectileField(", map);
            Assert.Contains("TryGetEmpowerLaunchPayload(", map);
            Assert.DoesNotContain("launch_projectile 已退役：empower 无 projectile 载体，恒 instant", map);

            string nav = ReadSource("src", "Core", "ForgePanelLayerNav.cs");
            Assert.Contains("public static bool IsEmpowerLaunchCarrier(SkillDefV3 def)", nav);
            Assert.Contains("!IsEmpowerLaunchCarrier(def)", nav);

            string panel = ReadSource("src", "SkillForgePanel.cs");
            Assert.Contains("MetaLaunchHint", panel);
        }

        [Fact]
        public void WorkshopWriteSide_ComposeEmpowerProjectile_CanSaveAndCompiles()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_S5A_COMPOSE",
                WuhunId = "W01",
                School = "强攻",
                Name = "赋能剑气探针",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Empower,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3,
                Empower = new SkillDefEmpowerV3
                {
                    WindowType = SkillDefWindowType.Count,
                    WindowCount = 3,
                    Repeat = SkillDefRepeatMode.Refresh
                }
            };
            var damage = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            damage.Params["scale"] = "1.5";
            damage.Params["type"] = "slash";
            def.Payloads.Add(damage);

            // 写侧：单 damage 块 ⇒ 可选「投射物」并可保存（矩阵/读侧/写侧口径一致）
            Assert.False(ForgePanelLayerNav.IsEmpowerLaunchCarrier(def));
            List<ForgeTriggerDeliveryBlock> blocked;
            Assert.Contains("projectile", ForgePanelLayerNav.AllowedDeliveryKinds(def, out blocked));
            Assert.True(ForgePanelLayerMap.TryWriteDeliveryKind(def, "projectile"));
            Assert.Equal("projectile", ForgePanelLayerMap.ResolveDeliveryKind(def));
            Assert.True(ForgePanelLayerNav.IsEmpowerLaunchCarrier(def));
            Assert.Empty(def.Payloads);
            Assert.NotNull(def.Empower.AttackPayload);
            Assert.Equal(SkillPayloadKind.LaunchProjectile, def.Empower.AttackPayload.Kind);
            Assert.Equal("auto", def.Empower.AttackPayload.Params["direction"]);
            Assert.Equal("1.5", def.Empower.AttackPayload.Params["scale"]);
            Assert.Equal("slash", def.Empower.AttackPayload.Params["type"]);

            // 读侧走 launch 词表（缺省键不落 → 读不到）；写侧对称落 launch params（不落 delivery_params）
            string value;
            Assert.False(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "speed", out value));
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "speed", "30"));
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "hit_radius", "2"));
            Assert.Equal("30", def.Empower.AttackPayload.Params["speed"]);
            Assert.Equal("2", def.Empower.AttackPayload.Params["radius"]);
            Assert.False(def.DeliveryParams.ContainsKey("hit_radius"));
            Assert.False(def.DeliveryParams.ContainsKey("speed"));
            string readBack;
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "speed", out readBack));
            Assert.Equal("30", readBack);

            // 保存门与编译链：lint 可保存 + 旁表注册出「载体 + 子伤害计划」两条
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.True(report.CanSave, "合成后的 empower×projectile 必须可保存");
            Assert.Equal(0, report.RedCount);

            SkillEmpowerPayloadRegistry.Clear();
            var diagnostics = new List<string>();
            Assert.Equal(1, SkillEmpowerPayloadRegistry.Register(new[] { def }, diagnostics));
            Assert.Empty(diagnostics);
            Assert.Equal(1, SkillEmpowerPayloadRegistry.Count);
            Assert.Equal(1, SkillEmpowerPayloadRegistry.LaunchChildCount);
            SkillPrimitivePlan child;
            Assert.True(SkillEmpowerPayloadRegistry.TryGetLaunchChild(def.SkillId, out child));
            Assert.Equal(1.5f, child.Payloads[0].Scale, 3);
            Assert.Equal(30f, child.Delivery.Speed, 3);
            Assert.Equal(2f, child.Delivery.Radius, 3);
            SkillEmpowerPayloadRegistry.Clear();

            // 逆分解回 instant：damage 块回来、载体参数回写 delivery_params
            Assert.True(ForgePanelLayerMap.TryWriteDeliveryKind(def, "instant"));
            Assert.Equal("instant", ForgePanelLayerMap.ResolveDeliveryKind(def));
            Assert.Null(def.Empower.AttackPayload);
            Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.Damage, def.Payloads[0].Kind);
            Assert.Equal("1.5", def.Payloads[0].Params["scale"]);
            Assert.Equal("slash", def.Payloads[0].Params["type"]);
            Assert.Equal("2", def.DeliveryParams["hit_radius"]);
            Assert.Equal("30", def.DeliveryParams["speed"]);
        }

        // ============================================================================================
        // ③ 负锁：swing_launch 仍封存 + 数据红线不动
        // ============================================================================================

        [Fact]
        public void SwingLaunchNegativeLock_StillSealed()
        {
            // 投送词表仍 9 值（S5a 不恢复 swing_launch；multi_hit 已更早退役）
            Assert.Equal(9, SkillV2Enums.DeliveryNames.Count);
            Assert.DoesNotContain("swing_launch", SkillV2Enums.DeliveryNames);
            Assert.Equal(9, Enum.GetValues(typeof(SkillDelivery)).Length);

            // 探针/命令不得复活（S5a 不动 ConsoleCommands）
            string console = ReadSource("src", "ConsoleCommands.cs");
            Assert.DoesNotContain("dd_swinglaunch", console);
            Assert.DoesNotContain("dd_attackfact", console);

            // 18 个 swing 文案键仍封存（旧键清空名单由 LegacyRetireR5bDeadKeySealTests 逐键锁，这里再加词族负锁）
            string loc = ReadSource("src", "Core", "Localization.cs");
            Assert.DoesNotContain("forge_swing_launch_", loc);
            // 禁令表仍 15 条（含 dd_swinglaunch / dd_attackfact 两条 refs；S5a 不动 regression.ps1）
            string regression = ReadSource("dev", "regression.ps1");
            int at = regression.IndexOf("foreach ($deadCmd in @(", StringComparison.Ordinal);
            Assert.True(at > 0, "regression.ps1 退役禁令表缺失");
            int end = regression.IndexOf(")) {", at, StringComparison.Ordinal);
            Assert.True(end > at, "退役禁令表行尾缺失");
            string deadList = regression.Substring(at, end - at);
            Assert.Equal(15, CountOccurrences(deadList, "'dd_"));
            Assert.Contains("'dd_swinglaunch'", deadList);
            Assert.Contains("'dd_attackfact'", deadList);

            // swing 运行期/规则类没跟着复活（S5b 才做）
            Assert.Null(typeof(SkillV2Enums).Assembly.GetType("DouluoDalu.SkillSwingLaunchRules", false));
            Assert.Null(typeof(SkillV2Enums).Assembly.GetType("DouluoDalu.SkillSwingLaunchRuntime", false));
        }

        [Fact]
        public void DataRedlines_Unchanged_Md5Lock()
        {
            // [规格同步 · 2026-12-29 wuhun.csv 删三列] 用户拍板删除写了但没实装的 tri_speed/tri_atkspd/tri_armor（14 列 → 11 列）
            AssertMd5("data/wuhun.csv", "f4978520169fdd988985970b8d7177e8");
            AssertMd5("data/active_skill_defs.csv", "4039f8f5a08e284b00e1c58e97a20c6d");
            AssertMd5("data/passive_skill_defs.csv", "204b94b46ac7ef1d9cc6a97e71d48f16");
            // [规格同步 · 2026-12-22 预设按形状重配] 全主动 vfx_preset 重配 ⇒ 5c8e8faf… → eada3ecc…（被动 504 行未动）。
            // [规格同步 · 2026-12-25 表现表描述同步批] 17 条 v4-only 表现行 effect_text 按 v4 新 display_desc 对齐 ⇒ 2daa154e… → 66cc8fb0…。
            AssertMd5("data/skill_presentation.csv", "0885ab792d75e4f8861fcfc9551b2fa3");
            // D21 生命诀 B（F9，尘批准）：v4 4 条 persistent_zone.duration 0→10 ⇒ v4 字节 a59a481f… → 420af28711c3426cec02932b875043bf
            // D22/F10（万剑归宗蓄力齐放）：v4 2 条 projectile 加 charge_release=true + W01_A02a display_desc 回写
            // ⇒ v4 字节 420af287… → 5946ad5ca4ca1359caa3af0810cd0df4
            // 区域跟随恢复批（zone-follow）：v4 10 条 zone 加 follow_caster="1" + 3 条 auto display_desc 回写
            // ⇒ v4 字节 5946ad5c… → cd36b6aa12f77f9e293aa0a686471d39
            // 荆棘领域改开关型（2026-12-21）：v4 W12_A09a instant→persistent_zone + toggle_origin=1 + timing
            // ⇒ v4 字节 cd36b6aa… → 079f3250ffced450eba0915a340aa02a
            // 区域半径对齐 + 跟随施法者（2026-12-21）：v4 W12_A09a / W16_A08a zone 加 radius=8 + follow_caster="1"
            // ⇒ v4 字节 079f3250… → 3695d3da8f8039d7f0ca287faf9695c8
            // 半径残留清理 + 描述补句（2026-12-21 第 2 轮）：v4 W12_A09a target_params.radius 10→8 + 两条 desc 补句
            // ⇒ v4 字节 3695d3da… → 64495a7e8a701b613ea2ef6e2d22e42c
            // 赋能描述模板按 window_type 分支（2026-12-22）：v4 87 条 auto 赋能行 display_desc 回写新句式
            // ⇒ v4 字节 64495a7e… → 6505b1d67c3bbe1dc86c0d2bbbb1f4bd
            // 自动描述四条登记不修项（2026-12-22）：冲撞措辞/光环半径去重/毒刃 dot 倍率/缺省武器门 ⇒ 5 条 auto 行 display_desc 变
            // ⇒ v4 字节 6505b1d6… → 07c5a637f1f52f1a66ce2de2540f0f8b
            // [规格同步 · 2026-12-22 位移距离全翻倍] 17 条 dash_move distance ×2 + 14 条 desc 距离数字回写
            // ⇒ v4 字节 07c5a637… → 6d5a19690365a929c48d5a91195561c8
            // [规格同步 · 2026-12-22 负分调值] 55 条负分内置技调值 + 44 条 auto 描述回写
            // ⇒ v4 字节 6d5a1969… → **f33c22209a344003c2121765b0ed0369**
            // [规格同步 · 2026-12-22 影袭描述对齐] v4 1 条手写 desc 数字（W06_A01a 3.0 倍→3.75 倍）
            // ⇒ v4 字节 f33c2220… → **9185b14b1133836326c25ac40f4823d7**
            // B19（2026-12-23）手写数字滞后修复：v4 44 条手写 display_desc 按数据真源回写（进度/百分比/倍率/开关口径，见 build-report-b19.md）
            // ⇒ v4 字节 9185b14b… → **ab392321b0ac401d1ad6a14cdae6da7c**（本轮不 bump 版本，发布批单独走）
            // B24（2026-12-26）：damage_taken_pct 自动描述「受伤增幅」→「减伤」（39 条 auto display_desc 回写，v4 同批重生）
            // ⇒ v4 字节 ab392321… → **a21ac85550bd453a8ff24ffc4da26cc0**
            // [规格同步 · 2026-12-24 槽位重排] v4 282 条 slot 改 + 剑心诀 2 条 30→27 秒 + W01_A08b 描述重生成
            // ⇒ v4 字节 a21ac855… → **b58965ee0a5c7fecf4644edaae639c43**
            // [规格同步 · 2026-12-24 槽位重排·第 2 轮 被动保序映射] ⇒ v4 字节 b58965ee… → **9d653ba6c30fe2d9a7652639a57e3e4a**
            // [规格同步 · 2026-12-25 组合拳批] v4 字节 9d653ba6… → **0491d0157b6fe5d9a26f5ba66b6a8a46**
            // [规格同步 · 2026-12-25 W22_P07a 差异化] W22「同食共暖」换属性 hp_regen 9.902 → stamina_regen 10.593（换属性不换分，P2 累进反解）＋ display_desc 改写
            // ⇒ v4 字节 0491d015… → **cf52122b67dcd306b4c2e7c83af5dd84**
            // [规格同步 · 2026-12-25 条件型被动扩充批] v4 新增 480 条 v4-only 条件被动 + 9 处旧同档同键修补
            // ⇒ v4 md5 cf52122b… → **a19e7eb9fbacbaf878387ddca9e1ffda**
            // [规格同步 · 2026-12-26 击杀节奏重设] v4 507 条主动 cd/cost_spirit 回填 + damage scale 重设 ⇒ 6eaa89a9… → 68997649…
            AssertMd5("data/skill_baseline_v4.json", "8da4e6d113695cf96b633d61cfabaa26");
            // D21 生命诀 B（F9，尘批准）：v3 源 4 条 toggle.max_duration 0→10 ⇒ 源字节 faeb91be… → ff94664348cb71a035676cdb537ea609
            // D22/F10：v3 源 2 条加 charge_release="1" + W01 描述回写 ⇒ ff946643… → 84d4f7cbc8a5144bfa379156b9a55473
            // 区域跟随恢复批（zone-follow）：v3 源 10 条加 follow_caster="1" + 3 条 desc 回写 ⇒ v3 字节 → 9b10266700483ce8c9ebbcfeb0646b28
            // 荆棘领域改开关型（2026-12-21）：v3 源 W12_A09a 加 toggle 块 + desc 尾句改开关说法
            // ⇒ v3 字节 9b102667… → 010793174d5be38e9faf948347052394
            // 区域半径对齐 + 跟随施法者（2026-12-21）：v3 源 W12_A09a / W16_A08a delivery_params 加 radius="8" + follow_caster="1"
            // ⇒ v3 字节 01079317… → 7ce2ee61c5e316b718d4aca66114a9f4
            // 半径残留清理 + 描述补句（2026-12-21 第 2 轮）：v3 源 W12_A09a target_params.radius 10→8 + 两条 desc 补句
            // ⇒ v3 字节 7ce2ee61… → c53986e54241a746d4dd866438b2eeb8
            // 赋能描述模板按 window_type 分支（2026-12-22）：v3 源 87 条 auto 赋能行 display_desc 同步回写
            // ⇒ v3 字节 c53986e5… → c681cd2549309420abde160760c526b1
            // 自动描述四条登记不修项（2026-12-22）：冲撞措辞/光环半径去重/毒刃 dot 倍率/缺省武器门 ⇒ 5 条 auto 行 display_desc 变
            // ⇒ v3 字节 c681cd25… → b1265b01e2c56c26df411dd135750bc7
            // [规格同步 · 2026-12-22 位移距离全翻倍] v3 源 17 条 dash_move distance ×2 + 14 条 desc 距离数字回写
            // ⇒ v3 字节 b1265b01… → 26e4bf4bfdd6aa867d3b63c038b4d50b
            // [规格同步 · 2026-12-22 负分调值] v3 源 55 条调值 + 44 条 auto 描述回写
            // ⇒ v3 字节 26e4bf4b… → **b8cd7f2e77e3ce0f5e22b2473a4dbb16**
            // [规格同步 · 2026-12-22 影袭描述对齐] v3 源 1 条手写 desc 数字（W06_A01a 3.0 倍→3.75 倍）
            // ⇒ v3 字节 b8cd7f2e… → **3a1ddeb564a9265f2588f8f59d4a1eb5**
            // B19：v3 源同批 44 条手写 display_desc 回写 ⇒ v3 字节 3a1ddeb5… → **f177af84d7ca168a1a8a5a00b780f48c**
            // B24：v3 源 39 条 auto display_desc「受伤增幅」→「减伤」⇒ v3 字节 f177af84… → **61239307eb27a52ac1a84398a62692b7**
            // [规格同步 · 2026-12-24 槽位重排] v3 源同上 ⇒ v3 字节 61239307… → **892593ccb2e2f22be8eec59aea264df4**
            // [规格同步 · 2026-12-24 槽位重排·第 2 轮 被动保序映射] ⇒ v3 字节 892593cc… → **76cf2c3aaa48fad785b309756d7bc8fa**
            // [规格同步 · 2026-12-25 组合拳批] v3 源字节 76cf2c3a… → **2b6ace52d2f02899d234fc3dd127b4e2**
            // [规格同步 · 2026-12-25 W22_P07a 差异化] v3 源 W22_P07a hp_regen 9.902 → stamina_regen 10.593 ＋ desc 回写
            // ⇒ v3 源字节 2b6ace52… → **d96d64fe8399e6b1c5355abb02c95d14**（冻结件 da5f5dc8… 仍未动）
            // [规格同步 · 2026-12-25 条件型被动扩充批] v3 源追加 480 条新被动 + 9 处旧同档同键修补
            // ⇒ v3 源字节 d96d64fe… → **fb21b1b184343caedfde18e918340357**（冻结件 da5f5dc8… 仍未动）
            // [规格同步 · 2026-12-26 击杀节奏重设] v3 源 507 条主动 cd/cost_spirit 回填 + scale 重设 ⇒ 9e31e90e… → 2a8bae96…
            AssertMd5("dev/migration/skill_baseline_v3.json", "eeb052549aef1ebba53a124d75db654e");
            AssertMd5("dev/migration/golden/skill_baseline_v3_frozen.json", "da5f5dc88985ea7c4e9075583bc07152");
            // catch 基线（本单零新增 silent/empty catch）
            AssertMd5("dev/baselines/catch_baseline.json", "5628e0d4af45fad5036d44a2167a3825");
        }

        [Fact]
        public void JoinFingerprint_Unchanged_Sha256()
        {
            // 按 Core HandshakeValidator.ComputeCoreDataFingerprint 同算法实算：四表 + 内置库 v4
            string[] files =
            {
                "data/wuhun.csv", "data/active_skill_defs.csv", "data/passive_skill_defs.csv",
                "data/skill_presentation.csv", "data/skill_baseline_v4.json"
            };
            var pairs = new List<KeyValuePair<string, string>>();
            foreach (string rel in files)
            {
                string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
                string name = Path.GetFileName(path).ToLowerInvariant();
                string content = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
                pairs.Add(new KeyValuePair<string, string>(name, content));
            }
            pairs.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            var sb = new StringBuilder();
            for (int i = 0; i < pairs.Count; i++)
            {
                sb.Append(pairs[i].Key).Append('\n').Append(pairs[i].Value).Append("\n---\n");
            }
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                var hex = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) hex.Append(hash[i].ToString("x2"));
                // D22/F10（万剑归宗蓄力齐放）：v4 变 ⇒ 指纹 d496a1f8… → 2773c3e8e4cdfe8ef4a97536802a7905c75b10ab9a2947eaf6bd00756e58b5c6
                // 区域跟随恢复批（zone-follow）：v4 变 ⇒ 指纹 2773c3e8… → ee7a01e3c96d81f01ab303b2722378ddef2865005582632f1d9f77a63b8731a7
                // 荆棘领域改开关型（2026-12-21）：v4 变 ⇒ 指纹 ee7a01e3… → b9af1a27b34359166763491ec047f3de2ec02c868b196c344f46f8c996baa03a
                // 区域半径对齐 + 跟随施法者（2026-12-21）：v4 变 ⇒ 指纹 b9af1a27… → 4c20d25f70ccaf9c2c0ae19d866eae02271da31ba2c7ff5e797877af67852eba
                // 半径残留清理 + 描述补句（2026-12-21 第 2 轮）：v4 变 ⇒ 指纹 4c20d25f… → c1833c87c2eaa21004c68ae408c1fa730eb5ed926b1c78b82d74548c1738b7a6
                // [规格同步 · 2026-12-22 预设按形状重配] 仅 skill_presentation.csv 变（v4 未动）⇒ 指纹 c1833c87… → 477dcb76003b826c39a4785638a69461d34d30dbccd8d7f972a1c9ae1ba6eaa4
                // [规格同步 · 2026-12-22 赋能描述模板] v4 87 条 auto 描述变 ⇒ 指纹 477dcb76… → d86590e17e2d928da42238bd12080f32e3bfc73f2d7a429eeff0bdb9c8439919
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（否则与旧包握手不拒、行为不同）
                // [规格同步 · 2026-12-22 自动描述四条登记不修项] v4 5 条 auto 描述变 ⇒ 指纹 d86590e1… → 9e6f7ce39efe2650a5e8b6a38ae235607ac6637fbf630296546e6ce3de2ca6c5
                // [规格同步 · 2026-12-22 位移距离全翻倍] v4 17 条 dash_move distance ×2（含 desc 回写）
                // ⇒ 指纹 9e6f7ce3… → eefbff212e612eb1762bb84946f4b97c7d26ecf2cd8d6d94fc7599f817f7d5a3
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（否则与旧包握手不拒、行为不同）
                // [规格同步 · 2026-12-22 负分调值] v4 55 条调值（含 44 条 auto 描述回写）
                // ⇒ 指纹 eefbff21… → 70529c6f7f68341a44b5b33dc136974499432b745373c0b990899be00790db87
                // [规格同步 · 2026-12-22 影袭描述对齐] v4 1 条手写 desc 数字（W06_A01a 3.0 倍→3.75 倍）
                // ⇒ 指纹 70529c6f… → e486fce184b56f0a9a384f12e4d84fed0ca714312832e1c2ec7b49c47590b7c0
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（否则与旧包握手不拒、行为不同）
                // B19（2026-12-23）手写数字滞后修复：v4 44 条手写 desc 变 ⇒ 指纹 e486fce1… → c7783c6a86345f69dc78118f8d440beca5db998b7310455df90a7d4f87d3045c
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（本轮不 bump，发布批单独走）
                // B24（2026-12-26）damage_taken_pct 描述改「减伤」：v4 39 条 auto 描述变 ⇒ 指纹 c7783c6a… → 777176da42484942136385d22da7a66aeaaf5c5190a985ab2286003dfaa9bece
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（本轮不 bump，发布批单独走）
                // [规格同步 · 2026-12-24 器武魂音效批] skill_presentation.csv 变（168 行 sound_key/volume/pitch 回写 + 追加 19 条 v4-only 表现行；v4 未动）
                // ⇒ 指纹 777176da… → 71510a0ef2a5889a1bdb3f75bc20e288f14d57691c289bb4aabc1b3dda942571
                // [规格同步 · 2026-12-24 兽/首领音效批] skill_presentation.csv 324 条 B*/S* 主动行 sound_key 改原版 prefab 名（v4 未动）
                // ⇒ 指纹 71510a0e… → 7d961683048d2768fe5972ba38d99f7ede40bcd372581ab379e8830d4e019e88；md5 316de1d6… → 2daa154e…
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（本轮不 bump，发布批单独走）
                // [规格同步 · 2026-12-24 槽位重排] v4 变 ⇒ 指纹 7d961683… → **4a8d2f50108e98fcc60f67cfceb420ddc76f796569d17800663d8ade2259abd2**
                // [规格同步 · 2026-12-24 槽位重排·第 2 轮 被动保序映射] v4 再变 ⇒ 指纹 4a8d2f50… → **0a11d68f220843a735f468017691125789de80dddaa6aef5d7c3a840a793a3c3**
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（本轮不 bump，发布批单独走）
                // [规格同步 · 2026-12-25 组合拳批] v4 变 ⇒ 进房指纹 0a11d68f… → **957c765448f1537c2a4d8f1bd0ace01c2782f59f50d8031872cd8b7014a81be0**
                // [规格同步 · 2026-12-25 表现表描述同步批] skill_presentation.csv 17 行 effect_text 变（v4 未动）
                // ⇒ 进房指纹 957c7654… → **481a82298fefab3444ba520420f44b80e3fc2a3f090ab19f6e328d4015c9bec8**
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（本轮不 bump，发布批单独走）
                // [规格同步 · 2026-12-25 W22_P07a 差异化] v4 1 条被动效果换键（hp_regen→stamina_regen）＋ desc 变
                // ⇒ 进房指纹 481a8229… → **f0068588fc49137188b069251559e54ca86bd37f9d2e659aaec8bd5fbff14fd6**
                // [规格同步 · 2026-12-25 条件型被动扩充批] v4 变（+480 条新被动 + 9 处旧同档同键修补）
                // ⇒ 进房指纹 f0068588… → **a5ff3846d9b2adc93eb5b4e520f063cf52a32590f6f8eba04ca8cb6472e233fc**
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（本轮不 bump，发布批单独走）
                // [规格同步 · 2026-12-26 conjure_food 修复] v4 5 条 cd/cost_spirit 恢复 ⇒ 指纹 a5ff3846… → **1306f2eb4500600aa46ace16e573925bc25fe077dd8e17df5ba1c8e4f9d94029**
                // [规格同步 · 2026-12-26 击杀节奏重设] v4 507 条 cd/cost_spirit + scale 变 ⇒ 指纹 1306f2eb… → 811902e3…
                // [规格同步 · 2026-12-29 wuhun.csv 删三列] 四表之一 wuhun.csv 14 列 → 11 列 ⇒ 进房指纹 e696262e… → **8bb75565c84e5fc7aa2921c7e04f2e8991829bb3f0b7d9734993d297f3d7203c**
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（本轮不 bump，发布批单独走）
                Assert.Equal("8bb75565c84e5fc7aa2921c7e04f2e8991829bb3f0b7d9734993d297f3d7203c", hex.ToString());
            }
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillPrimitivePlan TestPlan()
        {
            var row = new ActiveSkillRowV2
            {
                SkillId = "CUST_S5A_PROBE",
                Targeting = SkillTargeting.Self,
                TargetParams = SkillParamMap.Empty,
                Delivery = SkillDelivery.Instant,
                DeliveryParams = SkillParamMap.Empty
            };
            var list = new List<SkillPayloadSpec>();
            Assert.True(SkillParamSyntax.TryParsePayloadList("damage:scale=1,type=slash", out list, out _));
            row.Payloads = list;
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);
            return plan;
        }

        private static string RawOf(Dictionary<string, string> dict)
        {
            var sb = new StringBuilder();
            foreach (var kv in dict)
            {
                if (sb.Length > 0) sb.Append(';');
                sb.Append(kv.Key).Append('=').Append(kv.Value);
            }
            return sb.ToString();
        }

        private static SkillDefV3 FindDef(IReadOnlyList<SkillDefV3> defs, string skillId)
        {
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i] != null && string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal))
                    return defs[i];
            }
            return null;
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：" + result.Status + " " + result.Error);
            return result.Defs;
        }

        private static void AssertMd5(string relativePath, string expected)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到文件：" + path);
            using (MD5 md5 = MD5.Create())
            {
                byte[] hash = md5.ComputeHash(File.ReadAllBytes(path));
                var sb = new StringBuilder();
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                Assert.Equal(expected, sb.ToString());
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static int CountOccurrences(string text, string token)
        {
            int count = 0, index = 0;
            while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += token.Length;
            }
            return count;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
