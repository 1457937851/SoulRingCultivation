using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M8-17「最大魂环数参数化」：Rings.MaxRings 1..9（禁 >9），默认 9 零行为变化。
    // 纯 Core 可离线断言的部分：注入点收敛、读档截断、写入保真、槽位规则、页签/换位状态机、存档往返一致。
    // 吸收第 7 环被拒（SoulRing.Absorb 宿主层）与 HUD 六格（DouluoHud 渲染层）属端内验证项，见交付简报端内清单。
    //
    // 注入测试会短暂改写 SkillSlotRules.ConfiguredMaxSlots / L.UseEnglish 静态字段：
    // 与其余读 MaxSlots / 语言态输出的测试类同放 StaticRuntimeState collection 串行，
    // 且每个改写测试都在 finally 里恢复默认值，杜绝跨类并行读到注入残留的假红窗口。
    [Collection("StaticRuntimeState")]
    public sealed class MaxRingsParameterizationTests
    {
        private static void WithConfiguredMaxSlots(int configured, Action body)
        {
            int saved = SkillSlotRules.ConfiguredMaxSlots;
            try
            {
                SkillSlotRules.ConfiguredMaxSlots = configured;
                body();
            }
            finally
            {
                SkillSlotRules.ConfiguredMaxSlots = saved;
            }
        }

        private static List<AbsorbedRingRecord> Rings(int count)
        {
            var list = new List<AbsorbedRingRecord>();
            for (int i = 1; i <= count; i++)
                list.Add(new AbsorbedRingRecord { Slot = i, Year = 1000 + i * 100 });
            return list;
        }

        // ---------- 越界收敛（纯函数，不碰共享静态） ----------

        [Theory]
        [InlineData(9, 9)]
        [InlineData(6, 6)]
        [InlineData(1, 1)]
        [InlineData(0, 1)]
        [InlineData(-5, 1)]
        [InlineData(10, 9)]
        [InlineData(99, 9)]
        public void ClampMaxSlots_ConvergesToOneToNine(int configured, int expected)
        {
            Assert.Equal(expected, SkillSlotRules.ClampMaxSlots(configured));
        }

        // ---------- G1 刷新上界：min(活动 MaxSlots, 构建数组长度) ----------

        [Theory]
        [InlineData(9, 9, 9)]   // 默认：活动=构建=9
        [InlineData(6, 9, 6)]   // shrink：活动 6（同步调低）、构建数组 9 → 只渲染 6（多余隐藏）
        [InlineData(9, 6, 6)]   // grow：活动 9（同步调大）、构建数组 6 → 仍渲染 6（不越界，重启重建）
        [InlineData(9, 0, 0)]   // 异常构建长度 0 → 不渲染
        [InlineData(9, -3, 0)]  // 负构建长度防御 → 不渲染
        public void RenderableSlots_MinOfActiveMaxSlotsAndBuiltCount(int configured, int builtSlots, int expected)
        {
            WithConfiguredMaxSlots(configured, () =>
            {
                Assert.Equal(expected, SkillSlotRules.RenderableSlots(builtSlots));
            });
        }

        // ---------- 默认 9 零行为变化 ----------

        [Fact]
        public void DefaultNine_AllConsumersKeepLegacyBehavior()
        {
            WithConfiguredMaxSlots(SkillSlotRules.DefaultMaxSlots, () =>
            {
                Assert.Equal(9, SkillSlotRules.MaxSlots);
                Assert.Equal(9, RingArchiveRules.MaxRings);
                Assert.Equal(9, SkillSlotSwapState.SlotCount);

                // 满 9 退还路径不变：1..6 占 + 8/9 占 → 无空位
                Assert.Equal(0, SkillSlotRules.FirstFreeNormalSlot(s => s >= 1 && s <= 9));
                // 环预览槽数随 MaxRings 变（J8；R3 档案整块撤除后，原 RingsTabTitle 页签标题锁迁移至此）：
                // 探针族 appearance.ringslot{i} 是 cfg 驱动族（基数 = RingArchiveRules.MaxRings）
                Assert.Equal(UiProbeCountKind.CfgDriven, UiProbeCatalog.FamilyCountKind("appearance.ringslot"));
                Assert.Equal(9, UiProbeCatalog.FamilyCount("appearance.ringslot", RingArchiveRules.MaxRings));
                // 第 7 环授真身判定不变
                Assert.True(SkillSlotRules.ShouldGrantTrueBody(7, false));
                Assert.False(SkillSlotRules.ShouldGrantTrueBody(6, false));
            });
        }

        // ---------- MaxRings=6 注入生效 + 恢复无残留 ----------

        [Fact]
        public void ConfiguredSix_InjectionsTakeEffect_AndRestore()
        {
            WithConfiguredMaxSlots(6, () =>
            {
                Assert.Equal(6, SkillSlotRules.MaxSlots);
                Assert.Equal(6, RingArchiveRules.MaxRings);
                Assert.Equal(6, SkillSlotSwapState.SlotCount);
            });
            Assert.Equal(9, SkillSlotRules.MaxSlots);
            Assert.Equal(9, RingArchiveRules.MaxRings);
            Assert.Equal(9, SkillSlotSwapState.SlotCount);
        }

        // ---------- MaxRings=6 吸收第 7 环不可达（规则层） ----------

        [Fact]
        public void ConfiguredSix_SeventhRingUnreachable_NoTrueBodyGrant()
        {
            WithConfiguredMaxSlots(6, () =>
            {
                // 第 7 环永远到不了：FirstFreeNormalSlot 在 1..6 全占后无空位（7 保留，但 7 > MaxSlots 不参与分配）
                Assert.Equal(6, SkillSlotRules.FirstFreeNormalSlot(s => s >= 1 && s <= 5));
                Assert.Equal(0, SkillSlotRules.FirstFreeNormalSlot(s => s >= 1 && s <= 6));
                // v2→v3 迁移不补授真身（真身位超出有效槽域，与吸收闸同口径）
                var skills = new List<SkillRefRecord>();
                for (int i = 1; i <= 7; i++)
                    skills.Add(new SkillRefRecord { WuhunId = "W01", SkillId = "W01_A" + i.ToString("00"), Name = "技能" + i, Type = "active", Slot = i, Order = i });
                var result = SkillSlotRules.MigrateSlot7(skills, 9, "W01");
                Assert.DoesNotContain(result.Skills, s => s.Type == SkillSlotRules.TrueBodyType);
            });
        }

        // ---------- 存档往返一致（MaxRings=6 下的 6 环档） ----------

        [Fact]
        public void ConfiguredSix_SaveRoundTrip_PreservesSixRings()
        {
            WithConfiguredMaxSlots(6, () =>
            {
                string encoded = SoulSaveCodec.EncodeRings(Rings(6));
                var decoded = SoulSaveCodec.DecodeRings(encoded);
                Assert.Equal(6, decoded.Count);
                for (int i = 0; i < 6; i++) Assert.Equal(i + 1, decoded[i].Slot);
            });
        }

        // ---------- 读档截断：9 环旧档在 MaxRings=6 下裁到 6 ----------

        [Fact]
        public void ConfiguredSix_DecodeTrimsOldNineRingSave_ToSix()
        {
            WithConfiguredMaxSlots(6, () =>
            {
                string encoded = SoulSaveCodec.EncodeRings(Rings(9));
                var decoded = SoulSaveCodec.DecodeRings(encoded);
                Assert.Equal(6, decoded.Count);
                for (int i = 0; i < 6; i++) Assert.Equal(i + 1, decoded[i].Slot);
            });
        }

        // ---------- 写入不改槽位：EncodeRings 上限保持 9（读档裁剪语义在 DecodeRings，见下） ----------

        [Fact]
        public void ConfiguredSix_EncodeKeepsHighSlotsIntact_ForVerbatimWriteBack()
        {
            string encoded = "";
            WithConfiguredMaxSlots(6, () =>
            {
                encoded = SoulSaveCodec.EncodeRings(Rings(9));
            });
            // 恢复默认 9 口径解码：9 枚环原槽位完整（Encode 未被 MaxRings=6 钳改）——
            // 注意：这只说明写入侧不改写槽位；高环在 MaxRings=6 下读档即被 DecodeRings 裁剪，
            // 下次存盘落地即永久丢失，「调回 9 无损恢复」不成立（需先备份存档）。
            Assert.Equal(9, SkillSlotRules.MaxSlots);
            var decoded = SoulSaveCodec.DecodeRings(encoded);
            Assert.Equal(9, decoded.Count);
            Assert.Equal(9, decoded[8].Slot);
        }

        // ---------- 环预览槽数随 MaxRings 变（J8；原 RingsTabTitle 分母锁随 R3/J10 档案撤除迁移至此） ----------

        [Fact]
        public void ConfiguredSix_RingPreviewSlotCount_FollowsMaxRings()
        {
            // 宿主环预览数组长度与构建循环都读 RingArchiveRules.MaxRings（单源，不写死 9）
            string view = ReadSource("src", "CraftingTabAppearanceView.cs");
            Assert.Contains("new NativeSlot[RingArchiveRules.MaxRings]", view);
            Assert.Contains("for (int i = 0; i < RingArchiveRules.MaxRings; i++)", view);
            Assert.DoesNotContain("new NativeSlot[9]", view);

            WithConfiguredMaxSlots(6, () =>
            {
                Assert.Equal(6, RingArchiveRules.MaxRings);
                // 探针族基数与「构建期 9 格数组的可见槽数（shrink 隐藏 7..9）」都随活动 MaxRings 变
                Assert.Equal(6, UiProbeCatalog.FamilyCount("appearance.ringslot", RingArchiveRules.MaxRings));
                Assert.Equal(6, SkillSlotRules.RenderableSlots(SkillSlotRules.DefaultMaxSlots));
            });
            Assert.Equal(9, UiProbeCatalog.FamilyCount("appearance.ringslot", RingArchiveRules.MaxRings));
            Assert.Equal(9, SkillSlotRules.RenderableSlots(SkillSlotRules.DefaultMaxSlots));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        // ---------- 读档槽位压紧：超出 MaxRings 的普通技能保留原槽（不写入非法值） ----------

        [Fact]
        public void ConfiguredSix_NormalizeKeepsOverflowSlotsUnchanged()
        {
            WithConfiguredMaxSlots(6, () =>
            {
                var slots = new[] { 1, 2, 3, 4, 5, 6, 7 };
                var tbFlags = new[] { false, false, false, false, false, false, false };
                // nextNormal 到 6 后再无可分配空位 → 第 7 条保留原槽 7（与 9 上限时的豁免口径一致）
                Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7 }, SkillSlotRules.NormalizeSlotAssignments(slots, tbFlags));
            });
        }
    }
}
