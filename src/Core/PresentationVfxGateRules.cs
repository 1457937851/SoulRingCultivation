using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // A03 止血（2026-12-17 尘拍板 · D18 方案乙：只改代码门控，不动数据表）
    //
    // 背景：`data/skill_presentation.csv` 是上一代旧库的快照，v4 主动技按「剥变体后缀」整行继承旧行
    // 的 `vfx_preset`，于是 64 条 v4 主动技命中 `cone`（贴地扇形）、72 条命中 `shield`（竖弧墙），
    // 而 v4 里 `targeting = enemy_cone` 的技能是 0 条 ⇒ 全是形状错配。
    // 根因（A12 表现表系统性错位）另轮根治；本单只在「画不画这两个几何预设」的入口加单源门控。
    //
    // 尘的口径（2026-12-17 08:1x 第八轮拍板）：
    //   · cone：龙息/践踏 5 条有意保留（「留着，我游戏内看着不舒服再说」）⇒ 按**表现行 key** 豁免；
    //     将来工坊自定义的 `targeting == EnemyCone` 技能仍按真实形状画扇形（现役语义，全库当前 0 条）。
    //   · shield：竖弧墙全删（「纯白色弧形墙无论什么技能都丑」），连 D18 判「本来就该有」的 28 条盾/甲
    //     与 7 条边界也一起不画；分支夹带的 `DdNovaRing` / `fx_shield_start` 随分支一并消失
    //     （「其他特效不用」按「不要」执行，监工已落账可推翻）。
    //
    // 边界（停手条件/红线）：
    //   · **只判这两个几何分支**；`DdRangeLingerVfx`（范围余留圈，宿主在 `SpawnPresentationVfx` 里无条件调）
    //     与 `DdZoneBoundaryVfx`（领域边界）都不走 preset 链 ⇒ 不受影响。**宿主不得在 SpawnPresentationVfx
    //     上层提前 return**（那会连带跳过范围圈），只能在 `SpawnPresetVfx` 的两个 case 体里门控。
    //   · **不改 preset 名/解析结果**：`DragonBreathFxRules.ShouldPlayBreath` 以 `preset == "cone"` 触发
    //     真身龙母原版冰雾，那是独立代码路径 ⇒ 龙息演出保留。
    //   · 动作（anim_spec）与音效（sound_key）是独立链 ⇒ 不碰。
    // ============================================================================================

    /// <summary>
    /// A03 止血几何预设门控（`cone` 扇形 / `shield` 竖弧墙）的纯规则单源（零 UnityEngine，xUnit 直测）。
    /// </summary>
    public static class PresentationVfxGateRules
    {
        /// <summary>
        /// 2026-12-17 尘拍板保留龙息与践踏的 5 条**表现行 key**（不是 v4 技能 id）：
        /// 按表现行 key 豁免 ⇒ 剥后缀落到这些行的变体技能（`B05_A01a` 等）同豁免。
        /// 顺序与 D18 报告一致，末尾锁恰 5 项。
        /// </summary>
        public static readonly IReadOnlyList<string> ConeExemptPresentationKeys = new[]
        {
            "B05_A01", // 霜龙 · 霜龙冰袭
            "S04_A01", // 冰霜龙母 · 龙母冰袭
            "S04_A04", // 冰霜龙母 · 龙母咆哮（真身吐息锥形触发点，DragonBreathFxRules 依赖 preset=="cone"）
            "S07_A01", // 青焰龙王 · 龙王焰袭
            "S02_A06", // 古树长老 · 古树嗜血
        };

        /// <summary>cone 豁免名单恰好 5 项（xUnit 锁精确集合）。</summary>
        public const int ConeExemptCount = 5;

        /// <summary>
        /// 按本次技能 id 解析出**实际命中的表现行 key**（与 <c>SkillPresentationRuntime.TryGet</c> 同序：
        /// 直查键 → 剥变体后缀键 → 原样兜底键），不自行剥后缀（剥后缀算法单源仍在
        /// <see cref="SkillIdFormat.StripVariantSuffix"/>；这里只走它开的公开只读窗口，不碰音效链）。未命中任何行返回空串。
        /// </summary>
        public static string ResolvePresentationKey(string skillId, Func<string, bool> rowExists)
        {
            if (rowExists == null || string.IsNullOrEmpty(skillId)) return "";
            string direct = SkillIdFormat.Normalize(skillId);
            if (direct.Length > 0 && rowExists(direct)) return direct;
            string stripped = SkillIdFormat.StripVariantSuffix(skillId);
            if (stripped.Length > 0 && rowExists(stripped)) return stripped;
            string raw = skillId.Trim();
            if (raw.Length > 0 && rowExists(raw)) return raw;
            return "";
        }

        /// <summary>表现行 key 是否在 cone 豁免名单内（大小写不敏感）。</summary>
        public static bool IsConeExempt(string resolvedPresentationKey)
        {
            if (string.IsNullOrEmpty(resolvedPresentationKey)) return false;
            for (int i = 0; i < ConeExemptPresentationKeys.Count; i++)
            {
                if (string.Equals(ConeExemptPresentationKeys[i], resolvedPresentationKey, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 扇形（`DdConeSweepVfx`）画不画：
        /// ① 目标形状真的是 <see cref="SkillTargeting.EnemyCone"/> ⇒ 画（现役语义，将来工坊自定义 cone 技要能画）；
        /// ①b 【2026-12-22 预设按形状重配】目标形状是 <see cref="SkillTargeting.EnemyFrontSingle"/> ⇒ 画：
        ///      重配后数据里 `cone` 预设只出现在 `enemy_cone`（现役 0 条）/ `enemy_front_single`（14 条技能 → 12 个表现行）；
        ///      单目标正面技 = 朝前方的一小片扇形闪，按实际形状给 cone。
        /// ② 表现行在 5 条豁免名单内 ⇒ 画（2026-12-17 尘拍板保留龙息/践踏；重配后这 5 行已改回自身/圆形预设，
        ///      豁免名单按尘拍板保留不删，事实上已空转）；
        /// ③ 其余（剥后缀错配继承）⇒ 不画。
        /// </summary>
        public static bool ShouldDrawCone(string resolvedPresentationKey, SkillTargeting targeting)
        {
            if (targeting == SkillTargeting.EnemyCone) return true;
            if (targeting == SkillTargeting.EnemyFrontSingle) return true;
            return IsConeExempt(resolvedPresentationKey);
        }

        /// <summary>
        /// 竖弧墙（`DdShieldVfx`）画不画：**恒 false**。
        /// 2026-12-17 尘拍板全删竖弧墙（含 D18 判「本来就该有」的 28 条盾/甲与 7 条边界，72 条全不画）。
        /// 保留本函数与宿主分支结构（而不是删 case）：若将来要恢复，按新拍板改此谓词一行即可。
        /// </summary>
        public static bool ShouldDrawShield(string resolvedPresentationKey, SkillTargeting targeting)
        {
            return false;
        }
    }
}
