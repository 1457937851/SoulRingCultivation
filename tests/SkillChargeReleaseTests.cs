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
    /// D22/F10：**引导蓄力齐放**（`delivery_params.charge_release="1"` / v4 `delivery.projectile.charge_release`）锁面。
    ///
    /// 锁靶面：
    /// <list type="bullet">
    /// <item>语法/键面：`charge_release` 进 DeliveryParamKeys + flag 族 + 引导修饰键组（非形态专属）。</item>
    /// <item>Core 规则单源 <see cref="SkillChargeReleaseRules"/>：蓄力拍数累计（每拍 +max(1,count)）/ 上限 12（=
    ///   <see cref="OrbitVolleyRules.MaxVolleyCount"/>）/ 松手发数 / 视觉剑数；0 拍 = 不发。</item>
    /// <item>meta / 绑定：delivery.projectile 加行（Toggle，缺省 0，when 同 guide_orbit）+ 读写往返 + 中文标签。</item>
    /// <item>迁移器 / 适配器往返：v3 charge_release="1" → v4 true → v3 "1"；未写不落键（稀疏）。</item>
    /// <item>内置库：W01_A02a / W19_A02a 两条都开；W01 自动描述含蓄力齐放句且与生成器逐字一致。</item>
    /// <item>运行期源码锁：DdPrimitiveChannel 蓄力分支只累计不发弹、OnRelease 一次 SpawnVolley(shots)、
    ///   0 把提示 custom_charge_none；DdOrbitVisual 动态剑数 SetCount（纯视觉）；SpawnVolley 可选把数参。</item>
    /// </list>
    /// 本类只读文件/纯函数，无进程级静态账本 ⇒ 不挂 [Collection]。
    /// </summary>
    public sealed class SkillChargeReleaseTests
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        // ============================================================================================
        // ① 键面：语法白名单 / flag 族 / 引导修饰键组 / 非形态专属
        // ============================================================================================

        [Fact]
        public void A_Key_RegisteredInWhitelistFlagFamilyAndCarrierGroup()
        {
            Assert.Equal("charge_release", SkillChannelCarrierRules.ChargeReleaseParamKey);
            Assert.Contains(SkillChannelCarrierRules.ChargeReleaseParamKey, SkillParamRules.DeliveryParamKeys);
            Assert.True(SkillParamRules.IsFlagParamKey(SkillChannelCarrierRules.ChargeReleaseParamKey));
            Assert.False(SkillParamRules.IsNumericParamKey(SkillChannelCarrierRules.ChargeReleaseParamKey));
            Assert.False(SkillParamRules.IsSymbolicDeliveryKey(SkillChannelCarrierRules.ChargeReleaseParamKey));
            Assert.True(SkillChannelCarrierRules.IsChannelCarrierKey(SkillChannelCarrierRules.ChargeReleaseParamKey));
            Assert.Contains(SkillChannelCarrierRules.ChargeReleaseParamKey, SkillChannelCarrierRules.ChannelCarrierParamKeys);

            // 跨载体共用（同 guide_orbit 先例）⇒ 不进形态专属表（专属键冻结数仍 11）
            SkillDelivery ignoredOwner;
            Assert.False(SkillParamRules.TryGetDeliveryExclusiveOwner(SkillChannelCarrierRules.ChargeReleaseParamKey, out ignoredOwner));
            Assert.Equal(11, SkillParamRules.DeliveryExclusiveParamKeys.Count);
            Assert.Empty(SkillParamRules.SelfCheck());
        }

        [Fact]
        public void B_Syntax_AcceptsFlagOne_RejectsNonFlag()
        {
            SkillParamMap map;
            string error;
            // 引导×投射物 + charge_release=1 合法
            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=24;count=1;interval=0.5;duration=6;channel_hold=1;guide_orbit=1;charge_release=1",
                out map, out error), error);
            // flag 族值域：只能 0/1（写 "true" 会静默读假 ⇒ 语法层拒）
            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=24;duration=6;channel_hold=1;charge_release=true", out map, out error));
            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=24;duration=6;channel_hold=1;charge_release=2", out map, out error));
        }

        // ============================================================================================
        // ② Core 规则：累计 / 上限 12 / 松手发数 / 视觉剑数
        // ============================================================================================

        [Fact]
        public void C_Rules_AccumulateHoldReleaseAndCap()
        {
            // 上限单源 = OrbitVolleyRules.MaxVolleyCount（12）；禁另造第二个数
            Assert.Equal(12, SkillChargeReleaseRules.MaxChargeShots);
            Assert.Equal(OrbitVolleyRules.MaxVolleyCount, SkillChargeReleaseRules.MaxChargeShots);

            // 蓄力不射：每拍只累计（count=1 ⇒ 每拍 +1）；6 拍 = 6 把
            int pending = 0;
            for (int i = 0; i < 6; i++) pending = SkillChargeReleaseRules.AddPending(pending, 1);
            Assert.Equal(6, pending);
            // 松手一波齐放 6 把
            Assert.Equal(6, SkillChargeReleaseRules.ResolveReleaseShots(pending));

            // 上限保护：按住 30 拍仍钳在 12 把（不无限累加）
            for (int i = 0; i < 24; i++) pending = SkillChargeReleaseRules.AddPending(pending, 1);
            Assert.Equal(12, pending);
            Assert.Equal(12, SkillChargeReleaseRules.ResolveReleaseShots(pending));

            // 一拍没蓄到（0 拍）= 0 把 ⇒ 不发
            Assert.Equal(0, SkillChargeReleaseRules.ResolveReleaseShots(0));
            Assert.Equal(0, SkillChargeReleaseRules.ResolveReleaseShots(-3));

            // 脏 pending 超上限 ⇒ 松手发数仍钳 12
            Assert.Equal(12, SkillChargeReleaseRules.ResolveReleaseShots(99));

            // 每拍把数：count 缺省/非正 ⇒ 1；count>1 每拍多把、仍钳 12
            Assert.Equal(1, SkillChargeReleaseRules.PerTickShots(0));
            Assert.Equal(1, SkillChargeReleaseRules.PerTickShots(-2));
            Assert.Equal(3, SkillChargeReleaseRules.PerTickShots(3));
            int wide = 0;
            for (int i = 0; i < 10; i++) wide = SkillChargeReleaseRules.AddPending(wide, 3);
            Assert.Equal(12, wide);
            Assert.Equal(6, SkillChargeReleaseRules.AddPending(3, 3));   // 正常累加不被上限误伤

            // 非法/负数 pending 起步不炸
            Assert.Equal(1, SkillChargeReleaseRules.AddPending(-5, 1));
        }

        [Fact]
        public void D_Rules_VisualSwordCount_ZeroStartStepOneAndClamp()
        {
            // 0 拍 = 0 把（剑圈从空开始，每蓄一拍 +1）
            Assert.Equal(0, SkillChargeReleaseRules.VisualSwordCount(0));
            int pending = 0;
            for (int tick = 1; tick <= 12; tick++)
            {
                pending = SkillChargeReleaseRules.AddPending(pending, 1);
                Assert.Equal(tick, SkillChargeReleaseRules.VisualSwordCount(pending));
            }
            // 脏值超界仍钳 MaxVisualSwords（13）
            Assert.Equal(SkillOrbitVisualRules.MaxVisualSwords, SkillChargeReleaseRules.VisualSwordCount(999));
        }

        [Fact]
        public void E_DeliveryPlan_ReadsChargeReleaseFlag_StrictOneOnly()
        {
            // 缺键 / "0" / "true"（JSON bool 字符串化陷阱）都不算开；只认字面 "1"
            Assert.False(Plan("speed=24;count=1").Delivery.ChargeRelease);
            Assert.False(Plan("speed=24;count=1;charge_release=0").Delivery.ChargeRelease);
            // "true" 在语法层就被 flag 值域拒（见 B 测试）；此处绕开语法层直构 DeliveryPlan，
            // 钉运行期读侧只认字面 "1"（JSON bool 字符串化 "true" 静默读假是已知陷阱，不能宽容）。
            var loose = new DeliveryPlan(SkillDelivery.Projectile, 1, 0.5f, 6f, 24f, 0f, 0f, 0f, 0, 0f, false, false, 0.5f, 0f, false,
                "speed=24;charge_release=true");
            Assert.False(loose.ChargeRelease);
            SkillPrimitivePlan on = Plan("speed=24;count=1;interval=0.5;duration=6;channel_hold=1;guide_orbit=1;charge_release=1");
            Assert.True(on.Delivery.ChargeRelease);
            Assert.True(on.Delivery.IsChannel);
            Assert.True(on.Delivery.GuideOrbit);
            Assert.True(SkillChargeReleaseRules.IsChargeRelease(on.Delivery));
            // 定义侧孪生（字典版）同口径
            var dp = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SkillChannelCarrierRules.ChargeReleaseParamKey, "1" }
            };
            Assert.True(SkillChannelCarrierRules.IsChargeReleaseOn(dp));
            dp[SkillChannelCarrierRules.ChargeReleaseParamKey] = "true";
            Assert.False(SkillChannelCarrierRules.IsChargeReleaseOn(dp));
            Assert.False(SkillChannelCarrierRules.IsChargeReleaseOn(null));
        }

        // ============================================================================================
        // ③ meta + 绑定 + 标签
        // ============================================================================================

        [Fact]
        public void F_MetaAndBinding_ToggleDefault0_SameVisibleWhenAsGuideOrbit()
        {
            ForgeFieldMeta meta = MetaOf(ForgeFieldMetaTable.LayerDeliveryProjectile, "charge_release");
            Assert.NotNull(meta);
            Assert.Equal("蓄力齐放", meta.Label);
            Assert.Equal(ForgeControlKind.Toggle, meta.Control);
            Assert.Equal("0", meta.Default);
            Assert.Equal("delivery.common.kind = projectile && trigger.kind = channel_hold", meta.VisibleWhen);
            Assert.Equal(MetaOf(ForgeFieldMetaTable.LayerDeliveryProjectile, "guide_orbit").VisibleWhen, meta.VisibleWhen);
            Assert.Equal("蓄力齐放", SkillForgeFieldLabels.ParamKey(SkillChannelCarrierRules.ChargeReleaseParamKey));

            ForgeLayerBinding binding = ForgePanelLayerMap.Find(ForgeFieldMetaTable.LayerDeliveryProjectile, "charge_release");
            Assert.NotNull(binding);
            Assert.Equal(ForgeV3Slot.DeliveryParam, binding.Slot);
            Assert.Equal("delivery_params.charge_release", binding.Path);
            Assert.True(binding.MetaBacked);

            // 读写往返（同 guide_orbit 先例：写 "1" 进字典、读回 "1"、写空串删键）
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
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "charge_release", "1"));
            Assert.Equal("1", def.DeliveryParams["charge_release"]);
            string value;
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "charge_release", out value));
            Assert.Equal("1", value);
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "charge_release", ""));
            Assert.False(def.DeliveryParams.ContainsKey("charge_release"));
        }

        [Fact]
        public void G_VisibleWhenEvaluator_ShowsOnlyOnProjectileChannel()
        {
            ForgeFieldMeta meta = MetaOf(ForgeFieldMetaTable.LayerDeliveryProjectile, "charge_release");
            ForgeVisibleContext ctx = ForgeVisibleContext.FromMetaDefaults();
            ctx.Set("delivery.common", "kind", "projectile");
            ctx.Set("trigger", "kind", "channel_hold");
            Assert.True(ForgeVisibleWhenEvaluator.Evaluate(ForgeFieldMetaTable.LayerDeliveryProjectile, meta.VisibleWhen, ctx));
            ctx.Set("trigger", "kind", "instant");
            Assert.False(ForgeVisibleWhenEvaluator.Evaluate(ForgeFieldMetaTable.LayerDeliveryProjectile, meta.VisibleWhen, ctx));
            ctx.Set("trigger", "kind", "channel_hold");
            ctx.Set("delivery.common", "kind", "instant");
            Assert.False(ForgeVisibleWhenEvaluator.Evaluate(ForgeFieldMetaTable.LayerDeliveryProjectile, meta.VisibleWhen, ctx));
        }

        // ============================================================================================
        // ④ 迁移器 / 适配器往返 + 稀疏缺省
        // ============================================================================================

        [Fact]
        public void H_Migrator_MovesChargeRelease_DefaultStaysSparse()
        {
            ForgeJsonValue row = BuildLegacyProjectileRow("W98_F10a");
            row.Member("delivery_params").SetString("charge_release", "1");
            ForgeJsonValue staged = MigrateOneRow(row);
            ForgeJsonValue projectile = staged.Member("delivery").Member("projectile");
            Assert.NotNull(projectile);
            Assert.True(projectile.BoolOr("charge_release", false), "v4 必须保住 charge_release");

            SkillDefV3 back;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptDefinition(staged, out back, out error), error);
            Assert.Equal("1", back.DeliveryParams["charge_release"]);

            // 未写 ⇒ v4 不落键、v3 不落键（零字节变化前提）
            ForgeJsonValue off = BuildLegacyProjectileRow("W98_F10b");
            ForgeJsonValue stagedOff = MigrateOneRow(off);
            Assert.False(stagedOff.Member("delivery").Member("projectile").Has("charge_release"));
            SkillDefV3 backOff;
            Assert.True(ForgeToV3Adapter.TryAdaptDefinition(stagedOff, out backOff, out error), error);
            Assert.False(backOff.DeliveryParams.ContainsKey("charge_release"));
        }

        // ============================================================================================
        // ⑤ 内置库两条万剑归宗 + 自动描述
        // ============================================================================================

        [Fact]
        public void I_BuiltinLibrary_TwoWanjianRows_EnableChargeRelease()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult load = SkillBaselineFile.Load(path);
            Assert.True(load.Ok, "v4 内置库载入失败：" + load.Status + " " + load.Error);
            foreach (string id in new[] { "W01_A02a", "W19_A02a" })
            {
                SkillDefV3 def = null;
                for (int i = 0; i < load.Defs.Count; i++)
                {
                    if (string.Equals(load.Defs[i].SkillId, id, StringComparison.Ordinal)) { def = load.Defs[i]; break; }
                }
                Assert.NotNull(def);
                string cr;
                Assert.True(def.DeliveryParams.TryGetValue(SkillChannelCarrierRules.ChargeReleaseParamKey, out cr),
                    id + " 缺 charge_release（v4 经适配器应还原成 delivery_params.charge_release=1）");
                Assert.Equal("1", cr);
                Assert.Equal("1", def.DeliveryParams[SkillChannelCarrierRules.GuideOrbitParamKey]);
            }

            // W01_A02a desc_auto=true ⇒ 自动描述随动（v4 落盘 display_desc 与生成器逐字一致，且含蓄力句）
            SkillDefV3 w01 = Find(load.Defs, "W01_A02a");
            string generated = SkillForgeDescription.Generate(w01);
            Assert.Contains("引导期间只蓄不发，松手时一次齐放（最多 12 把）", generated);
            Assert.Contains("引导期剑阵绕身", generated);
            Assert.True(w01.DescAuto, "W01_A02a 是 desc_auto=true 行");
            Assert.Equal(generated, w01.DisplayDesc);
            // W19_A02a desc_auto=false（固定文案）⇒ 生成器有该句但落盘不被改写
            SkillDefV3 w19 = Find(load.Defs, "W19_A02a");
            Assert.Contains("引导期间只蓄不发，松手时一次齐放（最多 12 把）", SkillForgeDescription.Generate(w19));
        }

        // ============================================================================================
        // ⑥ 运行期源码锁（宿主行为：不逐拍发弹 / 松手一次齐放 / 取消不发 / 剑数逐拍 +1）
        // ============================================================================================

        [Fact]
        public void J_ChannelPulse_ChargeBranchAccumulatesOnly_NoPerTickSpawn()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "DdPrimitiveChannel.cs"));
            string body = SourceLockKit.ExtractMethodBody(src, "private void ExecutePulseWith(SkillTargetSelection sel)");

            int chargeAt = body.IndexOf("SkillChargeReleaseRules.IsChargeRelease(delivery)", StringComparison.Ordinal);
            Assert.True(chargeAt > 0, "ExecutePulseWith 缺蓄力分支判据");
            Assert.Contains("SkillChargeReleaseRules.AddPending(_pendingShots, delivery.Count)", body);
            Assert.Contains("_orbit.SetCount(SkillChargeReleaseRules.VisualSwordCount(_pendingShots))", body);

            // 蓄力分支内不得发弹：从判据到非蓄力 else 分支起点之间不得出现 SpawnVolley
            int spawnAt = body.IndexOf("DdPrimitiveProjectile.SpawnVolley(_ctx);", StringComparison.Ordinal);
            Assert.True(spawnAt > chargeAt, "非蓄力 SpawnVolley 必须排在蓄力分支之后（否则蓄力态仍逐拍发弹）");
            string chargeRegion = body.Substring(chargeAt, spawnAt - chargeAt);
            Assert.DoesNotContain("SpawnVolley", chargeRegion);
            // 蓄力分支也要刷新环绕剑数（逐拍 +1 把）
            Assert.Contains("SetCount", chargeRegion);
            // 非蓄力分支仍保留 NotifyFire（旧行为不变）
            Assert.Contains("_orbit.NotifyFire(_ctx.Forward)", body.Substring(spawnAt));

            // 「扣魂照旧」：扣魂在 Update 的 HitTick 分支里、ExecutePulse 之前（与本分支无关，蓄力态同样逐拍扣）
            string update = SourceLockKit.ExtractMethodBody(src, "void Update()");
            int spendAt = update.IndexOf("SkillSystem.SpendSpirit(soul, _sm.SpiritDrainPerSec", StringComparison.Ordinal);
            int pulseAt = update.IndexOf("ExecutePulse(tick.Elapsed);", StringComparison.Ordinal);
            Assert.True(spendAt > 0 && pulseAt > spendAt, "扣魂必须先于 ExecutePulse（蓄力态逐拍照旧扣魂）");
            // 蓄力分支只读 delivery.Count（不加条件跳过扣魂）：Update 的扣魂段不含蓄力判断
            string spendRegion = update.Substring(spendAt, pulseAt - spendAt);
            Assert.DoesNotContain("ChargeRelease", spendRegion);
        }

        [Fact]
        public void K_OnRelease_FiresAllAtOnce_ZeroShowsNoSwordMessage()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "DdPrimitiveChannel.cs"));
            string body = SourceLockKit.ExtractMethodBody(src, "protected override void OnRelease()");

            Assert.Contains("SkillChargeReleaseRules.IsChargeRelease(_ctx.Plan.Delivery)", body);
            Assert.Contains("SkillChargeReleaseRules.ResolveReleaseShots(_pendingShots)", body);
            Assert.Contains("DdPrimitiveProjectile.SpawnVolley(_ctx, shots);", body);
            Assert.Contains("L.T(\"custom_charge_none\")", body);
            // 齐放必须在 Orbit 收尾（BeginRelease）之前（发射朝向过渡与整波同帧）
            int fireAt = body.IndexOf("SpawnVolley(_ctx, shots)", StringComparison.Ordinal);
            int beginAt = body.IndexOf("_orbit.BeginRelease()", StringComparison.Ordinal);
            Assert.True(fireAt > 0 && beginAt > fireAt, "蓄力齐放必须在环绕件收尾之前");
            // 蓄力态不得再走通用「释放终段脉冲」（否则两类发射叠加）——ExecutePulseWith 只应在非蓄力 else 分支出现一次
            Assert.Equal(1, CountOf(body, "ExecutePulseWith(sel);"));
        }

        [Fact]
        public void L_CancelPath_NeverFires_OnCancelOnlyKillsOrbit()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "DdPrimitiveChannel.cs"));
            string cancelBody = SourceLockKit.ExtractMethodBody(src, "protected override void OnCancel()");
            Assert.Contains("_orbit.Kill()", cancelBody);
            Assert.DoesNotContain("SpawnVolley", cancelBody);
            // 基类 Cancel 走 OnCancel（不调 OnRelease）：取消/打断判 Cancel 时已蓄把数直接丢
            string baseSrc = SourceLockKit.StripComments(ReadSource("src", "SkillProjectiles.cs"));
            string baseCancel = SourceLockKit.ExtractMethodBody(baseSrc, "public virtual void Cancel()");
            Assert.Contains("OnCancel();", baseCancel);
            Assert.DoesNotContain("OnRelease();", baseCancel);
            // 打断矩阵命中 Release（still_release / release_on_interrupt）时才经 OnRelease 齐放
            string releaseBody = SourceLockKit.ExtractMethodBody(baseSrc, "public virtual void Release()");
            Assert.Contains("OnRelease();", releaseBody);
        }

        [Fact]
        public void M_IntervalZero_StillGetsHitTickFallback_ChargeDoesNotDependOnIntervalZero()
        {
            // interval=0（或缺失）时 InitFromPlan 回落 0.5 秒（ChannelTickDefaultSeconds）再喂状态机 ⇒ 仍会出 HitTick
            // （蓄力拍数累计复用 HitTick，不靠「interval=0 也出拍」这种假前提；状态机对 TickInterval<=0 不出 HitTick）。
            string src = SourceLockKit.StripComments(ReadSource("src", "DdPrimitiveChannel.cs"));
            string init = SourceLockKit.ExtractMethodBody(src, "public void InitFromPlan(SkillExecutionContext ctx)");
            Assert.Contains("float tickInt = d.TickInterval > 0f ? d.TickInterval : SkillChannelCarrierRules.ChannelTickDefaultSeconds;", init);
            Assert.Contains("_sm.Begin(ctx.Plan.SkillId, maxDur, rooting, drainPerSec, tickInt, StartedAt);", init);

            // 状态机实跑：TickInterval=0.5 连续步进 ⇒ 每满 0.5 秒一发 HitTick；TickInterval=0 ⇒ 永不出（负控）
            var sm = new SkillChannelStateMachine();
            sm.Begin("f10", 6f, false, 11f, 0.5f, 0f);
            int hits = 0;
            for (int i = 0; i < 120; i++)   // 120 × 0.05s = 6s（未到期前统计）
            {
                SkillChannelTick t = sm.Tick(i * 0.05f + 0.05f, 0.05f, 100f, false, false, false, false);
                if (t.Action == SkillChannelAction.HitTick) hits++;
            }
            Assert.True(hits >= 10, "0.5s tick 在 6s 内应至少 10 拍，实得 " + hits);

            var zero = new SkillChannelStateMachine();
            zero.Begin("f10z", 6f, false, 11f, 0f, 0f);
            for (int i = 0; i < 40; i++)
            {
                SkillChannelTick t = zero.Tick(i * 0.05f + 0.05f, 0.05f, 100f, false, false, false, false);
                Assert.NotEqual(SkillChannelAction.HitTick, t.Action);
            }
        }

        [Fact]
        public void N_SpawnVolley_HasOptionalCountOverride()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "SkillPrimitiveComponents.cs"));
            string body = SourceLockKit.ExtractMethodBody(src, "public static void SpawnVolley(SkillExecutionContext ctx, int countOverride = 0)");
            Assert.Contains("int count = countOverride > 0 ? countOverride : (d.Count > 0 ? d.Count : 1);", body);
            // 随动记录（联机表现 C · Wave 2 批 B）：12° 总弧单源搬到 Core SkillVolleyLayoutRules，
            // SpawnVolley 改调 ResolveSpreadDeg（值域不变，仍是 12°/0° 定值）。
            Assert.Contains("float spreadDeg = SkillVolleyLayoutRules.ResolveSpreadDeg(count);", body);
            Assert.Equal(12f, SkillVolleyLayoutRules.SpreadTotalDegMultiShot);
            Assert.Equal(0f, SkillVolleyLayoutRules.SpreadTotalDegSingleShot);
        }

        [Fact]
        public void O_OrbitVisual_DynamicSwordCount_IsPurePresentation()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "SkillOrbitVisual.cs"));
            Assert.Contains("public void SetCount(int count)", src);
            Assert.Contains("SkillOrbitVisualRules.MaxVisualSwords", src);
            string init = SourceLockKit.ExtractMethodBody(src, "public void Init(SkillExecutionContext ctx)");
            Assert.Contains("_count = d.ChargeRelease ? 0 : SkillOrbitVisualRules.VisualCount(d);", init);
            // 负控（与 SkillOrbitVisualTests 同口径）：动态剑数也不得引入 gameplay 符号
            foreach (string forbidden in new[] { "CombatDamageApplier", "SkillPayloadExecutor", "SpawnVolley", "HitData", "SpendSpirit", "SkillSystem." })
            {
                Assert.DoesNotContain(forbidden, src);
            }
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillPrimitivePlan Plan(string deliveryParams)
        {
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile, deliveryParams, out map, out error), error);
            List<SkillPayloadSpec> payloads;
            Assert.True(SkillParamRules.TryParsePayloads("damage:scale=1.76,type=slash", out payloads, out error), error);
            var row = new ActiveSkillRowV2
            {
                SkillId = "W98_F10_charge",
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

        private static ForgeFieldMeta MetaOf(string layer, string field)
        {
            foreach (ForgeFieldMeta m in ForgeFieldMetaTable.All)
            {
                if (string.Equals(m.Layer, layer, StringComparison.Ordinal) && string.Equals(m.Field, field, StringComparison.Ordinal))
                    return m;
            }
            return null;
        }

        private static SkillDefV3 Find(IReadOnlyList<SkillDefV3> defs, string id)
        {
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, id, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("库里找不到技能：" + id);
            return null;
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
            ForgeJsonValue dp = ForgeJsonValue.NewObject();
            dp.SetString("speed", "24");
            dp.SetString("count", "1");
            dp.SetString("interval", "0.5");
            dp.SetString("duration", "6");
            dp.SetString("channel_hold", "1");
            dp.SetString("guide_orbit", "1");
            dp.SetString("lock_move", "0");
            node.Set("delivery_params", dp);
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

        private static int CountOf(string text, string needle)
        {
            int n = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return n;
                n++;
                at = hit + needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
