using System;
using System.Collections.Generic;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// melee-empower-qi **S2 片**：`launch_projectile` 子伤害计划合成 + 赋能 Register 预编译的离线锁
    /// （spec §3.1.3 / §3.1.4 / §3.1.6 / §3.1.11）。
    ///
    /// 这一层的三条硬承诺必须**结构性**成立（不是靠人记）：
    ///   ① 子计划只含**一个 Damage 块** ⇒ 重放不会递归（launch 块进不来）；
    ///   ② 子计划永不带 suppress_vanilla_ms / tempo_* ⇒ 剑气命中永不延平砍压制窗（§3.1.6 情形 C）；
    ///   ③ 合成后走 SkillPrimitivePlan.TryCompile 同一链 ⇒ 白名单/值域/必需键零第二份。
    /// 变异 M4（子计划塞 suppress 键）的靶面就在这里。
    /// </summary>
    // 本类读写进程级静态旁表 SkillEmpowerPayloadRegistry（8 处 Clear + Register→断言窗口），
    // 按仓库口径归 StaticRuntimeState，与其余 4 个消费类串行（同 SkillEmpowerRulesTests 头注）。
    [Collection("StaticRuntimeState")]
    public sealed class SkillLaunchPlanRulesTests
    {
        // ============================================================================================
        // ① 合成白名单（结构性不可达）
        // ============================================================================================

        [Fact]
        public void ChildDamageWhitelist_ExcludesSuppressTempoAndLaunchItself()
        {
            // S5a 适配：R4a 真删 secondary_type/secondary_ratio（damage 载荷白名单同步收口）⇒ 子计划白名单 7 → 5 枚
            Assert.Equal(
                new[] { "scale", "ratio", "type", "stagger", "knockback" },
                SkillLaunchPlanRules.ChildDamageKeys);

            // 三个「绝不能进来」的键名：压制窗 / 变速 / launch 自身（递归）
            Assert.DoesNotContain("suppress_vanilla_ms", SkillLaunchPlanRules.ChildDamageKeys);
            Assert.DoesNotContain("tempo_scale", SkillLaunchPlanRules.ChildDamageKeys);
            Assert.DoesNotContain("tempo_duration", SkillLaunchPlanRules.ChildDamageKeys);
            Assert.False(SkillLaunchPlanRules.IsChildDamageKey("suppress_vanilla_ms"));
            Assert.False(SkillLaunchPlanRules.IsChildDamageKey("launch_projectile"));
            Assert.True(SkillLaunchPlanRules.IsChildDamageKey("scale"));
        }

        [Fact]
        public void ChildRow_OnlySingleDamageBlock_NoLaunch_NoSuppress_NoTempo()
        {
            // 参数表刻意塞进 suppress/tempo/launch 自有键（模拟「绕过语法层的脏定义」）：
            // 合成器只按白名单逐键复制 ⇒ 这些键**结构性地**进不来（变异 M4 的靶面）
            SkillParamMap raw = Map(
                "direction", "h",
                "scale", "1.5",
                "type", "frost",
                "secondary_type", "lightning",
                "secondary_ratio", "0.4",
                "stagger", "2",
                "knockback", "3",
                "suppress_vanilla_ms", "200",
                "tempo_scale", "0.8",
                "tempo_duration", "2",
                "min_distance", "1.5",
                "pattern", "lance",
                "prefab", "staff_fireball_projectile");

            SkillLaunchParams launch = SkillLaunchParams.Parse(raw);
            Assert.False(launch.Dirty);

            ActiveSkillRowV2 row;
            string error;
            Assert.True(SkillLaunchPlanRules.TryBuildChildRow(launch, raw, Template(2.5f), out row, out error), error);

            // 结构：单块 Damage + Projectile 投送 + Self 瞄准 + 零参数
            Assert.Single(row.Payloads);
            Assert.Equal(SkillPayloadKind.Damage, row.Payloads[0].Kind);
            Assert.Equal(SkillDelivery.Projectile, row.Delivery);
            Assert.Equal(SkillTargeting.Self, row.Targeting);
            Assert.True(row.TargetParams.IsEmpty);
            Assert.Equal(0f, row.Cd);
            Assert.Equal(0f, row.SpiritCost);
            Assert.Equal(2.5f, row.DmgScale, 4);                 // 倍率承接主定义

            // 投送参数只带 speed/distance/radius/pierce（min_distance/direction/pattern/count/prefab 都是载荷域键）
            var deliveryKeys = new List<string>(row.DeliveryParams.Keys);
            deliveryKeys.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "distance", "pierce", "radius", "speed" }, deliveryKeys);

            // 伤害键白名单内全在，白名单外一个都不在
            var damageKeys = new List<string>(row.Payloads[0].Params.Keys);
            damageKeys.Sort(StringComparer.Ordinal);
            // S5a 适配：secondary_* 已随 R4a 退场（白名单外 ⇒ 被过滤掉）；damage 键白名单内全在
            Assert.Equal(
                new[] { "knockback", "scale", "stagger", "type" },
                damageKeys);
            Assert.False(row.Payloads[0].Params.Has("secondary_type"));
            Assert.False(row.Payloads[0].Params.Has("secondary_ratio"));
            Assert.False(row.Payloads[0].Params.Has("suppress_vanilla_ms"));
            Assert.False(row.Payloads[0].Params.Has("tempo_scale"));
            Assert.False(row.Payloads[0].Params.Has("min_distance"));
        }

        [Fact]
        public void ChildRow_DamageDefaults_ScaleOne_TypeSlash()
        {
            // 全缺省 launch：子计划必须自己补 scale=1 / type=slash（spec §3.1.2 的缺省契约），
            // 否则「什么都没写」的剑气会变成 0 伤害的哑弹
            ActiveSkillRowV2 row;
            string error;
            Assert.True(SkillLaunchPlanRules.TryBuildChildRow(
                SkillLaunchParams.Parse(SkillParamMap.Empty), SkillParamMap.Empty, Template(1f), out row, out error), error);

            Assert.Equal("1", row.Payloads[0].Params.GetRaw("scale"));
            Assert.Equal(SkillLaunchPlanRules.DefaultDamageType, row.Payloads[0].Params.GetRaw("type"));
            Assert.Equal(SkillDamageTypeVocabulary.Names[(int)SkillDamageType.Slash], SkillLaunchPlanRules.DefaultDamageType);
        }

        [Fact]
        public void ChildRow_ExplicitZeroScaleIsPreserved()
        {
            // 作者显式写 scale=0（故意的 0 伤害剑气）= 保留，合成器**不**替他改成 1
            SkillParamMap raw = Map("scale", "0");
            ActiveSkillRowV2 row;
            string error;
            Assert.True(SkillLaunchPlanRules.TryBuildChildRow(
                SkillLaunchParams.Parse(raw), raw, Template(1f), out row, out error), error);
            Assert.Equal("0", row.Payloads[0].Params.GetRaw("scale"));
        }

        [Fact]
        public void ChildPlan_DirtyParams_AreRefusedWithHumanMessage()
        {
            // 脏值方向（spec §3.1.11）：拒绝合成（中性，绝不回落「0 = 不限」）
            SkillParamMap dirty = Map("direction", "zz");
            SkillLaunchParams launch = SkillLaunchParams.Parse(dirty);
            Assert.True(launch.Dirty);

            ActiveSkillRowV2 row;
            string error;
            Assert.False(SkillLaunchPlanRules.TryBuildChildRow(launch, dirty, Template(1f), out row, out error));
            Assert.Null(row);
            Assert.False(string.IsNullOrEmpty(error));

            SkillPrimitivePlan plan;
            string compileError;
            Assert.False(SkillLaunchPlanRules.TryCompileChildPlan(launch, dirty, Template(1f), null, out plan, out compileError));
            Assert.Null(plan);
            Assert.Contains("脏值", compileError);
        }

        // ============================================================================================
        // ② 编译走同一条链（禁旁路）
        // ============================================================================================

        [Fact]
        public void ChildPlan_CompilesThroughRuntimeChain_WithInheritedExtras()
        {
            SkillParamMap raw = Map(
                "direction", "r", "count", "5", "speed", "24", "distance", "10", "radius", "1.2",
                "min_distance", "2", "pierce", "0", "scale", "1.4", "type", "pierce",
                "stagger", "1.5", "knockback", "2");

            var extras = new SkillRuntimeExtras();
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillLaunchPlanRules.TryCompileChildPlan(
                SkillLaunchParams.Parse(raw), raw, Template(3f), extras, out plan, out error), error);

            Assert.NotNull(plan);
            Assert.Same(extras, plan.Extras);                       // Extras 承接主定义（同一个实例）
            Assert.Equal(3f, plan.DmgScale, 4);

            // 投送位：Projectile + 只带 speed/distance/radius/pierce 的解析结果
            Assert.Equal(SkillDelivery.Projectile, plan.Delivery.Kind);
            Assert.Equal(24f, plan.Delivery.Speed, 4);
            Assert.Equal(10f, plan.Delivery.Distance, 4);
            Assert.Equal(1.2f, plan.Delivery.Radius, 4);
            Assert.False(plan.Delivery.Pierce);
            // 退役批 R3a：delivery 级 pattern 机制已删（造形只走 launch_projectile 载荷域，R3b 整簇删）
            Assert.Equal(0, plan.Delivery.Count);

            // 载荷位：单块 damage
            Assert.Single(plan.Payloads);
            PayloadPlan p = plan.Payloads[0];
            Assert.Equal(SkillPayloadKind.Damage, p.Kind);
            Assert.Equal(1.4f, p.Scale, 4);
            Assert.Equal(SkillDamageType.Pierce, p.DamageType);
            Assert.True(p.HasStagger);
            Assert.Equal(1.5f, p.StaggerMul, 4);
            Assert.True(p.HasKnockback);
            Assert.Equal(2f, p.KnockbackMul, 4);

            // 结构承诺的语义级复核：R3a2 起 suppress_vanilla_ms / tempo_* 机制已整删
            // （PayloadPlan 上连字段都不存在）⇒ 子计划结构上不可能再带它们。
            // 子计划里没有 launch 块（递归结构性不可达）
            Assert.DoesNotContain(plan.Payloads, x => x.Kind == SkillPayloadKind.LaunchProjectile);
        }

        [Fact]
        public void ChildPlan_SecondaryPairIsFilteredOutThroughCompile()
        {
            // S5a 适配：R3a2/R4a 已真删 secondary_type/secondary_ratio（damage 载荷白名单不再收）⇒
            // 子计划合成器必须**过滤掉**这两个键（不能原样抄进子计划，否则整条赋能会编译失败）。
            SkillParamMap raw = Map("type", "slash", "secondary_type", "fire", "secondary_ratio", "0.3", "scale", "1");
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillLaunchPlanRules.TryCompileChildPlan(
                SkillLaunchParams.Parse(raw), raw, Template(1f), null, out plan, out error), error);

            PayloadPlan p = plan.Payloads[0];
            Assert.True(p.HasDamageType);
            Assert.Equal(SkillDamageType.Slash, p.DamageType);
            Assert.False(plan.Payloads[0].RawParams.Has("secondary_type"));
            Assert.False(plan.Payloads[0].RawParams.Has("secondary_ratio"));
        }

        [Fact]
        public void ChildPlan_EmptyAttackPayloadParams_CompilesWithContractDefaults()
        {
            // 最小可编译：一个键都没写（全缺省）也要能出计划（否则「新建即编译失败」）
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillLaunchPlanRules.TryCompileChildPlan(
                SkillLaunchParams.Parse(SkillParamMap.Empty), SkillParamMap.Empty, Template(1f), null, out plan, out error), error);

            Assert.Equal(SkillLaunchParams.DefaultSpeed, plan.Delivery.Speed, 4);
            Assert.Equal(SkillLaunchParams.DefaultDistance, plan.Delivery.Distance, 4);
            Assert.Equal(SkillLaunchParams.DefaultRadius, plan.Delivery.Radius, 4);
            Assert.True(plan.Delivery.Pierce);
            Assert.Equal(1f, plan.Payloads[0].Scale, 4);
        }

        // ============================================================================================
        // ③ 赋能 Register 预编译（spec §3.1.3）
        // ============================================================================================

        [Fact]
        public void Registry_PrecompilesLaunchChild_AlongsideCarrierPlan()
        {
            SkillEmpowerPayloadRegistry.Clear();
            try
            {
                var diagnostics = new List<string>();
                int applied = SkillEmpowerPayloadRegistry.Register(
                    new[] { EmpowerDef(SkillDefWeaponFilter.MeleeOnly, SkillPayloadKind.LaunchProjectile) }, diagnostics);

                Assert.Equal(1, applied);
                Assert.Empty(diagnostics);
                Assert.Equal(1, SkillEmpowerPayloadRegistry.Count);
                Assert.Equal(1, SkillEmpowerPayloadRegistry.LaunchChildCount);

                SkillPrimitivePlan child;
                Assert.True(SkillEmpowerPayloadRegistry.TryGetLaunchChild("CUST_QI_EMPOWER", out child));
                Assert.Single(child.Payloads);
                Assert.Equal(SkillPayloadKind.Damage, child.Payloads[0].Kind);
                Assert.Equal(SkillDelivery.Projectile, child.Delivery.Kind);

                // 载体计划仍在（与子计划同一条注册链）
                SkillPrimitivePlan carrier;
                Assert.True(SkillEmpowerPayloadRegistry.TryGet("CUST_QI_EMPOWER", out carrier));
                Assert.Equal(SkillDelivery.Instant, carrier.Delivery.Kind);
            }
            finally
            {
                SkillEmpowerPayloadRegistry.Clear();
            }
        }

        [Fact]
        public void Registry_NonLaunchPayload_HasNoLaunchChild()
        {
            SkillEmpowerPayloadRegistry.Clear();
            try
            {
                var diagnostics = new List<string>();
                Assert.Equal(1, SkillEmpowerPayloadRegistry.Register(
                    new[] { EmpowerDef(SkillDefWeaponFilter.MeleeOnly, SkillPayloadKind.Damage) }, diagnostics));
                Assert.Equal(1, SkillEmpowerPayloadRegistry.Count);
                Assert.Equal(0, SkillEmpowerPayloadRegistry.LaunchChildCount);

                SkillPrimitivePlan child;
                Assert.False(SkillEmpowerPayloadRegistry.TryGetLaunchChild("CUST_QI_EMPOWER", out child));
            }
            finally
            {
                SkillEmpowerPayloadRegistry.Clear();
            }
        }

        [Fact]
        public void Registry_Clear_DropsBothTables()
        {
            SkillEmpowerPayloadRegistry.Clear();
            var diagnostics = new List<string>();
            SkillEmpowerPayloadRegistry.Register(
                new[] { EmpowerDef(SkillDefWeaponFilter.MeleeOnly, SkillPayloadKind.LaunchProjectile) }, diagnostics);
            Assert.Equal(1, SkillEmpowerPayloadRegistry.LaunchChildCount);

            SkillEmpowerPayloadRegistry.Clear();
            Assert.Equal(0, SkillEmpowerPayloadRegistry.Count);
            Assert.Equal(0, SkillEmpowerPayloadRegistry.LaunchChildCount);
            SkillPrimitivePlan child;
            Assert.False(SkillEmpowerPayloadRegistry.TryGetLaunchChild("CUST_QI_EMPOWER", out child));
        }

        [Fact]
        public void Registry_InvalidLaunchBlock_RejectsTheWholeArm_FailFast()
        {
            SkillEmpowerPayloadRegistry.Clear();
            try
            {
                var def = EmpowerDef(SkillDefWeaponFilter.MeleeOnly, SkillPayloadKind.LaunchProjectile);
                // 语法层会硬拒的值（direction 闭集外）⇒ 载体计划编译失败 ⇒ 整条不注册
                def.Empower.AttackPayload.Params[SkillLaunchParams.DirectionKey] = "zz";

                var diagnostics = new List<string>();
                int applied = SkillEmpowerPayloadRegistry.Register(new[] { def }, diagnostics);

                Assert.Equal(0, applied);
                Assert.Equal(0, SkillEmpowerPayloadRegistry.Count);
                Assert.Equal(0, SkillEmpowerPayloadRegistry.LaunchChildCount);
                Assert.NotEmpty(diagnostics);
            }
            finally
            {
                SkillEmpowerPayloadRegistry.Clear();
            }
        }

        [Fact]
        public void Registry_LaunchChildCompileIsWiredInSource()
        {
            // 防死码：预编译入口与旁表写入都在源码里被真实调用（常量存在 ≠ 有人调用）
            string src = ReadSource("src", "Core", "SkillEmpowerRules.cs");
            Assert.Contains("TryCompileLaunchChildPlan", src);
            Assert.Contains("SkillLaunchPlanRules.TryCompileChildPlan", src);
            Assert.Contains("s_launchChildren[def.SkillId] = launchChild;", src);
            Assert.Contains("if (launchChild != null) s_launchChildren[def.SkillId] = launchChild;", src);
            // 失效点：Clear 两颗表一起清（与旁表同生命周期）
            Assert.Contains("s_launchChildren.Clear();", src);
        }

        [Fact]
        public void Runtime_ResolvesEmpowerChildFromRegistry_AndFallsBackToCache()
        {
            // 防「通用语境忘了缓存」/「赋能语境绕开预编译」的静默退化
            string runtime = ReadSource("src", "SkillLaunchProjectileRuntime.cs");
            Assert.Contains("SkillEmpowerPayloadRegistry.TryGetLaunchChild(", runtime);
            Assert.Contains("ReferenceEquals(carrier, ctx.Plan)", runtime);      // 只在载体计划语境走预编译
            Assert.Contains("SkillLaunchPlanRules.TryCompileChildPlan(", runtime); // 通用语境 = 同一条合成链
            Assert.Contains("s_childCache[key] = entry;", runtime);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>主定义承接位（只承接身份与倍率；Delivery/Payloads/Targeting 由合成器覆盖）。</summary>
        private static ActiveSkillRowV2 Template(float dmgScale)
        {
            return new ActiveSkillRowV2
            {
                SkillId = "CUST_QI_LAUNCH",
                WuhunId = "W01",
                Slot = 2,
                School = "强攻",
                NameBase = "剑气",
                Line = 7,
                DmgScale = dmgScale
            };
        }

        /// <summary>赋能定义：delivery=empower + attack_payload = 指定 kind（清单式，仿 S1 测试同名助手）。</summary>
        private static SkillDefV3 EmpowerDef(SkillDefWeaponFilter filter, SkillPayloadKind attackKind)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_QI_EMPOWER",
                WuhunId = "W01",
                Name = "剑气赋能",
                School = "强攻",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Empower,
            };
            def.WeaponFilter = new SkillDefWeaponFilterV3 { Filter = filter };

            var attack = new SkillDefPayloadV3 { Kind = attackKind };
            if (attackKind == SkillPayloadKind.LaunchProjectile)
            {
                attack.Params[SkillLaunchParams.DirectionKey] = "h";
                attack.Params["scale"] = "1.2";
                attack.Params["type"] = "slash";
            }
            else
            {
                attack.Params["scale"] = "1";
            }
            def.Empower = new SkillDefEmpowerV3 { WindowTime = 5f, AttackPayload = attack };

            // 主载荷给一个干净的 damage 块（赋能施放本身照发；与 attack_payload 互不干扰）
            var main = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            main.Params["scale"] = "1";
            def.Payloads.Add(main);
            return def;
        }

        private static SkillParamMap Map(params string[] pairs)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i + 1 < pairs.Length; i += 2) dict[pairs[i]] = pairs[i + 1];

            var raw = new StringBuilder();
            foreach (var kv in dict)
            {
                if (raw.Length > 0) raw.Append(';');
                raw.Append(kv.Key).Append('=').Append(kv.Value);
            }
            return SkillParamMap.FromDictionary(dict, raw.ToString());
        }

        private static string ReadSource(params string[] parts)
        {
            string path = System.IO.Path.Combine(RepoRoot(), System.IO.Path.Combine(parts));
            Assert.True(System.IO.File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(System.IO.File.ReadAllBytes(path));
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
        }
    }
}
