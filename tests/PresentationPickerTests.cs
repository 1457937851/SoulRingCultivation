using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M8-03 ui 资源选择器纯内核：筛选 / 白名单 / 空串语义 none / 演出侧预算 / 管理员门禁。
    public sealed class PresentationPickerTests
    {
        // ---------------- 筛选（白名单内 分类 + 搜索） ----------------

        [Fact]
        public void FilterAnimTriggers_AllCategory_Returns110()
        {
            Assert.Equal(110, PresentationPicker.FilterAnimTriggers(0, "").Count);
        }

        [Fact]
        public void FilterAnimTriggers_SwordCategory_OnlySwordNames()
        {
            var list = PresentationPicker.FilterAnimTriggers(1, "");
            Assert.NotEmpty(list);
            foreach (string n in list)
            {
                Assert.Equal(1, PresentationResourceCatalog.CategorizeAnim(n));
            }
        }

        [Fact]
        public void FilterAnimTriggers_CreatureAnim_NotPresent()
        {
            // 生物动画不在人形白名单内，任何分类/搜索都不可能命中
            var list = PresentationPicker.FilterAnimTriggers(0, "walk");
            Assert.DoesNotContain("walk", list);
        }

        [Fact]
        public void FilterAnimTriggers_SearchIsCaseInsensitive()
        {
            var lower = PresentationPicker.FilterAnimTriggers(0, "swing");
            var upper = PresentationPicker.FilterAnimTriggers(0, "SWING");
            Assert.Equal(lower.Count, upper.Count);
        }

        [Fact]
        public void FilterSounds_CategoryAndSearchAndSort()
        {
            var names = new[] { "sfx_axe_hit", "sfx_sword_hit", "sfx_bow_fire", "sfx_staff_charge" };
            var sword = PresentationPicker.FilterSounds(names, 1, "");
            Assert.Single(sword);
            Assert.Equal("sfx_sword_hit", sword[0]);

            var empty = PresentationPicker.FilterSounds(names, 1, "bow");
            Assert.Empty(empty);
        }

        [Fact]
        public void FilterVfx_SearchFiltersAndKeepsOrder()
        {
            // P2-7：预设名 19→23（天降四名尾插）；批 B · 件 4：23→24（support 尾插）⇒ 空查询计数同步 24
            Assert.Equal(24, PresentationPicker.FilterVfx("").Count);
            var list = PresentationPicker.FilterVfx("sla");
            Assert.Single(list);
            Assert.Equal("slash", list[0]);
        }

        // ---------------- 空串语义 none ----------------

        [Fact]
        public void AnimSpecOrNone_EmptyBecomesNone()
        {
            Assert.Equal("none", PresentationPicker.AnimSpecOrNone(""));
            Assert.Equal("none", PresentationPicker.AnimSpecOrNone("   "));
            Assert.Equal("swing_axe", PresentationPicker.AnimSpecOrNone(" swing_axe "));
        }

        [Fact]
        public void SoundKeyOrNone_EmptyBecomesNone()
        {
            Assert.Equal("none", PresentationPicker.SoundKeyOrNone(""));
            Assert.Equal("sfx_hit", PresentationPicker.SoundKeyOrNone(" sfx_hit "));
        }

        // ---------------- 演出侧预算（G28） ----------------

        [Fact]
        public void CountPresentation_AllThreeCounts()
        {
            var c = PresentationPicker.CountPresentation("swing_axe", "sfx_hit", "slash");
            Assert.Equal(1, c.Anim);
            Assert.Equal(1, c.Sound);
            Assert.Equal(1, c.Vfx);
            Assert.Equal(3, c.Total);
            Assert.True(c.Over);
        }

        [Fact]
        public void CountPresentation_NoneOrEmptyDoesNotCount()
        {
            var c = PresentationPicker.CountPresentation("none", "none", "");
            Assert.Equal(0, c.Total);
            Assert.False(c.Over);
        }

        [Fact]
        public void CountPresentation_MultiTokenAnimStillCountsOnce()
        {
            // 多段动作编排仍只计 1 个动画（每个演出面最多 1 项），总额与阈值同源
            var c = PresentationPicker.CountPresentation("swing_axe;swing_pickaxe", "sfx_hit", "slash");
            Assert.Equal(1, c.Anim);
            Assert.Equal(3, c.Total);
            Assert.True(c.Over);
        }

        [Fact]
        public void DescribeBudget_HumanReadable()
        {
            var c = PresentationPicker.CountPresentation("swing_axe", "sfx_hit", "");
            Assert.Equal("演出 动画1 / 音效1 / 特效0（阈值 2）", PresentationPicker.DescribeBudget(c));
        }

        // ---------------- 管理员门禁 ----------------

        [Fact]
        public void CanTune_AdminOnlyRequiresHostOrAdmin()
        {
            Assert.False(PresentationAccessRules.CanTune(true, false));
            Assert.True(PresentationAccessRules.CanTune(true, true));
        }

        [Fact]
        public void CanTune_OpenToAllWhenAdminOnlyOff()
        {
            Assert.True(PresentationAccessRules.CanTune(false, false));
            Assert.True(PresentationAccessRules.CanTune(false, true));
        }
    }
}
