using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M7-05 切片三 + 工单 09：魂技魂环浮起纯规则测试。
    // 覆盖：技能↔环序对应（Order 优先/Slot 回退/无效）、环序钳制、
    // 器武魂触发判定（无 SpiritPrefab 映射仍触发环）、浮起时间轴（升空/驻留脉冲/回落/结束，transient vs 复用槽位）、
    // 工单 09 多环规则（闪烁波形/竖向排槽/逐个回落错开/整队驻留重算/延迟回落）。
    public sealed class SpiritRingFloatRulesTests
    {
        // ---------- 技能 ↔ 环序对应（复用 GrantFromRing 谱系口径） ----------

        [Fact]
        public void RingIndexForSkill_OrderTakesPriorityOverSlot()
        {
            // Order = 获得顺序 = 环序（1-based），减 1 得 0-based 环序；Slot 只是按键位置可被交换
            Assert.Equal(0, SpiritRingFloatRules.RingIndexForSkill(1, 3));
            Assert.Equal(6, SpiritRingFloatRules.RingIndexForSkill(7, 1));
            Assert.Equal(8, SpiritRingFloatRules.RingIndexForSkill(9, 2));
        }

        [Fact]
        public void RingIndexForSkill_FallsBackToSlotWhenOrderMissing()
        {
            // 旧存档 Order<=0 回退 Slot（与 EffectiveRingYear 口径一致）
            Assert.Equal(0, SpiritRingFloatRules.RingIndexForSkill(0, 1));
            Assert.Equal(5, SpiritRingFloatRules.RingIndexForSkill(0, 6));
            Assert.Equal(0, SpiritRingFloatRules.RingIndexForSkill(-1, 1));
        }

        [Fact]
        public void RingIndexForSkill_BothInvalid_ReturnsMinusOne()
        {
            Assert.Equal(-1, SpiritRingFloatRules.RingIndexForSkill(0, 0));
            Assert.Equal(-1, SpiritRingFloatRules.RingIndexForSkill(-1, -1));
            Assert.Equal(-1, SpiritRingFloatRules.RingIndexForSkill(0, -5));
        }

        // ---------- 环序钳制 ----------

        [Fact]
        public void ClampRingIndex_ValidIndexPassesThrough()
        {
            Assert.Equal(0, SpiritRingFloatRules.ClampRingIndex(0, 9));
            Assert.Equal(8, SpiritRingFloatRules.ClampRingIndex(8, 9));
        }

        [Theory]
        [InlineData(-1, 9)]
        [InlineData(9, 9)]    // index == count 越界
        [InlineData(99, 9)]
        [InlineData(0, 0)]    // 无环
        [InlineData(0, -1)]
        public void ClampRingIndex_OutOfRangeOrNoRings_ReturnsMinusOne(int index, int ringCount)
        {
            Assert.Equal(-1, SpiritRingFloatRules.ClampRingIndex(index, ringCount));
        }

        // ---------- 工单 09：多环浮起纯规则（推翻旧「单实例切换」ShouldSwitchRing 语义） ----------

        [Fact]
        public void BlinkGlowFactor_ThreePulsesWithinOneSecond()
        {
            // 闪烁 3 下共约 1.0s（每下约 0.33s）：窗口内 3 个完整余弦脉冲（起点满亮、每周期触底全暗），窗口外恒 1（不闪烁）
            float dur = SpiritRingFloatRules.BlinkDurationSeconds;
            Assert.Equal(1.0f, dur, 3);
            Assert.Equal(1f, SpiritRingFloatRules.BlinkGlowFactor(0f), 3);
            Assert.Equal(0f, SpiritRingFloatRules.BlinkGlowFactor(dur / 6f), 3);
            Assert.Equal(1f, SpiritRingFloatRules.BlinkGlowFactor(dur / 3f), 3);
            Assert.Equal(1f, SpiritRingFloatRules.BlinkGlowFactor(dur), 3);
            Assert.Equal(1f, SpiritRingFloatRules.BlinkGlowFactor(dur + 0.5f), 3);
            Assert.Equal(1f, SpiritRingFloatRules.BlinkGlowFactor(-1f), 3);
        }

        [Fact]
        public void FloatSlotHeight_FirstUsedHighest_StackDownward_ThenClamp()
        {
            // 最先使用的最高（slot 0 = 基准高度），后续向下错开 0.22m，并收敛 [0.3,3.0]
            float baseH = 1.15f;
            Assert.Equal(1.15f, SpiritRingFloatRules.FloatSlotHeight(baseH, 0), 3);
            Assert.Equal(0.93f, SpiritRingFloatRules.FloatSlotHeight(baseH, 1), 3);
            Assert.Equal(0.71f, SpiritRingFloatRules.FloatSlotHeight(baseH, 2), 3);
            // 向下越界重新收敛到 0.3（第 5 环 1.15-4*0.22=0.27 → 0.3）
            Assert.Equal(0.3f, SpiritRingFloatRules.FloatSlotHeight(baseH, 4), 3);
            // 负槽位防御按 0 计
            Assert.Equal(1.15f, SpiritRingFloatRules.FloatSlotHeight(baseH, -1), 3);
        }

        [Fact]
        public void FloatSlotRadius_FirstUsedLargest_Decreasing_ThenClamp()
        {
            // R4：脚底浮起半径按使用槽位梯度——slot0=最大（maxConeRadius），按锥位步长 0.085 递减，钳制下限=最内常驻半径
            float maxCone = SoulRingOrbitTimeline.ConeRadiusBaseMeters + 8 * SoulRingOrbitTimeline.ConeRadiusStepMeters; // 0.56+8*0.085=1.24（9 环）
            Assert.Equal(1.24f, maxCone, 3);
            Assert.Equal(maxCone, SpiritRingFloatRules.FloatSlotRadius(maxCone, 0), 3); // 单放/最先=最大
            Assert.Equal(maxCone - SoulRingOrbitTimeline.ConeRadiusStepMeters, SpiritRingFloatRules.FloatSlotRadius(maxCone, 1), 3);
            Assert.Equal(maxCone - 2 * SoulRingOrbitTimeline.ConeRadiusStepMeters, SpiritRingFloatRules.FloatSlotRadius(maxCone, 2), 3);
            // 递减越界钳制到最内常驻半径（0.45）
            Assert.Equal(SoulRingOrbitTimeline.PersistentRadiusBaseMeters, SpiritRingFloatRules.FloatSlotRadius(0.5f, 2), 3);
            // 负槽位防御按 0 计
            Assert.Equal(maxCone, SpiritRingFloatRules.FloatSlotRadius(maxCone, -1), 3);
        }

        [Fact]
        public void HoldSecondsForSlot_StaggerByUsageOrder()
        {
            // 逐个回落：最先使用（slot 0）驻留最短、最先落；各环起落错开 0.25s
            Assert.Equal(0.9f, SpiritRingFloatRules.HoldSecondsForSlot(0.9f, 0), 3);
            Assert.Equal(1.15f, SpiritRingFloatRules.HoldSecondsForSlot(0.9f, 1), 3);
            Assert.Equal(1.4f, SpiritRingFloatRules.HoldSecondsForSlot(0.9f, 2), 3);
            Assert.Equal(0f, SpiritRingFloatRules.HoldSecondsForSlot(-3f, 0), 3); // 负 hold 钳 0
        }

        [Fact]
        public void ResetOrbitHoldDuration_ExtendsHoldEndFromNow()
        {
            // A 整队驻留重算：驻留终点 = 当前 elapsed + hold（相对开魂起点）；H 段命中延长驻留
            float stageA = SoulRingOrbitTimeline.StageAEndSeconds; // 2.0
            // H 段（elapsed=3.0）：新驻留时长 = 3 + 2 - 2 = 3
            Assert.Equal(3f, SpiritRingFloatRules.ResetOrbitHoldDuration(3f, 2f), 3);
            // A 段（elapsed=1.0，升空中）：新驻留时长 = 1 + 2 - 2 = 1（继续升空到位后按剩余 hold 驻留）
            Assert.Equal(1f, SpiritRingFloatRules.ResetOrbitHoldDuration(1f, 2f), 3);
            // 升空剩余 > hold 时钳 0（升空到位后立即收拢）
            Assert.Equal(0f, SpiritRingFloatRules.ResetOrbitHoldDuration(0f, 1f), 3);
            Assert.Equal(stageA, SpiritRingFloatRules.ResetOrbitHoldDuration(2f, 2f), 3);
        }

        [Fact]
        public void EvaluateSettle_RiseHoldReturn_ThreePhases()
        {
            // B/F5 滞留回升：Rise 从 start（当前世界位）平滑升到 target，Hold 停在 target，Return 有过渡回 rest，超时 Done
            float hold = 0.9f;
            float rise = SpiritRingFloatRules.RiseSeconds;
            float ret = SpiritRingFloatRules.ReturnSeconds;
            // 起点=当前世界位（如塌缩高度 0.5），目标=槽位高度 1.15，rest=常驻 0.135
            var atStart = SpiritRingFloatRules.EvaluateSettle(0f, 0.5f, 0.6f, 1.15f, 0.7f, 0.135f, 0.45f, hold);
            Assert.Equal(0.5f, atStart.HeightMeters, 3); // 起点=当前位，不瞬跳
            Assert.False(atStart.Done);

            var atRiseEnd = SpiritRingFloatRules.EvaluateSettle(rise, 0.5f, 0.6f, 1.15f, 0.7f, 0.135f, 0.45f, hold);
            Assert.Equal(1.15f, atRiseEnd.HeightMeters, 3); // 升空末=目标高度
            Assert.Equal(1f, atRiseEnd.GlowPulse, 3);
            Assert.False(atRiseEnd.Done);

            var midHold = SpiritRingFloatRules.EvaluateSettle(rise + hold * 0.5f, 0.5f, 0.6f, 1.15f, 0.7f, 0.135f, 0.45f, hold);
            Assert.Equal(1.15f, midHold.HeightMeters, 3);
            Assert.False(midHold.Done);

            var midReturn = SpiritRingFloatRules.EvaluateSettle(rise + hold + ret * 0.5f, 0.5f, 0.6f, 1.15f, 0.7f, 0.135f, 0.45f, hold);
            Assert.True(midReturn.HeightMeters < 1.15f && midReturn.HeightMeters > 0.135f);
            Assert.False(midReturn.Done);

            Assert.True(SpiritRingFloatRules.EvaluateSettle(rise + hold + ret, 0.5f, 0.6f, 1.15f, 0.7f, 0.135f, 0.45f, hold).Done);
        }

        [Fact]
        public void EvaluateRetarget_KeepsGlowPulseSemantics()
        {
            // G2：C 环槽位重排保持 C 光晕语义（升空渐亮/驻留脉冲/回落渐隐），仅升空起点从 rest 换成当前位（不切 Settle 恒亮）
            float hold = 0.9f;
            float rise = SpiritRingFloatRules.RiseSeconds;
            float ret = SpiritRingFloatRules.ReturnSeconds;
            float ceiling = SpiritRingFloatRules.GlowPulseCeiling;
            float floor = SpiritRingFloatRules.GlowPulseFloor;

            // 升空起点=当前位（如 0.93），目标=新槽位（1.15）：起点=当前位不瞬跳
            var atStart = SpiritRingFloatRules.EvaluateRetarget(0f, 0.93f, 0.6f, 1.15f, 0.7f, 0.135f, 0.45f, hold);
            Assert.Equal(0.93f, atStart.HeightMeters, 3);
            Assert.Equal(0f, atStart.GlowPulse, 3); // 升空起点 glow 渐亮自 0

            // 升空末=目标高度，glow 渐亮到 Ceiling
            var atRiseEnd = SpiritRingFloatRules.EvaluateRetarget(rise, 0.93f, 0.6f, 1.15f, 0.7f, 0.135f, 0.45f, hold);
            Assert.Equal(1.15f, atRiseEnd.HeightMeters, 3);
            Assert.Equal(ceiling, atRiseEnd.GlowPulse, 3);

            // 驻留段 glow 脉冲 [floor, ceiling]（与 Evaluate 驻留段同语义，非恒亮 1.0）
            for (float dt = 0.05f; dt < hold; dt += 0.05f)
            {
                var p = SpiritRingFloatRules.EvaluateRetarget(rise + dt, 0.93f, 0.6f, 1.15f, 0.7f, 0.135f, 0.45f, hold);
                Assert.True(p.GlowPulse >= floor - 1e-4f && p.GlowPulse <= ceiling + 1e-4f, "glow=" + p.GlowPulse);
            }

            // 回落段 glow 渐隐（非 Settle 的满亮）
            var midReturn = SpiritRingFloatRules.EvaluateRetarget(rise + hold + ret * 0.5f, 0.93f, 0.6f, 1.15f, 0.7f, 0.135f, 0.45f, hold);
            Assert.True(midReturn.GlowPulse < ceiling && midReturn.GlowPulse > 0f);
            Assert.True(midReturn.HeightMeters < 1.15f && midReturn.HeightMeters > 0.135f);

            Assert.True(SpiritRingFloatRules.EvaluateRetarget(rise + hold + ret, 0.93f, 0.6f, 1.15f, 0.7f, 0.135f, 0.45f, hold).Done);
        }

        [Fact]
        public void FindFloatingSlot_ExistingIndex_ReturnsSlot()
        {
            // 同环重复释放判定：已在浮空集合 → 返回使用顺序槽位（宿主据此刷新不新增）
            Assert.Equal(0, SpiritRingFloatRules.FindFloatingSlot(new[] { 2, 5, 7 }, 2));
            Assert.Equal(1, SpiritRingFloatRules.FindFloatingSlot(new[] { 2, 5, 7 }, 5));
            Assert.Equal(2, SpiritRingFloatRules.FindFloatingSlot(new[] { 2, 5, 7 }, 7));
        }

        [Fact]
        public void FindFloatingSlot_NewIndex_ReturnsMinusOne()
        {
            // 不在浮空集合 → -1（宿主据此新增条目）
            Assert.Equal(-1, SpiritRingFloatRules.FindFloatingSlot(new[] { 2, 5, 7 }, 3));
            Assert.Equal(-1, SpiritRingFloatRules.FindFloatingSlot(new int[0], 0));
            Assert.Equal(-1, SpiritRingFloatRules.FindFloatingSlot(null, 0));
        }

        // ---------- 工单 09（A1）：紧凑槽位分配（槽号有界，杜绝无限增长/深槽共面） ----------

        [Fact]
        public void CompactFloatOrder_NewRing_AppendsToEnd()
        {
            // 新环（不在列表）追加到末尾=最新使用=最下（槽位=索引，有界）
            var r = SpiritRingFloatRules.CompactFloatOrder(new[] { 2, 5, 7 }, 9);
            Assert.Equal(new[] { 2, 5, 7, 9 }, r);
            Assert.Equal(4, r.Count);
        }

        [Fact]
        public void CompactFloatOrder_RepeatRing_MovesToEnd()
        {
            // 同环复放排底：移除旧位置（其余相对序保持）后追加到末尾
            var r = SpiritRingFloatRules.CompactFloatOrder(new[] { 2, 5, 7 }, 2);
            Assert.Equal(new[] { 5, 7, 2 }, r);
            Assert.Equal(3, r.Count); // 不新增（复放不新增环）

            var r2 = SpiritRingFloatRules.CompactFloatOrder(new[] { 2, 5, 7 }, 5);
            Assert.Equal(new[] { 2, 7, 5 }, r2);

            var r3 = SpiritRingFloatRules.CompactFloatOrder(new[] { 2, 5, 7 }, 7);
            Assert.Equal(new[] { 2, 5, 7 }, r3); // 已在末尾则相对序不变
        }

        [Fact]
        public void CompactFloatOrder_SlotIndexIsBounded()
        {
            // 槽位=列表索引：任意操作后索引均 < 浮空数（≤ count，杜绝无限增长）
            var cur = new List<int> { 0, 1, 2 };
            for (int cast = 0; cast < 20; cast++)
            {
                int ring = cast % 3;
                cur = SpiritRingFloatRules.CompactFloatOrder(cur, ring);
                Assert.True(cur.Count <= 3, "浮空数不得超过环数上限 3");
                for (int i = 0; i < cur.Count; i++) Assert.True(cur[i] < 3);
                Assert.Equal(ring, cur[cur.Count - 1]); // 最新使用的排最下
            }
        }

        [Fact]
        public void RemoveFloatOrder_RemovesAndKeepsRelativeOrder()
        {
            // 环落定离栈：移除该环序，剩余相对序保持（槽位紧凑前移）
            Assert.Equal(new[] { 2, 7 }, SpiritRingFloatRules.RemoveFloatOrder(new[] { 2, 5, 7 }, 5));
            Assert.Equal(new[] { 5, 7 }, SpiritRingFloatRules.RemoveFloatOrder(new[] { 2, 5, 7 }, 2));
            Assert.Equal(new[] { 2, 5 }, SpiritRingFloatRules.RemoveFloatOrder(new[] { 2, 5, 7 }, 7));
        }

        [Fact]
        public void CompactFloatOrder_Slot0IsFirstUsedHighestLargest()
        {
            // 最先使用（slot 0）最高/最大；后续按槽位递减——组合锁「使用顺序=高度/尺寸梯度」
            float baseH = 1.15f;
            float maxCone = 1.24f;
            for (int slot = 0; slot < 5; slot++)
            {
                float h = SpiritRingFloatRules.FloatSlotHeight(baseH, slot);
                float r = SpiritRingFloatRules.FloatSlotRadius(maxCone, slot);
                if (slot > 0)
                {
                    Assert.True(h < SpiritRingFloatRules.FloatSlotHeight(baseH, slot - 1), "高度随槽位递减");
                    Assert.True(r < SpiritRingFloatRules.FloatSlotRadius(maxCone, slot - 1), "半径随槽位递减");
                }
            }
        }

        [Fact]
        public void TreatAsNewCast_FallbackOrInactiveRing_TreatAsNew()
        {
            // G1：旧条目为兜底环（Fallback）或身周环已失效（未浮起）→ 按新环处理（销毁旧兜底对象）
            Assert.True(SpiritRingFloatRules.TreatAsNewCast(wasFloating: true, oldFallback: true, oldRingActive: true));   // 兜底环（即使其自身仍浮起）
            Assert.True(SpiritRingFloatRules.TreatAsNewCast(wasFloating: true, oldFallback: true, oldRingActive: false));
            Assert.True(SpiritRingFloatRules.TreatAsNewCast(wasFloating: true, oldFallback: false, oldRingActive: false)); // 幽灵条目（身周环被销毁）
        }

        [Fact]
        public void TreatAsNewCast_ActiveRing_RetargetNotNew()
        {
            // G1：仅「身周环正常浮起中」才复放排底（Retarget），不按新环
            Assert.False(SpiritRingFloatRules.TreatAsNewCast(wasFloating: true, oldFallback: false, oldRingActive: true));
            Assert.False(SpiritRingFloatRules.TreatAsNewCast(wasFloating: false, oldFallback: false, oldRingActive: false)); // 新环（非复放）
            Assert.False(SpiritRingFloatRules.TreatAsNewCast(wasFloating: false, oldFallback: true, oldRingActive: true));
        }

        [Fact]
        public void Constants_Order09_TargetValues()
        {
            // 工单 09 参数默认锁定：闪烁 3 下 1.0s、槽距 0.22、错开 0.25、槽位钳制 [0.3,3.0]、排队超时 1s
            Assert.Equal(3f, SpiritRingFloatRules.BlinkCount, 3);
            Assert.Equal(1.0f, SpiritRingFloatRules.BlinkDurationSeconds, 3);
            Assert.Equal(0.22f, SpiritRingFloatRules.SlotSpacingMeters, 3);
            Assert.Equal(0.25f, SpiritRingFloatRules.StaggerReturnSeconds, 3);
            Assert.Equal(0.3f, SpiritRingFloatRules.MinFloatHeightMeters, 3);
            Assert.Equal(3.0f, SpiritRingFloatRules.MaxFloatHeightMeters, 3);
            Assert.Equal(1.0f, SpiritRingFloatRules.QueueFallbackTimeoutSeconds, 3);
        }

        // ---------- 远端魂技环浮起目标解析（切片四 RPC 接收端纯函数） ----------

        [Fact]
        public void TryResolveRemoteFloatTarget_OrderTakesPriorityOverSlot()
        {
            int index, year;
            Assert.True(SpiritRingFloatRules.TryResolveRemoteFloatTarget(3, 1, new[] { 100, 500, 1000 }, out index, out year));
            Assert.Equal(2, index);    // Order=3 → 0-based 环序 2
            Assert.Equal(1000, year);  // 第三环年份
        }

        [Fact]
        public void TryResolveRemoteFloatTarget_FallsBackToSlotWhenOrderMissing()
        {
            int index, year;
            Assert.True(SpiritRingFloatRules.TryResolveRemoteFloatTarget(0, 1, new[] { 100, 500 }, out index, out year));
            Assert.Equal(0, index);    // Order<=0 回退 Slot=1 → 0-based 0
            Assert.Equal(100, year);
        }

        [Fact]
        public void TryResolveRemoteFloatTarget_InvalidOrderSlot_ReturnsFalse()
        {
            int index, year;
            Assert.False(SpiritRingFloatRules.TryResolveRemoteFloatTarget(0, 0, new[] { 100 }, out index, out year));
            Assert.Equal(-1, index);
            Assert.False(SpiritRingFloatRules.TryResolveRemoteFloatTarget(-1, -1, new[] { 100 }, out index, out year));
        }

        [Fact]
        public void TryResolveRemoteFloatTarget_NoRings_ReturnsFalse()
        {
            int index, year;
            Assert.False(SpiritRingFloatRules.TryResolveRemoteFloatTarget(1, 1, null, out index, out year));
            Assert.False(SpiritRingFloatRules.TryResolveRemoteFloatTarget(1, 1, new int[0], out index, out year));
        }

        [Fact]
        public void TryResolveRemoteFloatTarget_OutOfRange_ReturnsFalse()
        {
            int index, year;
            // 9 环但 order=10 → 环序 9 越界 → false
            Assert.False(SpiritRingFloatRules.TryResolveRemoteFloatTarget(10, 10, new[] { 100, 500, 1000, 2000, 5000, 10000, 20000, 50000, 100000 }, out index, out year));
            Assert.Equal(-1, index);
        }

        [Fact]
        public void TryResolveRemoteFloatTarget_MatchesLocalDerivation()
        {
            // 与本地 OnSkillCast 口径一致：同 order/slot 得到同环序
            int order = 4, slot = 2;
            int localIndex = SpiritRingFloatRules.ClampRingIndex(SpiritRingFloatRules.RingIndexForSkill(order, slot), 5);
            int index, year;
            Assert.True(SpiritRingFloatRules.TryResolveRemoteFloatTarget(order, slot, new[] { 10, 100, 1000, 10000, 100000 }, out index, out year));
            Assert.Equal(localIndex, index);
            Assert.Equal(10000, year); // order=4 → 环序 3 → 第 4 环年份 10000
        }

        [Fact]
        public void TryResolveRemoteFloatTarget_NegativeYear_ClampedToZero()
        {
            // 远端 ZDO RingYears 正常只含正数（ParseRingYears 过滤），负数防御性收敛到 0
            int index, year;
            Assert.True(SpiritRingFloatRules.TryResolveRemoteFloatTarget(1, 1, new[] { -50 }, out index, out year));
            Assert.Equal(0, year);
        }

        // ---------- 器武魂触发判定（无 SpiritPrefab 映射仍触发环） ----------

        [Theory]
        [InlineData("active", true)]
        [InlineData("Active", true)]
        [InlineData("passive", false)]
        [InlineData("truebody", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void RingFloatTriggersForActiveSkill_OnlyActive(string skillType, bool expected)
        {
            Assert.Equal(expected, SpiritRingFloatRules.RingFloatTriggersForActiveSkill(skillType));
        }

        [Fact]
        public void WeaponSoul_HasNoSpiritPrefab_ButStillTriggersRingFloat()
        {
            // 器武魂 W01 无虚影映射（SpiritPhantom no-op），但环演出照常——触发判定与虚影映射解耦
            Assert.Null(BeastFormRules.SpiritPrefab("W01"));
            Assert.True(SpiritRingFloatRules.RingFloatTriggersForActiveSkill("active"));
        }

        // ---------- 浮起时间轴：升空 / 驻留 / 回落 / 结束 ----------

        private const float Fh = 1.15f;
        private const float Fr = 0.70f;
        private const float Rh = 0.135f;  // 复用槽位回落基准（单环常驻高度）
        private const float Rr = 0.45f;   // 复用槽位回落半径（i=0 最内环）

        [Fact]
        public void Evaluate_RisePhase_HeightAndRadiusEaseFromRestToFloat()
        {
            var start = SpiritRingFloatRules.Evaluate(0f, Fh, Fr, Rh, Rr, 0.9f, transient: false);
            Assert.Equal(Rh, start.HeightMeters, 3);
            Assert.Equal(Rr, start.RadiusMeters, 3);
            Assert.Equal(0f, start.GlowPulse, 3);
            Assert.False(start.Done);

            var apex = SpiritRingFloatRules.Evaluate(SpiritRingFloatRules.RiseSeconds, Fh, Fr, Rh, Rr, 0.9f, false);
            Assert.Equal(Fh, apex.HeightMeters, 3);
            Assert.Equal(Fr, apex.RadiusMeters, 3);
            Assert.Equal(SpiritRingFloatRules.GlowPulseCeiling, apex.GlowPulse, 3);
            Assert.False(apex.Done);
        }

        [Fact]
        public void Evaluate_RisePhase_MonotonicHeightAndRadiusIncrease()
        {
            var a = SpiritRingFloatRules.Evaluate(SpiritRingFloatRules.RiseSeconds * 0.3f, Fh, Fr, Rh, Rr, 0.9f, false);
            var b = SpiritRingFloatRules.Evaluate(SpiritRingFloatRules.RiseSeconds * 0.7f, Fh, Fr, Rh, Rr, 0.9f, false);
            Assert.True(b.HeightMeters > a.HeightMeters);
            Assert.True(b.RadiusMeters > a.RadiusMeters);
        }

        [Fact]
        public void Evaluate_HoldPhase_GlowPulsesWithinFloorToCeiling()
        {
            // 驻留期任意采样 glow 均落在 [GlowPulseFloor, GlowPulseCeiling]（呼吸脉冲，绝不熄灭到 0 造成暗环；切片六 ceiling=0.8）
            float rise = SpiritRingFloatRules.RiseSeconds;
            for (float dt = 0f; dt < 0.9f; dt += 0.05f)
            {
                var p = SpiritRingFloatRules.Evaluate(rise + dt, Fh, Fr, Rh, Rr, 0.9f, false);
                Assert.Equal(Fh, p.HeightMeters, 3);
                Assert.Equal(Fr, p.RadiusMeters, 3);
                Assert.Equal(SpiritRingFloatRules.MaxAlpha, p.Alpha, 3);
                Assert.True(p.GlowPulse >= SpiritRingFloatRules.GlowPulseFloor - 1e-4f, "glow=" + p.GlowPulse);
                Assert.True(p.GlowPulse <= SpiritRingFloatRules.GlowPulseCeiling + 1e-4f, "glow=" + p.GlowPulse);
            }
        }

        [Fact]
        public void Evaluate_ReturnPhase_FallsBackToRestAndFadesGlow()
        {
            float rise = SpiritRingFloatRules.RiseSeconds;
            float ret = SpiritRingFloatRules.ReturnSeconds;
            var mid = SpiritRingFloatRules.Evaluate(rise + 0.9f + ret * 0.5f, Fh, Fr, Rh, Rr, 0.9f, false);
            Assert.True(mid.HeightMeters < Fh && mid.HeightMeters > Rh, "回落中段高度应介于浮起与归位之间");
            Assert.True(mid.RadiusMeters < Fr && mid.RadiusMeters > Rr, "回落中段半径应介于浮起与归位之间");
            Assert.Equal(0.5f * SpiritRingFloatRules.GlowPulseCeiling, mid.GlowPulse, 3);
        }

        [Fact]
        public void Evaluate_Done_AtOrBeyondTotalDuration()
        {
            float total = SpiritRingFloatRules.RiseSeconds + 0.9f + SpiritRingFloatRules.ReturnSeconds;
            var before = SpiritRingFloatRules.Evaluate(total - 0.001f, Fh, Fr, Rh, Rr, 0.9f, false);
            Assert.False(before.Done);

            var at = SpiritRingFloatRules.Evaluate(total, Fh, Fr, Rh, Rr, 0.9f, false);
            Assert.True(at.Done);
            var after = SpiritRingFloatRules.Evaluate(total + 1f, Fh, Fr, Rh, Rr, 0.9f, false);
            Assert.True(after.Done);
        }

        [Fact]
        public void Evaluate_DonePose_ReturnsToRestAndGlowZero()
        {
            float total = SpiritRingFloatRules.RiseSeconds + 0.9f + SpiritRingFloatRules.ReturnSeconds;
            var done = SpiritRingFloatRules.Evaluate(total + 0.5f, Fh, Fr, Rh, Rr, 0.9f, false);
            Assert.True(done.Done);
            Assert.Equal(Rh, done.HeightMeters, 3);
            Assert.Equal(Rr, done.RadiusMeters, 3);
            Assert.Equal(0f, done.GlowPulse, 3);
        }

        // ---------- transient（兜底新实例） vs 复用槽位 的透明度区别 ----------

        [Fact]
        public void Evaluate_ReusedSlot_AlphaStaysAtMaxAlphaThroughout()
        {
            // 复用槽位：全程可见（仅 glow 高亮渐隐），不做整体淡入淡出；切片六 alpha 上限 0.85
            float rise = SpiritRingFloatRules.RiseSeconds;
            float ret = SpiritRingFloatRules.ReturnSeconds;
            Assert.Equal(SpiritRingFloatRules.MaxAlpha, SpiritRingFloatRules.Evaluate(0f, Fh, Fr, Rh, Rr, 0.9f, false).Alpha, 3);
            Assert.Equal(SpiritRingFloatRules.MaxAlpha, SpiritRingFloatRules.Evaluate(rise + 0.2f, Fh, Fr, Rh, Rr, 0.9f, false).Alpha, 3);
            Assert.Equal(SpiritRingFloatRules.MaxAlpha, SpiritRingFloatRules.Evaluate(rise + 0.9f + ret * 0.5f, Fh, Fr, Rh, Rr, 0.9f, false).Alpha, 3);
        }

        [Fact]
        public void Evaluate_TransientFallback_FadesInThenOut()
        {
            // 兜底新实例：升空渐入 0→MaxAlpha，驻留 MaxAlpha，回落渐隐 MaxAlpha→0
            float rise = SpiritRingFloatRules.RiseSeconds;
            float ret = SpiritRingFloatRules.ReturnSeconds;
            Assert.Equal(0f, SpiritRingFloatRules.Evaluate(0f, Fh, Fr, 0f, Fr, 0.9f, true).Alpha, 3);
            Assert.Equal(SpiritRingFloatRules.MaxAlpha, SpiritRingFloatRules.Evaluate(rise + 0.2f, Fh, Fr, 0f, Fr, 0.9f, true).Alpha, 3);
            Assert.Equal(0.5f * SpiritRingFloatRules.MaxAlpha, SpiritRingFloatRules.Evaluate(rise + 0.9f + ret * 0.5f, Fh, Fr, 0f, Fr, 0.9f, true).Alpha, 3);
        }

        // ---------- 退化输入防御 ----------

        [Fact]
        public void Evaluate_NegativeElapsed_IsClampedToZero()
        {
            var p = SpiritRingFloatRules.Evaluate(-5f, Fh, Fr, Rh, Rr, 0.9f, false);
            Assert.Equal(Rh, p.HeightMeters, 3);
            Assert.Equal(0f, p.GlowPulse, 3);
        }

        [Fact]
        public void Constants_Slice6_TargetValues()
        {
            // 切片六（C8）目标值锁定：高度 1.15m、半径 0.70m、alpha 上限 0.85、脚底常驻环压暗 0.25；
            // [规格同步 · 2026-12-22 尘拍板「亮起更明显」] glow ceiling 0.8 → 1.0（floor 0.30 → 0.40）
            Assert.Equal(1.15f, SpiritRingFloatRules.DefaultFloatHeightMeters, 3);
            Assert.Equal(0.70f, SpiritRingFloatRules.DefaultFloatRadiusMeters, 3);
            Assert.Equal(1.0f, SpiritRingFloatRules.GlowPulseCeiling, 3);
            Assert.Equal(0.85f, SpiritRingFloatRules.MaxAlpha, 3);
            Assert.Equal(0.25f, SpiritRingFloatRules.GroundDimAlpha, 3);
        }

        // ---------- 2026-12-22 尘拍板：魂环浮起精细化（放大 / 快转 / 亮起更明显 / 缓入缓出 / 1.0s） ----------
        // [规格同步 · 2026-12-22 真机反馈] 柔光晕盘已删（只让魂环自身 glow 层脉冲发亮）；快转 480 → 240°/s

        [Fact]
        public void Constants_Refine2026_12_22_TargetValues()
        {
            // 尘拍板：驻留 1.0s、放大 1.25×、快转 240°/s（原 480 降一半）、glow floor 0.40 / ceiling 1.0
            Assert.Equal(1.0f, SpiritRingFloatRules.DefaultHoldSeconds, 3);
            Assert.Equal(0.40f, SpiritRingFloatRules.GlowPulseFloor, 3);
            Assert.Equal(1.0f, SpiritRingFloatRules.GlowPulseCeiling, 3);
            Assert.Equal(1.25f, SpiritRingFloatRules.FloatScaleMultiplier, 3);
            Assert.Equal(240f, SpiritRingFloatRules.FloatSpinDegPerSecond, 3);
            Assert.InRange(SpiritRingFloatRules.FloatSpinDegPerSecond, 120f, 300f); // 原 480 降一半为 240°/s
        }

        [Fact]
        public void Evaluate_RiseAndReturn_UseEaseInOutCurve()
        {
            // 2026-12-22：上浮/回落改缓入缓出（SmoothStep t²(3-2t)）——四分位 |k - 线性| 明显
            float rise = SpiritRingFloatRules.RiseSeconds;
            float ret = SpiritRingFloatRules.ReturnSeconds;
            float hold = SpiritRingFloatRules.DefaultHoldSeconds;
            float easeQuarter = 0.25f * 0.25f * (3f - 2f * 0.25f); // 0.15625
            float linearQuarter = 0.25f;

            var riseQuarter = SpiritRingFloatRules.Evaluate(rise * 0.25f, Fh, Fr, Rh, Rr, hold, false);
            Assert.Equal(Rh + (Fh - Rh) * easeQuarter, riseQuarter.HeightMeters, 3);
            Assert.True(riseQuarter.HeightMeters < Rh + (Fh - Rh) * linearQuarter, "上浮四分位应低于线性（缓入）");
            var riseMid = SpiritRingFloatRules.Evaluate(rise * 0.5f, Fh, Fr, Rh, Rr, hold, false);
            Assert.Equal(Rh + (Fh - Rh) * 0.5f, riseMid.HeightMeters, 3); // 中点=线性中点

            var retQuarter = SpiritRingFloatRules.Evaluate(rise + hold + ret * 0.25f, Fh, Fr, Rh, Rr, hold, false);
            Assert.Equal(Fh + (Rh - Fh) * easeQuarter, retQuarter.HeightMeters, 3);
            Assert.True(retQuarter.HeightMeters > Fh + (Rh - Fh) * linearQuarter, "回落四分位应高于线性（缓起）");
        }

        [Fact]
        public void Evaluate_Hold_ScalesUpAndSpinsFast_ThenReturnsToBase()
        {
            // 浮起期间放大（1→1.25×）、快速旋转（0→240°/s，原 480 降一半）、回落减速归位（→1× / 0°/s）
            float rise = SpiritRingFloatRules.RiseSeconds;
            float ret = SpiritRingFloatRules.ReturnSeconds;
            float hold = SpiritRingFloatRules.DefaultHoldSeconds;
            float maxScale = SpiritRingFloatRules.FloatScaleMultiplier;
            float spin = SpiritRingFloatRules.FloatSpinDegPerSecond;

            var atStart = SpiritRingFloatRules.Evaluate(0f, Fh, Fr, Rh, Rr, hold, false);
            Assert.Equal(1f, atStart.Scale, 3);
            Assert.Equal(0f, atStart.SpinDegPerSecond, 3);

            var apex = SpiritRingFloatRules.Evaluate(rise, Fh, Fr, Rh, Rr, hold, false);
            Assert.Equal(maxScale, apex.Scale, 3);
            Assert.Equal(spin, apex.SpinDegPerSecond, 3);

            var midHold = SpiritRingFloatRules.Evaluate(rise + hold * 0.5f, Fh, Fr, Rh, Rr, hold, false);
            Assert.Equal(maxScale, midHold.Scale, 3);
            Assert.Equal(spin, midHold.SpinDegPerSecond, 3);

            var midRet = SpiritRingFloatRules.Evaluate(rise + hold + ret * 0.5f, Fh, Fr, Rh, Rr, hold, false);
            Assert.Equal((maxScale + 1f) * 0.5f, midRet.Scale, 3); // 回落中段（EaseInOut 中点=0.5）
            Assert.Equal(spin * 0.5f, midRet.SpinDegPerSecond, 3); // 回落减速
            Assert.True(midRet.SpinDegPerSecond > 0f && midRet.SpinDegPerSecond < spin);

            var done = SpiritRingFloatRules.Evaluate(rise + hold + ret, Fh, Fr, Rh, Rr, hold, false);
            Assert.True(done.Done);
            Assert.Equal(1f, done.Scale, 3);
            Assert.Equal(0f, done.SpinDegPerSecond, 3);
        }

        [Fact]
        public void Halo_Removed_NoHaloFieldsConstantsOrMethods()
        {
            // [规格同步 · 2026-12-22 真机反馈] 浮起柔光晕盘已整块删除（不再叠额外大光斑）：
            // 负锁姿态结构体字段 / 规则常量 / 私有半径函数，防回归复活。
            Assert.Null(typeof(SpiritRingFloatPose).GetProperty("HaloAlpha"));
            Assert.Null(typeof(SpiritRingFloatPose).GetProperty("HaloRadiusMeters"));
            Assert.Null(typeof(SpiritRingFloatRules).GetField("HaloAlphaPeak"));
            Assert.Null(typeof(SpiritRingFloatRules).GetField("HaloRadiusScale"));
            Assert.Null(typeof(SpiritRingFloatRules).GetField("HaloExpandEnd"));
            Assert.Null(typeof(SpiritRingFloatRules).GetMethod("HaloRadiusAt",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic));
            // 姿态结构体构造参数仍是 7 个（Height/Radius/GlowPulse/Alpha/Scale/Spin/Done）
            Assert.Single(typeof(SpiritRingFloatPose).GetConstructors());
            Assert.Equal(7, typeof(SpiritRingFloatPose).GetConstructors()[0].GetParameters().Length);
        }

        [Fact]
        public void EvaluateSettle_And_Retarget_CarryRefinedAux()
        {
            // B 滞留（EvaluateSettle）与 C 重排（EvaluateRetarget）：放大/快转与 Evaluate 同源
            float rise = SpiritRingFloatRules.RiseSeconds;
            float ret = SpiritRingFloatRules.ReturnSeconds;
            float hold = SpiritRingFloatRules.DefaultHoldSeconds;
            float maxScale = SpiritRingFloatRules.FloatScaleMultiplier;
            float spin = SpiritRingFloatRules.FloatSpinDegPerSecond;

            var settleHold = SpiritRingFloatRules.EvaluateSettle(rise + hold * 0.5f, 0.5f, 0.6f, 1.15f, 0.7f, 0.135f, 0.45f, hold);
            Assert.Equal(maxScale, settleHold.Scale, 3);
            Assert.Equal(spin, settleHold.SpinDegPerSecond, 3);

            var settleRet = SpiritRingFloatRules.EvaluateSettle(rise + hold + ret * 0.5f, 0.5f, 0.6f, 1.15f, 0.7f, 0.135f, 0.45f, hold);
            Assert.Equal(spin * 0.5f, settleRet.SpinDegPerSecond, 3);

            var settleDone = SpiritRingFloatRules.EvaluateSettle(rise + hold + ret, 0.5f, 0.6f, 1.15f, 0.7f, 0.135f, 0.45f, hold);
            Assert.True(settleDone.Done);
            Assert.Equal(1f, settleDone.Scale, 3);
            Assert.Equal(0f, settleDone.SpinDegPerSecond, 3);

            var retargetHold = SpiritRingFloatRules.EvaluateRetarget(rise + hold * 0.5f, 0.93f, 0.6f, 1.15f, 0.7f, 0.135f, 0.45f, hold);
            Assert.Equal(maxScale, retargetHold.Scale, 3);
            Assert.Equal(spin, retargetHold.SpinDegPerSecond, 3);

            var retargetDone = SpiritRingFloatRules.EvaluateRetarget(rise + hold + ret, 0.93f, 0.6f, 1.15f, 0.7f, 0.135f, 0.45f, hold);
            Assert.True(retargetDone.Done);
            Assert.Equal(1f, retargetDone.Scale, 3);
            Assert.Equal(0f, retargetDone.SpinDegPerSecond, 3);
        }

        [Fact]
        public void Evaluate_NegativeHold_IsClampedToZero()
        {
            // hold<0 按 0：直接升空后立即回落，总时长 = rise + 0 + return
            float total = SpiritRingFloatRules.RiseSeconds + SpiritRingFloatRules.ReturnSeconds;
            Assert.True(SpiritRingFloatRules.Evaluate(total, Fh, Fr, Rh, Rr, -3f, false).Done);
            Assert.False(SpiritRingFloatRules.Evaluate(total - 0.001f, Fh, Fr, Rh, Rr, -3f, false).Done);
        }

        [Fact]
        public void Evaluate_NonFiniteLengths_SanitizeToSafeDefaults()
        {
            var nan = SpiritRingFloatRules.Evaluate(0f, float.NaN, float.NaN, float.NaN, float.NaN, 0.9f, false);
            Assert.False(float.IsNaN(nan.HeightMeters) || float.IsInfinity(nan.HeightMeters));
            Assert.False(float.IsNaN(nan.RadiusMeters) || float.IsInfinity(nan.RadiusMeters));
            Assert.True(nan.RadiusMeters >= 0f);
        }
    }
}
