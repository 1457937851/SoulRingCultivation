using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>Stage E2：vfx 预设的统一形状类别（一种类型一个特效入口）。
    /// 【2026-12-22 自身法阵】新增 SelfCircle（自身/脚下法阵闪：skeleton_self + 居中徽章），仅 `support` 映射于此。</summary>
    public enum PresetShapeKind
    {
        Circle = 0,
        Line = 1,
        Cone = 2,
        SelfCircle = 3,
    }

    /// <summary>
    /// Stage E2：vfx 预设名 → 形状类别的**唯一映射表**（纯 Core，可离线直测）。
    /// 24 个旧 preset 名全部保留为别名（不新增第 25 个 preset 名；名单锁 `PresentationResourceCatalog.VfxPresetNames` 24 名不动）；
    /// 2026-12-22 尘拍板：`support` → <see cref="PresetShapeKind.SelfCircle"/>（自身/脚下法阵闪），其余 23 名映射不变；
    /// 未知 / 空 / 脏串安全回退 Circle（SpawnPresetVfx 原来 default 也走圆闪）。
    /// </summary>
    public static class PresentationPresetShapes
    {
        private static readonly Dictionary<string, PresetShapeKind> s_shapes =
            new Dictionary<string, PresetShapeKind>(StringComparer.Ordinal)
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
                { "support", PresetShapeKind.SelfCircle },
            };

        /// <summary>映射表显式登记的 preset 名集合（24 个旧名；测试与 Catalog 名单双向对账；support 改映 SelfCircle 不增删名单）。</summary>
        public static readonly IReadOnlyCollection<string> MappedPresets = s_shapes.Keys;

        /// <summary>预设名归一（空 = nova，与 SpawnPresetVfx 旧缺省一致；trim + 小写）。</summary>
        public static string NormalizePreset(string preset)
        {
            if (string.IsNullOrEmpty(preset)) return "nova";
            return preset.Trim().ToLowerInvariant();
        }

        /// <summary>预设名 → 形状。映射表命中返回对应形状；未知/空/脏串回退 Circle（不返回 null 语义：
        /// 调用侧可 `?? PresetShapeKind.Circle` 兜底）。</summary>
        public static PresetShapeKind? ShapeOf(string preset)
        {
            string p = NormalizePreset(preset);
            PresetShapeKind kind;
            return s_shapes.TryGetValue(p, out kind) ? kind : PresetShapeKind.Circle;
        }
    }
}
