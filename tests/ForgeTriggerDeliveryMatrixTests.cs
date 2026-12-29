using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // ForgeTriggerDeliveryMatrix（片 5a 触发×投送矩阵 + 目标矩阵串联）xUnit 锁
    // 锁面：
    //   T1 尺寸：触发 4 / 投送 5（同一份名单，禁复制）/ 禁格 5 / 合法格 15（派生计数；批 B2 后 6/10 → 5/11；
    //      模块组装化批 B4 投送 4 → 5 ⇒ 11 → 15，禁格不新增）
    //   T2 20 格逐格分类（矩阵受理面 15 通/5 禁（4×5−5 禁）+ 越界全拦）
    //   T3 旁路：legacy / none / world_terrain / 适配器 "chain" 字面量只「未求值」，一律不抛
    //   T4 三维串联：目标矩阵禁格优先报；与目标矩阵名单（22 通/6 禁）互锁
    //   T5 M3/B4：位移块仅 instant×dash_move（B4 前是 instant×instant，见 AllowsDashBlock 注释）
    //   T6 chain_jump 词表唯一（"chain" 不是成员）+ 禁因文案非空且点题
    // 本类只读静态表，不挂 [Collection]。
    // ============================================================================================
    public class ForgeTriggerDeliveryMatrixTests
    {
        private static readonly string[] Allowed =
        {
            "instant|instant", "instant|projectile", "instant|persistent_zone", "instant|chain_jump",
            // 模块组装化批 B4：dash_move 进闭集后四格全通（矩阵注释写清「无第二条真实禁因」）
            "instant|dash_move",
            "empower|instant", "empower|projectile", "empower|dash_move",
            "channel_hold|instant", "channel_hold|projectile", "channel_hold|dash_move",
            "reactive_window|instant", "reactive_window|projectile", "reactive_window|persistent_zone",
            "reactive_window|dash_move"
        };

        [Fact]
        public void T1_Sizes_AndDerivedCellCounts()
        {
            Assert.Equal(4, ForgeTriggerDeliveryMatrix.Triggers.Count);
            Assert.Equal(5, ForgeTriggerDeliveryMatrix.Deliveries.Count);
            Assert.Equal(5, ForgeTriggerDeliveryMatrix.Blocked.Count);
            Assert.Equal(15, ForgeTriggerDeliveryMatrix.AllowedCellCount);
            Assert.Equal(ForgeTargetDeliveryMatrix.Deliveries, ForgeTriggerDeliveryMatrix.Deliveries);
            Assert.Equal(4 * 5 - 5, ForgeTriggerDeliveryMatrix.AllowedCellCount);

            // 禁格不得与合法格重叠、不得重复
            Assert.Equal(5, ForgeTriggerDeliveryMatrix.Blocked
                .Select(b => b.Trigger + "|" + b.Delivery).Distinct().Count());
            foreach (ForgeTriggerDeliveryBlock b in ForgeTriggerDeliveryMatrix.Blocked)
            {
                Assert.DoesNotContain(b.Trigger + "|" + b.Delivery, Allowed);
            }
        }

        [Fact]
        public void T2_AllTwentyCells_Classified()
        {
            int allowed = 0;
            foreach (string trigger in ForgeTriggerDeliveryMatrix.Triggers)
            {
                foreach (string delivery in ForgeTriggerDeliveryMatrix.Deliveries)
                {
                    bool isAllowed;
                    string reason;
                    Assert.True(ForgeTriggerDeliveryMatrix.TryAllows(trigger, delivery, out isAllowed, out reason),
                        "已知 wire 必须求值：" + trigger + "×" + delivery);
                    string key = trigger + "|" + delivery;
                    if (isAllowed)
                    {
                        Assert.Contains(key, Allowed);
                        Assert.Null(reason);
                        allowed++;
                    }
                    else
                    {
                        Assert.DoesNotContain(key, Allowed);
                        Assert.False(string.IsNullOrEmpty(reason), "禁格必须有禁因：" + key);
                    }
                }
            }
            Assert.Equal(15, allowed);
        }

        [Fact]
        public void T3_UnknownAndLegacyWires_AreBypassed_NoThrow()
        {
            // legacy / none / 适配器字面量：一律「未求值」（返回 false），绝不抛
            // 模块组装化批 B4：dash_move 已进闭集 ⇒ 从本旁路清单移出（它的求值见 T2/T5）
            foreach (string delivery in new[] { "multi_hit", "swing_launch", "reactive_window", "none", "chain", "", null })
            {
                bool allowed;
                string reason;
                Assert.False(ForgeTriggerDeliveryMatrix.TryAllows("instant", delivery, out allowed, out reason),
                    "legacy/未知投送应旁路：" + (delivery ?? "<null>"));
            }
            foreach (string trigger in new[] { "swing_launch", "reactive", "", null })
            {
                bool allowed;
                string reason;
                Assert.False(ForgeTriggerDeliveryMatrix.TryAllows(trigger, "instant", out allowed, out reason),
                    "legacy/未知触发应旁路：" + (trigger ?? "<null>"));
            }

            // 目标矩阵对 world_terrain 会抛（这正是不许直接串的原因）；本矩阵串联必须旁路不抛
            Assert.Throws<ArgumentOutOfRangeException>(() => ForgeTargetDeliveryMatrix.ReasonForBlock("world_terrain", "projectile"));
            foreach (string target in new[] { "world_terrain", "none", "" })
            {
                bool allowed;
                string reason;
                Assert.False(ForgeTriggerDeliveryMatrix.TryAllowsWithTarget(target, "instant", "projectile", out allowed, out reason),
                    "非 7 值目标应旁路：" + target);
            }
            bool ok;
            string why;
            Assert.False(ForgeTriggerDeliveryMatrix.TryAllowsWithTarget("self", "instant", "multi_hit", out ok, out why));
        }

        [Fact]
        public void T4_CombinedWithTargetMatrix()
        {
            // 目标矩阵禁格优先报（enemy_cone×projectile 由目标侧拦）
            bool allowed;
            string reason;
            Assert.True(ForgeTriggerDeliveryMatrix.TryAllowsWithTarget("enemy_cone", "instant", "projectile", out allowed, out reason));
            Assert.False(allowed);
            Assert.Equal(ForgeTargetDeliveryMatrix.ReasonForBlock("enemy_cone", "projectile"), reason);

            // 目标允许但触发侧禁（enemy_cone×chain_jump 两侧都禁：目标先报）
            Assert.True(ForgeTriggerDeliveryMatrix.TryAllowsWithTarget("enemy_cone", "instant", "chain_jump", out allowed, out reason));
            Assert.False(allowed);

            // 目标允许 + 触发允许 ⇒ 放行（enemy_circle_point × projectile × instant）
            Assert.True(ForgeTriggerDeliveryMatrix.TryAllowsWithTarget("enemy_circle_point", "instant", "projectile", out allowed, out reason));
            Assert.True(allowed);
            Assert.Null(reason);

            // 受击 × 连锁：两侧都不禁目标，触发侧显式拒
            Assert.True(ForgeTriggerDeliveryMatrix.TryAllowsWithTarget("enemy_circle_point", "reactive_window", "chain_jump", out allowed, out reason));
            Assert.False(allowed);
            Assert.Contains("连锁", reason);

            // 目标矩阵口径：B4 投送 4 → 5 ⇒ 22 通 → 29 通（禁格仍 6 条，互锁）
            Assert.Equal(29, ForgeTargetDeliveryMatrix.AllowedCellCount);
            Assert.Equal(6, ForgeTargetDeliveryMatrix.Blocked.Count);
        }

        [Fact]
        public void T5_DashBlock_OnlyInstantDashMove()
        {
            // B4 翻面：位移块的真实落点是「instant 触发 × dash_move 投送」——
            // instant 投送下没有承载 distance/speed/mode 的槽位（B4 前这里断言的是 instant×instant）
            Assert.True(ForgeTriggerDeliveryMatrix.AllowsDashBlock("instant", "dash_move"));
            Assert.False(ForgeTriggerDeliveryMatrix.AllowsDashBlock("instant", "instant"));
            Assert.False(ForgeTriggerDeliveryMatrix.AllowsDashBlock("instant", "projectile"));
            Assert.False(ForgeTriggerDeliveryMatrix.AllowsDashBlock("empower", "dash_move"));
            Assert.False(ForgeTriggerDeliveryMatrix.AllowsDashBlock("reactive_window", "dash_move"));
            Assert.False(ForgeTriggerDeliveryMatrix.AllowsDashBlock("channel_hold", "dash_move"));
            // dash 占投送槽 ⇒ 与任何载体互斥（非 instant 触发一律无落点）
            Assert.Equal(1, ForgeTriggerDeliveryMatrix.EmpowerMaxEffectBlocks);
        }

        [Fact]
        public void T6_ChainVocabularyAndReasons()
        {
            Assert.Contains("chain_jump", ForgeTriggerDeliveryMatrix.Deliveries);
            Assert.DoesNotContain("chain", ForgeTriggerDeliveryMatrix.Deliveries);
            Assert.True(ForgeTriggerDeliveryMatrix.IsKnownDelivery("chain_jump"));
            Assert.False(ForgeTriggerDeliveryMatrix.IsKnownDelivery("chain"));

            foreach (ForgeTriggerDeliveryBlock b in ForgeTriggerDeliveryMatrix.Blocked)
            {
                Assert.Contains("「", b.Reason);       // 人话带引号机制说明
                Assert.Contains("」", b.Reason);
            }
            Assert.Null(ForgeTriggerDeliveryMatrix.ReasonForBlock("channel_hold", "projectile"));
            Assert.Contains("单块槽", ForgeTriggerDeliveryMatrix.ReasonForBlock("empower", "persistent_zone"));
            Assert.Contains("连锁", ForgeTriggerDeliveryMatrix.ReasonForBlock("reactive_window", "chain_jump"));
            Assert.Null(ForgeTriggerDeliveryMatrix.ReasonForBlock("instant", "instant"));
        }

        // ============================================================================================
        // T7（模块组装化批 B2 翻面）：引导×投射物**已开闸**（派发器实装），引导×区域/连锁**仍禁**——
        // 禁因必须是真话（「没派发器」→「没逐 tick 派发区域/连锁的语义，有瞬发等价替代」），
        // 且不得再出现 B1 已证伪的「只结算一次」与已消失的「载体槽被占」。
        // ============================================================================================
        [Fact]
        public void T7_ChannelProjectileIsAllowed_ZoneAndChainStillBlocked_WithTruthfulReasons()
        {
            // ① 开闸面：引导×投射物允许，且无禁因
            bool allowed;
            string reason;
            Assert.True(ForgeTriggerDeliveryMatrix.TryAllows("channel_hold", "projectile", out allowed, out reason));
            Assert.True(allowed, "B2 实装逐 tick 派发器后，引导×投射物必须开闸");
            Assert.Null(reason);

            // ② 仍禁面：区域/连锁，禁因说真话
            string[] carriers = { "persistent_zone", "chain_jump" };
            foreach (string delivery in carriers)
            {
                string blockReason = ForgeTriggerDeliveryMatrix.ReasonForBlock("channel_hold", delivery);
                Assert.NotNull(blockReason);
                Assert.DoesNotContain("只结算一次", blockReason);
                Assert.DoesNotContain("载体槽", blockReason);   // B2 后载体槽已解放，再说「被占」就是在说谎
                Assert.Contains("派发", blockReason);
            }

            Assert.Equal(5, ForgeTriggerDeliveryMatrix.Blocked.Count);
            Assert.Equal(15, ForgeTriggerDeliveryMatrix.AllowedCellCount);
        }
    }
}
