using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 机制补齐波 · 批 2 · S1：编辑器字段访问往返（规格 §1.3①/§2.3③b 的 B3 裁决交付物）。
    /// 面 = <see cref="SkillForgeFieldAccess"/> 两新键（<c>variant_group</c> / <c>shared_for</c>）：
    ///   ① 变体组：整串写回/读回逐字相同（空串 = 不分组）；
    ///   ② 共享引用：数组 ↔ **英文逗号**串往返（顺序原样，不排序不去重）；
    ///   ③ 清空语义：空串/全空白/nul ⇒ 空列表；非法项与重复项**原样保留**交给 lint（值域校验单源 = lint，
    ///      编辑器再做一遍就是第二份判据，会把拼错静默吞成「干净值」）。
    /// 本文件只锁「字符串呈现 ↔ 强类型字段」这一层；JSON 键序/读写归 SkillDefV3Tests，lint 码归后续片。
    /// </summary>
    public sealed class SkillFieldAccessRoundTripTests
    {
        [Fact]
        public void GetSet_VariantGroup_RoundTrip()
        {
            var def = new SkillDefV3();
            Assert.Equal("", SkillForgeFieldAccess.GetValue(def, "variant_group"));

            Assert.True(SkillForgeFieldAccess.SetValue(def, "variant_group", "w01_slash"));
            Assert.Equal("w01_slash", def.VariantGroup);
            Assert.Equal("w01_slash", SkillForgeFieldAccess.GetValue(def, "variant_group"));

            // 空串 = 不分组（清空语义；GetValue 回落空串而不是 null，面板不会拿到 null 显示）
            Assert.True(SkillForgeFieldAccess.SetValue(def, "variant_group", ""));
            Assert.Equal("", def.VariantGroup);
            Assert.Equal("", SkillForgeFieldAccess.GetValue(def, "variant_group"));

            // null 输入不炸、归空串
            Assert.True(SkillForgeFieldAccess.SetValue(def, "variant_group", null));
            Assert.Equal("", SkillForgeFieldAccess.GetValue(def, "variant_group"));
        }

        [Fact]
        public void GetSet_SharedFor_CommaJoinSplit()
        {
            var def = new SkillDefV3();
            def.SharedFor.Add("W02");
            def.SharedFor.Add("W05");

            // 数组 → 英文逗号串（顺序原样）
            Assert.Equal("W02,W05", SkillForgeFieldAccess.GetValue(def, "shared_for"));

            // 串 → 数组：逐项相同且顺序相同
            var back = new SkillDefV3();
            Assert.True(SkillForgeFieldAccess.SetValue(back, "shared_for", "W02,W05"));
            Assert.Equal(2, back.SharedFor.Count);
            Assert.Equal("W02", back.SharedFor[0]);
            Assert.Equal("W05", back.SharedFor[1]);
            Assert.Equal("W02,W05", SkillForgeFieldAccess.GetValue(back, "shared_for"));

            // 项首尾空白被裁剪（手输逗号串的常见形态），不产生空项
            var padded = new SkillDefV3();
            Assert.True(SkillForgeFieldAccess.SetValue(padded, "shared_for", " W02 , W05 "));
            Assert.Equal(2, padded.SharedFor.Count);
            Assert.Equal("W02,W05", SkillForgeFieldAccess.GetValue(padded, "shared_for"));
        }

        [Fact]
        public void Set_SharedFor_EmptyOrBlank_ClearsList()
        {
            var def = new SkillDefV3();
            def.SharedFor.Add("W02");
            def.SharedFor.Add("W05");

            // 空串 ⇒ 空列表（不是「保留旧值」：清空本身合法，哨兵缺 shared_for 的红码归 lint 报）
            Assert.True(SkillForgeFieldAccess.SetValue(def, "shared_for", ""));
            Assert.Empty(def.SharedFor);
            Assert.Equal("", SkillForgeFieldAccess.GetValue(def, "shared_for"));

            // 全空白同样清空
            def.SharedFor.Add("W02");
            Assert.True(SkillForgeFieldAccess.SetValue(def, "shared_for", "   "));
            Assert.Empty(def.SharedFor);

            // null 同样清空
            Assert.True(SkillForgeFieldAccess.SetValue(def, "shared_for", null));
            Assert.Empty(def.SharedFor);

            // 非法项照写不拦、重复项不静默去重（都交给 lint 摊开）
            Assert.True(SkillForgeFieldAccess.SetValue(def, "shared_for", "W02,W02,NOT_A_WUHUN"));
            Assert.Equal(3, def.SharedFor.Count);
            Assert.Equal("W02", def.SharedFor[0]);
            Assert.Equal("W02", def.SharedFor[1]);
            Assert.Equal("NOT_A_WUHUN", def.SharedFor[2]);

            // 中文逗号不是分隔符 ⇒ 整串成为一个未知 id 项（红码会亮），而不是被静默吞掉
            Assert.True(SkillForgeFieldAccess.SetValue(def, "shared_for", "W02，W05"));
            Assert.Single(def.SharedFor);
            Assert.Equal("W02，W05", def.SharedFor[0]);
        }
    }
}
