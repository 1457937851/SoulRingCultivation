using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// N20：枚举下拉闭框文本契约（值文本不含指示符）。
    ///
    /// 尘目检：「指定点圆形 V」「— V」读起来像值的一部分 —— 因为 26b 把 ASCII 'v' 指示符
    /// 直接拼进了闭框值字符串。本测试锁死修法：
    ///   · 值文本 = 纯值（空值给占位「—」），永不含指示符；
    ///   · 指示符字形单源 SkillForgeDropdownText.CaretGlyph，UI 侧由 DdUiKit.AttachDropdownCaret
    ///     挂独立小 label（右对齐/固定宽/9 号/DimText 暗色），不参与选中回显。
    /// </summary>
    public sealed class SkillForgeDropdownTextTests
    {
        [Fact]
        public void CaretGlyph_IsAsciiV_FallbackForMissingGlyph()
        {
            // ▼（U+25BC）在 Valheim TMP 字体字形未确认 → 保留 ASCII 兜底 + 零字符长度风险
            Assert.Equal("v", SkillForgeDropdownText.CaretGlyph);
            Assert.Single(SkillForgeDropdownText.CaretGlyph);
        }

        [Fact]
        public void EmptyPlaceholder_IsEmDash()
        {
            Assert.Equal("—", SkillForgeDropdownText.EmptyPlaceholder);
        }

        [Fact]
        public void ClosedBoxValue_EmptyFallsBackToPlaceholder()
        {
            Assert.Equal(SkillForgeDropdownText.EmptyPlaceholder, SkillForgeDropdownText.ClosedBoxValue(null));
            Assert.Equal(SkillForgeDropdownText.EmptyPlaceholder, SkillForgeDropdownText.ClosedBoxValue(""));
        }

        [Fact]
        public void ClosedBoxValue_PassesValueUntouched_NoCaretSuffix()
        {
            string label = "指定点圆形";
            string boxed = SkillForgeDropdownText.ClosedBoxValue(label);
            Assert.Equal(label, boxed);
            Assert.False(SkillForgeDropdownText.HasCaretSuffix(boxed));
        }

        [Fact]
        public void TargetingLabels_ClosedBoxHasNoCaret()
        {
            for (int i = 0; i < SkillV2Enums.TargetingNames.Count; i++)
            {
                string wire = SkillV2Enums.TargetingNames[i];
                string label = SkillForgeFieldLabels.EnumValue("targeting", wire);
                Assert.False(string.IsNullOrEmpty(label), "targeting=" + wire + " 中文标签为空");
                string boxed = SkillForgeDropdownText.ClosedBoxValue(label);
                Assert.Equal(label, boxed);
                Assert.False(SkillForgeDropdownText.HasCaretSuffix(boxed), "targeting=" + wire + " 闭框值混入指示符：" + boxed);
            }
        }

        [Fact]
        public void DeliveryLabels_ClosedBoxHasNoCaret()
        {
            for (int i = 0; i < SkillV2Enums.DeliveryNames.Count; i++)
            {
                string wire = SkillV2Enums.DeliveryNames[i];
                string label = SkillForgeFieldLabels.EnumValue("delivery", wire);
                Assert.False(string.IsNullOrEmpty(label), "delivery=" + wire + " 中文标签为空");
                string boxed = SkillForgeDropdownText.ClosedBoxValue(label);
                Assert.Equal(label, boxed);
                Assert.False(SkillForgeDropdownText.HasCaretSuffix(boxed), "delivery=" + wire + " 闭框值混入指示符：" + boxed);
            }
        }

        [Fact]
        public void PayloadKindLabels_ClosedBoxHasNoCaret()
        {
            for (int i = 0; i < SkillV2Enums.PayloadKindNames.Count; i++)
            {
                string wire = SkillV2Enums.PayloadKindNames[i];
                string label = SkillForgeFieldLabels.PayloadKind(wire);
                Assert.False(string.IsNullOrEmpty(label), "payload=" + wire + " 中文标签为空");
                string boxed = SkillForgeDropdownText.ClosedBoxValue(label);
                Assert.Equal(label, boxed);
                Assert.False(SkillForgeDropdownText.HasCaretSuffix(boxed), "payload=" + wire + " 闭框值混入指示符：" + boxed);
            }
        }

        [Fact]
        public void PhaseHookLabels_ClosedBoxHasNoCaret()
        {
            for (int i = 0; i < SkillDefV3Wire.PhaseHookPhases.Count; i++)
            {
                string wire = SkillDefV3Wire.PhaseHookPhases[i];
                string label = SkillForgeFieldLabels.PhaseHookPhase(wire);
                Assert.False(string.IsNullOrEmpty(label), "phase=" + wire + " 中文标签为空");
                string boxed = SkillForgeDropdownText.ClosedBoxValue(label);
                Assert.Equal(label, boxed);
                Assert.False(SkillForgeDropdownText.HasCaretSuffix(boxed), "phase=" + wire + " 闭框值混入指示符：" + boxed);
            }
        }

        [Fact]
        public void HasCaretSuffix_DetectsLegacySplice()
        {
            // 旧版「值 + 空格 + V」拼接痕迹必须被识别出来（防回归）
            Assert.True(SkillForgeDropdownText.HasCaretSuffix("指定点圆形 V"));
            Assert.True(SkillForgeDropdownText.HasCaretSuffix("— V"));
            Assert.True(SkillForgeDropdownText.HasCaretSuffix("指定点圆形v"));
            Assert.False(SkillForgeDropdownText.HasCaretSuffix("指定点圆形"));
            Assert.False(SkillForgeDropdownText.HasCaretSuffix(""));
            Assert.False(SkillForgeDropdownText.HasCaretSuffix(null));
        }

        [Fact]
        public void EmptyPlaceholder_IsCaretFree()
        {
            // 尘目检「— V」：空占位后面同样不得出现指示符（指示符是另一枚 label）
            Assert.False(SkillForgeDropdownText.HasCaretSuffix(SkillForgeDropdownText.EmptyPlaceholder));
            Assert.Equal(SkillForgeDropdownText.EmptyPlaceholder,
                SkillForgeDropdownText.ClosedBoxValue(SkillForgeDropdownText.EmptyPlaceholder));
        }

        [Fact]
        public void ParamEnumValues_ClosedBoxHasNoCaret()
        {
            // 参数键枚举值全集（瞄准/投送/效果块三张参数键表）：中文值不得空心、不得混入指示符
            for (int t = 0; t < 3; t++)
            {
                System.Collections.Generic.IReadOnlyList<string> keys =
                    t == 0 ? SkillParamRules.TargetParamKeys
                    : t == 1 ? SkillParamRules.DeliveryParamKeys
                    : SkillParamRules.PayloadParamKeys;
                for (int i = 0; i < keys.Count; i++)
                {
                    string key = keys[i];
                    var options = SkillForgeEditing.ParamEnumOptions(key);
                    if (options == null) continue; // 数值/文本键不属枚举下拉
                    for (int j = 0; j < options.Count; j++)
                    {
                        string label = SkillForgeFieldLabels.ParamValue(key, options[j]);
                        Assert.False(string.IsNullOrEmpty(label), key + "=" + options[j] + " 中文值为空");
                        string boxed = SkillForgeDropdownText.ClosedBoxValue(label);
                        Assert.Equal(label, boxed);
                        Assert.False(SkillForgeDropdownText.HasCaretSuffix(boxed), key + "=" + options[j] + " 闭框值混入指示符：" + boxed);
                    }
                }
            }
        }
    }
}
