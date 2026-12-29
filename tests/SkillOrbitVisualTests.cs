using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 模块组装化批 B3：**引导环绕视觉**（通用新生成器 + `guide_orbit` / `orbit_facing` 接线）。
    ///
    /// 本类的锁靶面（R2 §5）：
    /// <list type="bullet">
    /// <item>槽位绑定：两键从 `Unmapped` 升成 `delivery_params` 真落点（读/写/往返都通）。</item>
    /// <item>编码往返：v3 → v4（`delivery.projectile.guide_orbit/orbit_facing`）→ v3 逐键幸存；
    ///   缺省值（`down` / 未开）走稀疏省键，不给现库造噪声。</item>
    /// <item>环绕数学单源：Core <see cref="SkillOrbitVisualRules"/> 的常量/角度/偏移/偏航与旧万剑归宗逐位一致。</item>
    /// <item>朝向四值 + 朝向过渡：`aim/up/down/outward` 全解析，过渡曲线在 0.2s 窗口内从 1 线性降到 0。</item>
    /// <item>运行期判据：只有「引导 + 载体=投射物 + guide_orbit=1」才起环绕件（legacy 引导恒 false）。</item>
    /// <item>纯视觉负控：生成器源码里**不出现**任何伤害/结算/派发符号。</item>
    /// <item>DdChargedSwords 冻结：legacy 聚剑视觉逐字未动（本批禁改）。</item>
    /// </list>
    /// 本类只读文件/纯函数，无进程级静态账本 ⇒ 不挂 [Collection]。
    /// </summary>
    public sealed class SkillOrbitVisualTests
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        // ============================================================================================
        // ① 槽位绑定 + 编码往返（B2 只做语法白名单，B3 补绑定）
        // ============================================================================================

        [Fact]
        public void A_Binding_GuideOrbitAndFacing_AreDeliveryParams()
        {
            ForgeLayerBinding guide = ForgePanelLayerMap.Find(ForgeFieldMetaTable.LayerDeliveryProjectile,
                SkillChannelCarrierRules.GuideOrbitParamKey);
            Assert.NotNull(guide);
            Assert.Equal(ForgeV3Slot.DeliveryParam, guide.Slot);
            Assert.Equal("delivery_params.guide_orbit", guide.Path);

            ForgeLayerBinding facing = ForgePanelLayerMap.Find(ForgeFieldMetaTable.LayerDeliveryProjectile,
                SkillChannelCarrierRules.OrbitFacingParamKey);
            Assert.NotNull(facing);
            Assert.Equal(ForgeV3Slot.DeliveryParam, facing.Slot);
            Assert.Equal("delivery_params.orbit_facing", facing.Path);

            // 绑定必须能吃住真实读写（不是只把枚举值换个名字）
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                Delivery = SkillDelivery.Projectile,
                DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { SkillChannelCarrierRules.ChannelHoldParamKey, "1" },
                    { "duration", "6" },
                    { "speed", "24" }
                }
            };
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryProjectile,
                SkillChannelCarrierRules.GuideOrbitParamKey, "1"));
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryProjectile,
                SkillChannelCarrierRules.OrbitFacingParamKey, "outward"));
            string value;
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerDeliveryProjectile,
                SkillChannelCarrierRules.GuideOrbitParamKey, out value));
            Assert.Equal("1", value);
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerDeliveryProjectile,
                SkillChannelCarrierRules.OrbitFacingParamKey, out value));
            Assert.Equal("outward", value);

            // 写空串 = 未设 ⇒ 键移除（面板「关掉」的第二种写法，不能留幽灵键）
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryProjectile,
                SkillChannelCarrierRules.OrbitFacingParamKey, ""));
            Assert.False(def.DeliveryParams.ContainsKey(SkillChannelCarrierRules.OrbitFacingParamKey));
        }

        [Fact]
        public void A_RoundTrip_V3ToV4ToV3_KeepsBothKeys()
        {
            // B2 的往返锁只覆盖 channel_hold/duration/interval（两键当时 Unmapped，无法断言）；
            // B3 绑定后必须补上——否则「面板存一次就丢环绕设置」这类假绿会漏过去。
            ForgeJsonValue row = BuildLegacyProjectileRow("W98_B30a");
            ForgeJsonValue dp = row.Member("delivery_params");
            dp.SetString("channel_hold", "1");
            dp.SetString("duration", "6");
            dp.SetString("speed", "24");
            dp.SetString("guide_orbit", "1");
            dp.SetString("orbit_facing", "outward");

            ForgeJsonValue staged = MigrateOneRow(row);
            ForgeJsonValue projectile = staged.Member("delivery").Member("projectile");
            Assert.NotNull(projectile);
            Assert.True(projectile.BoolOr(SkillChannelCarrierRules.GuideOrbitParamKey, false),
                "v4 必须保住 guide_orbit（丢了就是面板一存环绕设置就消失）");
            Assert.Equal(SkillChannelCarrierRules.OrbitFacingOutward,
                projectile.StringOr(SkillChannelCarrierRules.OrbitFacingParamKey, ""));

            SkillDefV3 back;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptDefinition(staged, out back, out error), error);
            Assert.Equal("1", back.DeliveryParams[SkillChannelCarrierRules.GuideOrbitParamKey]);
            Assert.Equal(SkillChannelCarrierRules.OrbitFacingOutward,
                back.DeliveryParams[SkillChannelCarrierRules.OrbitFacingParamKey]);
            // 载体与引导修饰键也还在（往返不许吞掉 B2 成果）
            Assert.Equal(SkillDelivery.Projectile, back.Delivery);
            Assert.Equal("1", back.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey]);
        }

        [Fact]
        public void A_RoundTrip_DefaultAndOffValues_StaySparse()
        {
            // 未开环绕 + **缺省朝向（down，2026-12-11 监工裁决）** ⇒ v4 不落键、v3 也不落键
            // （现库 0 行有这两键 ⇒ 零字节影响的前提）。
            ForgeJsonValue row = BuildLegacyProjectileRow("W98_B30b");
            ForgeJsonValue dp = row.Member("delivery_params");
            dp.SetString("speed", "30");
            dp.SetString("orbit_facing", SkillChannelCarrierRules.OrbitFacingDown);

            ForgeJsonValue staged = MigrateOneRow(row);
            ForgeJsonValue projectile = staged.Member("delivery").Member("projectile");
            Assert.False(projectile.Has(SkillChannelCarrierRules.GuideOrbitParamKey));
            Assert.False(projectile.Has(SkillChannelCarrierRules.OrbitFacingParamKey),
                "缺省朝向（down）必须稀疏省键，否则每条投射物行都会多一个假差异键");

            SkillDefV3 back;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptDefinition(staged, out back, out error), error);
            Assert.False(back.DeliveryParams.ContainsKey(SkillChannelCarrierRules.GuideOrbitParamKey));
            Assert.False(back.DeliveryParams.ContainsKey(SkillChannelCarrierRules.OrbitFacingParamKey));
        }

        [Fact]
        public void A_DefaultFacing_IsDownAndAimIsNoLongerDefault()
        {
            // 裁决值锁字面值（禁只锁常量互相引用 ⇒ 两道都改也能绿）：缺省 = "down"
            Assert.Equal("down", SkillChannelCarrierRules.OrbitFacingDefault);
            Assert.Equal("down", ForgeModelDefaults.ProjectileOrbitFacing);
            ForgeFieldMeta meta = MetaOf(ForgeFieldMetaTable.LayerDeliveryProjectile,
                SkillChannelCarrierRules.OrbitFacingParamKey);
            Assert.NotNull(meta);
            Assert.Equal("down", meta.Default);
            // 运行期缺键回落同源（读原文的单一读点）
            Assert.Equal("down", SkillChannelCarrierRules.ReadOrbitFacing("speed=24"));
            Assert.Equal("down", SkillChannelCarrierRules.ReadOrbitFacing("orbit_facing=bogus"));
            Assert.Equal("aim", SkillChannelCarrierRules.ReadOrbitFacing("orbit_facing=aim"));

            // 旧缺省 aim 现在是非缺省值 ⇒ 必须落键（往返不得丢）
            ForgeJsonValue row = BuildLegacyProjectileRow("W98_B30c");
            ForgeJsonValue dp = row.Member("delivery_params");
            dp.SetString("speed", "30");
            dp.SetString("orbit_facing", SkillChannelCarrierRules.OrbitFacingAim);
            ForgeJsonValue staged = MigrateOneRow(row);
            Assert.Equal(SkillChannelCarrierRules.OrbitFacingAim,
                staged.Member("delivery").Member("projectile")
                    .StringOr(SkillChannelCarrierRules.OrbitFacingParamKey, ""));
        }

        // ============================================================================================
        // ② 计数锁联动（Nav 移出两键 ⇒ 暴露 11→13、Deferred 清空；NoSlot 5→3，批 C P3c 再 →2）
        // ============================================================================================

        [Fact]
        public void B_Nav_DeferredClearedAndNoSlotNarrowed()
        {
            Assert.Empty(ForgePanelLayerNav.DeferredProjectileFields);
            // 批 C P3c：spread 的 meta 行整行撤走 ⇒ 它不再需要「隐身」，NoSlot 3 → 2（return_window / trigger_point）
            // S5b（2026-12-17）：trigger_point 已接线 ⇒ NoSlot 2 → 1（只余 return_window）
            Assert.Single(ForgePanelLayerNav.NoSlotFields);
            Assert.DoesNotContain(SkillChannelCarrierRules.GuideOrbitParamKey, ForgePanelLayerNav.NoSlotFields);
            Assert.DoesNotContain(SkillChannelCarrierRules.OrbitFacingParamKey, ForgePanelLayerNav.NoSlotFields);
            Assert.DoesNotContain("spread", ForgePanelLayerNav.NoSlotFields);

            int exposed = 0;
            foreach (ForgeFieldMeta m in ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerDeliveryProjectile))
            {
                if (!ForgePanelLayerNav.IsNoSlotField(m.Layer, m.Field)) exposed++;
            }
            // 批 C P3c：projectile 层 13 行全是真落点（无 spread 假控件）⇒ 渲染候选 = 13（不再被无落点键削 1）。
            // D22/F10：charge_release 加行（真落点）⇒ 14。
            Assert.Equal(14, exposed);
        }

        // ============================================================================================
        // ③ 环绕数学单源（与旧万剑归宗逐位一致）
        // ============================================================================================

        [Fact]
        public void C_OrbitMath_MatchesLegacyConstants()
        {
            // 旧值实读自 src/SkillProjectiles.cs DdChargedSwords.Update 的环绕段（禁用「差不多」式的近似值）
            Assert.Equal(1.0f, SkillOrbitVisualRules.OrbitRadiusMeters);
            Assert.Equal(1.35f, SkillOrbitVisualRules.OrbitCenterHeightMeters);
            Assert.Equal(2.2f, SkillOrbitVisualRules.OrbitAngularSpeedRad);
            Assert.Equal(0.2f, SkillOrbitVisualRules.OrbitBobAmplitudeMeters);
            Assert.Equal(3.0f, SkillOrbitVisualRules.OrbitBobFrequency);
            Assert.Equal(180.0f, SkillOrbitVisualRules.FacingDownFlipDegrees);
            Assert.Equal(13, SkillOrbitVisualRules.MaxVisualSwords);
        }

        [Fact]
        public void C_OrbitMath_AngleOffsetAndYaw()
        {
            // 均匀分布：count=4 ⇒ 相邻差 90°；count=1 ⇒ 恒 0 偏移不除零
            float a0 = SkillOrbitVisualRules.AngleAt(0f, 0, 4);
            float a1 = SkillOrbitVisualRules.AngleAt(0f, 1, 4);
            Assert.Equal(0f, a0, 4);
            Assert.Equal((float)(Math.PI / 2.0), a1, 4);
            Assert.Equal(0f, SkillOrbitVisualRules.AngleAt(0f, 0, 1), 4);

            // 角速：t=1 ⇒ 2.2 rad
            Assert.Equal(2.2f, SkillOrbitVisualRules.AngleAt(1f, 0, 1), 4);

            // 偏移：半径 1.0（t=0, index=0 ⇒ x=1,z=0），y 走 ±0.2 浮动且不越界
            float x, y, z;
            SkillOrbitVisualRules.OffsetAt(0f, 0, 1, out x, out y, out z);
            Assert.Equal(1.0f, x, 4);
            Assert.Equal(0f, z, 4);
            Assert.Equal(0f, y, 4);
            for (int i = 0; i < 32; i++)
            {
                SkillOrbitVisualRules.OffsetAt(i * 0.13f, i % 5, 5, out x, out y, out z);
                Assert.True(Math.Abs(y) <= SkillOrbitVisualRules.OrbitBobAmplitudeMeters + 1e-4f);
                float r = (float)Math.Sqrt(x * x + z * z);
                Assert.Equal(SkillOrbitVisualRules.OrbitRadiusMeters, r, 3);
            }

            // 偏航 = 弧度转度（旧实现同一算式）
            Assert.Equal(180f, SkillOrbitVisualRules.YawDegrees((float)Math.PI), 3);
        }

        // ============================================================================================
        // ④ 朝向四值 + 朝向过渡
        // ============================================================================================

        [Fact]
        public void D_Facing_FourValuesResolve()
        {
            SkillOrbitFacingMode mode;
            Assert.True(SkillOrbitVisualRules.TryResolveFacing(SkillChannelCarrierRules.OrbitFacingAim, out mode));
            Assert.Equal(SkillOrbitFacingMode.TowardAim, mode);
            Assert.True(SkillOrbitVisualRules.TryResolveFacing(SkillChannelCarrierRules.OrbitFacingUp, out mode));
            Assert.Equal(SkillOrbitFacingMode.Up, mode);
            Assert.True(SkillOrbitVisualRules.TryResolveFacing(SkillChannelCarrierRules.OrbitFacingDown, out mode));
            Assert.Equal(SkillOrbitFacingMode.Down, mode);
            Assert.True(SkillOrbitVisualRules.TryResolveFacing(SkillChannelCarrierRules.OrbitFacingOutward, out mode));
            Assert.Equal(SkillOrbitFacingMode.Outward, mode);

            // 词表外的值一律不认（大小写不宽容，与他枚举键同口径）；四值集合本身钉住
            Assert.False(SkillOrbitVisualRules.TryResolveFacing("sideways", out mode));
            Assert.False(SkillOrbitVisualRules.TryResolveFacing("Down", out mode));
            Assert.Equal(4, SkillChannelCarrierRules.OrbitFacingWireNames.Count);
        }

        [Fact]
        public void D_Transition_BlendWindow()
        {
            // 发射当帧 = 完全朝发射方向；过渡窗口结束 = 回到环绕姿态；中间线性
            Assert.Equal(1f, SkillOrbitVisualRules.FireTransitionBlend(0f), 4);
            Assert.Equal(0f, SkillOrbitVisualRules.FireTransitionBlend(SkillOrbitVisualRules.FireTransitionSeconds), 4);
            Assert.Equal(0f, SkillOrbitVisualRules.FireTransitionBlend(99f), 4);
            float half = SkillOrbitVisualRules.FireTransitionBlend(SkillOrbitVisualRules.FireTransitionSeconds * 0.5f);
            Assert.True(half > 0.4f && half < 0.6f, "半窗权重应约 0.5，实得 " + half);
            // 未发过（负秒 / 从未发射的哨兵）不得算出 >1 / NaN
            Assert.Equal(1f, SkillOrbitVisualRules.FireTransitionBlend(-1f), 4);
        }

        // ============================================================================================
        // ⑤ 运行期判据（引导 + 载体=投射物 + guide_orbit=1，三缺一不起环绕）
        // ============================================================================================

        [Fact]
        public void E_Runtime_IsEnabled_RequiresChannelCarrierAndFlag()
        {
            SkillPrimitivePlan plan = CompileProjectilePlan("count=1;speed=24;duration=6;channel_hold=1;guide_orbit=1;orbit_facing=down");
            Assert.True(plan.Delivery.IsChannel);
            Assert.True(plan.Delivery.GuideOrbit);
            Assert.Equal(SkillOrbitFacingMode.Down, plan.Delivery.OrbitFacing);
            Assert.True(SkillOrbitVisualRules.IsEnabled(plan.Delivery));
            Assert.Equal(1, SkillOrbitVisualRules.VisualCount(plan.Delivery));

            // 缺 guide_orbit ⇒ 不起（开关缺省关）
            SkillPrimitivePlan noFlag = CompileProjectilePlan("count=1;speed=24;duration=6;channel_hold=1");
            Assert.False(noFlag.Delivery.GuideOrbit);
            Assert.False(SkillOrbitVisualRules.IsEnabled(noFlag.Delivery));
            // 缺键回落缺省朝向 = down（2026-12-11 裁决；环绕期朝下、发射过渡到前向）
            Assert.Equal(SkillOrbitFacingMode.Down, noFlag.Delivery.OrbitFacing);

            // 普通投射物（无引导）：即使 guide_orbit=1 也不起（没有「发射拍」可以对）
            SkillPrimitivePlan plain = CompileProjectilePlan("count=1;speed=24;guide_orbit=1");
            Assert.False(plain.Delivery.IsChannel);
            Assert.True(plain.Delivery.GuideOrbit);
            Assert.False(SkillOrbitVisualRules.IsEnabled(plain.Delivery));
        }

        [Fact]
        public void E_Runtime_VisualCountClamped()
        {
            SkillPrimitivePlan wide = CompileProjectilePlan("count=40;speed=24;duration=6;channel_hold=1;guide_orbit=1");
            Assert.Equal(SkillOrbitVisualRules.MaxVisualSwords, SkillOrbitVisualRules.VisualCount(wide.Delivery));

            SkillPrimitivePlan many = CompileProjectilePlan("count=3;speed=24;duration=6;channel_hold=1;guide_orbit=1");
            Assert.Equal(3, SkillOrbitVisualRules.VisualCount(many.Delivery));
        }

        // ============================================================================================
        // ⑥ 生成器纯视觉负控 + 造型源三选 + 生命周期接线
        // ============================================================================================

        [Fact]
        public void F_VisualGenerator_IsPurePresentation()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "SkillOrbitVisual.cs"));
            // 负控：环绕件禁碰任何 gameplay 符号（0 伤害/0 结算/0 派发）
            foreach (string forbidden in new[]
            {
                "CombatDamageApplier", "SkillPayloadExecutor", "SpawnVolley", "HitData", "SpendSpirit",
                "SkillSystem.", "DamageAt", "m_hitType"
            })
            {
                Assert.DoesNotContain(forbidden, src);
            }
            // 正锁：数学只经 Core 单源（宿主不得自带一份常量）
            Assert.Contains("SkillOrbitVisualRules.OffsetAt(", src);
            Assert.Contains("SkillOrbitVisualRules.AngleAt(", src);
            Assert.Contains("SkillOrbitVisualRules.FireTransitionBlend(", src);
            Assert.DoesNotContain("2.2f", src);
            Assert.DoesNotContain("1.35f", src);
        }

        [Fact]
        public void F_VisualGenerator_ShapeSourcesAreTheThreeExistingOnes()
        {
            string src = ReadSource("src", "SkillOrbitVisual.cs");
            // 造型源三选必须复用既有入口（禁自造第四套造型链）
            Assert.Contains("SkillProjectiles.CreateSwordVisual(", src);
            Assert.Contains("SkillProjectiles.AttachVanillaProjectileVisual(", src);
            Assert.Contains("SkillProjectileExtras.Parse(", src);
        }

        [Fact]
        public void F_Channel_OrbitLifecycleWired()
        {
            string src = ReadSource("src", "DdPrimitiveChannel.cs");
            // 创建判据单源 + 三处生命周期（建 / 发 / 收）
            Assert.Contains("SkillOrbitVisualRules.IsEnabled(d)", src);
            Assert.Contains("_orbit.NotifyFire(", src);
            Assert.Contains("_orbit.BeginRelease();", src);
            Assert.Contains("_orbit.Kill();", src);
            // 创建点必须在 InitFromPlan 内（引导被状态机正式开启之后），不能在别处再建一份
            string init = SourceLockKit.ExtractMethodBody(src, "public void InitFromPlan(SkillExecutionContext ctx)");
            Assert.Contains("SkillOrbitVisualRules.IsEnabled(d)", init);
            // 取消路径必须清场（独立根对象不随引导 GameObject 销毁）
            string cancel = SourceLockKit.ExtractMethodBody(src, "protected override void OnCancel()");
            Assert.Contains("_orbit.Kill();", cancel);
        }

        [Fact]
        public void F_VisualGenerator_AppliesFireTransition()
        {
            // 批 B3 变异靶③（施工时亲放）：只「记住发射时不把这张记分牌用上」不算接线——
            // 本锁钉死「过渡权重来自 Core 单源，且真的进了旋转插值」，否则摘掉那行 Slerp 仍然是绿的。
            string src = SourceLockKit.ExtractMethodBody(ReadSource("src", "SkillOrbitVisual.cs"), "void Update()");
            Assert.Contains("SkillOrbitVisualRules.FireTransitionBlend(now - _fireAt)", src);
            Assert.Contains("Quaternion.Slerp(orbit, fireRot, blend)", src);
            // 取向分派必须真读四值枚举（禁“随便朝个向”）
            string rot = SourceLockKit.ExtractMethodBody(ReadSource("src", "SkillOrbitVisual.cs"),
                "private Quaternion OrbitRotation(int index, float now, Vector3 center, Vector3 pos, Vector3 aim)");
            Assert.Contains("SkillOrbitFacingMode.Up", rot);
            Assert.Contains("SkillOrbitFacingMode.Down", rot);
            Assert.Contains("SkillOrbitFacingMode.Outward", rot);
        }

        // ============================================================================================
        // ⑦ DdChargedSwords 冻结（本批禁动，legacy 聚剑视觉逐字保留）
        // ============================================================================================

        [Fact]
        public void G_DdChargedSwords_Frozen()
        {
            string src = ReadSource("src", "SkillProjectiles.cs");
            // 旧环绕段逐字仍在（半径/角速/浮动/朝下 180°；drain 曲线锁也钉在这段附近）
            Assert.Contains("float ang = Time.time * 2.2f + i * Mathf.PI * 2f / Mathf.Max(1, swords.Count);", src);
            Assert.Contains("+ new Vector3(Mathf.Cos(ang) * 1.0f, Mathf.Sin(Time.time * 3f + i) * 0.2f, Mathf.Sin(ang) * 1.0f);", src);
            Assert.Contains("swords[i].transform.rotation = Quaternion.Euler(0f, ang * Mathf.Rad2Deg, 180f);", src);
            // 通用生成器不许把触手伸进 legacy 文件（SkillProjectiles.cs 零 guide_orbit 引用）
            Assert.DoesNotContain("GuideOrbitParamKey", src);
            Assert.DoesNotContain("SkillOrbitVisualRules", src);
        }

        // ============================================================================================
        // ⑧ 描述层：引导×投射物讲清「先引导后齐射」+ 环绕视觉有话说
        // ============================================================================================

        [Fact]
        public void H_Description_ChannelCarrierLeadAndOrbitNote()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                Delivery = SkillDelivery.Projectile,
                SpiritDrainPerSec = 11f,
                DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { SkillChannelCarrierRules.ChannelHoldParamKey, "1" },
                    { "duration", "6" },
                    { "speed", "24" },
                    { "count", "1" }
                },
                Payloads = new List<SkillDefPayloadV3>
                {
                    new SkillDefPayloadV3
                    {
                        Kind = SkillPayloadKind.Damage,
                        Params = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            { "scale", "1.76" }, { "type", "slash" }
                        }
                    }
                }
            };

            string text = SkillForgeDescription.Generate(def);
            Assert.Contains("引导 6 秒", text);
            Assert.Contains("发射", text);
            Assert.Contains("投射物", text);
            Assert.DoesNotContain("剑阵绕身", text);   // 未开环绕 ⇒ 不许自己加戏

            def.DeliveryParams[SkillChannelCarrierRules.GuideOrbitParamKey] = "1";
            text = SkillForgeDescription.Generate(def);
            Assert.Contains("引导 6 秒", text);
            Assert.Contains("剑阵绕身", text);

            // legacy 无载体引导句不变（批 B5a 前的现库口径）
            var legacy = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                Delivery = SkillDelivery.ChannelHold,
                DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal) { { "duration", "6" } },
                Payloads = new List<SkillDefPayloadV3>()
            };
            Assert.Equal("引导 6 秒后释放", SkillForgeDescription.Generate(legacy));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static ForgeFieldMeta MetaOf(string layer, string field)
        {
            List<ForgeFieldMeta> rows = ForgeFieldMetaTable.ForLayer(layer);
            for (int i = 0; i < rows.Count; i++)
            {
                if (string.Equals(rows[i].Field, field, StringComparison.Ordinal)) return rows[i];
            }
            return null;
        }

        private static SkillPrimitivePlan CompileProjectilePlan(string deliveryParams)
        {
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile, deliveryParams, out map, out error), error);

            List<SkillPayloadSpec> payloads;
            Assert.True(SkillParamRules.TryParsePayloads("damage:scale=1.76,type=slash", out payloads, out error), error);

            var row = new ActiveSkillRowV2
            {
                SkillId = "W98_B3_orbit",
                Targeting = SkillTargeting.Self,
                TargetParams = SkillParamMap.Empty,
                Delivery = SkillDelivery.Projectile,
                DeliveryParams = map,
                Payloads = payloads
            };
            SkillPrimitivePlan plan;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);
            return plan;
        }

        private static ForgeJsonValue BuildLegacyProjectileRow(string skillId)
        {
            ForgeJsonValue node = ForgeJsonValue.NewObject();
            node.SetString("type", "active");
            node.SetString("skill_id", skillId);
            node.SetNumber("def_version", 1);
            node.SetString("name", skillId);
            node.SetString("targeting", "enemy_line");
            node.Set("target_params", ForgeJsonValue.NewObject());
            node.SetString("delivery", "projectile");
            node.Set("delivery_params", ForgeJsonValue.NewObject());
            ForgeJsonValue dmg = ForgeJsonValue.NewObject();
            dmg.SetString("kind", "damage");
            var prms = ForgeJsonValue.NewObject();
            prms.SetString("scale", "1.76");
            prms.SetString("type", "slash");
            dmg.Set("params", prms);
            var payloads = ForgeJsonValue.NewArray();
            payloads.ArrayAdd(dmg);
            node.Set("payloads", payloads);
            node.Set("empower", ForgeJsonValue.NewObject());
            node.SetBool("desc_auto", true);
            return node;
        }

        private static ForgeJsonValue MigrateOneRow(ForgeJsonValue row)
        {
            var lib = ForgeJsonValue.NewObject();
            lib.SetNumber("version", 1);
            var skills = ForgeJsonValue.NewArray();
            skills.ArrayAdd(row);
            lib.Set("skills", skills);

            string stagedText;
            ForgeMigrationReport report;
            string error;
            Assert.True(ForgeSkillMigrator.TryMigrateLibrary(lib.ToJson(), out stagedText, out report, out error), error);

            List<ForgeJsonValue> defs;
            int version;
            Assert.True(ForgeSkillJson.TryParseLibrary(stagedText, out defs, out version, out error), error);
            Assert.Single(defs);
            return defs[0];
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return Utf8NoBom.GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
