using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 工单 02：主 HUD 纯核心视图模型（9 槽态 / CDR 折算遮罩 / U·Y 双徽章 / 魂力条显隐 / 缩放偏移钳制 / 未觉醒提示）
    public sealed class HudViewModelTests
    {
        // ---------- 缩放 / 偏移钳制 ----------

        [Theory]
        [InlineData(-1f, 0.5f)]
        [InlineData(0.4f, 0.5f)]
        [InlineData(0.5f, 0.5f)]
        [InlineData(1f, 1f)]
        [InlineData(1.35f, 1.35f)]
        [InlineData(2f, 2f)]
        [InlineData(3f, 2f)]
        public void ClampScale_ConvergesOutOfRangeValues(float raw, float expected)
        {
            Assert.Equal(expected, HudViewModel.ClampScale(raw), 4);
        }

        [Fact]
        public void ClampScale_NaN_FallsBackToDefaultOne()
        {
            Assert.Equal(1f, HudViewModel.ClampScale(float.NaN), 4);
        }

        [Theory]
        [InlineData(-2000f, -1000f)]
        [InlineData(-1000f, -1000f)]
        [InlineData(0f, 0f)]
        [InlineData(333f, 333f)]
        [InlineData(1000f, 1000f)]
        [InlineData(5000f, 1000f)]
        public void ClampOffset_ConvergesOutOfRangeValues(float raw, float expected)
        {
            Assert.Equal(expected, HudViewModel.ClampOffset(raw), 4);
        }

        [Fact]
        public void ClampOffset_NaN_FallsBackToZero()
        {
            Assert.Equal(0f, HudViewModel.ClampOffset(float.NaN), 4);
        }

        // ---------- 9 槽状态：灰锁与缺魂蓝底互斥优先级 ----------

        [Fact]
        public void ComputeSlot_Empty_WhenNoSkillName()
        {
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput { Slot = 1, Type = "active", RemainingCd = 0f });
            Assert.Equal(HudSlotState.Empty, view.State);
            Assert.False(view.IsInsufficientSpirit);
            Assert.Equal(0f, view.CooldownFill, 4);
        }

        [Fact]
        public void ComputeSlot_NullInput_TreatedAsEmpty()
        {
            var view = HudViewModel.ComputeSlot(null);
            Assert.Equal(HudSlotState.Empty, view.State);
            Assert.Equal("-", view.KeyLabel);
        }

        [Fact]
        public void ComputeSlot_Passive_ShowsPassiveStateAndNeverBlueBg()
        {
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 3,
                KeyLabel = "N",
                SkillName = "铁壁",
                Type = "passive",
                CurrentSpirit = 1f,
                SpiritCost = 99f,
                RemainingCd = 12f
            });
            Assert.Equal(HudSlotState.Passive, view.State);
            Assert.False(view.IsInsufficientSpirit);
            Assert.Equal(0f, view.CooldownFill, 4);
        }

        [Fact]
        public void ComputeSlot_Locked_WinsOverBlueBg()
        {
            // 未开启武魂且魂力不足：灰锁优先，蓝底必须被抑制（互斥）
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 1,
                KeyLabel = "Z",
                SkillName = "烈焰斩",
                Type = "active",
                IsLocked = true,
                CurrentSpirit = 3f,
                SpiritCost = 30f,
                RemainingCd = 0f,
                BaseCd = 20f,
                CdrPct = 0f
            });
            Assert.Equal(HudSlotState.Locked, view.State);
            Assert.False(view.IsInsufficientSpirit);
            Assert.Equal(0f, view.CooldownFill, 4);
            Assert.Equal("", view.CooldownText);
        }

        [Fact]
        public void ComputeSlot_Charging_BeatsCooldownDisplay()
        {
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 2,
                KeyLabel = "B",
                SkillName = "飞剑",
                Type = "active",
                IsCharging = true,
                CurrentSpirit = 100f,
                SpiritCost = 20f,
                RemainingCd = 8f,
                BaseCd = 20f,
                CdrPct = 0f
            });
            Assert.Equal(HudSlotState.Charging, view.State);
            Assert.False(view.IsInsufficientSpirit);
            Assert.Equal(0f, view.CooldownFill, 4);
        }

        [Fact]
        public void ComputeSlot_InsufficientSpirit_BlueBg_WhenReady()
        {
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 4,
                KeyLabel = "J",
                SkillName = "雷霆",
                Type = "active",
                CurrentSpirit = 5f,
                SpiritCost = 20f,
                RemainingCd = 0f,
                BaseCd = 20f,
                CdrPct = 0f
            });
            Assert.Equal(HudSlotState.Ready, view.State);
            Assert.True(view.IsInsufficientSpirit);
            Assert.Equal(0f, view.CooldownFill, 4);
        }

        [Fact]
        public void ComputeSlot_InsufficientSpirit_KeepsCooldownAndBlueBgTogether()
        {
            // 蓝底与冷却遮罩可共存（冷却秒数仍可读），仅与灰锁互斥
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 5,
                KeyLabel = "K",
                SkillName = "风刃",
                Type = "active",
                CurrentSpirit = 5f,
                SpiritCost = 20f,
                RemainingCd = 10f,
                BaseCd = 20f,
                CdrPct = 0f
            });
            Assert.Equal(HudSlotState.Cooling, view.State);
            Assert.True(view.IsInsufficientSpirit);
            Assert.Equal(0.5f, view.CooldownFill, 4);
        }

        [Fact]
        public void ComputeSlot_Affordable_NoBlueBg_WhenReady()
        {
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 6,
                KeyLabel = "L",
                SkillName = "斩击",
                Type = "active",
                CurrentSpirit = 25f,
                SpiritCost = 20f,
                RemainingCd = 0f,
                BaseCd = 20f,
                CdrPct = 0f
            });
            Assert.Equal(HudSlotState.Ready, view.State);
            Assert.False(view.IsInsufficientSpirit);
        }

        [Fact]
        public void ComputeSlot_NegativeRemainingCd_ClampedToReady()
        {
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 7,
                KeyLabel = "I",
                SkillName = "重锤",
                Type = "active",
                CurrentSpirit = 50f,
                SpiritCost = 20f,
                RemainingCd = -3f,
                BaseCd = 20f,
                CdrPct = 0f
            });
            Assert.Equal(HudSlotState.Ready, view.State);
        }

        // ---------- 冷却遮罩分母：CDR 折算（0% 与高 CDR 同频） ----------

        [Fact]
        public void CooldownFill_ZeroCdr_UsesRawBaseAsDenominator()
        {
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 1,
                KeyLabel = "Z",
                SkillName = "烈焰斩",
                Type = "active",
                CurrentSpirit = 100f,
                SpiritCost = 20f,
                RemainingCd = 10f,
                BaseCd = 20f,
                CdrPct = 0f
            });
            Assert.Equal(HudSlotState.Cooling, view.State);
            Assert.Equal(0.5f, view.CooldownFill, 4);

            view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 1,
                KeyLabel = "Z",
                SkillName = "烈焰斩",
                Type = "active",
                CurrentSpirit = 100f,
                SpiritCost = 20f,
                RemainingCd = 20f,
                BaseCd = 20f,
                CdrPct = 0f
            });
            Assert.Equal(1f, view.CooldownFill, 4);
        }

        [Fact]
        public void CooldownFill_HighCdr_UsesAdjustedTotalAsDenominator()
        {
            // 50% CDR：20s 表冷却 → 10s 真实总冷却；剩 10s = 满遮罩，剩 5s = 半遮罩
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 1,
                KeyLabel = "Z",
                SkillName = "烈焰斩",
                Type = "active",
                CurrentSpirit = 100f,
                SpiritCost = 20f,
                RemainingCd = 10f,
                BaseCd = 20f,
                CdrPct = 50f
            });
            Assert.Equal(HudSlotState.Cooling, view.State);
            Assert.Equal(1f, view.CooldownFill, 4);

            view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 1,
                KeyLabel = "Z",
                SkillName = "烈焰斩",
                Type = "active",
                CurrentSpirit = 100f,
                SpiritCost = 20f,
                RemainingCd = 5f,
                BaseCd = 20f,
                CdrPct = 50f
            });
            Assert.Equal(0.5f, view.CooldownFill, 4);
        }

        [Fact]
        public void CooldownFill_CdrAboveHardCap_ClampedTo50Percent()
        {
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 1,
                KeyLabel = "Z",
                SkillName = "烈焰斩",
                Type = "active",
                CurrentSpirit = 100f,
                SpiritCost = 20f,
                RemainingCd = 5f,
                BaseCd = 20f,
                CdrPct = 80f
            });
            // 80% 越界 → 按 50% 折算：总冷却 10s，剩 5s = 半遮罩
            Assert.Equal(0.5f, view.CooldownFill, 4);
        }

        [Fact]
        public void EffectiveCooldown_MatchesCombatPipelineFormula()
        {
            Assert.Equal(20f, HudViewModel.EffectiveCooldown(20f, 0f), 4);
            Assert.Equal(14f, HudViewModel.EffectiveCooldown(20f, 30f), 4);
            Assert.Equal(10f, HudViewModel.EffectiveCooldown(20f, 50f), 4);
            Assert.Equal(0f, HudViewModel.EffectiveCooldown(-5f, 20f), 4);
        }

        [Fact]
        public void CooldownText_FormatsIntegerAndSubSecond()
        {
            Assert.Equal("3", HudViewModel.FormatCooldownText(3.4f));
            Assert.Equal("10", HudViewModel.FormatCooldownText(10f));
            Assert.Equal("0.8", HudViewModel.FormatCooldownText(0.8f));
            Assert.Equal("", HudViewModel.FormatCooldownText(0f));
        }

        // ---------- U 徽章：未觉醒 / 未激活 / 已激活 ----------

        [Theory]
        [InlineData(false, false, SoulActivateBadgeState.Unawakened)]
        [InlineData(true, false, SoulActivateBadgeState.Inactive)]
        [InlineData(true, true, SoulActivateBadgeState.Active)]
        public void SoulActivateBadge_CoversAllThreeStates(bool awakened, bool soulActive, SoulActivateBadgeState expected)
        {
            var badge = HudViewModel.ComputeSoulActivateBadge(awakened, soulActive, "U");
            Assert.Equal(expected, badge.State);
            Assert.Equal("U", badge.KeyLabel);
        }

        // ---------- Y 徽章：未满 70 锁定 / 就绪 / 持续倒计时 / 冷却 ----------

        [Fact]
        public void TrueBodyBadge_LockedBelow70_BeatsAnyTimer()
        {
            var badge = HudViewModel.ComputeTrueBodyBadge(69, 999f, 999f, "Y", 0f);
            Assert.Equal(TrueBodyBadgeState.LockedBelow70, badge.State);
            Assert.Equal(0f, badge.RemainingSeconds, 4);
        }

        [Fact]
        public void TrueBodyBadge_ActiveCountdown_UsesTrueBodyUntil()
        {
            var badge = HudViewModel.ComputeTrueBodyBadge(70, 15f, 0f, "Y", 10f);
            Assert.Equal(TrueBodyBadgeState.ActiveCountdown, badge.State);
            Assert.Equal(5f, badge.RemainingSeconds, 4);
        }

        [Fact]
        public void TrueBodyBadge_CountdownEndsExactlyAtUntilTimestamp()
        {
            var badge = HudViewModel.ComputeTrueBodyBadge(70, 10f, 999f, "Y", 10f);
            Assert.Equal(TrueBodyBadgeState.Cooldown, badge.State);
        }

        [Fact]
        public void TrueBodyBadge_Cooldown_UsesTrueBodyReady()
        {
            var badge = HudViewModel.ComputeTrueBodyBadge(70, 0f, 130f, "Y", 10f);
            Assert.Equal(TrueBodyBadgeState.Cooldown, badge.State);
            Assert.Equal(120f, badge.RemainingSeconds, 4);
        }

        [Fact]
        public void TrueBodyBadge_Ready_WhenAllTimersPast()
        {
            var badge = HudViewModel.ComputeTrueBodyBadge(70, 5f, 8f, "Y", 10f);
            Assert.Equal(TrueBodyBadgeState.Ready, badge.State);
            Assert.Equal(0f, badge.RemainingSeconds, 4);
        }

        [Fact]
        public void TrueBodyBadge_UnlocksExactlyAtLevel70()
        {
            var locked = HudViewModel.ComputeTrueBodyBadge(69, 0f, 0f, "Y", 0f);
            Assert.Equal(TrueBodyBadgeState.LockedBelow70, locked.State);

            var ready = HudViewModel.ComputeTrueBodyBadge(70, 0f, 0f, "Y", 0f);
            Assert.Equal(TrueBodyBadgeState.Ready, ready.State);
        }

        // ---------- 魂力条显隐与位置 ----------

        [Fact]
        public void SpiritBar_Shown_WhileDrained_BeforeRefill()
        {
            // 不满（差值 > 0.5）即显形，与 showUntil 无关
            Assert.True(HudViewModel.ComputeSpiritBarShow(false, true, 30f, 100f, -999f, 0f));
            Assert.True(HudViewModel.ComputeSpiritBarShow(false, true, 0f, 100f, -999f, 0f));
        }

        [Fact]
        public void SpiritBar_Hidden_OneAndHalfSecondsAfterRefill()
        {
            // 回满瞬间（t=0）起计时：t=1.4 仍显示，t=1.5 隐藏
            Assert.True(HudViewModel.ComputeSpiritBarShow(false, true, 100f, 100f, 1.5f, 0f));
            Assert.True(HudViewModel.ComputeSpiritBarShow(false, true, 100f, 100f, 1.5f, 1.4f));
            Assert.False(HudViewModel.ComputeSpiritBarShow(false, true, 100f, 100f, 1.5f, 1.5f));
        }

        [Fact]
        public void SpiritBar_AlwaysShow_OverridesRefillHide()
        {
            Assert.True(HudViewModel.ComputeSpiritBarShow(true, true, 100f, 100f, 1.5f, 99f));
        }

        [Fact]
        public void SpiritBar_Hidden_WhenNotAwakened_EvenWithAlwaysShow()
        {
            Assert.False(HudViewModel.ComputeSpiritBarShow(true, false, 10f, 100f, 999f, 0f));
        }

        [Theory]
        [InlineData(152f, 40f, false, 192f)]
        [InlineData(152f, 40f, true, 230f)]
        [InlineData(152f, -60f, false, 92f)]
        [InlineData(152f, 0f, true, 190f)]
        public void SpiritBarBottomY_AddsOffsetAndEitrLift(float baseBottom, float offsetY, bool vanillaBarShown, float expected)
        {
            Assert.Equal(expected, HudViewModel.ComputeSpiritBarBottomY(baseBottom, offsetY, vanillaBarShown), 4);
        }

        [Fact]
        public void SpiritBarEitrLift_Is38Pixels()
        {
            Assert.Equal(38f, HudViewModel.SpiritBarEitrLift);
        }

        // ---------- 未觉醒柔和提示 ----------

        [Theory]
        [InlineData(false, true, true)]    // 未觉醒且存活 → 显示
        [InlineData(true, true, false)]    // 已觉醒 → 立刻隐藏
        [InlineData(false, false, false)]  // 阵亡 → 隐藏
        public void UnawakenedHint_VisibleOnlyWhenNotAwakenedAndAlive(bool awakened, bool alive, bool expected)
        {
            Assert.Equal(expected, HudViewModel.ComputeUnawakenedHintVisible(awakened, alive));
        }

        // ---------- 工单 03：准星极简引导计数（严禁按键指引字样） ----------

        private static readonly string[] ForbiddenKeyWords =
        {
            "右键", "Esc", "esc", "Escape", "按住", "松开", "按下", "[E]", "[H]", "键", "Press", "Hold",
        };

        private static void AssertNoKeyHints(string text)
        {
            for (int i = 0; i < ForbiddenKeyWords.Length; i++)
            {
                Assert.DoesNotContain(ForbiddenKeyWords[i], text);
            }
        }

        [Fact]
        public void ChannelCounter_CountMode_FormatsGatheredSwords()
        {
            var view = HudViewModel.FormatChannelCounter("万剑归宗", 4, 12, 0f, 20f);
            Assert.True(view.IsCountMode);
            Assert.Equal("已聚万剑归宗 4/12", view.Text);
            AssertNoKeyHints(view.Text);
        }

        [Fact]
        public void ChannelCounter_TimeMode_FormatsElapsedSeconds()
        {
            var view = HudViewModel.FormatChannelCounter("斧刃风暴", 0, 0, 6.2f, 15f);
            Assert.False(view.IsCountMode);
            Assert.Equal("斧刃风暴 6.2s/15.0s", view.Text);
            AssertNoKeyHints(view.Text);
        }

        [Fact]
        public void ChannelCounter_ElapsedClamped_ToZeroAndMax()
        {
            var lo = HudViewModel.FormatChannelCounter("斧刃风暴", 0, 0, -5f, 15f);
            Assert.Equal("斧刃风暴 0.0s/15.0s", lo.Text);
            var hi = HudViewModel.FormatChannelCounter("斧刃风暴", 0, 0, 99f, 15f);
            Assert.Equal("斧刃风暴 15.0s/15.0s", hi.Text);
        }

        [Fact]
        public void ChannelCounter_CountClamped_ToMax()
        {
            var view = HudViewModel.FormatChannelCounter("万剑归宗", 20, 12, 0f, 20f);
            Assert.Equal("已聚万剑归宗 12/12", view.Text);
            AssertNoKeyHints(view.Text);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public void ChannelCounter_EmptyName_YieldsEmptyText(string name)
        {
            Assert.Equal("", HudViewModel.FormatChannelCounter(name, 4, 12, 0f, 20f).Text);
        }

        [Fact]
        public void ChannelCounter_InvalidDuration_YieldsEmptyText()
        {
            Assert.Equal("", HudViewModel.FormatChannelCounter("斧刃风暴", 0, 0, 1f, 0f).Text);
            Assert.Equal("", HudViewModel.FormatChannelCounter("斧刃风暴", 0, 0, float.NaN, 15f).Text);
            Assert.Equal("", HudViewModel.FormatChannelCounter("斧刃风暴", 0, 0, 1f, float.NaN).Text);
        }

        // ---------- 工单 03：中下吸收读条标签（无按键指引 / 震荡轮次标注） ----------

        [Fact]
        public void AbsorbBarLabel_Shock_ShowsRoundOfFour()
        {
            string label = HudViewModel.FormatAbsorbBarLabel(true, 2, 4, 1.5f, 4f);
            Assert.Equal("灵魂震荡 第 2/4 轮", label);
            AssertNoKeyHints(label);
        }

        [Fact]
        public void AbsorbBarLabel_Shock_RoundClamped_ToTotal()
        {
            Assert.Equal("灵魂震荡 第 1/4 轮", HudViewModel.FormatAbsorbBarLabel(true, 0, 4, 0f, 4f));
            Assert.Equal("灵魂震荡 第 4/4 轮", HudViewModel.FormatAbsorbBarLabel(true, 9, 4, 3.9f, 4f));
        }

        [Fact]
        public void AbsorbBarLabel_Normal_ShowsRemainingStyleSeconds()
        {
            string label = HudViewModel.FormatAbsorbBarLabel(false, 0, 4, 1.25f, 3f);
            Assert.Equal("吸收中 1.3s / 3.0s", label);
            AssertNoKeyHints(label);
        }

        [Fact]
        public void AbsorbBarLabel_Normal_InvalidDuration_Empty()
        {
            Assert.Equal("", HudViewModel.FormatAbsorbBarLabel(false, 0, 4, 1f, 0f));
        }

        // ---------- 工单 03：原版血条金黄 ShieldHP 覆盖比例与盾值文本 ----------

        [Theory]
        [InlineData(0f, 100f, 0f)]
        [InlineData(50f, 100f, 0.5f)]
        [InlineData(100f, 100f, 1f)]
        [InlineData(150f, 100f, 1f)]
        [InlineData(-5f, 100f, 0f)]
        public void ShieldFillRatio_ClampedZeroToOne(float shield, float maxHp, float expected)
        {
            Assert.Equal(expected, HudViewModel.ShieldFillRatio(shield, maxHp), 4);
        }

        [Fact]
        public void ShieldFillRatio_DegenerateInputs_Zero()
        {
            Assert.Equal(0f, HudViewModel.ShieldFillRatio(50f, 0f), 4);
            Assert.Equal(0f, HudViewModel.ShieldFillRatio(50f, -1f), 4);
            Assert.Equal(0f, HudViewModel.ShieldFillRatio(float.NaN, 100f), 4);
            Assert.Equal(0f, HudViewModel.ShieldFillRatio(50f, float.NaN), 4);
        }

        [Fact]
        public void ShieldText_IntegerRemainingValue()
        {
            Assert.Equal("320", HudViewModel.FormatShieldText(320.4f));
            Assert.Equal("1", HudViewModel.FormatShieldText(0.6f));
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-3f)]
        [InlineData(float.NaN)]
        public void ShieldText_NonPositive_Empty(float shield)
        {
            Assert.Equal("", HudViewModel.FormatShieldText(shield));
        }

        // ---------- 护盾 HUD 金框化波：显隐/比例/文本三件套单源判定 ----------

        [Theory]
        [InlineData(0f, 100f)]
        [InlineData(-5f, 100f)]
        [InlineData(float.NaN, 100f)]
        [InlineData(20f, 0f)]
        [InlineData(20f, -1f)]
        public void ComputeShieldHud_HiddenMeansEmptyText(float shield, float maxHp)
        {
            // 残留数字 60 的根治点：不可见时文本必须为空串（结构体默认 Text 不得为 null）
            HudViewModel.ShieldHudView view = HudViewModel.ComputeShieldHud(shield, maxHp);
            Assert.False(view.Visible);
            Assert.Equal(0f, view.FillRatio, 4);
            Assert.Equal("", view.Text);
        }

        [Fact]
        public void ComputeShieldHud_Visible_DerivesRatioAndTextFromSingleSource()
        {
            // 比例与文本必须与既有单源函数逐字一致（防另写一份算式后两边漂移）
            HudViewModel.ShieldHudView view = HudViewModel.ComputeShieldHud(60f, 200f);
            Assert.True(view.Visible);
            Assert.Equal(HudViewModel.ShieldFillRatio(60f, 200f), view.FillRatio, 4);
            Assert.Equal(HudViewModel.FormatShieldText(60f), view.Text);
            Assert.Equal(0.3f, view.FillRatio, 4);
            Assert.Equal("60", view.Text);
        }

        [Fact]
        public void ComputeShieldHud_ShieldExceedsMaxHealth_RatioClampedToOne()
        {
            HudViewModel.ShieldHudView view = HudViewModel.ComputeShieldHud(500f, 100f);
            Assert.True(view.Visible);
            Assert.Equal(1f, view.FillRatio, 4);
            Assert.Equal("500", view.Text);
        }

        [Theory]
        [InlineData(0.4f, 100f)]   // FormatShieldText 会四舍五入成“0”→ 旧口径下数字框孤零零一个 0
        [InlineData(0.5f, 100f)]   // 恰在 0/1 取整分界（0.5 → “1”），同样不可见条 → 必须隐
        [InlineData(0.99f, 100f)]
        [InlineData(0.4f, 1f)]     // 比例并不小（40%），但比值 <1 → 阈值只看绝对余量，不看比例
        public void ComputeShieldHud_ShieldBelowOne_HidesWholeLayer(float shield, float maxHp)
        {
            // MIN-1 回归锁：条宽 <1px 肉眼不可见，数字框却还显示“0”/“1”——整层判隐（含文本清空）才是单一正确表现
            HudViewModel.ShieldHudView view = HudViewModel.ComputeShieldHud(shield, maxHp);
            Assert.False(view.Visible);
            Assert.Equal(0f, view.FillRatio, 4);
            Assert.Equal("", view.Text);
        }

        [Fact]
        public void ComputeShieldHud_ShieldExactlyOne_Visible()
        {
            // 阈值边界正向锁：余量 1.0 必须仍可见（不得把阈值抬到 >1 而误杀 1 点盾）
            HudViewModel.ShieldHudView view = HudViewModel.ComputeShieldHud(1f, 100f);
            Assert.True(view.Visible);
            Assert.Equal(0.01f, view.FillRatio, 4);
            Assert.Equal("1", view.Text);
        }

        [Theory]
        [InlineData(float.PositiveInfinity, 100f)]
        [InlineData(float.NegativeInfinity, 100f)]
        [InlineData(60f, float.PositiveInfinity)]
        [InlineData(60f, float.NegativeInfinity)]
        public void ComputeShieldHud_NonFiniteInputs_Hidden(float shield, float maxHp)
        {
            // ADV-6：±∞ 不得渗出（+∞ ≥1f 与 +∞ >0f 都为真，旧口径会算出比例 1 并输出溢出文本）
            HudViewModel.ShieldHudView view = HudViewModel.ComputeShieldHud(shield, maxHp);
            Assert.False(view.Visible);
            Assert.Equal(0f, view.FillRatio, 4);
            Assert.Equal("", view.Text);
        }

        // ---------- M5-03 S3：真身期怪物技槽态（HUD 真身分支构造的输入口径，拍板 7） ----------

        [Fact]
        public void ComputeSlot_TrueBodyMonsterSkill_Ready_ShowsActionNameNoBlueBg()
        {
            // 真身期槽 1-6：怪物技名 + 不耗魂力（SpiritCost=0）→ 就绪、无缺魂蓝底
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 1,
                KeyLabel = "Z",
                SkillName = "撕咬",
                Type = "active",
                IsLocked = false,
                CurrentSpirit = 0f,
                SpiritCost = 0f,
                RemainingCd = 0f,
                BaseCd = 4f,
                CdrPct = 0f
            });
            Assert.Equal(HudSlotState.Ready, view.State);
            Assert.Equal("撕咬", view.SkillName);
            Assert.False(view.IsInsufficientSpirit);
            Assert.Equal(0f, view.CooldownFill, 4);
        }

        [Fact]
        public void ComputeSlot_TrueBodyMonsterSkill_Cooling_ShowsCdRingWithoutCdr()
        {
            // 真身期怪物技冷却：分母 = 表冷却（不经 CDR，CdrPct=0），剩 2s / 总 4s = 半遮罩，不蓝底
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 3,
                KeyLabel = "N",
                SkillName = "碾压",
                Type = "active",
                IsLocked = false,
                CurrentSpirit = 0f,
                SpiritCost = 0f,
                RemainingCd = 2f,
                BaseCd = 4f,
                CdrPct = 0f
            });
            Assert.Equal(HudSlotState.Cooling, view.State);
            Assert.False(view.IsInsufficientSpirit);
            Assert.Equal(0.5f, view.CooldownFill, 4);
            Assert.Equal("2", view.CooldownText);
        }

        [Fact]
        public void ComputeSlot_TrueBodyMonsterGapOrSlot8To9_Empty()
        {
            // 缺口位 / slot 4-6（映射恒空）/ slot 8-9：SkillName 空 → Empty（拍板 7 空槽，非灰锁）
            for (int slot = 4; slot <= 9; slot++)
            {
                var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
                {
                    Slot = slot,
                    KeyLabel = "-",
                    SkillName = "",
                    Type = "active",
                    RemainingCd = 0f
                });
                Assert.Equal(HudSlotState.Empty, view.State);
            }
        }

        [Fact]
        public void TrueBodyBadge_DuringTrueBodyPeriod_Slot7Countdown()
        {
            // 真身期 slot 7：RenderTrueBodySlot 复用 ComputeTrueBodyBadge → ActiveCountdown 倒计时（拍板 3）
            var badge = HudViewModel.ComputeTrueBodyBadge(70, 20f, 0f, "I", 15f);
            Assert.Equal(TrueBodyBadgeState.ActiveCountdown, badge.State);
            Assert.Equal(5f, badge.RemainingSeconds, 4);
        }
    }
}
