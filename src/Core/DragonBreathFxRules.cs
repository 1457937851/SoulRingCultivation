using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // m10 龙母演出对齐波 片 2：真身 S04「冰霜龙母」吐息接**原版**冰雾（`vfx_dragon_coldbreath`）
    // 与**原版**吐息音效（`sfx_dragon_coldbreath_start` / `sfx_dragon_coldbreath_trailon`）的纯规则单源。
    //
    // 零 UnityEngine / 零 IO：宿主层（`src/SoulSkillFx.cs` 生成链、`src/BeastMorph.cs` 口部锚点）
    // 只许从这里取名字与判据，xUnit 直接断言本文件的真值表与常量。
    //
    // 为什么必须有这一层（两条断环防线）：
    //  · **门控只能按施法者 soulId，绝不能按 plan.WuhunId**：借用是通用机制（机制位可以借任何一行的
    //    damage 块，借来的计划里 `WuhunId` 恒为**原行**的武魂），按 plan.WuhunId 门控会让借行的武魂
    //    一起喷龙冰雾——只有施法者自己的 soulId 区分得出是谁在吐息。
    //    （历史例：m16 之前 S08 冰霜巨人借 S04_A04「冰龙吐息」；m16 起 S08 已换 FrozenKing_p3 且不再借该行，
    //    门控判据本身仍是「按施法者 soulId」这一条，不随后续借行关系变化而改。）
    //  · **资产名 / 玩家侧剥离名单 / 时序常量单源**：宿主层不许再抄一份字面量，免得「改了 prefab 名
    //    只改一处」这类断环（本仓三大断环之一：同语义两处各写）。
    // ============================================================================================

    /// <summary>
    /// 真身 S04 吐息「原版冰雾 + 原版音效」的门控、资产名与玩家侧剥离名单单源。
    /// </summary>
    public static class DragonBreathFxRules
    {
        /// <summary>冰霜龙母的武魂 id（门控唯一权威；比对口径见 <see cref="IsDragonMotherBreath"/>）。</summary>
        public const string DragonMotherSoulId = "S04";

        /// <summary>
        /// 原版吐息冰雾 prefab 名（soft-reference 名，`valheim_Data/StreamingAssets/SoftRef/manifest_extended`
        /// 本版本实证存在）。视觉结构：根 = ZNetView + TimedDestruction + ZSyncTransform，子节点
        /// clouds / pixel flakes / spray / blob_splat 四个 ParticleSystem（World 空间、寿命 4~15s）+ 点光。
        /// 注意**不是** `fx_` 前缀——那个名字不存在，别按 VFX 惯例猜。
        /// </summary>
        public const string BreathVfxPrefab = "vfx_dragon_coldbreath";

        /// <summary>原版吐息起手音效 prefab（龙张嘴那一下）。</summary>
        public const string BreathStartSfxPrefab = "sfx_dragon_coldbreath_start";

        /// <summary>
        /// 原版吐息持续音 prefab。**自带 CamShaker（震屏）**——玩家侧必须剥离该组件（尘 2026-12-03 拍板
        ///「不震屏」），见 <see cref="ShouldStripComponent"/>。
        /// </summary>
        public const string BreathTrailSfxPrefab = "sfx_dragon_coldbreath_trailon";

        /// <summary>
        /// 冰雾实例的存活秒数：原版四个 ParticleSystem 寿命上限 15s，留 1s 余量让最后的粒子自然散完，
        /// 绝不提前销毁把烟一刀切掉。
        /// </summary>
        public const float BreathVisualLifetimeSeconds = 16f;

        /// <summary>起手音实例存活秒数（与 <c>SkillSounds.PlayPrefab</c> 的 4s 同口径）。</summary>
        public const float BreathStartSfxSeconds = 4f;

        /// <summary>
        /// 持续音实例存活秒数：**简化口径**——mod 的吐息是 0.42s 瞬时 cone，原版 2.92s 的吐息包络对齐
        /// 归观感二段，本片只求「一喷就有一声持续寒气」。到期由 <c>ZNetDestroyUtil.ScheduleDestroy</c> 收尾。
        /// </summary>
        public const float BreathTrailSfxSeconds = 2f;

        /// <summary>
        /// 触发本演出的 VFX 预设名（与 <c>SoulSkillFx.SpawnPresetVfx</c> 的 <c>case "cone"</c> 分支镜像；
        /// 只认这一个预设，其它预设零影响）。
        /// </summary>
        public const string ConePresetWire = "cone";

        // ---------------- 口部锚点（BeastMorph 侧消费） ----------------

        /// <summary>
        /// 真身克隆体上的口部锚点名，按优先级排列（逐名字在整棵子树里找，OrdinalIgnoreCase 全名匹配）：
        /// <c>Jaw</c>（真口部）→ <c>EyePos</c>（原版给龙类留的吐息/视线标记）→ <c>Head</c>（头骨，兜底）。
        /// 三者全落空时才回落到包围盒近似点（见下面的比例常量）。
        /// </summary>
        public static readonly IReadOnlyList<string> MouthAnchorNames = new[]
        {
            "Jaw", "EyePos", "Head"
        };

        /// <summary>包围盒兜底锚点：竖直取包围盒高度的 30%（头部大致在身体上半部）。</summary>
        public const float FallbackMouthUpRatioOfHeight = 0.30f;

        /// <summary>
        /// 包围盒兜底锚点：沿视线在水平面上的投影推「半长」的 85%（贴到吻部附近）。
        /// 用「包围盒在视线轴上的投影半长」而不是裸 <c>size.z</c>，才能不依赖克隆体朝向的轴向约定。
        /// </summary>
        public const float FallbackMouthForwardRatioOfHalfExtent = 0.85f;

        // ---------------- 玩家侧剥离名单（staging 里同步剥离，激活前组件物理不存在） ----------------

        /// <summary>
        /// 整节点克隆时必须剥离的组件类型名（Ordinal 精确匹配 Unity 类型名）：
        /// <c>ZNetView</c> / <c>ZSyncTransform</c>（联网，激活即建 ZDO——红线：零新 ZDO）、
        /// <c>TimedDestruction</c>（原版定时自毁，会与我们的存活秒数打架）、
        /// <c>CamShaker</c>（原版持续吐息音自带的震屏，玩家侧剥离，尘拍板不震屏）。
        ///
        /// <b>三个消费点，名单只此一份</b>：① 吐息冰雾 staging（<c>DdDragonBreathFx</c>）；
        /// ② 原版投射物造型的**整节点克隆**（<c>SkillProjectiles.StripInteractiveComponents</c>，m10 片 2.5 起复用，
        /// 它只额外补投射物侧独有的 <c>Projectile</c> / <c>Aoe</c> / <c>HitArea</c> / <c>Destructible</c>）；
        /// ③ 真身 S01 原版 fx staging（<c>DdEikthyrFx.StripCloneComponents</c>，m14 S01 演出对齐波起）。
        /// 正因语义已从「玩家侧」泛化到「克隆侧」（吐息 / 造型克隆 / Boss fx 都吃），三审 S6 把名字从
        /// <c>PlayerSideStrippedComponentNames</c> 改为 <see cref="CloneStrippedComponentNames"/>。
        /// </summary>
        public static readonly IReadOnlyList<string> CloneStrippedComponentNames = new[]
        {
            "ZNetView", "ZSyncTransform", "TimedDestruction", "CamShaker"
        };

        private static readonly HashSet<string> s_stripped = BuildSet(CloneStrippedComponentNames);

        private static HashSet<string> BuildSet(IReadOnlyList<string> names)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++)
            {
                if (!string.IsNullOrEmpty(names[i])) set.Add(names[i]);
            }
            return set;
        }

        /// <summary>
        /// 施法者是不是冰霜龙母（门控第一段）。口径：去掉首尾空白后 <b>Ordinal</b> 精确等于
        /// <see cref="DragonMotherSoulId"/>——不做大小写折叠、不做前缀/包含匹配：
        /// 宁可「存档里 id 不规范时不出冰雾」，也绝不误伤任何借行武魂（借行位只吃 damage 块，身份仍是原行）。
        /// </summary>
        public static bool IsDragonMotherBreath(string casterSoulId)
        {
            if (string.IsNullOrEmpty(casterSoulId)) return false;
            return string.Equals(casterSoulId.Trim(), DragonMotherSoulId, StringComparison.Ordinal);
        }

        /// <summary>
        /// 本次施放该不该上「原版吐息」演出：<b>施法者 soulId 是 S04</b> 且 VFX 预设是 cone。
        /// 两个条件都在这一个入口判完，宿主层不得自己拼条件（防「两处各写、改一处漏一处」）。
        /// </summary>
        public static bool ShouldPlayBreath(string casterSoulId, string vfxPreset)
        {
            if (!IsDragonMotherBreath(casterSoulId)) return false;
            if (string.IsNullOrEmpty(vfxPreset)) return false;
            return string.Equals(vfxPreset.Trim(), ConePresetWire, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 实例化出来的 prefab 上，这个组件类型名该不该在 staging（非激活）里被同步剥离。
        /// 名单单源在 <see cref="CloneStrippedComponentNames"/>；Ordinal 精确匹配（Unity 类型名恒稳定，
        /// 不做大小写折叠＝不给「以为剥了其实没剥」留缝隙）。
        /// </summary>
        public static bool ShouldStripComponent(string componentTypeName)
        {
            if (string.IsNullOrEmpty(componentTypeName)) return false;
            return s_stripped.Contains(componentTypeName.Trim());
        }
    }
}
