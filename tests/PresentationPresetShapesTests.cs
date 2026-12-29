using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// Stage E2 + 2026-12-22 自身法阵：vfx 预设名 → 形状单源映射表（Core 离线测试）。
    /// 24 个旧 preset 名全部保留作别名（support → SelfCircle）；未知/空/脏串回退 Circle。
    /// </summary>
    public sealed class PresentationPresetShapesTests
    {
        [Fact]
        public void ShapeOf_MapsAll24CatalogNames_WithNoMissingOrExtra()
        {
            var expected = new Dictionary<string, PresetShapeKind>(StringComparer.Ordinal)
            {
                { "cone", PresetShapeKind.Cone },
                { "line", PresetShapeKind.Line },
                { "pierce", PresetShapeKind.Line },
                { "beam", PresetShapeKind.Line },
                { "dash", PresetShapeKind.Line },
                { "wall", PresetShapeKind.Line },
                { "chain", PresetShapeKind.Line },
                { "seal", PresetShapeKind.Circle },
                { "nova", PresetShapeKind.Circle },
                { "burst", PresetShapeKind.Circle },
                { "zone", PresetShapeKind.Circle },
                { "trap", PresetShapeKind.Circle },
                { "slash", PresetShapeKind.Circle },
                { "orbit", PresetShapeKind.Circle },
                { "summon_phantom", PresetShapeKind.Circle },
                { "food", PresetShapeKind.Circle },
                { "shield", PresetShapeKind.Circle },
                { "blunt", PresetShapeKind.Circle },
                { "heal", PresetShapeKind.Circle },
                { "rain", PresetShapeKind.Circle },
                { "meteor", PresetShapeKind.Circle },
                { "bolt", PresetShapeKind.Circle },
                { "arrow_rain", PresetShapeKind.Circle },
                // [规格同步 · 2026-12-22 自身法阵] support 由 Circle 改映 SelfCircle（24 名单不增删，不新增第 25 个 preset 名）。
                { "support", PresetShapeKind.SelfCircle },
            };

            Assert.Equal(24, expected.Count);
            Assert.Equal(24, PresentationResourceCatalog.VfxPresetNames.Count);
            Assert.Equal(new HashSet<string>(PresentationResourceCatalog.VfxPresetNames, StringComparer.Ordinal),
                new HashSet<string>(PresentationPresetShapes.MappedPresets, StringComparer.Ordinal));
            Assert.Equal(24, PresentationPresetShapes.MappedPresets.Count);

            foreach (string preset in PresentationResourceCatalog.VfxPresetNames)
            {
                PresetShapeKind? shape = PresentationPresetShapes.ShapeOf(preset);
                Assert.True(shape.HasValue, "preset 缺形状映射：" + preset);
                Assert.Equal(expected[preset], shape.Value);
            }
        }

        [Fact]
        public void ShapeOf_UnknownEmptyNull_AllFallbackToCircle()
        {
            Assert.Equal(PresetShapeKind.Circle, PresentationPresetShapes.ShapeOf("not_a_preset").Value);
            Assert.Equal(PresetShapeKind.Circle, PresentationPresetShapes.ShapeOf("").Value);
            Assert.Equal(PresetShapeKind.Circle, PresentationPresetShapes.ShapeOf(null).Value);
            Assert.Equal(PresetShapeKind.Circle, PresentationPresetShapes.ShapeOf("   ").Value);
            Assert.Equal("nova", PresentationPresetShapes.NormalizePreset(null));
            Assert.Equal("nova", PresentationPresetShapes.NormalizePreset(""));
        }

        [Fact]
        public void ShapeOf_NormalizesCaseAndWhitespace()
        {
            Assert.Equal(PresetShapeKind.Cone, PresentationPresetShapes.ShapeOf(" CONE ").Value);
            Assert.Equal(PresetShapeKind.Line, PresentationPresetShapes.ShapeOf("PIERCE").Value);
            Assert.Equal(PresetShapeKind.Circle, PresentationPresetShapes.ShapeOf(" Nova ").Value);
        }
    }
}
