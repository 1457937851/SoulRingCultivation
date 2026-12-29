using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // m14 片 1：S02 古树长老（gd_king）真身「咆哮 / 践踏 / 召根」三处演出接**原版资产**的纯规则单源。
    //
    // 零 UnityEngine / 零 IO / 零 BepInEx：宿主层（`src/ElderSkillFx.cs` 生成链、
    // `src/SoulSkillFx.cs` 演出门控、`src/BossSummonUnitRuntime.cs` 召根生成后音效）只许从这里取
    // 名字与判据，xUnit 直接断言本文件的真值表、常量与数据面（CSV 行 / 真身映射行）。
    //
    // 为什么必须有这一层（三条断环防线，结构照 m10 `DragonBreathFxRules` 的同款裁决）：
    //  · **门控双键（施法者 soulId + 技能行 id）**：真身输入链里 S02 槽 2 与左键都是**CSV 技能行**
    //    （`S02_A07` 森林领域 / `S02_A06` 缠绕），不是机制位；若只按 vfx 预设门控（如 m10 只认 cone），
    //    S02 的 A04 树精根域同样是 zone 预设 ⇒ 会连带把咆哮音效挂到别的领域技上。故这里**同时**钉
    //    施法者 soulId 与技能行 id，两个条件都在这一个入口判完，宿主层不得自己拼条件。
    //  · **资产名 / 锚点 / 存活秒数单源**：宿主层不许再抄一份字面量（本仓三大断环之一：
    //    同语义两处各写），端内换名改这一处即可。
    //  · **映射依据可复核**：原版 gd_king 的四招取证在
    //    `E:/tools/dd-backlog/boss-attack-inventory.md` §三 S02 节；「哪一招对真身哪一槽」的
    //    几何/语义依据写在下面每个常量上，任何人可对着取证表复核，不必回头猜。
    //
    // 原版四招 → 真身映射（本片只做演出，不动伤害与判定）：
    //   ① `rootspawn`（→ `spawn_roots` → SpawnAbility TentaRoot×15，start=[sfx_gdking_spawn]）
    //      → 真身槽 1「召根」；**单位本体**在 `BossMechanicRules`+`SummonUnitRuntime`（真单位化），
    //        本文件只负责生成点那一声 `sfx_gdking_spawn`。
    //   ② `scream`（type=None 无伤害，trigger=[sfx_gdking_scream]，纯声音无视觉 prefab）
    //      → 真身槽 2「森林领域」`S02_A07`（该行 anim_spec 本来就带 `emote_roar`，preset=zone）。
    //      咆哮行已搬入通用 BossRoarRules 技能行表（见下「跨波合并协调」），本类不再持有其资产名/判据。
    //   ③ `shoot`（`gdking_root_projectile` 25 连发根刺）→ 真身槽 3「根刺投射」，m12 已原版直放，
    //      **本波零触碰**（含载体自带的 `vfx/sfx_gdking_projectile_hit` 由原版 EffectList 自动播）。
    //   ④ `stomp`（type=Area angle90 range3 height0 ray5，trigger=[sfx_gdking_footstep,
    //      vfx_gdking_stomp, sfx_gdking_rock_destroyed]）→ 真身左键「缠绕」`S02_A06`
    //      （enemy_cone angle=90 range=5 —— 与原版 stomp 的 90° 锥角 + 5 米作用半径几何同构；
    //      该行 2026-12-04 伤害范围可视化波次 G1/D1a 已由 radius= 定谳为 range=，判定语义不变）。
    //
    // **跨波合并协调（已执行，m14 S02 合入 main 时）**：咆哮行已整行搬进通用 `BossRoarRules` 技能行表
    //   （`S02|S02_A07 → sfx_gdking_scream`，常量 `ElderSoulId/ElderScreamSkillId/ElderScreamSfxPrefab`），
    //   本类原 `ElderRoarFxProfile`/`RoarProfiles`/`TryGetRoarProfile` 咆哮段与 `DdElderSkillFx.PlayRoar` 已删，
    //   宿主挂接换成通用入口 `BossRoarRuntime.PlaySkillRow`（与 S05 同一调用点，只加行不加分支）。
    //   动画侧不碰（S02 槽 2 的 `anim_spec` 已带 `emote_roar`，四表驱动播放），与 S04 的动画接管不重叠。
    //   本类只保留践踏 / 召根两处演出的规则单源。
    //
    // 红线：零新 CSV 行 / 零枚举 / 零新 RPC / 零新持久 ZDO 键 / 零新 cfg 键；只实例化原版 prefab、
    // 不改原版资产（实例字段与组件剥离都只发生在克隆体上）。
    // ============================================================================================

    /// <summary>
    /// 真身 S02「践踏 / 召根」原版演出（视觉 + 音效）的门控、资产名、锚点与存活秒数单源。
    /// 咆哮已搬入通用 <see cref="BossRoarRules"/> 技能行表（见文件头「跨波合并协调」）。
    /// </summary>
    public static class ElderSkillFxRules
    {
        /// <summary>古树长老的武魂 id（门控第一键；比对口径见 <see cref="IsElderSoul"/>）。</summary>
        public const string ElderSoulId = "S02";

        // ---------------- 真身技能行（第二键；真身映射单源 = TrueBodyInputRules S02 行） ----------------

        /// <summary>
        /// 践踏演出挂接的技能行：真身左键「缠绕」（`enemy_cone angle=90 range=5`）。
        /// 依据 = 与原版 `gd_king_stomp`（Area angle90 ray5）几何同构；见文件头映射 ④。
        /// 注：伤害范围可视化波次 G1/D1a（2026-12-04）把该行 `radius=5` 定为 `range=5`——过去写 radius 时代
        /// 扇形无限距（编译层根除 radius），现在 range=5 才是真 5 米作用距离；90° 锥角/几何同构结论不变。
        /// </summary>
        public const string StompSkillId = "S02_A06a";

        /// <summary>
        /// 召根演出挂接的机制键（真身槽 1；真单位化在 `BossMechanicRules.SummonUnitPrefabFor`）。
        /// **字面量单源在 <see cref="BossMechanicRules.SummonMechanicKeyElderRoots"/>**（机制键表的主人），
        /// 本常量只做转发——禁在这里写第二份 "S02_summon"。
        /// </summary>
        public const string RootSpawnMechanicKey = BossMechanicRules.SummonMechanicKeyElderRoots;

        // ---------------- 原版资产名 ----------------
        //
        // **实证来源（两层，均可复核，照 m10 `DragonBreathFxRules:33-40` 的 soft-reference 实证格式）**：
        //   ① 端内 prefab dump：`boss-attack-inventory.md` §三 S02 节（gd_king 武器池的 sharedFx，
        //      即「原版真的在这些攻击上挂这些资产」——语义正确性的权威）；
        //   ② 本机资产清单：`valheim_Data/StreamingAssets/SoftRef/manifest_extended`（Valheim 1.0.21）。
        //      本次逐条 grep 实测（行号为 2026-12-04 实测值；改版本后同一条 grep 可复核存在性）：
        //        vfx_gdking_stomp          :33496  Assets/Characters/Greydwarf_king/fx/vfx_gdking_stomp.prefab
        //        sfx_gdking_footstep       :51433  Assets/Characters/Greydwarf_king/fx/sfx_gdking_footstep.prefab
        //        sfx_gdking_rock_destroyed :41842  Assets/Characters/Greydwarf_king/fx/sfx_gdking_rock_destroyed.prefab
        //        sfx_gdking_scream         :12676  Assets/Characters/Greydwarf_king/fx/sfx_gdking_scream.prefab
        //          （咆哮资产名单源已搬至 BossRoarRules.ElderScreamSfxPrefab，此处仅留取证记录）
        //        sfx_gdking_spawn          :7924   Assets/Characters/Greydwarf_king/fx/sfx_gdking_spawn.prefab
        //      命令：`grep -n "<名字>" valheim_Data/StreamingAssets/SoftRef/manifest_extended`
        //      （在 Valheim 安装根目录执行）。
        //   ③ 运行时仍有兜底：注册表取不到即走 `m_prefabs` 线性回落（三审 G2），再取不到才告警一次并跳过。
        //
        // **已知视觉缺口（F5 登记）**：同目录还存在 `fx_gdking_rootspawn`（:23107）——原版召根的**起手视觉**；
        //   本波只接了 `sfx_gdking_spawn` 音效，**未接该视觉**（端内若觉得「召根有声无影」，缺口就在这里，另立单补）。

        /// <summary>
        /// 原版践踏视觉 prefab（`gd_king_stomp` 攻击的 trigger 之一；清单实证 :33496）。
        /// 结构取证实测：标准联网 fx（ZNetView 非持久 + TimedDestruction + 粒子群），
        /// 与 m10 吐息同族 ⇒ 克隆时按 <see cref="ShouldStripComponent"/> 剥联网/限时/震屏。
        /// </summary>
        public const string StompVfxPrefab = "vfx_gdking_stomp";

        /// <summary>原版践踏脚步声（stomp trigger 之一；先于岩石迸裂声；清单实证 :51433）。</summary>
        public const string StompSfxPrefab = "sfx_gdking_footstep";

        /// <summary>原版践踏岩石迸裂声（stomp trigger 之一；清单实证 :41842）。</summary>
        public const string StompRockSfxPrefab = "sfx_gdking_rock_destroyed";

        /// <summary>原版召根起手音效（`gd_king_rootspawn` 的 start；FrozenKing_p3 召触手也借它；清单实证 :7924）。</summary>
        public const string RootSpawnSfxPrefab = "sfx_gdking_spawn";

        // ---------------- 存活秒数（克隆体寿命由 mod 单源管；原版 TimedDestruction 已剥） ----------------

        /// <summary>
        /// 践踏视觉克隆体的存活秒数。**保守上限**：原版该 fx 的粒子寿命/TimedDestruction 时长未单独取证
        /// （取证表只登记了它存在），取 8 秒覆盖常见地面尘土/石屑时长；到期由
        /// <c>ZNetDestroyUtil.ScheduleDestroy</c> 统一收尾（绝不裸 Destroy）。
        /// 端内若发现某簇粒子被切掉再放宽这一处（单源）。
        /// </summary>
        public const float StompVfxLifetimeSeconds = 8f;

        /// <summary>音效克隆体存活秒数（与 <c>SkillSounds.PlayPrefab</c> 的 4 秒同口径）。</summary>
        public const float SfxLifetimeSeconds = 4f;

        /// <summary>
        /// 践踏演出的最小间隔（秒）。原版 `gd_king_stomp` 是**独立一招**（`aiRange=3 / aiInterval=5`，5 秒一次），
        /// 而真身左键「缠绕」是 0.9s CD 的轻击 ⇒ 不加间隔就会「每次平A都震地」，与原版节奏完全不像。
        /// 取原版 aiInterval = 5s：平A连击时约每 5 秒见一次震地，单次施放照常演。
        /// </summary>
        public const float StompPresentationIntervalSeconds = 5f;

        /// <summary>
        /// 距上次践踏演出是否已过间隔（纯函数，零 Unity；`secondsSinceLast` 为负/NaN 时放行＝首帧必演）。
        /// 消费点：<c>DdElderSkillFx.PlayStomp</c> 的节流门（状态在运行时，判据在此单源）。
        /// </summary>
        public static bool IsStompCooldownElapsed(double secondsSinceLast)
        {
            if (double.IsNaN(secondsSinceLast) || secondsSinceLast < 0d) return true;
            return secondsSinceLast >= StompPresentationIntervalSeconds;
        }

        // ---------------- 锚点（米；全部相对施法者/生成点） ----------------

        /// <summary>践踏视觉锚点：脚下地面（原版 stomp 以 boss 自身为中心，`height=0`）。</summary>
        public const float StompAnchorUpMeters = 0f;

        /// <summary>召根音效锚点：贴地 0.2 米（原版 SpawnAbility `snapToTerrain=1 groundOffset=0.2`）。</summary>
        public const float RootSpawnAnchorUpMeters = 0.2f;

        // ---------------- 克隆侧剥离名单（转发 m10 单源，禁第二份） ----------------

        /// <summary>
        /// 该组件类型名要不要在 staging（非激活）里剥掉——**直接转发 m10 单源**
        /// <see cref="DragonBreathFxRules.ShouldStripComponent"/>（名单本体：`ZNetView` / `ZSyncTransform` /
        /// `TimedDestruction` / `CamShaker`）。为什么复用而不是自建第二份：m10 三审 S6 已把该名单的语义
        /// 从「玩家侧」泛化成「克隆侧」（吐息 + 投射物造型都吃它），本波是第三个消费点；
        /// 禁止在这里再抄一份名字表（同语义两处各写 = 改一处漏一处）。
        /// </summary>
        public static bool ShouldStripComponent(string componentTypeName)
        {
            return DragonBreathFxRules.ShouldStripComponent(componentTypeName);
        }

        // ---------------- 门控（两个演出入口，判据全部在这里判完；咆哮门控在 BossRoarRules.RoarSfxFor） ----------------

        /// <summary>
        /// 施法者是不是古树长老：去首尾空白后 <b>Ordinal</b> 精确等于 <see cref="ElderSoulId"/>。
        /// 不做大小写折叠、不做前缀/包含匹配——宁可「存档 id 不规范时不上演出」，也绝不误伤别的 Boss。
        /// </summary>
        public static bool IsElderSoul(string casterSoulId)
        {
            if (string.IsNullOrEmpty(casterSoulId)) return false;
            return string.Equals(casterSoulId.Trim(), ElderSoulId, StringComparison.Ordinal);
        }

        /// <summary>
        /// 本次施放该不该上「原版践踏」演出：**真身期** + 施法者是 S02 + 技能行是 <see cref="StompSkillId"/>。
        ///
        /// 为什么必须有 <paramref name="trueBodyActive"/> 这一键：`S02_A06` 是**普通形态也在用的**玩家魂技
        /// （S02 常驻左键），只在真身期才该有「原版 Boss 践踏」的排面；若不加这一键，玩家平时按左键都会在脚下
        /// 炸一坨原版 Boss 尘土 ⇒ 普通形态观感被越界改动。
        /// **宿主实传 <c>SkillTrueBodyState.IsActive(ctx.Soul)</c>**（层 2 真身态口径：`Time.time &lt; TrueBodyUntil`，
        /// 单源在 `src/SkillSystem.cs` 的 `SkillTrueBodyState`）。**禁止**改用第 0 层专用的
        /// `TrueBodyInput.IsActive`（它额外要求「本魂有怪物技映射」，器/辅助恒 false，且双口径铁律禁止
        /// 层 2 代码读 `TrueBodyInput`）——铁律锁在 `tests/SkillTrueBodyVariantWiringTests.LayerTwo_Code_ReadsNoTrueBodyInput`，
        /// 本波实传值由 `tests/ElderRealUnitWiringLockTests.PresentationHooks_UseCasterSoulId_SkillId_AndTrueBodyGate` 钉住。
        /// </summary>
        public static bool ShouldPlayStomp(string casterSoulId, string skillId, bool trueBodyActive)
        {
            if (!trueBodyActive) return false;
            return IsElderSoul(casterSoulId) && IsSkill(skillId, StompSkillId);
        }

        /// <summary>
        /// 本次召唤该不该上「原版召根起手」演出：施法者是 S02 且机制键是 <see cref="RootSpawnMechanicKey"/>。
        /// **不需要真身期第三键**：机制位（槽 1）只在真身期可达——`TrueBodyInput` 的槽位施放入口挂在真身窗口上，
        /// 普通形态没有机制位按键（与 A06/A07 两条技能行不同，那两个普通形态也能放）。
        /// </summary>
        public static bool ShouldPlaySpawnRoots(string casterSoulId, string mechanicKey)
        {
            if (!IsElderSoul(casterSoulId)) return false;
            if (string.IsNullOrEmpty(mechanicKey)) return false;
            return string.Equals(mechanicKey.Trim(), RootSpawnMechanicKey, StringComparison.Ordinal);
        }

        private static bool IsSkill(string skillId, string expected)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            return string.Equals(skillId.Trim(), expected, StringComparison.Ordinal);
        }
    }
}
