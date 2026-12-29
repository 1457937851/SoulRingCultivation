using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// P3：5 个被动皮肤模板的**复制后描述**验证（尘拍⑧：模板保持 <c>DescAuto=true</c>，靠生成器填实，禁补 false）。
    ///
    /// <para>口径：复制流（<see cref="SkillForgeCopyAsCustom.ApplyCustomIdentity"/>）不碰 <c>DescAuto</c>/<c>DisplayDesc</c>，
    /// 所以复制后 <see cref="SkillForgeDescription.Resolve"/> 走生成器 ⇒ 描述必须**非空且语义正确**：</para>
    /// <list type="bullet">
    /// <item>#25/#26 是事件被动（缺省 4 秒时效 buff）⇒ 必须出现「效果持续 4 秒」，**不得**再说「常驻生效」；</item>
    /// <item>#27/#28 是 on_hit + scope_tag + damage_pct ⇒ 修饰槽被事件包剔除，只能渲成「使用{流派}系魂技时：伤害+N%」，
    ///        **不得**渲成「命中时触发：伤害加成+N%」（双重假话）；</item>
    /// <item>#29 是 link 壳（effects 空 + DescAuto=false）⇒ 生成串为空，Resolve 回手写说明。</item>
    /// </list>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class PassiveTemplateCopyDescTests : IDisposable
    {
        private readonly bool _origEnglish;

        public PassiveTemplateCopyDescTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        private const string SlugOnKill = "showcase_passive_on_kill";
        private const string SlugOnBlock = "showcase_passive_on_block";
        private const string SlugOnDodge = "showcase_passive_on_dodge";
        private const string SlugProjectile = "showcase_passive_projectile";
        private const string SlugChannel = "showcase_passive_channel";
        private const string SlugLink = "showcase_passive_link";

        // legacy 退役批·R2：link 壳模板（showcase_passive_link）随 passive_link 机制删除 ⇒ 5 条。
        private static readonly string[] PassiveSlugs =
        {
            SlugOnKill, SlugOnBlock, SlugOnDodge, SlugProjectile, SlugChannel
        };

        private static SkillTemplate Find(string slug)
        {
            foreach (SkillTemplate t in SkillDefV3TemplateSeeds.BuildShowcaseTemplates())
            {
                if (t != null && t.Definition != null
                    && t.Definition.SkillId == SkillTemplateRules.CustPrefix + slug)
                {
                    return t;
                }
            }
            Assert.Fail("找不到模板：" + slug);
            return null;
        }

        // 走真实复制流：换 id（防撞）+ 保留 DescAuto/DisplayDesc（复制流本来就不碰这两个字段）。
        private static SkillDefV3 Copy(string slug)
        {
            SkillTemplate t = Find(slug);
            SkillDefV3 def = t.Definition;
            Assert.NotNull(def);
            string newId = SkillForgeCopyAsCustom.ApplyCustomIdentity(def, new HashSet<string>(StringComparer.Ordinal));
            Assert.False(string.IsNullOrEmpty(newId));
            Assert.True(def.SkillId.StartsWith(SkillForgeCopyAsCustom.SkillIdPrefix, StringComparison.Ordinal),
                "复制后应为自定义 id：" + def.SkillId);
            return def;
        }

        // ============================================================================================
        // 1. 尘拍⑧：模板保持自动描述（禁补 false），只有 #29 link 壳是手写
        // ============================================================================================


        // ============================================================================================
        // 2. 复制后描述非空 + 逐个语义正确
        // ============================================================================================

        [Fact]
        public void Copy_OnKill_HasTriggeredEffectWithTimeLimitChanceAndIcd()
        {
            SkillDefV3 def = Copy(SlugOnKill);
            string desc = SkillForgeDescription.Resolve(def);
            Assert.StartsWith("击杀时触发：", desc, StringComparison.Ordinal);
            Assert.Contains("伤害加成+8%", desc, StringComparison.Ordinal);
            Assert.Contains("效果持续 4 秒", desc, StringComparison.Ordinal);   // 事件缺省 4s，不写会暗示常驻
            Assert.Contains("触发几率 50%", desc, StringComparison.Ordinal);
            Assert.Contains("内置冷却 5 秒", desc, StringComparison.Ordinal);
        }

        // #25/#26：事件被动是 4 秒时效 buff ⇒ 必须写时长（「常驻生效」假话已由生成器消解）
        [Fact]
        public void Copy_OnBlock_SaysFourSecondWindow_NotPermanent()
        {
            SkillDefV3 def = Copy(SlugOnBlock);
            string desc = SkillForgeDescription.Resolve(def);
            Assert.Equal("格挡时触发：格挡值+10点。效果持续 4 秒。", desc);
            Assert.DoesNotContain("常驻", desc);
        }

        [Fact]
        public void Copy_OnDodge_SaysFourSecondWindow_NotPermanent()
        {
            SkillDefV3 def = Copy(SlugOnDodge);
            string desc = SkillForgeDescription.Resolve(def);
            Assert.Equal("闪避时触发：移动速度+10%。效果持续 4 秒。", desc);
            Assert.DoesNotContain("常驻", desc);
        }

        // #27/#28：scope 通道句；**不得**出现「命中时触发」（修饰槽被事件包剔除后恒空，写出来就是双重假话）
        [Fact]
        public void Copy_ProjectileScope_RendersScopeChannelOnly()
        {
            SkillDefV3 def = Copy(SlugProjectile);
            string desc = SkillForgeDescription.Resolve(def);
            Assert.Equal("使用投射系魂技时：伤害+10%。", desc);
            Assert.DoesNotContain("命中时触发", desc);
            Assert.DoesNotContain("伤害加成", desc);
        }

        [Fact]
        public void Copy_ChannelScope_RendersScopeChannelOnly()
        {
            SkillDefV3 def = Copy(SlugChannel);
            string desc = SkillForgeDescription.Resolve(def);
            Assert.Equal("使用引导系魂技时：伤害+10%。", desc);
            Assert.DoesNotContain("命中时触发", desc);
            Assert.DoesNotContain("伤害加成", desc);
        }

        // #29 link 壳：生成串空 ⇒ Resolve 回手写说明（说明保留，不撒谎）

        // 全量收口：5 个自动模板复制后 Generate 非空（禁任何一条退化成空描述）
        [Fact]
        public void Copy_AllAutoPassiveTemplates_GenerateNonEmpty()
        {
            foreach (string slug in PassiveSlugs)
            {
                SkillDefV3 def = Copy(slug);
                string desc = SkillForgeDescription.Resolve(def);
                Assert.False(string.IsNullOrEmpty(desc), "复制后描述为空：" + slug);
                Assert.DoesNotContain("待定", desc);
            }
        }

        // ============================================================================================
        // 3. N8：模板选择器预览措辞（Core 内 0 数据）
        // ============================================================================================

        // #25/#26 的 TemplateCard preview 曾写「（常驻生效）」——与引擎的 4 秒时效包相反；
        // 本批改为时效语义，并锁住「不得再出现常驻生效」。
        [Fact]
        public void TemplatePreview_OnBlockOnDodge_SayTimeWindow_NotPermanent()
        {
            SkillDefV3 block = Find(SlugOnBlock).Definition;
            SkillDefV3 dodge = Find(SlugOnDodge).Definition;
            Assert.DoesNotContain("常驻生效", block.DisplayDesc);
            Assert.DoesNotContain("常驻生效", dodge.DisplayDesc);
            Assert.Contains("4 秒", block.DisplayDesc, StringComparison.Ordinal);
            Assert.Contains("4 秒", dodge.DisplayDesc, StringComparison.Ordinal);
        }

        // 复制流不碰 DescAuto/DisplayDesc（复制前后逐字一致）⇒ 模板预览与复制后描述各自独立、互不污染
        [Fact]
        public void Copy_DoesNotTouchDescAutoOrDisplayDesc()
        {
            SkillTemplate t = Find(SlugOnBlock);
            bool autoBefore = t.Definition.DescAuto;
            string previewBefore = t.Definition.DisplayDesc;
            SkillDefV3 def = Copy(SlugOnBlock);
            Assert.Equal(autoBefore, def.DescAuto);
            Assert.Equal(previewBefore, def.DisplayDesc);
        }
    }
}
