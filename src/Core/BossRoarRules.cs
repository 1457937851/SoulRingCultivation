using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // S04 冰霜龙母「咆哮」演出真源（m14 S04 剩余技能对齐波 片 1）。
    //
    // 取证（E:/tools/dd-backlog/boss-carrier-forensics.md §四 / boss-attack-inventory.md S04 节）：
    //   原版咆哮武器 dragon_taunt（sharedName=scream）攻击级 `type=None / anim=attack_taunt / damages=0`，
    //   sharedFx **trigger=[sfx_dragon_scream] 唯一演出**，start/hit/trailStart 全空 ⇒
    //   **咆哮没有任何视觉 prefab**，原版演出 = 角色动画 attack_taunt + 一声龙吼。
    //
    // 因此本波「原版对齐」的做法只能是：播原版音效 + 触发动画，**不自产视觉**（自造冰雾环之类反而偏离原版）。
    // 本文件是这份演出参数的唯一真源（运行时 BossRoarRuntime 只消费，不散写字面量）。
    //
    // 零新枚举（红线）：咆哮槽挂在既有 <see cref="BossMechanicKind.Shake"/> 载体上（ShakeStrength = ShakeNone，
    // 即不震屏 —— 原版 taunt 无屏震），机制语义由 MechanicKey 精确区分；不为「咆哮」新增枚举值。
    //
    // 远端可见性：原版咆哮是 Boss 自身的 ZSFX；mod 机制的演出今天一律本地（BroadcastSkillCastVisual 仍是空实现，
    // 见 BossMechanicRuntime），故咆哮音效/动画双端各播各的 = 仅本机可闻可看。归 M7-05 广播出口统一收口。
    // 音效两轴（机制键轴 TryPlay + 技能行轴 PlaySkillRow）自 2026-12-16 起均走 DdVanillaFxClone.SpawnAt（staged 克隆
    // 剥 ZNetView/ZSyncTransform/TimedDestruction/CamShaker）—— 与上面「仅本机」声明一致，不再有裸 Instantiate 路径。

    /// <summary>一条咆哮演出档：音效 prefab + 音量/音高 + 动画 trigger 候选（人形玩家优先、真身克隆次之）。</summary>
    public readonly struct BossRoarProfile
    {
        public BossRoarProfile(bool enabled, string soundPrefab, float volume, float pitch, string[] animTriggers)
        {
            Enabled = enabled;
            SoundPrefab = soundPrefab ?? "";
            Volume = volume;
            Pitch = pitch;
            AnimTriggers = animTriggers ?? Array.Empty<string>();
        }

        /// <summary>该机制键是否登记了咆哮演出（false = 不播任何东西，旧机制零变化）。</summary>
        public bool Enabled { get; }

        /// <summary>原版音效 prefab 名（如 sfx_dragon_scream），空 = 无音效。</summary>
        public string SoundPrefab { get; }

        /// <summary>音量（0~1）。机制键轴/技能行轴自 2026-12-16 均走 staged 克隆（SpawnAt 不注入音量，保留原版作者设定）
        /// ⇒ 运行时暂无消费点，仅保留 Core 档表口径与单测断言。</summary>
        public float Volume { get; }

        /// <summary>音高（0.1~3）。同 <see cref="Volume"/>：两轴均走 staged 克隆 ⇒ 运行时暂无消费点。</summary>
        public float Pitch { get; }

        /// <summary>动画 trigger 候选（按顺序试：命中哪个打哪个；都不命中就只出声不打动作）。</summary>
        public IReadOnlyList<string> AnimTriggers { get; }

        /// <summary>未登记时的缺省档（Enabled=false）。</summary>
        public static BossRoarProfile Disabled
        {
            get { return new BossRoarProfile(false, "", 1f, 1f, Array.Empty<string>()); }
        }
    }

    /// <summary>
    /// Boss 真身「咆哮」演出的判据与参数真源（零 Unity）。**双键轴单源表**（m14 S05 合入时统一，禁同语义两处各写）：
    /// 机制键轴（<see cref="RoarFor"/>，S04 龙母槽 4）+ CSV 技能行轴（<see cref="RoarSfxFor"/>，S05 真身右键）。
    /// 原 S05 波独立表类 BossTauntFxRules 已并入本类并删除。
    /// </summary>
    public static class BossRoarRules
    {
        /// <summary>S04 咆哮机制键（真身槽 4 挂载；<see cref="BossMechanicRules"/> 里有同名 Shake 规格）。</summary>
        public const string DragonRoarKey = "S04_roar";

        /// <summary>原版咆哮音效 prefab（取证：dragon_taunt 的 sharedFx trigger 唯一项）。</summary>
        public const string DragonRoarSoundPrefab = "sfx_dragon_scream";

        /// <summary>人形玩家 Animator 的咆哮 trigger（Valheim 表情动作，白名单见 PresentationResourceCatalog）。</summary>
        public const string PlayerRoarTrigger = "emote_roar";

        /// <summary>
        /// 真身克隆体的咆哮 trigger：原版龙类 Boss 的 taunt 动画名。
        /// 克隆体 Animator 参数集随模型而异 ⇒ 运行时逐个试（参数不存在就跳过），不假设一定命中。
        /// </summary>
        public const string CloneRoarTrigger = "attack_taunt";

        /// <summary>咆哮音量（原版 taunt 无独立音量字段，取 1 = 原样）。自 2026-12-16 起两轴走 staged 克隆
        /// （不注入音量，保留原版作者设定），运行时无消费点，仅余档表/单测口径。</summary>
        public const float DragonRoarVolume = 1f;

        /// <summary>咆哮音高（1 = 原样）。同 <see cref="DragonRoarVolume"/>：运行时无消费点。</summary>
        public const float DragonRoarPitch = 1f;

        /// <summary>
        /// 音量钳到 0~1；NaN/越界回落 1。**转发** <see cref="SkillCastVisualRules.ClampVolume"/>
        /// （远端演出音量同一条钳制链）——本类不写第二份上下界（三审 V5：同语义两处各写）。
        /// </summary>
        public static float ClampVolume(float requested)
        {
            return SkillCastVisualRules.ClampVolume(requested);
        }

        /// <summary>
        /// 音高钳到 0.1~3；NaN/非正回落 1。**转发** <see cref="SkillCastVisualRules.ClampPitch"/>
        /// （与远端演出 / SkillSounds 播放侧同一钳制口径），禁第二份上下界。
        /// </summary>
        public static float ClampPitch(float requested)
        {
            return SkillCastVisualRules.ClampPitch(requested);
        }

        private static readonly Dictionary<string, BossRoarProfile> s_profiles = BuildProfiles();

        private static Dictionary<string, BossRoarProfile> BuildProfiles()
        {
            var l = new Dictionary<string, BossRoarProfile>(StringComparer.Ordinal);
            // S04 冰霜龙母：原版 dragon_taunt（None 无伤害、零视觉，只有 sfx_dragon_scream + attack_taunt 动画）。
            // **候选序 = 克隆体优先（攻讦 1）**：真身期玩家本体模型被隐藏、观感由克隆体承担，先试
            // attack_taunt 才能让可见的那个模型动起来；非真身期没有克隆体，自然回落到玩家人形 emote_roar。
            // 反过来（玩家优先）会在真身期把 trigger 打在玩家隐藏骨架上——命中判定成功但屏幕上看不到。
            l[DragonRoarKey] = new BossRoarProfile(
                true,
                DragonRoarSoundPrefab,
                ClampVolume(DragonRoarVolume),
                ClampPitch(DragonRoarPitch),
                new[] { CloneRoarTrigger, PlayerRoarTrigger });
            return l;
        }

        /// <summary>取某机制键的咆哮演出档；未登记/未知键返回 <see cref="BossRoarProfile.Disabled"/>（零演出）。</summary>
        public static BossRoarProfile RoarFor(string mechanicKey)
        {
            if (string.IsNullOrEmpty(mechanicKey)) return BossRoarProfile.Disabled;
            BossRoarProfile p;
            return s_profiles.TryGetValue(mechanicKey, out p) ? p : BossRoarProfile.Disabled;
        }

        /// <summary>该机制键是否有咆哮演出（宿主/探针只读判据）。</summary>
        public static bool HasRoar(string mechanicKey)
        {
            return RoarFor(mechanicKey).Enabled;
        }

        // ============================================================================================
        // CSV 技能行键轴（m14 S05 合并协调：咆哮表统一，原 BossTauntFxRules 整表搬入本类后删除）
        //
        // 两条键轴是**同一语义（真身咆哮原版音效）的两个触发路径**，不是两套语义：
        //   · 机制键轴（上方 RoarFor）：BossMechanicRuntime.DispatchDetailedCore 在 kind 分派前触发
        //     （S04_roar，真身槽 4 机制位），播放走 DdVanillaFxClone.SpawnAt staged 克隆 + 动画 trigger 候选；
        //   · 技能行轴（下方 RoarSfxFor）：SoulSkillFx.SpawnPresentationVfx 按 CSV 技能行施放触发
        //     （S05|S05_A07，真身右键灼烧），播放走 DdVanillaFxClone.SpawnAt staged 克隆。
        // 两轴播放路径自 2026-12-16（A3 方案 B）起统一为 staged 克隆：部分原版咆哮 sfx 属「被引用但未注册」
        // 资产，需三级回落取件 + 剥离联网/限时/震屏组件，且都按原版 prefab 自身音量/音高播放（不注入档值）。
        // 差异只在动画与锚点：技能行轴的动画面由 CSV 表现行 anim_spec 承担（S05_A07=emote_roar），
        // 本轴只补音效、不打动画 trigger；机制键轴自带动画 trigger 候选且锚点抬高量单源 DragonRoarSfxUpMeters。
        // 运行时入口各自唯一：BossRoarRuntime.TryPlay / PlaySkillRow，
        // 宿主禁绕过本表直写资产名。将来 S02 古树长老等咆哮对齐只加行不加分支、禁再建第二张表类。
        // ============================================================================================

        /// <summary>亚格鲁斯的武魂 id（技能行轴门控唯一权威：按施法者 soulId，不按 plan.WuhunId——借行场景会被带错）。</summary>
        public const string YagluthSoulId = "S05";

        /// <summary>
        /// S05 真身里承担「咆哮」语义的 CSV 行（右键「灼烧」）：真身 S05 只绑三张行（左 A02 / 右 A07 / 槽 1 借 A06），
        /// 只有 A07 的表现行 anim_spec=emote_roar，inventory S05 映射表就把原版 Taunt 对到它（形态近似/原创）。
        /// </summary>
        public const string YagluthTauntSkillId = "S05_A08a";

        /// <summary>原版咆哮音效 prefab（GoblinKing_Taunt 武器 Attack.m_triggerEffects 唯一项；取证见 boss-attack-inventory S05 节）。</summary>
        public const string YagluthTauntSfxPrefab = "sfx_goblinking_taunt";

        /// <summary>古树长老的武魂 id（m14 S02 合并协调搬入；技能行轴门控同样只认施法者 soulId，不按 plan.WuhunId）。</summary>
        public const string ElderSoulId = "S02";

        /// <summary>
        /// S02 真身里承担「咆哮」语义的 CSV 行（槽 2「森林领域」，persistent_zone，anim_spec=emote_roar）。
        /// 依据 = 原版 `gd_king_scream` 是 type=None 无伤害的纯声音姿态招，真身侧对应的姿态技即本行；
        /// 取证见 boss-attack-inventory.md §三 S02 节（原 ElderSkillFxRules.ScreamSkillId，合并时整行搬入）。
        /// </summary>
        public const string ElderScreamSkillId = "S02_A02a";

        /// <summary>原版咆哮音效 prefab（gd_king_scream 的 trigger 唯一项，无视觉 prefab；清单实证 manifest_extended :12676）。</summary>
        public const string ElderScreamSfxPrefab = "sfx_gdking_scream";

        /// <summary>音效实例存活秒数：ZSFX 播完即无用，4s 与 SkillSounds.PlayPrefab 原窗口同口径；机制键轴（TryPlay）与技能行轴（PlaySkillRow）共用本常量。</summary>
        public const float TauntSfxLifetimeSeconds = 4f;

        /// <summary>音效生成点相对施法者脚底的抬高量（米）：胸口高度，听感来自「人」而不是地面。</summary>
        public const float TauntSfxUpMeters = 1.4f;

        /// <summary>机制键轴（S04 龙母咆哮）音效生成点抬高量（米）：与原 <c>SkillSounds.PlayPrefab</c> 的
        /// <c>player.transform.position + Vector3.up * 1.2f</c> 锚点同口径，迁 staged 克隆后保持不变。</summary>
        public const float DragonRoarSfxUpMeters = 1.2f;

        private static readonly Dictionary<string, string> s_skillRowSfx = BuildSkillRowSfx();

        // 技能行咆哮音效真源表：键 = "soulId|skillId"；登记 S05/S02 两行（S02 行为 m14 S02 合并协调
        // 自 ElderSkillFxRules.RoarProfiles 整行搬入，原表/原播放器已删；其余 Boss 零变化）。
        private static Dictionary<string, string> BuildSkillRowSfx()
        {
            var l = new Dictionary<string, string>(StringComparer.Ordinal);
            l[YagluthSoulId + "|" + YagluthTauntSkillId] = YagluthTauntSfxPrefab;
            l[ElderSoulId + "|" + ElderScreamSkillId] = ElderScreamSfxPrefab;
            return l;
        }

        /// <summary>
        /// 该次施放该播哪条原版咆哮音效（技能行轴**唯一门控入口**，照 m10 DragonBreathFxRules.ShouldPlayBreath
        /// 的「Core 里一个谓词说完，宿主只负责实例化」范式）。三个条件全中才返回音效名，否则空串：
        /// ① <paramref name="trueBodyActive"/> 为真（真身期才有咆哮；取值由宿主递 G41 层 2 口径
        /// SkillTrueBodyState.IsActive(soul)，Core 只消费布尔值、零 Unity）；② <paramref name="casterSoulId"/>
        /// 与 <paramref name="skillId"/> **同时**命中表内某行（Ordinal 精确比对，CSV id 全大写）。
        /// 门控语义禁散成 Core/宿主两处（宿主不再自己包一层 if(真身)）。
        /// </summary>
        public static string RoarSfxFor(string casterSoulId, string skillId, bool trueBodyActive)
        {
            if (!trueBodyActive) return "";
            if (string.IsNullOrEmpty(casterSoulId) || string.IsNullOrEmpty(skillId)) return "";
            string key = casterSoulId + "|" + skillId;
            string prefab;
            return s_skillRowSfx.TryGetValue(key, out prefab) ? prefab : "";
        }
    }
}
