using System;
using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C 波 · S4 · C3（伤害重定向）**Core 契约**：均分口径真值表 / 自留比例 / 钳制 / 方向词表 / 参数包 /
    /// 登记完备性 / lint 黄码。
    ///
    /// <para>规格 = <c>E:/tools/dd-backlog/skill-rewrite/spec-forge-ui-w4-2026-12-09.md</c> §4「4c-1 伤害均分」
    /// （待办 #18；推翻原 <c>c-wave-spec.md</c> §3.2 的 A3「吃满」裁决）+ §9 B10/B17 + §12 C16。</para>
    ///
    /// <para><b>为什么均分值得一整套真值表</b>：均分与「每只吃全额」在**只被 1 只怪围**时数值完全一样
    /// （都是 total × ratio）——只有在 2 只以上才分叉。端内目检基本抓不到「悄悄退回吃满」，
    /// 所以必须由纯函数真值表 + 一条**必抓变异**（把 PerTargetFull 的 <c>÷ count</c> 去掉 ⇒ 必须红）来守。
    /// 另一半在自身侧：分叉点不在 perTarget 而在 <c>SelfDamage</c> 的算法来源——必须由 ratio 直算，
    /// 一旦有人图省事写成 <c>total − perTarget</c>，自留会从 40 变 85（这条也由真值表钉住）。</para>
    /// </summary>
    public sealed class DamageRedirectRulesTests
    {
        // ============================================================================================
        // 一、均分口径（片 4c-1 · 待办 #18；A3「吃满」已推翻）
        // ============================================================================================

        [Fact]
        public void G1_PerTargetFull_IsTotalRatioEvenlySplit_ByCount()
        {
            // 荆棘领域：ratio=0.6，受 100 伤 ⇒ 自己 40、4 只怪各吃 15（合计 60 = 100 × 0.6）
            DamageRedirectSplit split = DamageRedirectRules.ResolveSplit(
                totalDamage: 100f, ratio: 0.6f, selfTakePct: 0f,
                targetCount: 4, hasAnyTarget: true);

            Assert.Equal(40f, split.SelfDamage, 4);
            Assert.Equal(15f, split.PerTargetFull, 4);      // 均分：40 自己 + 60 ÷ 4 每只
            Assert.Equal(4, split.EffectiveCount);
            Assert.Equal(60f, split.Redirected, 4);        // 转移总量恒 total × ratio
        }

        [Fact]
        public void G1_PerTargetFull_DoesDependOnTargetCount_TotalDoesNot()
        {
            // 同一发伤害、同一 ratio：每只吃多少随 count 变小而变大，但**转移总量恒 60**。
            // 这条是「去掉 ÷ count」变异的正面锁：一旦退回吃满，count=4 那一格会涨到 60（总量 240）。
            float[] counts = { 1f, 2f, 3f, 4f, 8f };
            foreach (float count in counts)
            {
                DamageRedirectSplit split = DamageRedirectRules.ResolveSplit(
                    100f, 0.6f, 0f, (int)count, hasAnyTarget: true);
                Assert.Equal(60f / (int)count, split.PerTargetFull, 4);
                Assert.Equal(40f, split.SelfDamage, 4);
                Assert.Equal(60f, split.Redirected, 4);
            }
        }

        [Fact]
        public void G1_OneEnemy_Sixty_FourEnemies_Fifteen()
        {
            // 观感锚点：被 1 只围 = 每只 60（总量 60）；被 4 只围 = 每只 15（总量仍是 60）。
            Assert.Equal(60f, DamageRedirectRules.ResolveSplit(100f, 0.6f, 0f, 1, true).PerTargetFull, 4);
            Assert.Equal(15f, DamageRedirectRules.ResolveSplit(100f, 0.6f, 0f, 4, true).PerTargetFull, 4);
            Assert.Equal(60f, DamageRedirectRules.ResolveSplit(100f, 0.6f, 0f, 4, true).Redirected, 4);
        }

        [Fact]
        public void G1_FewerEnemiesThanCount_NoRefund_SelfStillReduced()
        {
            // 怪不足 count：打到几只就几只，**自留恒 total × (1−ratio) 不打折**（「不返还」说的是自己这边）；
            // 没打满的部分也没人补——转移总量随实际目标数缩水，但自身该留的一分不少。
            for (int available = 0; available <= 4; available++)
            {
                DamageRedirectSplit split = DamageRedirectRules.ResolveSplit(
                    100f, 0.6f, 0f, available, hasAnyTarget: available > 0);
                Assert.Equal(40f, split.SelfDamage, 4);       // 与 available 无关
                Assert.Equal(available, split.EffectiveCount);
                Assert.Equal(available == 0 ? 0f : 60f / available, split.PerTargetFull, 4);
                Assert.Equal(available == 0 ? 0f : 60f, split.Redirected, 4);
            }
        }

        [Fact]
        public void G1_ZeroEnemies_StillReduced_BySpec()
        {
            // 规格只对**建筑变体**立「无目标 ⇒ 不减免」的护栏（§3.2 G2）；怪变体没有这条。
            // C16 除零守卫：count = 0 ⇒ perTarget 显式 0（不是 ÷0 的 ∞/NaN），自身仍按 1−ratio 减。
            DamageRedirectSplit split = DamageRedirectRules.ResolveSplit(
                100f, 0.6f, 0f, 0, hasAnyTarget: false);
            Assert.Equal(40f, split.SelfDamage, 4);
            Assert.Equal(0f, split.PerTargetFull, 4);      // 除零守卫
            Assert.Equal(0, split.EffectiveCount);
            Assert.Equal(0f, split.Redirected, 4);
            Assert.False(split.HasRedirected);
        }

        // ============================================================================================
        // 二、建筑变体（规格 §3.2 G2：self_take_pct 覆盖 + 无目标护栏）
        // ============================================================================================

        [Fact]
        public void G2_Buildings_SelfTakePct_OverridesSelfDamage()
        {
            // 工坊领域：ratio=1.0（钳到 0.9）、self_take_pct=0 ⇒ 自己 0；3 面墙各吃 30（90 ÷ 3）
            DamageRedirectSplit full = DamageRedirectRules.ResolveSplit(
                100f, 1.0f, 0f, 3, hasAnyTarget: true, aim: RedirectAim.ToBuildings);
            Assert.Equal(0f, full.SelfDamage, 4);
            Assert.Equal(30f, full.PerTargetFull, 4);      // ratio 上钳 0.9 后按 3 面均分
            Assert.Equal(90f, full.Redirected, 4);

            // self_take_pct=0.25 ⇒ 自己 25，但转移总量不变 ⇒ 每面仍是 30
            DamageRedirectSplit quarter = DamageRedirectRules.ResolveSplit(
                100f, 0.9f, 0.25f, 3, hasAnyTarget: true, aim: RedirectAim.ToBuildings);
            Assert.Equal(25f, quarter.SelfDamage, 4);
            Assert.Equal(30f, quarter.PerTargetFull, 4);
        }

        [Fact]
        public void G2_Buildings_NoTarget_RatioFallsToZero_SelfTakesEverything()
        {
            // G2 护栏：建筑拆光 ⇒ 本次 ratio 按 0（你全额承受），绝不白免伤。
            DamageRedirectSplit split = DamageRedirectRules.ResolveSplit(
                100f, 0.9f, 0f, 0, hasAnyTarget: false, aim: RedirectAim.ToBuildings);
            Assert.Equal(100f, split.SelfDamage, 4);
            Assert.Equal(0f, split.PerTargetFull, 4);
            Assert.Equal(0, split.EffectiveCount);
            Assert.Equal(0f, split.Redirected, 4);
            Assert.False(split.HasRedirected);
        }

        [Fact]
        public void G2_Buildings_NoTarget_IgnoresSelfTakePct()
        {
            // 护栏要的是「不白免伤」而不是「强制自留」：无目标时无论 self_take_pct 写多少，自己都吃满。
            DamageRedirectSplit split = DamageRedirectRules.ResolveSplit(
                100f, 0.9f, 0.4f, 0, hasAnyTarget: false, aim: RedirectAim.ToBuildings);
            Assert.Equal(100f, split.SelfDamage, 4);
        }

        [Fact]
        public void SelfTakePct_OnlyAffectsBuildings()
        {
            // 怪变体恒按 1 − ratio：把 self_take_pct 写成 0.8 也不许影响荆棘领域。
            DamageRedirectSplit split = DamageRedirectRules.ResolveSplit(
                100f, 0.6f, 0.8f, 2, hasAnyTarget: true, aim: RedirectAim.ToEnemies);
            Assert.Equal(40f, split.SelfDamage, 4);
        }

        // ============================================================================================
        // 三、边界与钳制（规格 §3.3-1：ClampRatio∈[0,0.9] / ClampCount∈[1,8] / ClampSelfTake∈[0,1]）
        // ============================================================================================

        [Fact]
        public void ClampRatio_BoundsAndDirtyValues()
        {
            Assert.Equal(0f, DamageRedirectRules.ClampRatio(-1f), 5);
            Assert.Equal(0f, DamageRedirectRules.ClampRatio(float.NaN), 5);
            Assert.Equal(0f, DamageRedirectRules.ClampRatio(float.PositiveInfinity), 5);
            Assert.Equal(0.5f, DamageRedirectRules.ClampRatio(0.5f), 5);
            Assert.Equal(0.9f, DamageRedirectRules.ClampRatio(0.9f), 5);
            Assert.Equal(0.9f, DamageRedirectRules.ClampRatio(1f), 5);
            Assert.Equal(0.9f, DamageRedirectRules.ClampRatio(99f), 5);
        }

        [Fact]
        public void ClampCount_BoundsAtEight()
        {
            Assert.Equal(1, DamageRedirectRules.ClampCount(0));
            Assert.Equal(1, DamageRedirectRules.ClampCount(-5));
            Assert.Equal(2, DamageRedirectRules.ClampCount(2));
            Assert.Equal(8, DamageRedirectRules.ClampCount(8));
            // 「被 10 只围」一次性打 10 份 —— 上钳 8 就是这里（规格 §3.8-R2b）
            Assert.Equal(8, DamageRedirectRules.ClampCount(10));
            Assert.Equal(8, DamageRedirectRules.ClampCount(999));
        }

        [Fact]
        public void ClampSelfTakePct_BoundsZeroToOne()
        {
            Assert.Equal(0f, DamageRedirectRules.ClampSelfTakePct(-0.5f), 5);
            Assert.Equal(0f, DamageRedirectRules.ClampSelfTakePct(float.NaN), 5);
            Assert.Equal(0f, DamageRedirectRules.ClampSelfTakePct(0f), 5);
            Assert.Equal(1f, DamageRedirectRules.ClampSelfTakePct(1f), 5);
            Assert.Equal(1f, DamageRedirectRules.ClampSelfTakePct(3f), 5);
        }

        [Fact]
        public void EffectiveCount_IsMinOfCountAndAvailable_AndCappedAtEight()
        {
            Assert.Equal(0, DamageRedirectRules.EffectiveCount(4, 0));
            Assert.Equal(2, DamageRedirectRules.EffectiveCount(4, 2));      // 怪少 ⇒ 打到几只就几只
            Assert.Equal(4, DamageRedirectRules.EffectiveCount(4, 4));
            Assert.Equal(4, DamageRedirectRules.EffectiveCount(4, 9));      // count 是上限
            Assert.Equal(8, DamageRedirectRules.EffectiveCount(50, 50));    // 上钳 8
            Assert.Equal(0, DamageRedirectRules.EffectiveCount(4, -3));     // 脏值不变成负数
        }

        [Fact]
        public void ResolveSplit_RatioZero_IsNoOp()
        {
            DamageRedirectSplit split = DamageRedirectRules.ResolveSplit(100f, 0f, 0f, 3, true);
            Assert.Equal(100f, split.SelfDamage, 4);
            Assert.Equal(0f, split.PerTargetFull, 4);
            Assert.False(split.HasRedirected);
        }

        [Fact]
        public void ResolveSplit_RatioAtCap_LeavesTenPercent()
        {
            DamageRedirectSplit split = DamageRedirectRules.ResolveSplit(100f, 0.9f, 0f, 2, true);
            Assert.Equal(10f, split.SelfDamage, 4);
            Assert.Equal(45f, split.PerTargetFull, 4);      // 90 ÷ 2（均分）
            Assert.Equal(90f, split.Redirected, 4);
        }

        [Fact]
        public void ResolveSplit_NonPositiveTotal_ReturnsNone()
        {
            Assert.Equal(0f, DamageRedirectRules.ResolveSplit(0f, 0.6f, 0f, 3, true).PerTargetFull, 4);
            Assert.Equal(0f, DamageRedirectRules.ResolveSplit(-5f, 0.6f, 0f, 3, true).PerTargetFull, 4);
            Assert.Equal(DamageRedirectSplit.None.SelfDamage,
                DamageRedirectRules.ResolveSplit(float.NaN, 0.6f, 0f, 3, true).SelfDamage, 4);
        }

        [Fact]
        public void ResolveSplit_NaN_Ratio_MeansNoRedirect_NotFullImmunity()
        {
            // 规格 §3.3-1 写「NaN ⇒ 全 0（不重定向）」。字面实现「全 0」会让调用方把自身伤害缩成 0
            // （= 白送全额免伤），与同一句里「不重定向」的意图相反 ⇒ 按意图落地：NaN 比例 = 不转移，
            // **自己全吃**。本用例把这条安全带钉死（SelfDamage 必须是 total，不是 0）。
            DamageRedirectSplit split = DamageRedirectRules.ResolveSplit(
                100f, float.NaN, 0f, 3, hasAnyTarget: true);
            Assert.Equal(100f, split.SelfDamage, 4);
            Assert.Equal(0f, split.PerTargetFull, 4);
            Assert.Equal(0f, split.Redirected, 4);
            Assert.Equal(0, split.EffectiveCount);
        }

        [Fact]
        public void ResolveSplit_DefaultAim_IsEnemies()
        {
            // 规格写的五参调用形式（不带方向）语义必须 = 荆棘领域，否则「按规格写的调用」会静默变拆家。
            DamageRedirectSplit fiveArgs = DamageRedirectRules.ResolveSplit(100f, 0.6f, 0f, 2, true);
            DamageRedirectSplit explicitAim = DamageRedirectRules.ResolveSplit(
                100f, 0.6f, 0f, 2, true, RedirectAim.ToEnemies);
            Assert.Equal(explicitAim.SelfDamage, fiveArgs.SelfDamage, 5);
            Assert.Equal(explicitAim.PerTargetFull, fiveArgs.PerTargetFull, 5);
            Assert.Equal(explicitAim.EffectiveCount, fiveArgs.EffectiveCount);
        }

        // ============================================================================================
        // 四、方向词表（§3.3-2：`redirect_mode` 两值闭集）
        // ============================================================================================

        [Fact]
        public void TryParseAim_CaseInsensitive_AndRejectsUnknown()
        {
            RedirectAim aim;
            string error;

            Assert.True(DamageRedirectRules.TryParseAim("to_enemies", out aim, out error));
            Assert.Equal(RedirectAim.ToEnemies, aim);
            Assert.True(DamageRedirectRules.TryParseAim("  TO_BUILDINGS ", out aim, out error));
            Assert.Equal(RedirectAim.ToBuildings, aim);

            Assert.False(DamageRedirectRules.TryParseAim("to_wolves", out aim, out error));
            Assert.Contains("to_enemies", error);
            Assert.Contains("to_buildings", error);
            Assert.False(DamageRedirectRules.TryParseAim("", out aim, out error));
            Assert.False(DamageRedirectRules.TryParseAim(null, out aim, out error));
        }

        [Fact]
        public void AimWireNames_RoundTripAndCountIsTwo()
        {
            Assert.Equal(2, DamageRedirectRules.AimWireNames.Count);
            foreach (string wire in DamageRedirectRules.AimWireNames)
            {
                RedirectAim aim;
                string error;
                Assert.True(DamageRedirectRules.TryParseAim(wire, out aim, out error), wire);
                Assert.Equal(wire, DamageRedirectRules.ToWire(aim));
            }
            Assert.Equal(DamageRedirectRules.ToEnemiesWire, DamageRedirectRules.ToWire(RedirectAim.ToEnemies));
            Assert.Equal(DamageRedirectRules.ToBuildingsWire, DamageRedirectRules.ToWire(RedirectAim.ToBuildings));
        }

        // ============================================================================================
        // 五、参数包（§3.3-2 五键；缺省即合法默认）
        // ============================================================================================

        [Fact]
        public void Params_OnlyMode_AppliesDocumentedDefaults()
        {
            RedirectParams p;
            string error;
            Assert.True(RedirectParams.TryParse(Map("redirect_mode", DamageRedirectRules.ToEnemiesWire), out p, out error), error);

            Assert.Equal(RedirectAim.ToEnemies, p.Aim);
            Assert.Equal(DamageRedirectRules.DefaultRatio, p.Ratio, 5);
            Assert.Equal(DamageRedirectRules.DefaultRadiusMeters, p.RadiusMeters, 5);
            Assert.Equal(DamageRedirectRules.DefaultCount, p.Count);
            Assert.Equal(0f, p.SelfTakePct, 5);
        }

        [Fact]
        public void Params_FullFiveKeys_AreClamped()
        {
            RedirectParams p;
            string error;
            Assert.True(RedirectParams.TryParse(Map(
                "redirect_mode", DamageRedirectRules.ToBuildingsWire,
                "ratio", "1",
                "radius", "12",
                "count", "20",
                "self_take_pct", "0.25"), out p, out error), error);

            Assert.Equal(RedirectAim.ToBuildings, p.Aim);
            Assert.Equal(0.9f, p.Ratio, 5);        // 上钳
            Assert.Equal(12f, p.RadiusMeters, 5);
            Assert.Equal(8, p.Count);              // 上钳
            Assert.Equal(0.25f, p.SelfTakePct, 5);
        }

        [Fact]
        public void Params_MissingMode_Fails()
        {
            RedirectParams p;
            string error;
            Assert.False(RedirectParams.TryParse(Map("ratio", "0.5"), out p, out error));
            Assert.Contains(DamageRedirectRules.RedirectModeKey, error);
        }

        [Fact]
        public void Params_BadNumber_Fails_InsteadOfSilentlyDefaulting()
        {
            RedirectParams p;
            string error;
            Assert.False(RedirectParams.TryParse(Map(
                "redirect_mode", DamageRedirectRules.ToEnemiesWire, "count", "many"), out p, out error));
            Assert.Contains("count", error);

            Assert.False(RedirectParams.TryParse(Map(
                "redirect_mode", DamageRedirectRules.ToEnemiesWire, "self_take_pct", "half"), out p, out error));
            Assert.Contains(DamageRedirectRules.SelfTakePctKey, error);
        }

        [Fact]
        public void Params_BadRadius_FallsBackToDefault()
        {
            RedirectParams p;
            string error;
            Assert.True(RedirectParams.TryParse(Map(
                "redirect_mode", DamageRedirectRules.ToEnemiesWire, "radius", "0"), out p, out error), error);
            Assert.Equal(DamageRedirectRules.DefaultRadiusMeters, p.RadiusMeters, 5);
        }

        // ============================================================================================
        // 六、登记完备性（新增 kind 的八层清单里能被 xUnit 验的那几层）
        // ============================================================================================

        [Fact]
        public void Registration_KindAndKeys_AreRegisteredEverywhere()
        {
            // ① 枚举 + 双向 wire 词表（S456 合并后 15；片 4a-1R 后 execute 载荷退役 ⇒ 总数仍是 15）
            Assert.Equal(15, Enum.GetValues(typeof(SkillPayloadKind)).Length);
            Assert.Equal("damage_redirect", SkillV2Enums.ToWire(SkillPayloadKind.DamageRedirect));
            Assert.Equal("damage_redirect", SkillV2Enums.PayloadKindNames[12]);
            SkillPayloadKind parsed;
            Assert.True(SkillV2Enums.TryParsePayloadKind("damage_redirect", out parsed));
            Assert.Equal(SkillPayloadKind.DamageRedirect, parsed);

            // ② 全局键白名单 + per-kind 放行
            Assert.Contains(DamageRedirectRules.RedirectModeKey, SkillParamRules.PayloadParamKeys);
            Assert.Contains(DamageRedirectRules.SelfTakePctKey, SkillParamRules.PayloadParamKeys);
            string[] five =
            {
                DamageRedirectRules.RedirectModeKey, "ratio", "radius", "count", DamageRedirectRules.SelfTakePctKey
            };
            foreach (string key in five)
            {
                Assert.True(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.DamageRedirect, key),
                    key + " 未被 damage_redirect 放行");
            }
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Damage, DamageRedirectRules.RedirectModeKey),
                "redirect_mode 只归 damage_redirect（写在别的块上必须由 per-kind 白名单拒红）");

            // ③ 必需键表（redirect_mode）
            var required = PayloadRequiredKeys.ForKind(SkillPayloadKind.DamageRedirect);
            Assert.Single(required);
            Assert.Equal(DamageRedirectRules.RedirectModeKey, required[0].Key);
            Assert.Equal(DamageRedirectRules.ToEnemiesWire, required[0].DefaultValue);

            // ④ 数值键 / 符号键口径（lint 才不会把词表键当数字判）
            Assert.True(SkillParamRules.IsNumericParamKey(DamageRedirectRules.SelfTakePctKey));
            Assert.False(SkillParamRules.IsFlagParamKey(DamageRedirectRules.SelfTakePctKey));
            Assert.False(SkillParamRules.IsNumericParamKey(DamageRedirectRules.RedirectModeKey));

            // ⑤ 编辑器：中文标签 + 真下拉
            Assert.Equal("伤害重定向", SkillForgeFieldLabels.PayloadKind("damage_redirect"));
            Assert.Equal("重定向方向", SkillForgeFieldLabels.ParamKey(DamageRedirectRules.RedirectModeKey));
            Assert.Equal("自身仍承受比例", SkillForgeFieldLabels.ParamKey(DamageRedirectRules.SelfTakePctKey));
            Assert.Equal(DamageRedirectRules.AimWireNames.ToArray(),
                SkillForgeEditing.ParamEnumOptions(DamageRedirectRules.RedirectModeKey, SkillPayloadKind.DamageRedirect).ToArray());
        }

        [Fact]
        public void Registration_SeedValue_PassesSyntaxLayer()
        {
            // 落种值与校验层不许打架（SkillForgeSeedRequiredKeysTests 的同一口径，本处补 damage_redirect 这一格）
            foreach (PayloadRequiredParam r in PayloadRequiredKeys.ForKind(SkillPayloadKind.DamageRedirect))
            {
                var map = SkillParamMap.FromDictionary(
                    new Dictionary<string, string>(StringComparer.Ordinal) { { r.Key, r.DefaultValue } }, "");
                string error;
                Assert.True(SkillParamRules.TryValidatePayload(
                    new SkillPayloadSpec(SkillPayloadKind.DamageRedirect, map, ""), out error),
                    "种子被拒：" + error);
            }

            // 反断言：一个键都不写 ⇒ 缺必需参数（redirect_mode）
            string missError;
            Assert.False(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(SkillPayloadKind.DamageRedirect, SkillParamMap.Empty, ""), out missError));
            Assert.Contains("缺少必需参数", missError);
        }

        [Fact]
        public void Syntax_RatioAboveCap_Passes_BecauseClampIsRuntimeNotSyntax()
        {
            // ratio=0.95：语法层放行（0~1 广域），运行时钳到 0.9 + lint 黄提示。
            // 这条锁住「钳制不在语法层」的口径——否则作者写 1.0 会整条技能编译失败（过严）。
            string error;
            Assert.True(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(SkillPayloadKind.DamageRedirect,
                    Map("redirect_mode", "to_enemies", "ratio", "0.95"), ""), out error), error);
        }

        [Fact]
        public void Syntax_RejectsBadModeAndOutOfRangeSelfTake()
        {
            string error;
            Assert.False(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(SkillPayloadKind.DamageRedirect,
                    Map("redirect_mode", "to_wolves"), ""), out error));
            Assert.Contains(DamageRedirectRules.RedirectModeKey, error);

            Assert.False(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(SkillPayloadKind.DamageRedirect,
                    Map("redirect_mode", "to_enemies", DamageRedirectRules.SelfTakePctKey, "1.5"), ""), out error));
            Assert.Contains(DamageRedirectRules.SelfTakePctKey, error);

            Assert.False(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(SkillPayloadKind.DamageRedirect,
                    Map("redirect_mode", "to_enemies", DamageRedirectRules.SelfTakePctKey, "abc"), ""), out error));
            Assert.Contains(DamageRedirectRules.SelfTakePctKey, error);
        }

        [Fact]
        public void Syntax_RejectsKeysOutsideTheFiveKeySet()
        {
            // 伤害面倍率键**故意不放行**：转出去的量由受击派生，再乘倍率就是第二份伤害公式。
            string error;
            Assert.False(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(SkillPayloadKind.DamageRedirect,
                    Map("redirect_mode", "to_enemies", "scale", "2"), ""), out error));
            Assert.Contains("scale", error);

            // R3 已撤销的单只上限键也不许悄悄复活
            Assert.False(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(SkillPayloadKind.DamageRedirect,
                    Map("redirect_mode", "to_enemies", "per_target_cap", "50"), ""), out error));
        }

        // ============================================================================================
        // 七、lint：黄 redirect_ratio_extreme（§3.3-7 R3 改写）
        // ============================================================================================

        [Fact]
        public void Lint_ExtremeRatio_IsYellow_AndSaysClamped()
        {
            // ratio=1.0 + 没写 self_take_pct ⇒ 近乎白免伤 ⇒ 黄（不红：定义合法能跑，运行时会钳）
            var def = ValidActive();
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.DamageRedirect };
            payload.Params["redirect_mode"] = "to_buildings";
            payload.Params["ratio"] = "1.0";
            def.Payloads.Add(payload);

            var issues = SkillDefV3Lint.LintSingle(def).Issues;
            var issue = issues.FirstOrDefault(i => i.Code == SkillDefV3Lint.YRedirectRatioExtreme);
            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Contains("钳", issue.Suggestion);
            // 定义仍然可存（黄不拦保存）
            Assert.True(SkillDefV3Lint.LintSingle(def).CanSave);
        }

        [Fact]
        public void Lint_ModerateRatio_IsGreen()
        {
            var def = ValidActive();
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.DamageRedirect };
            payload.Params["redirect_mode"] = "to_enemies";
            payload.Params["ratio"] = "0.6";
            def.Payloads.Add(payload);

            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YRedirectRatioExtreme);
        }

        [Fact]
        public void Lint_ExtremeRatio_ButSelfTakeKeepsDamage_IsGreen()
        {
            // 建筑变体留了自留（self_take_pct>0）⇒ 不是白免伤 ⇒ 不提示（判据是「比值 + 自留」两者）
            var def = ValidActive();
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.DamageRedirect };
            payload.Params["redirect_mode"] = "to_buildings";
            payload.Params["ratio"] = "0.9";
            payload.Params["self_take_pct"] = "0.3";
            def.Payloads.Add(payload);

            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YRedirectRatioExtreme);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static SkillParamMap Map(params string[] pairs)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i + 1 < pairs.Length; i += 2) dict[pairs[i]] = pairs[i + 1];
            return SkillParamMap.FromDictionary(dict, "");
        }

        private static SkillDefV3 ValidActive()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                // C 平衡批 C3：零代价压力红门（RZeroCostNoPressure）要求主动定义至少一项代价 ⇒ 探针统一给 CD 5
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f,
                SkillId = "CUST_C3",
                WuhunId = "W01",
                School = "强攻",
                Name = "荆棘",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
                MinRing = 1,
                FixedRing = 0
            };
        }
    }
}
