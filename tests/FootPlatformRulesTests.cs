using System;
using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C 波 · S6 · C6（脚下平台）**Core 规则测试**（规格 §6.6）：
    /// 键名单源 / 模式词表 / 锚点解算（air/water/液体无效回落/地面让位）/ 让位判定 /
    /// 「站在真实地形」判定 / 下降门 / 跟随门 / 钳制 / 载荷解析 + lint 出码。
    ///
    /// <para><b>宿主面</b>（建本地 GameObject、写 transform、读 Crouch）在
    /// <see cref="FootPlatformLockTests"/> 源码锁；端内验收（W4：空中开板走两步不下坠、蹲下降、
    /// 关开关立刻坠落、水面不游泳、斜坡不被顶飞）归串行回归。</para>
    /// </summary>
    public sealed class FootPlatformRulesTests
    {
        // ============================================================================================
        // 一、键名与词表单源
        // ============================================================================================

        [Fact]
        public void Keys_AreExactlyTheSpecThree()
        {
            Assert.Equal("platform_mode", FootPlatformRules.ModeKey);
            Assert.Equal("platform_thickness", FootPlatformRules.ThicknessKey);
            Assert.Equal("descend_speed", FootPlatformRules.DescendKey);
        }

        [Fact]
        public void ModeVocabulary_IsExactlyAirWater()
        {
            Assert.Equal(new[] { "air", "water" }, FootPlatformRules.ModeWireNames.ToArray());
            Assert.Equal("air, water", FootPlatformRules.ModeWireList);
        }

        [Fact]
        public void TryParseMode_AcceptsOnlyAirWater_CaseInsensitiveTrimmed()
        {
            FootPlatformMode mode;
            Assert.True(FootPlatformRules.TryParseMode("air", out mode));
            Assert.Equal(FootPlatformMode.Air, mode);
            Assert.True(FootPlatformRules.TryParseMode("WATER", out mode));
            Assert.Equal(FootPlatformMode.Water, mode);
            Assert.True(FootPlatformRules.TryParseMode("  Air  ", out mode));
            Assert.Equal(FootPlatformMode.Air, mode);

            // 空 / null / 脏值都拒绝（严格口径；「缺省=air」由 ResolveMode 单独承担）
            Assert.False(FootPlatformRules.TryParseMode("", out mode));
            Assert.False(FootPlatformRules.TryParseMode(null, out mode));
            Assert.False(FootPlatformRules.TryParseMode("sky", out mode));
            Assert.True(FootPlatformRules.TryParseMode("air ", out mode)); // 两端空白忽略
            Assert.Equal(FootPlatformMode.Air, mode);
        }

        [Fact]
        public void ResolveMode_DirtyOrMissing_FallsBackToAir()
        {
            Assert.Equal(FootPlatformMode.Air, FootPlatformRules.ResolveMode(null));
            Assert.Equal(FootPlatformMode.Air, FootPlatformRules.ResolveMode(""));
            Assert.Equal(FootPlatformMode.Air, FootPlatformRules.ResolveMode("lava"));
            Assert.Equal(FootPlatformMode.Water, FootPlatformRules.ResolveMode("water"));
        }

        [Fact]
        public void ToWire_RoundTripsVocabulary()
        {
            Assert.Equal("air", FootPlatformRules.ToWire(FootPlatformMode.Air));
            Assert.Equal("water", FootPlatformRules.ToWire(FootPlatformMode.Water));
            Assert.Equal("air", FootPlatformRules.ToWire((FootPlatformMode)99)); // 非法枚举回落 air
        }

        // ============================================================================================
        // 二、钳制
        // ============================================================================================

        [Fact]
        public void ClampThickness_ClampsAndSanitizes()
        {
            Assert.Equal(FootPlatformRules.DefaultThickness, FootPlatformRules.ClampThickness(float.NaN));
            Assert.Equal(FootPlatformRules.DefaultThickness, FootPlatformRules.ClampThickness(float.PositiveInfinity));
            Assert.Equal(FootPlatformRules.MinThickness, FootPlatformRules.ClampThickness(0.01f));
            Assert.Equal(FootPlatformRules.MaxThickness, FootPlatformRules.ClampThickness(99f));
            Assert.Equal(0.3f, FootPlatformRules.ClampThickness(0.3f), 4);
        }

        [Fact]
        public void ClampDescendSpeed_ClampsAndSanitizes()
        {
            Assert.Equal(FootPlatformRules.DefaultDescendSpeed, FootPlatformRules.ClampDescendSpeed(float.NaN));
            Assert.Equal(FootPlatformRules.MinDescendSpeed, FootPlatformRules.ClampDescendSpeed(0.01f));
            Assert.Equal(FootPlatformRules.MaxDescendSpeed, FootPlatformRules.ClampDescendSpeed(99f));
            Assert.Equal(4f, FootPlatformRules.ClampDescendSpeed(4f), 4);
        }

        // ============================================================================================
        // 三、锚点解算（G1/G2/G3 的算术单源）
        // ============================================================================================

        [Fact]
        public void ResolveAnchorY_Air_IsFootMinusThickness()
        {
            // 板底 = 脚底 − 板厚 ⇒ 顶面正好落在脚底（人不会先掉一截）
            float anchor = FootPlatformRules.ResolveAnchorY(FootPlatformMode.Air, 10f, -10000f, 0f, 0.25f, false);
            Assert.Equal(9.75f, anchor, 4);
        }

        [Fact]
        public void ResolveAnchorY_Water_PinsToLiquidPlusOffset()
        {
            float anchor = FootPlatformRules.ResolveAnchorY(FootPlatformMode.Water, 5f, 8f, 0f, 0.25f, false);
            Assert.Equal(8f + FootPlatformRules.WaterSurfaceOffsetMeters, anchor, 4);
        }

        [Fact]
        public void ResolveAnchorY_WaterWithInvalidLiquid_FallsBackToAir()
        {
            // 液体读数 = 原版无水体哨兵 ⇒ 回落 air（规格 §6.8 R3：否则板跟着人沉到地心）
            float anchor = FootPlatformRules.ResolveAnchorY(FootPlatformMode.Water, 5f, -10000f, 0f, 0.25f, false);
            Assert.Equal(4.75f, anchor, 4);
            Assert.False(FootPlatformRules.HasValidWater(-10000f));
            Assert.False(FootPlatformRules.HasValidWater(float.NaN));
            Assert.True(FootPlatformRules.HasValidWater(0.5f));
        }

        [Fact]
        public void ResolveAnchorY_GroundHigherThanAnchor_YieldsToGround()
        {
            // 斜坡/贴墙：地面高过解算锚点 ⇒ 取地面高度（板让位贴地，不把玩家顶起来，G3）
            float anchor = FootPlatformRules.ResolveAnchorY(FootPlatformMode.Air, 10f, -10000f, 10.5f, 0.25f, true);
            Assert.Equal(10.5f, anchor, 4);

            // 地面比锚点低 ⇒ 不参与
            float low = FootPlatformRules.ResolveAnchorY(FootPlatformMode.Air, 10f, -10000f, 9f, 0.25f, true);
            Assert.Equal(9.75f, low, 4);

            // 没有地面命中 ⇒ 不可能产生「地面比脚高」的钳制
            float none = FootPlatformRules.ResolveAnchorY(FootPlatformMode.Air, 10f, -10000f, 99f, 0.25f, false);
            Assert.Equal(9.75f, none, 4);
        }

        [Fact]
        public void ResolveAnchorY_DirtyFootY_PassesThroughUnchanged()
        {
            Assert.True(float.IsNaN(FootPlatformRules.ResolveAnchorY(FootPlatformMode.Air, float.NaN, -10000f, 0f, 0.25f, false)));
        }

        // ============================================================================================
        // 三-b、板底锚点 → 碰撞盒中心（bug-footplatform：宿主曾把板底当板中心写进 transform.y）
        // ============================================================================================

        [Fact]
        public void PlateCenterY_IsAnchorPlusHalfThickness()
        {
            // 板底 9.75 + 板厚 0.25 的一半 = 9.875
            Assert.Equal(9.875f, FootPlatformRules.PlateCenterY(9.75f, 0.25f), 4);
            // 板顶 = 中心 + 板厚的另一半 = 锚点 + 板厚（真碰撞顶面语义）
            float t = FootPlatformRules.DefaultThickness;
            float anchor = 9.75f;
            float center = FootPlatformRules.PlateCenterY(anchor, t);
            Assert.Equal(anchor + t, center + t * 0.5f, 4);
        }

        [Fact]
        public void AirAnchor_ToPlateCenter_PutsRealTopExactlyAtFeet()
        {
            // 端内真凶回归锁：air 模式 anchor = footY − t；宿主写 transform.y 必须走 PlateCenterY，
            // 于是真实碰撞顶面（Cube 中心 + t/2）= footY。旧实现把 anchor 当中心 ⇒ 顶面低 t/2（本断言必红）。
            float footY = 10f;
            float t = FootPlatformRules.DefaultThickness;
            float anchor = FootPlatformRules.ResolveAnchorY(FootPlatformMode.Air, footY, -10000f, 0f, t, false);
            float center = FootPlatformRules.PlateCenterY(anchor, t);
            float realTop = center + t * 0.5f;
            Assert.Equal(footY, realTop, 4);
            // 旧错误写法（中心 = anchor）的顶面 = footY − 0.125：显式钉住它不再成立
            Assert.Equal(0.125f, footY - (anchor + t * 0.5f), 4);
        }

        [Fact]
        public void PlateCenterY_ClampsThicknessLikeClampThickness()
        {
            // 越下界 → MinThickness；越上界 → MaxThickness
            Assert.Equal(5f + FootPlatformRules.MinThickness * 0.5f,
                FootPlatformRules.PlateCenterY(5f, 0.01f), 4);
            Assert.Equal(5f + FootPlatformRules.MaxThickness * 0.5f,
                FootPlatformRules.PlateCenterY(5f, 99f), 4);
            // 脏厚度（NaN / ±Inf）⇒ ClampThickness 回落缺省
            Assert.Equal(5f + FootPlatformRules.DefaultThickness * 0.5f,
                FootPlatformRules.PlateCenterY(5f, float.NaN), 4);
            Assert.Equal(5f + FootPlatformRules.DefaultThickness * 0.5f,
                FootPlatformRules.PlateCenterY(5f, float.PositiveInfinity), 4);
            Assert.Equal(5f + FootPlatformRules.DefaultThickness * 0.5f,
                FootPlatformRules.PlateCenterY(5f, float.NegativeInfinity), 4);
        }

        [Fact]
        public void PlateCenterY_DirtyAnchorY_PassesThroughUnchanged()
        {
            Assert.True(float.IsNaN(FootPlatformRules.PlateCenterY(float.NaN, 0.25f)));
            Assert.Equal(float.PositiveInfinity, FootPlatformRules.PlateCenterY(float.PositiveInfinity, 0.25f));
            Assert.Equal(float.NegativeInfinity, FootPlatformRules.PlateCenterY(float.NegativeInfinity, 0.25f));
            // 脏锚点不会被厚度换算洗成有限值（调用方 IsWritableAnchor 仍能拦住它）
            Assert.False(FootPlatformRules.IsWritableAnchor(FootPlatformRules.PlateCenterY(float.NaN, 0.25f)));
        }

        // ============================================================================================
        // 三-c、静水面读法与「施放抬到板顶」（bug-footplatform-water）
        // ============================================================================================

        [Fact]
        public void ResolveStaticWaterLevel_VolumeBaseWinsOverFallback()
        {
            // 命中 WaterVolume ⇒ 用基准面 + m_surfaceOffset（不含波浪）；海面 = 30 + 0
            Assert.Equal(30f, FootPlatformRules.ResolveStaticWaterLevel(true, 30f, 0f, 37.5f), 4);
            Assert.Equal(30.3f, FootPlatformRules.ResolveStaticWaterLevel(true, 30f, 0.3f, 37.5f), 4);
            // 脏 offset ⇒ 按 0（只取基准面）
            Assert.Equal(30f, FootPlatformRules.ResolveStaticWaterLevel(true, 30f, float.NaN, 37.5f), 4);
            // 命中但基准脏 ⇒ 回落旧读数
            Assert.Equal(29f, FootPlatformRules.ResolveStaticWaterLevel(true, float.NaN, 0f, 29f), 4);
        }

        [Fact]
        public void ResolveStaticWaterLevel_NoVolume_FallsBackToLegacyLiquidLevel()
        {
            // 焦油 LiquidSurface（或别的旧读数）⇒ 保留旧值
            Assert.Equal(29f, FootPlatformRules.ResolveStaticWaterLevel(false, 0f, 0f, 29f), 4);
            // 无水 / 脏值 ⇒ NoWaterLevel（-10000 ⇒ ResolveAnchorY 回落 air）
            Assert.Equal(FootPlatformRules.NoWaterLevel, FootPlatformRules.ResolveStaticWaterLevel(false, 0f, 0f, -10000f), 4);
            Assert.Equal(FootPlatformRules.NoWaterLevel, FootPlatformRules.ResolveStaticWaterLevel(false, 0f, 0f, float.NaN), 4);
            // 语义边界：-1000（= NoWaterLevel）自身不算有效（HasValidWater 严格 >）
            Assert.Equal(FootPlatformRules.NoWaterLevel, FootPlatformRules.ResolveStaticWaterLevel(false, 0f, 0f, -1000f), 4);
            Assert.True(FootPlatformRules.ResolveStaticWaterLevel(false, 0f, 0f, -999.9f) > FootPlatformRules.NoWaterLevel);
        }

        [Fact]
        public void WaterMode_StaticSurface_LiftsSwimmerToPlateTop()
        {
            // 端内场景复算：游泳脚底 28.5（液位 30 − 预制件 m_swimDepth 1.5）⇒ 板顶 = 30 + 0.02 + 0.25 = 30.27
            float staticWater = FootPlatformRules.ResolveStaticWaterLevel(true, 30f, 0f, -10000f);
            float anchor = FootPlatformRules.ResolveAnchorY(FootPlatformMode.Water, 28.5f, staticWater, 0f, 0.25f, false);
            float plateTop = FootPlatformRules.PlateTopY(anchor, 0.25f);
            Assert.Equal(30.02f, anchor, 4);
            Assert.Equal(30.27f, plateTop, 4);
            Assert.True(FootPlatformRules.ShouldLiftOntoPlate(FootPlatformMode.Water, true, true, 28.5f, plateTop));
            // 抬完脚底 = 板顶（且已退出液体）⇒ 不再抬
            Assert.False(FootPlatformRules.ShouldLiftOntoPlate(FootPlatformMode.Water, true, false, plateTop, plateTop));
        }

        [Fact]
        public void ShouldLiftOntoPlate_TruthTable()
        {
            float plateTop = 30.27f;
            // ① 四个条件全成立：water + 有效水面 + 在液体/游泳 + 脚底低于板顶 − 阈值 ⇒ true
            Assert.True(FootPlatformRules.ShouldLiftOntoPlate(FootPlatformMode.Water, true, true, 28.5f, plateTop));
            // ② 岸上 / 不在液体里 ⇒ false
            Assert.False(FootPlatformRules.ShouldLiftOntoPlate(FootPlatformMode.Water, true, false, 28.5f, plateTop));
            // ③ 无水面（静面无效 / -10000 哨兵）⇒ false
            Assert.False(FootPlatformRules.ShouldLiftOntoPlate(FootPlatformMode.Water, false, true, 28.5f, plateTop));
            Assert.False(FootPlatformRules.ShouldLiftOntoPlate(
                FootPlatformMode.Water, FootPlatformRules.HasValidWater(-10000f), true, 28.5f, plateTop));
            // ④ 脚底已在板顶（含略高于板顶）⇒ false
            Assert.False(FootPlatformRules.ShouldLiftOntoPlate(FootPlatformMode.Water, true, true, plateTop, plateTop));
            Assert.False(FootPlatformRules.ShouldLiftOntoPlate(FootPlatformMode.Water, true, true, plateTop + 1f, plateTop));
            // ⑤ air 模式 ⇒ false（板跟着脚底，不抬）
            Assert.False(FootPlatformRules.ShouldLiftOntoPlate(FootPlatformMode.Air, true, true, 28.5f, plateTop));
            // ⑥ 阈值边界：恰好等于阈值 ⇒ false；阈值以内 ⇒ false；超过阈值 ⇒ true
            Assert.Equal(0.05f, FootPlatformRules.LiftEpsilonMeters, 4);
            Assert.False(FootPlatformRules.ShouldLiftOntoPlate(
                FootPlatformMode.Water, true, true, plateTop - FootPlatformRules.LiftEpsilonMeters, plateTop));
            Assert.False(FootPlatformRules.ShouldLiftOntoPlate(FootPlatformMode.Water, true, true, plateTop - 0.02f, plateTop));
            Assert.True(FootPlatformRules.ShouldLiftOntoPlate(FootPlatformMode.Water, true, true, plateTop - 0.06f, plateTop));
            // ⑦ 脏入参 ⇒ false（不动玩家）
            Assert.False(FootPlatformRules.ShouldLiftOntoPlate(FootPlatformMode.Water, true, true, float.NaN, plateTop));
            Assert.False(FootPlatformRules.ShouldLiftOntoPlate(FootPlatformMode.Water, true, true, 28.5f, float.NaN));
            Assert.False(FootPlatformRules.ShouldLiftOntoPlate(FootPlatformMode.Water, true, true, float.NegativeInfinity, plateTop));
        }

        // ============================================================================================
        // 四、让位与「真实地形」判定
        // ============================================================================================

        [Fact]
        public void ShouldYieldToTerrain_OnlyWhenGroundReachesPlateTop()
        {
            // 地形够到板顶（减容差）⇒ 让位
            Assert.True(FootPlatformRules.ShouldYieldToTerrain(10f, 10f, FootPlatformRules.TerrainYieldToleranceMeters));
            Assert.True(FootPlatformRules.ShouldYieldToTerrain(10f, 9.98f, FootPlatformRules.TerrainYieldToleranceMeters));
            // 差得多 ⇒ 不让
            Assert.False(FootPlatformRules.ShouldYieldToTerrain(10f, 9.5f, FootPlatformRules.TerrainYieldToleranceMeters));
            // 脏值 ⇒ 保守让位（不顶人）
            Assert.True(FootPlatformRules.ShouldYieldToTerrain(float.NaN, 10f, 0.05f));
            Assert.True(FootPlatformRules.ShouldYieldToTerrain(10f, float.PositiveInfinity, 0.05f));
        }

        [Fact]
        public void IsOnRealGround_OnlyWhenGroundIsAtFeet()
        {
            // 站在真实地形：脚底与地面高度差 ≤ 容差
            Assert.True(FootPlatformRules.IsOnRealGround(true, 10f, 9.9f));
            // 站在板上：射线打到远处地面/河床，高度差远大于容差 ⇒ 不是真实地形
            Assert.False(FootPlatformRules.IsOnRealGround(true, 10f, 2f));
            // 无命中 / 脏值
            Assert.False(FootPlatformRules.IsOnRealGround(false, 10f, 10f));
            Assert.False(FootPlatformRules.IsOnRealGround(true, float.NaN, 10f));
        }

        [Fact]
        public void ShouldDescend_OnlyWhenCrouchHeldAndNotOnRealGround()
        {
            Assert.True(FootPlatformRules.ShouldDescend(true, false));   // 板上蹲 = 降
            Assert.False(FootPlatformRules.ShouldDescend(true, true));   // 地上蹲 = 不降（G4：防「走开悬崖掉到旧板高度」）
            Assert.False(FootPlatformRules.ShouldDescend(false, false)); // 松手停住
        }

        [Fact]
        public void ShouldSnapFollow_OnlyBeyondThreshold()
        {
            Assert.True(FootPlatformRules.ShouldSnapFollow(FootPlatformRules.SnapFollowDistanceMeters + 0.1f));
            Assert.False(FootPlatformRules.ShouldSnapFollow(0.5f));
            Assert.True(FootPlatformRules.ShouldSnapFollow(float.NaN)); // 判不了 ⇒ 吸附
        }

        [Fact]
        public void IsWritableAnchor_RejectsNonFinite()
        {
            Assert.True(FootPlatformRules.IsWritableAnchor(5f));
            Assert.False(FootPlatformRules.IsWritableAnchor(float.NaN));
        }

        // ============================================================================================
        // 五、载荷解析
        // ============================================================================================

        [Fact]
        public void Payload_Resolve_AllKeysDefaultWhenMissing()
        {
            var plan = PlanWith(Payload(SkillPayloadKind.FootPlatform, Map()));
            FootPlatformSpec spec = FootPlatformPayload.ResolveFromPlan(plan);

            Assert.Equal(FootPlatformMode.Air, spec.Mode);
            Assert.Equal(FootPlatformRules.DefaultThickness, spec.Thickness, 4);
            Assert.Equal(FootPlatformRules.DefaultDescendSpeed, spec.DescendSpeed, 4);
            Assert.Null(spec.ModeRaw);
        }

        [Fact]
        public void Payload_Resolve_ReadsAllThreeKeys_LegalValuesOnly()
        {
            // 语法层会硬拒脏值（descend_speed 负 / air_jump 越界都编译失败）⇒ 脏值归一只能由 Clamp* 函数承担
            // （已单独测）；这里验「合法边界值」的透传。
            var plan = PlanWith(Payload(SkillPayloadKind.FootPlatform, Map(
                ("platform_mode", "water"), ("platform_thickness", "0.5"), ("descend_speed", "8"))));
            FootPlatformSpec spec = FootPlatformPayload.ResolveFromPlan(plan);

            Assert.Equal(FootPlatformMode.Water, spec.Mode);
            Assert.Equal("water", spec.ModeRaw);
            Assert.Equal(0.5f, spec.Thickness, 4);
            Assert.Equal(8f, spec.DescendSpeed, 4);
        }

        [Fact]
        public void Payload_SyntaxRejectsDirtyValuesAtCompileTime()
        {
            // 换包边界（规格 §0.4）：脏值在语法层整条拒收（不是静默钳制）
            SkillDefV3 def = Def();
            def.Payloads.Add(Payload(SkillPayloadKind.FootPlatform, Map(("descend_speed", "-3"))));
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillDefV3Migrator.TryCompile(def, out plan, out error));
            Assert.Contains("descend_speed", error);
        }

        [Fact]
        public void Payload_TryFind_FalseWhenNoFootPlatformBlock()
        {
            PayloadPlan found;
            Assert.False(FootPlatformPayload.TryFind(PlanWith(Payload(SkillPayloadKind.Damage, Map(("scale", "1")))), out found));
            Assert.False(FootPlatformPayload.TryFind(null, out found));
        }

        // ============================================================================================
        // 六、lint 出码（C6 两条：红 platform_mode_invalid / 黄 platform_without_toggle）
        // ============================================================================================

        [Fact]
        public void Lint_PlatformModeInvalid_IsRed_AndNamesTheVocabulary()
        {
            SkillDefV3 def = Def();
            def.Payloads.Add(Payload(SkillPayloadKind.FootPlatform, Map(("platform_mode", "sky"))));

            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.RPlatformModeInvalid);

            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Equal("payloads[0].params", issue.Field);
            Assert.Contains("air, water", issue.Suggestion);
            Assert.Contains("air", issue.Message);
        }

        [Fact]
        public void Lint_PlatformModeInvalid_DoesNotFire_ForValidOrMissing()
        {
            SkillDefV3 water = Def();
            water.Payloads.Add(Payload(SkillPayloadKind.FootPlatform, Map(("platform_mode", "water"))));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(water).Issues,
                i => i.Code == SkillDefV3Lint.RPlatformModeInvalid);

            SkillDefV3 missing = Def();
            missing.Payloads.Add(Payload(SkillPayloadKind.FootPlatform, Map()));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(missing).Issues,
                i => i.Code == SkillDefV3Lint.RPlatformModeInvalid);
        }

        [Fact]
        public void Lint_PlatformWithoutToggle_IsYellow_AndSilentWithToggle()
        {
            SkillDefV3 def = Def();
            def.Payloads.Add(Payload(SkillPayloadKind.FootPlatform, Map()));

            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.YPlatformWithoutToggle);

            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Equal("payloads[0].params", issue.Field);
            Assert.Contains("toggle", issue.Suggestion);

            def.Toggle = new SkillDefToggleV3 { Enabled = true };
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YPlatformWithoutToggle);
        }

        [Fact]
        public void Lint_NeitherCode_FiresOnOtherPayloadKinds()
        {
            SkillDefV3 def = Def();
            def.Payloads.Add(Payload(SkillPayloadKind.Damage, Map(("scale", "1"), ("platform_mode", "sky"))));

            var issues = SkillDefV3Lint.LintSingle(def).Issues;
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.RPlatformModeInvalid);
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YPlatformWithoutToggle);
        }

        [Fact]
        public void EditorSeeds_SingleKeysCompile()
        {
            // 落种模板（platform_mode=air / air_jump_count=2）单键必过语法校验（照 teleport_targets 种子先例）
            SkillDefV3 fp = Def();
            fp.Payloads.Add(Payload(SkillPayloadKind.FootPlatform,
                new Dictionary<string, string>(SkillForgeEditing.SeedPayloadPlatformDefaults(), StringComparer.Ordinal)));
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(fp, out plan, out error), error);

            SkillDefV3 aj = Def();
            aj.Payloads.Add(Payload(SkillPayloadKind.AirJump,
                new Dictionary<string, string>(SkillForgeEditing.SeedPayloadAirJumpDefaults(), StringComparer.Ordinal)));
            Assert.True(SkillDefV3Migrator.TryCompile(aj, out plan, out error), error);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static SkillDefV3 Def()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_C6_TEST",
                WuhunId = "W11",
                School = "控制",
                Name = "平台单测",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Enabled = true,
                DmgScale = 0f,
                DefVersion = 3
            };
        }

        private static SkillDefPayloadV3 Payload(SkillPayloadKind kind, Dictionary<string, string> parameters)
        {
            var p = new SkillDefPayloadV3 { Kind = kind };
            if (parameters != null)
            {
                foreach (KeyValuePair<string, string> kv in parameters) p.Params[kv.Key] = kv.Value;
            }
            return p;
        }

        private static Dictionary<string, string> Map(params (string Key, string Value)[] pairs)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < pairs.Length; i++) map[pairs[i].Key] = pairs[i].Value;
            return map;
        }

        private static SkillPrimitivePlan PlanWith(params SkillDefPayloadV3[] payloads)
        {
            SkillDefV3 def = Def();
            if (payloads != null)
            {
                for (int i = 0; i < payloads.Length; i++) def.Payloads.Add(payloads[i]);
            }
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), error);
            return plan;
        }
    }
}
