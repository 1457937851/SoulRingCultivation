using System;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C2（需求 truebody-v1 §C2「远端可见施法动作（仅槽 1-6）」）的纯判定面。
    /// 锁四件事：
    ///   ① 覆盖范围恰为槽 1-6 —— 鼠标左/右键（运行时键 -1 / -2）必须被挡掉（本单明确不做）；
    ///   ② 动作键分流与 TrueBodyInput.CastMonsterSkill **同源**：机制位取 MechanicKey，绝不能误取 borrow SkillId；
    ///   ③ 「槽 → trigger」只是桥，不是第二份表：有键就与 TrueFormCastAnimRules 逐位一致；
    ///   ④ 发送守卫真值表（本地玩家 ∧ 联机 ∧ ZDOID 有效 ∧ 槽在范围内）。
    /// </summary>
    public sealed class TrueBodyCastVisualRulesTests
    {
        // ============================================================================================
        // ① 覆盖范围：只发槽 1-6
        // ============================================================================================

        [Fact]
        public void MaxCoveredSlot_TracksInputRulesSlotCount()
        {
            // 禁写字面量 6：槽数改了这里必须跟着改，否则会出现「本地能按、远端不发」的静默缺口
            Assert.Equal(TrueBodyInputRules.MonsterSlotCount, TrueBodyCastVisualRules.MaxCoveredSlot);
            Assert.Equal(6, TrueBodyCastVisualRules.MaxCoveredSlot);
        }

        [Fact]
        public void IsCoveredSlot_CoversExactlyOneThroughSix()
        {
            for (int slot = 1; slot <= 6; slot++)
            {
                Assert.True(TrueBodyCastVisualRules.IsCoveredSlot(slot), "槽 " + slot + " 必须在覆盖范围内");
            }
            // 0 不是槽（HUD/调用方越界的经典值）
            Assert.False(TrueBodyCastVisualRules.IsCoveredSlot(0));
            // 7 = 第 7 魂技（真身本身），真身键自己不走本条路
            Assert.False(TrueBodyCastVisualRules.IsCoveredSlot(7));
            // 鼠标左/右键（TrueBodyInput.LeftKey / HeavyKey）——本单不做的两个键，必须被挡住
            Assert.False(TrueBodyCastVisualRules.IsCoveredSlot(-1));
            Assert.False(TrueBodyCastVisualRules.IsCoveredSlot(-2));
            Assert.False(TrueBodyCastVisualRules.IsCoveredSlot(int.MinValue));
            Assert.False(TrueBodyCastVisualRules.IsCoveredSlot(int.MaxValue));
        }

        [Fact]
        public void MouseKeys_NeverResolveAnyTrigger()
        {
            // 全武魂扫一遍：鼠标键在每条 soul 上都必须落空且原因为 noslot（不是 unbound/notable，语义要分清）
            foreach (string soulId in TrueBodyInputRules.MappedSouls)
            {
                Assert.Empty(TrueBodyCastVisualRules.TriggersForSlot(soulId, -1));
                Assert.Empty(TrueBodyCastVisualRules.TriggersForSlot(soulId, -2));
                Assert.Equal("noslot", TrueBodyCastVisualRules.ExplainMissing(soulId, -1));
                Assert.Equal("noslot", TrueBodyCastVisualRules.ExplainMissing(soulId, -2));
            }
        }

        // ============================================================================================
        // ② 动作键分流：机制位优先取 MechanicKey
        // ============================================================================================

        [Fact]
        public void ResolveActionKey_MechanicSlotTakesMechanicKeyNotBorrowSkillId()
        {
            // S01 槽 1 = 机制位「雷电齐射」：MechanicKey = S01_volley，borrow SkillId = S01_A09（雷域那条 CSV 行）
            Assert.Equal("S01_volley", TrueBodyCastVisualRules.ResolveActionKey("S01", 1));
            // 若有人把分流写反（先取 SkillId），远端就会演成「雷域」的震地动作 —— 把错法的具体后果一起锁住
            Assert.NotEqual("S01_A09a", TrueBodyCastVisualRules.ResolveActionKey("S01", 1));
            Assert.NotEmpty(TrueFormCastAnimRules.TriggersFor("S01", "S01_A09a")); // borrow 行本身是有动画的
            Assert.Empty(TrueBodyCastVisualRules.TriggersForSlot("S01", 1));      // 但机制键这行登记的是空行
            Assert.Equal("notable", TrueBodyCastVisualRules.ExplainMissing("S01", 1));
        }

        [Fact]
        public void ResolveActionKey_PlainSlotTakesSkillId()
        {
            // S01 槽 2 = 普通槽「雷域」，CSV 行 S01_A09（非机制位：MechanicKey 为空）
            Assert.Equal("S01_A09a", TrueBodyCastVisualRules.ResolveActionKey("S01", 2));
            Assert.Equal(new[] { "attack_stomp" }, TrueBodyCastVisualRules.TriggersForSlot("S01", 2));
            Assert.Equal("", TrueBodyCastVisualRules.ExplainMissing("S01", 2));
        }

        [Fact]
        public void ResolveActionKey_MechanicSlotWithTableRowResolvesTrigger()
        {
            // S07 槽 1 = 机制位「陨石雨」(S07_obstacle)，动画表登记了 taunt（原版 Fader_Meteors 就是 taunt）
            Assert.Equal("S07_obstacle", TrueBodyCastVisualRules.ResolveActionKey("S07", 1));
            Assert.Equal(new[] { "taunt" }, TrueBodyCastVisualRules.TriggersForSlot("S07", 1));
            // S08 槽 1 = 机制位「旋风」(S08_whirl)；Put6 的第 3/4 参是左/右键，槽位从第 5 参起
            Assert.Equal("S08_whirl", TrueBodyCastVisualRules.ResolveActionKey("S08", 1));
            Assert.Equal(new[] { "attack_chain_whirl" }, TrueBodyCastVisualRules.TriggersForSlot("S08", 1));
        }

        [Fact]
        public void ResolveActionKey_GapSlotIsEmpty()
        {
            // S01 槽 3 = Gap()（两串都空）
            Assert.Equal("", TrueBodyCastVisualRules.ResolveActionKey("S01", 3));
            Assert.Equal("unbound", TrueBodyCastVisualRules.ExplainMissing("S01", 3));
            Assert.Empty(TrueBodyCastVisualRules.TriggersForSlot("S01", 3));
        }

        // ============================================================================================
        // ③ 「槽 → trigger」是桥不是表
        // ============================================================================================

        [Fact]
        public void EveryMappedSlot_ResolvesConsistentlyWithInputBindingTable()
        {
            int resolvedKeys = 0;
            foreach (string soulId in TrueBodyInputRules.MappedSouls)
            {
                for (int slot = 1; slot <= 6; slot++)
                {
                    var binding = TrueBodyInputRules.SlotBinding(soulId, slot);
                    string key = TrueBodyCastVisualRules.ResolveActionKey(soulId, slot);
                    if (binding == null)
                    {
                        Assert.Equal("", key);
                        Assert.Empty(TrueBodyCastVisualRules.TriggersForSlot(soulId, slot));
                        continue;
                    }

                    string expected = binding.Value.IsMechanic
                        ? (binding.Value.MechanicKey ?? "")
                        : (binding.Value.SkillId ?? "");
                    Assert.Equal(expected, key);
                    if (key.Length == 0) continue;

                    resolvedKeys++;
                    // 有键 ⇒ 必须就是动画表对该键的回答（本文件只做桥，禁第二份触发名副本）。
                    // 注：**不**要求该键已登记 —— 28 只兽的 trigger 表是 B3 欠账；表是本地/远端**同一单源**，
                    // 未登记意味着本地/远端**同样**只有轮换动作（C2 对 28 兽零新增收益，不是“只影响远端”）。
                    Assert.Equal(
                        TrueFormCastAnimRules.TriggersFor(soulId, key),
                        TrueBodyCastVisualRules.TriggersForSlot(soulId, slot));
                }
            }

            Assert.True(resolvedKeys > 0, "一个可解析的槽位都没有 = 映射表或本桥断了");
        }

        [Fact]
        public void TriggersForSlot_NonEmptyImpliesRegisteredRow()
        {
            foreach (string soulId in TrueBodyInputRules.MappedSouls)
            {
                for (int slot = 1; slot <= 6; slot++)
                {
                    string[] triggers = TrueBodyCastVisualRules.TriggersForSlot(soulId, slot);
                    if (triggers.Length == 0) continue;
                    string key = TrueBodyCastVisualRules.ResolveActionKey(soulId, slot);
                    Assert.Contains(TrueFormCastAnimRules.ComposeKey(soulId, key), TrueFormCastAnimRules.RegisteredKeys);
                    Assert.Equal("", TrueBodyCastVisualRules.ExplainMissing(soulId, slot));
                    for (int i = 0; i < triggers.Length; i++)
                    {
                        Assert.False(string.IsNullOrEmpty(triggers[i]));
                    }
                }
            }
        }

        [Fact]
        public void TriggersForSlot_UnknownSoulOrEmptySoulIsSilent()
        {
            Assert.Empty(TrueBodyCastVisualRules.TriggersForSlot("", 1));
            Assert.Equal("nosoul", TrueBodyCastVisualRules.ExplainMissing("", 1));
            Assert.Equal("nosoul", TrueBodyCastVisualRules.ExplainMissing(null, 1));
            // 已同步到 soulId 但本端不认识（旧存档/别端新增武魂）：unbound，不是异常
            Assert.Empty(TrueBodyCastVisualRules.TriggersForSlot("W99_NOT_A_SOUL", 1));
            Assert.Equal("unbound", TrueBodyCastVisualRules.ExplainMissing("W99_NOT_A_SOUL", 1));
        }

        // ============================================================================================
        // R1-2：真身直发包的包类判别（负哨兵 order）
        // ============================================================================================

        [Fact]
        public void SentinelOrder_IsOutsideBothNormalAndG44OrderDomains()
        {
            // 域一：存档域 1..9（SoulSaveCodec.cs:441-454 只接受正 Order；NormalizeLearned 上限 MaxSkills）
            Assert.True(TrueBodyCastVisualRules.SentinelOrder < 0, "哨兵必须是负值（0 落在“未使用”区间但语义不清）");
            for (int normalOrder = 0; normalOrder <= 9; normalOrder++)
            {
                Assert.NotEqual(TrueBodyCastVisualRules.SentinelOrder, normalOrder);
            }

            // 域二（R2-2）：G44 槽位重绑的替身负键 TempOrderFor(slot) = -1000 - slot ⇒ -1001..-1009。
            // 这才是“今天真的会在普通施法包里出现的非正 order”（SkillSystem.cs:2248-2253 替换 active 后发出），
            // 哨兵必须与它逐位不撞。
            for (int slot = 1; slot <= 9; slot++)
            {
                int g44Order = SkillSlotRebindRules.TempOrderFor(slot);
                Assert.Equal(-1000 - slot, g44Order);
                Assert.NotEqual(TrueBodyCastVisualRules.SentinelOrder, g44Order);
            }
            // 两个域自身的边界：G44 键恒 ≤ TempOrderBase，存档域恒 ≥ 1，哨兵落在两者之间的空档
            Assert.True(TrueBodyCastVisualRules.SentinelOrder > SkillSlotRebindRules.TempOrderBase,
                "哨兵必须大于 G44 域上界（否则会与 -1001..-1009 混在一起）");
        }

        [Fact]
        public void IsTrueBodyCastPacket_OnlyMatchesSentinel()
        {
            Assert.True(TrueBodyCastVisualRules.IsTrueBodyCastPacket(TrueBodyCastVisualRules.SentinelOrder));
            // 关键一行：0 **不**算真身包（0 在存档域里已被解码层排除，但判别不得靠值域猜）
            Assert.False(TrueBodyCastVisualRules.IsTrueBodyCastPacket(0));
            for (int normalOrder = 1; normalOrder <= 9; normalOrder++)
            {
                Assert.False(TrueBodyCastVisualRules.IsTrueBodyCastPacket(normalOrder));
            }
            // R2-2：G44 替身负键 1..9 槽全量——只要有一个被认成真身包，队友一重绑槽就会误演怪物技
            for (int slot = 1; slot <= 9; slot++)
            {
                Assert.False(TrueBodyCastVisualRules.IsTrueBodyCastPacket(SkillSlotRebindRules.TempOrderFor(slot)));
            }
            Assert.False(TrueBodyCastVisualRules.IsTrueBodyCastPacket(int.MinValue));
            Assert.False(TrueBodyCastVisualRules.IsTrueBodyCastPacket(int.MaxValue));
        }

        [Fact]
        public void SentinelOrder_IsHarmlessOnLegacyClients()
        {
            // 旧端（没有 T3a 代码）收到本包只会走 SpiritRingFloatRules.RingIndexForSkill(order, slot)，
            // 口径是 order > 0 ? order : slot ⇒ 负哨兵与 0 表现完全一致（环序退回 slot、浮同一条环）。
            for (int slot = 1; slot <= TrueBodyCastVisualRules.MaxCoveredSlot; slot++)
            {
                int fromSentinel = SpiritRingFloatRules.RingIndexForSkill(TrueBodyCastVisualRules.SentinelOrder, slot);
                int fromZero = SpiritRingFloatRules.RingIndexForSkill(0, slot);
                Assert.Equal(slot - 1, fromSentinel);
                Assert.Equal(fromZero, fromSentinel);
            }
        }

        // ============================================================================================
        // R2-5：远端抑制窗用实测动画长度（而不是固定 1.5s）
        // ============================================================================================

        [Fact]
        public void RemoteSuppressWindow_FollowsMeasuredLength_AndCapsAtCoreConstant()
        {
            // 与 BeastTrueFormAnim.UpdateCastLockMeasurement 远端分支同一条式子：
            //   until = 施法时刻 + ResolveRotationSuppressSeconds(实测长度)
            float shortAnim = TrueFormCastAnimRules.ResolveRotationSuppressSeconds(0.3f); // 快速爪击
            Assert.Equal(0.3f, shortAnim, 4);
            Assert.True(shortAnim < TrueFormCastAnimRules.RotationSuppressSeconds,
                "短动画的远端抑制窗必须短于固定 1.5s，否则队友的爪击也会僵满 1.5s");

            float longAnim = TrueFormCastAnimRules.ResolveRotationSuppressSeconds(9f);    // 长演出
            Assert.Equal(TrueFormCastAnimRules.RotationSuppressSeconds, longAnim, 4);
        }

        [Fact]
        public void RemoteSuppressWindow_FallsBackToCoreConstantOnUnusableReading()
        {
            // 读数不可用（NaN/Inf/≤0）⇒ ResolveRotationSuppressSeconds 自身契约回落 RotationSuppressSeconds；
            // 远端分支单步就用它，所以“读不到”等价于“宁长不短”的 1.5s（不凭空缩短窗）。
            float[] unusable = { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            for (int i = 0; i < unusable.Length; i++)
            {
                Assert.Equal(TrueFormCastAnimRules.RotationSuppressSeconds,
                    TrueFormCastAnimRules.ResolveRotationSuppressSeconds(unusable[i]), 4);
            }
        }

        // ============================================================================================
        // ④ 发送守卫真值表
        // ============================================================================================

        [Fact]
        public void ShouldSend_RequiresAllFourConditions()
        {
            Assert.True(TrueBodyCastVisualRules.ShouldSend(1, true, true, true));

            Assert.False(TrueBodyCastVisualRules.ShouldSend(1, false, true, true), "非本地玩家不得广播");
            Assert.False(TrueBodyCastVisualRules.ShouldSend(1, true, false, true), "单机（无 peer）零包");
            Assert.False(TrueBodyCastVisualRules.ShouldSend(1, true, true, false), "ZDOID 无效没法定位施放者");
        }

        [Fact]
        public void ShouldSend_BlocksMouseKeysEvenWhenEverythingElseIsTrue()
        {
            Assert.False(TrueBodyCastVisualRules.ShouldSend(-1, true, true, true));
            Assert.False(TrueBodyCastVisualRules.ShouldSend(-2, true, true, true));
            Assert.False(TrueBodyCastVisualRules.ShouldSend(0, true, true, true));
            Assert.False(TrueBodyCastVisualRules.ShouldSend(7, true, true, true));
        }

        [Fact]
        public void EverySlotOfEveryMappedSoul_HasNamedReasonOrSuccess()
        {
            // ExplainMissing 的契约：要么空串（可播），要么是四个已知名字之一（便于 debug 日志定因）
            string[] known = { "", "noslot", "nosoul", "unbound", "notable" };
            foreach (string soulId in TrueBodyInputRules.MappedSouls)
            {
                for (int slot = -2; slot <= 7; slot++)
                {
                    string why = TrueBodyCastVisualRules.ExplainMissing(soulId, slot);
                    Assert.Contains(why, known);
                }
            }
        }
    }
}
