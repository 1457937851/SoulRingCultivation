using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 真身攻击模板改造 P2 · 时序与按键判据锁（Core 纯逻辑）。
    // 规格真源：`.scratch/truebody-v1/attack-template-spec.md`（§三「延迟到动画中点」/ §五「按键映射」）。
    // 覆盖：运行时键 → 第几招（含非法键）/ 中点延迟的钳制与坏读数回落 / 每槽冷却单源 / 提示文案不拼半句话 /
    //       8 个按键槽＋轮播池余量下标（至 MaxSlotCount-1=11）与文案一一对应（防未来加槽时漏改）。
    public sealed class MonsterAttackTimingRulesTests
    {
        // ---------- ① 运行时键 → 第几招（规格 §五） ----------

        /// <summary>左键=第 1 招、右键=第 2 招、槽 1-6=第 3-8 招（下标 0 基，与 P1 的 ResolveForSlot 同口径）。</summary>
        [Fact]
        public void SlotIndexForKey_LeftRightAndSlots()
        {
            Assert.Equal(0, MonsterAttackTimingRules.SlotIndexForKey(MonsterAttackTimingRules.LeftKey));
            Assert.Equal(1, MonsterAttackTimingRules.SlotIndexForKey(MonsterAttackTimingRules.HeavyKey));
            for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
            {
                Assert.Equal(MonsterAttackTemplateRules.FirstSlotAttackIndex + slot - 1,
                    MonsterAttackTimingRules.SlotIndexForKey(slot));
            }
            // 槽 1 → 下标 2、槽 6 → 下标 7（= 最后一个按键槽；MaxSlotCount=12 中 8..11 是轮播池余量下标，
            // 不由按键映射）：两端都要钉住，防未来改 FirstSlotAttackIndex 时错位
            Assert.Equal(2, MonsterAttackTimingRules.SlotIndexForKey(1));
            Assert.Equal(7, MonsterAttackTimingRules.SlotIndexForKey(6));
        }

        /// <summary>
        /// 非法键一律 -1（不做兜底映射）：0 / 槽 7 / 正负越界 / int 极值。
        /// 为什么要钉：兜底映射会让「按了一个没意义的键」也放出一招，端内无法归因是哪条映射错了。
        /// </summary>
        [Fact]
        public void SlotIndexForKey_InvalidKeysAreMinusOne()
        {
            Assert.Equal(-1, MonsterAttackTimingRules.SlotIndexForKey(0));
            Assert.Equal(-1, MonsterAttackTimingRules.SlotIndexForKey(7));
            Assert.Equal(-1, MonsterAttackTimingRules.SlotIndexForKey(-3));
            Assert.Equal(-1, MonsterAttackTimingRules.SlotIndexForKey(int.MinValue));
            Assert.Equal(-1, MonsterAttackTimingRules.SlotIndexForKey(int.MaxValue));
        }

        /// <summary>IsSlotIndex 的边界：恰好 0..MaxSlotCount-1 为真（当前 0..11；与 MaxSlotCount 单源）。</summary>
        [Fact]
        public void IsSlotIndex_BoundsFollowMaxSlotCount()
        {
            Assert.True(MonsterAttackTimingRules.IsSlotIndex(0));
            Assert.True(MonsterAttackTimingRules.IsSlotIndex(MonsterAttackTemplateRules.MaxSlotCount - 1));
            Assert.False(MonsterAttackTimingRules.IsSlotIndex(-1));
            Assert.False(MonsterAttackTimingRules.IsSlotIndex(MonsterAttackTemplateRules.MaxSlotCount));
        }

        /// <summary>
        /// 8 个运行时按键（左键/右键/槽 1-6）必须**恰好**覆盖 8 个键位槽下标 0..7 各一次（互不重复）：
        /// 这条锁的是「按键总数 == 键位槽数」，而不是某个具体数字（P1 的 MaxSlotCount 改了会在这里红）。
        /// <para>BA2 · MaxSlotCount=12（T-B02 轮播池余量）后：按键仍只映射 0..7；下标 8..11 是池余量，
        /// 仅由轮播游标可达、不由任何按键映射（下面独立断言 hit=0 ＋「池下标可超键位槽、由游标驱动」）。</para>
        /// </summary>
        [Fact]
        public void EverySlotIndex_IsReachableFromExactlyOneKey()
        {
            int keyedSlots = TrueBodyInputRules.MonsterSlotCount + 2; // 左键 + 右键 + 槽 1-6 = 8
            Assert.Equal(8, keyedSlots);
            var hit = new int[MonsterAttackTemplateRules.MaxSlotCount];
            hit[MonsterAttackTimingRules.SlotIndexForKey(MonsterAttackTimingRules.LeftKey)]++;
            hit[MonsterAttackTimingRules.SlotIndexForKey(MonsterAttackTimingRules.HeavyKey)]++;
            for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
            {
                hit[MonsterAttackTimingRules.SlotIndexForKey(slot)]++;
            }
            for (int i = 0; i < keyedSlots; i++) Assert.Equal(1, hit[i]);
            for (int i = keyedSlots; i < hit.Length; i++) Assert.Equal(0, hit[i]);

            // 池下标可超键位槽（8..11）、由游标驱动：仍是合法池下标（IsSlotIndex=true），但没有任何按键映射到它
            for (int i = keyedSlots; i < MonsterAttackTemplateRules.MaxSlotCount; i++)
            {
                Assert.True(MonsterAttackTimingRules.IsSlotIndex(i));
                Assert.Equal(-1, MonsterAttackTimingRules.SlotIndexForKey(i));
            }
        }

        // ---------- ② 动画中点延迟 ----------

        /// <summary>正常读数：延迟 = 长度 × 0.5（规格钦定的「挥到中点」）。</summary>
        [Theory]
        [InlineData(1.0f, 0.5f)]
        [InlineData(0.4f, 0.2f)]
        [InlineData(0.8f, 0.4f)]
        public void ResolveStrikeDelay_HalfOfMeasuredLength(float length, float expected)
        {
            Assert.Equal(expected, MonsterAttackTimingRules.ResolveStrikeDelaySeconds(length), 4);
        }

        /// <summary>坏读数（0 / 负数 / NaN / 无穷）→ 假定长度 1.0s 的中点 0.5s（**不**回落 0）。</summary>
        [Fact]
        public void ResolveStrikeDelay_BadReadingsFallBackToHalfSecond()
        {
            float fallback = MonsterAttackTimingRules.FallbackStrikeDelaySeconds;
            Assert.Equal(0.5f, fallback, 4);
            Assert.Equal(fallback, MonsterAttackTimingRules.ResolveStrikeDelaySeconds(0f), 4);
            Assert.Equal(fallback, MonsterAttackTimingRules.ResolveStrikeDelaySeconds(-2f), 4);
            Assert.Equal(fallback, MonsterAttackTimingRules.ResolveStrikeDelaySeconds(float.NaN), 4);
            Assert.Equal(fallback, MonsterAttackTimingRules.ResolveStrikeDelaySeconds(float.PositiveInfinity), 4);
        }

        /// <summary>上下钳制：极短动画不早于 0.05s、超长读数不晚于 0.75s（防「两秒后才掉血」）。</summary>
        [Fact]
        public void ResolveStrikeDelay_ClampedToFloorAndCeiling()
        {
            Assert.Equal(MonsterAttackTimingRules.MinStrikeDelaySeconds,
                MonsterAttackTimingRules.ResolveStrikeDelaySeconds(0.02f), 4);
            Assert.Equal(MonsterAttackTimingRules.MaxStrikeDelaySeconds,
                MonsterAttackTimingRules.ResolveStrikeDelaySeconds(10f), 4);
            // 上限两侧各取一个值，确认「钳的是延迟而不是长度」
            Assert.Equal(0.7f, MonsterAttackTimingRules.ResolveStrikeDelaySeconds(1.4f), 4);
            Assert.Equal(MonsterAttackTimingRules.MaxStrikeDelaySeconds,
                MonsterAttackTimingRules.ResolveStrikeDelaySeconds(1.5f), 4);
        }

        /// <summary>回落值本身必须落在钳制区间内（否则「回落」会被钳制改掉，日志上看起来像测量成功）。</summary>
        [Fact]
        public void FallbackStrikeDelay_IsInsideClampRange()
        {
            Assert.InRange(MonsterAttackTimingRules.FallbackStrikeDelaySeconds,
                MonsterAttackTimingRules.MinStrikeDelaySeconds, MonsterAttackTimingRules.MaxStrikeDelaySeconds);
            // 中线比例与假定长度的乘积必须等于回落延迟（防有人只改一边）
            Assert.Equal(MonsterAttackTimingRules.FallbackAttackLengthSeconds * MonsterAttackTimingRules.MidpointFactor,
                MonsterAttackTimingRules.FallbackStrikeDelaySeconds, 4);
        }

        // ---------- ③ 冷却单源 ----------

        /// <summary>
        /// 模板招没有 CSV 行 ⇒ 冷却由本判据给。B3/P2=乙（口径卡 §12）：兽真身只剩左键、删 3.0s 重击特例
        /// ⇒ **所有合法槽位统一 0.9s**（ActionCdHeavySeconds 常量仍留供 Boss，L-05 绿）。
        /// 槽位刻意**不是** 0：无 CD 时一帧一按能连放（既不像原版也会把读池/克隆推到热路径）。
        /// </summary>
        [Fact]
        public void CooldownSecondsForSlot_FollowsExistingActionTiers()
        {
            Assert.Equal(TrueBodyInputRules.ActionCdLeftSeconds, MonsterAttackTimingRules.CooldownSecondsForSlot(0), 4);
            // B3/P2=乙：slotIndex==1 旧 3.0s 特例已删 ⇒ 与其余槽位同值 0.9s
            Assert.Equal(TrueBodyInputRules.ActionCdLeftSeconds, MonsterAttackTimingRules.CooldownSecondsForSlot(1), 4);
            Assert.NotEqual(TrueBodyInputRules.ActionCdHeavySeconds, MonsterAttackTimingRules.CooldownSecondsForSlot(1));
            for (int i = 2; i < MonsterAttackTemplateRules.MaxSlotCount; i++)
            {
                Assert.Equal(TrueBodyInputRules.ActionCdLeftSeconds,
                    MonsterAttackTimingRules.CooldownSecondsForSlot(i), 4);
            }
            // 越界 → 0（调用方本就该早退；不抛、不返回冷却）
            Assert.Equal(0f, MonsterAttackTimingRules.CooldownSecondsForSlot(-1), 4);
            Assert.Equal(0f, MonsterAttackTimingRules.CooldownSecondsForSlot(MonsterAttackTemplateRules.MaxSlotCount), 4);
            // 任何合法槽都不得是 0 冷却（无 CD ⇒ 可以一帧放完）
            for (int i = 0; i < MonsterAttackTemplateRules.MaxSlotCount; i++)
            {
                Assert.True(MonsterAttackTimingRules.CooldownSecondsForSlot(i) > 0f, "槽位冷却不得为 0：" + i);
            }
        }

        // ---------- ④ 文案 ----------

        /// <summary>
        /// B3/P3（口径卡 §12 候选 A）：兽真身只剩鼠标左键（轮播整池）⇒ 合法池下标的键位名统一为新叫法
        /// 「普攻键（鼠标左键，轮播整池）」（旧「左键/右键/槽 N」在兽语境整体退役）；越界给通用兜底名。
        /// </summary>
        [Fact]
        public void KeyLabel_CoversAllKeysAndFallsBack()
        {
            Assert.Equal("普攻键（鼠标左键，轮播整池）", MonsterAttackTimingRules.BeastAttackKeyLabel);
            for (int i = 0; i < MonsterAttackTemplateRules.MaxSlotCount; i++)
                Assert.Equal(MonsterAttackTimingRules.BeastAttackKeyLabel, MonsterAttackTimingRules.KeyLabel(i));
            // 边界移 12（BA2 · M-B1）：8..11 返回 BeastAttackKeyLabel 已由上面 for i<MaxSlotCount 循环覆盖
            Assert.Equal("按键", MonsterAttackTimingRules.KeyLabel(MonsterAttackTemplateRules.MaxSlotCount));
            Assert.Equal("按键", MonsterAttackTimingRules.KeyLabel(-1));
        }

        /// <summary>招式序数文案 = 下标 + 1（左键那句正是「第 1 招」，与规格 §五 的表格读法一致）。</summary>
        [Fact]
        public void MoveOrdinalText_IsOneBased()
        {
            Assert.Equal("第 1 招", MonsterAttackTimingRules.MoveOrdinalText(0));
            Assert.Equal("第 8 招", MonsterAttackTimingRules.MoveOrdinalText(7));
            Assert.Equal("", MonsterAttackTimingRules.MoveOrdinalText(-1));
            // 8..11 = 轮播池余量下标（BA2 · M-B1）：序数文案仍按 下标+1
            Assert.Equal("第 9 招", MonsterAttackTimingRules.MoveOrdinalText(8));
            Assert.Equal("第 10 招", MonsterAttackTimingRules.MoveOrdinalText(9));
            Assert.Equal("第 11 招", MonsterAttackTimingRules.MoveOrdinalText(10));
            Assert.Equal("第 12 招", MonsterAttackTimingRules.MoveOrdinalText(11));
            Assert.Equal("", MonsterAttackTimingRules.MoveOrdinalText(MonsterAttackTemplateRules.MaxSlotCount));
        }

        /// <summary>缺口提示句（B3/P3 新口径：兽游标轮播整池后不再有「第 N 招 / 槽 N」读法）。</summary>
        [Fact]
        public void NoSuchMoveMessage_WordingMatchesSpec()
        {
            Assert.Equal("该武魂真身没有可用招式", MonsterAttackTimingRules.NoSuchMoveMessage(2));
            Assert.Equal("该武魂真身没有可用招式", MonsterAttackTimingRules.NoSuchMoveMessage(5));
        }

        /// <summary>
        /// 时序判据与 P1 的按键口径必须同源：`SlotIndexForKey` 产出的每个下标都要能喂进
        /// `MonsterAttackTemplateRules.ResolveForSlot` 且不越界（两个 Core 类不许各说一套）。
        /// </summary>
        [Fact]
        public void SlotIndex_FeedsResolveForSlot_WithoutOverflow()
        {
            var pool = new System.Collections.Generic.List<MonsterAttackTemplate>();
            for (int i = 0; i < MonsterAttackTemplateRules.MaxSlotCount; i++)
            {
                pool.Add(new MonsterAttackTemplate("w" + i, i, "attack" + i, 2f, 0.6f, 90f, 0f, false,
                    MonsterAttackKind.Horizontal));
            }
            for (int i = 0; i < MonsterAttackTemplateRules.MaxSlotCount; i++)
            {
                Assert.True(MonsterAttackTimingRules.IsSlotIndex(i));
                var resolved = MonsterAttackTemplateRules.ResolveForSlot(pool, i);
                Assert.NotNull(resolved);
                Assert.Equal(i, resolved.Value.Index);
            }
        }
    }
}
