using System;

namespace DouluoDalu
{
    // ============================================================================================
    // m14 S01 赤血灵鹿（Eikthyr）演出对齐波：真身「冲撞 / 践踏」接**原版** Eikthyr 演出
    // （`fx_eikthyr_forwardshockwave` 冲撞冲击波 / `fx_eikthyr_stomp` 践踏波纹）的纯规则单源。
    //
    // 零 UnityEngine / 零 IO：宿主层（`src/EikthyrFx.cs` 生成链 + `src/SoulSkillFx.cs` 落点）
    // 只许从这里取名字、判据与存活秒数，xUnit 直接断言本文件的真值表与常量。
    //
    // 为什么必须有这一层（照 m10 `DragonBreathFxRules` 的同类防线）：
    //  · **资产名 / 技能行 / 存活秒数单源**：宿主层不许再抄一份字面量，免得「改了 prefab 名
    //    只改一处」这类断环（本仓三大断环之一：同语义两处各写）。
    //  · **门控三段都在一个入口判完**：宿主层不得自己拼条件（防「两处各写、改一处漏一处」）。
    //
    // 门控三段的来由（缺一段都会打歪）：
    //  ① **施法者 soulId == S01**（不是 `plan.WuhunId`）：`active_skill_defs.csv` 的行归属是
    //     `wuhun_id`，「同一行被别的武魂借去施放」在本仓是既有事实（m10 的 S08 借 S04_A04 即先例）。
    //     按 `plan.WuhunId` 门控 = 借行者一起演原版鹿的冲击波。
    //  ② **技能行**：本波只对齐原版 3 招里「真身找得到对应」的两招 ——
    //     `S01_A01` 雷角冲撞（`dash_move distance=6` 正向突进 ⇒ 原版 charge 的位移语义）
    //     → 冲击波；`S01_A09` 雷域（真身槽 2，圆形落点领域 ⇒ 原版 stomp 的 Area ray10 语义）
    //     → 跺地波纹。**按 skillId 而不是按 VFX 预设**：预设是表现表的软标签（可被表现覆盖层改），
    //     技能行才是「这一招是什么」的硬身份；且用预设还得在宿主层再抄一份预设字样。
    //  ③ **真身怪物技施放中**（`TrueBodyInput.IsMonsterSkillCastActive`）：本波对齐的是**真身**演出，
    //     普通形态施放保持原样；更关键的是挡住「机制位借用同一行伤害计划」的重复触发 ——
    //     S01 雷电齐射（`S01_volley`）借的正是 `S01_A09` 这张计划，落雷逐点
    //     `SkillPrimitiveRunner.Execute` 会再进一次演出链，而机制位**不置**该标记（刻意口径），
    //     于是「一次齐射 N 个落点各跺一次脚」这种荒谬叠加不会发生。
    //
    // 伤害类型处置（本波零改动，如实申报）：原版武器 `Eikthyr_stomp` 的 `shared.m_damages` 实测
    // **lightning 15**（取证存档 boss-carrier-forensics.md §一），而真身 `S01_A09` 的效果块已是
    // `damage:type=lightning` + `dot:type=lightning` ⇒ **类型本就与原版一致，数值走 mod 计划总量×倍率
    // 的既有口径**（原版 15 属参考值，不进 mod 数值面）。因此本波不引入任何平衡面改动。
    // ============================================================================================

    /// <summary>
    /// 真身 S01 该演哪一出原版演出。`None` = 不演（宿主据此零动作）。
    /// </summary>
    public enum EikthyrFxKind
    {
        /// <summary>不演：施法者不是 S01 / 不是这两行技能 / 不是真身怪物技施放。</summary>
        None = 0,

        /// <summary>原版冲撞冲击波 `fx_eikthyr_forwardshockwave`（对应 `S01_A01` 雷角冲撞）。</summary>
        ChargeShockwave = 1,

        /// <summary>原版践踏波纹 `fx_eikthyr_stomp`（对应 `S01_A09` 雷域）。</summary>
        Stomp = 2,
    }

    /// <summary>
    /// 真身 S01 原版演出的门控、资产名与存活秒数单源。
    /// </summary>
    public static class EikthyrFxRules
    {
        /// <summary>赤血灵鹿的武魂 id（门控第一段的唯一权威；比对口径见 <see cref="IsEikthyr"/>）。</summary>
        public const string EikthyrSoulId = "S01";

        /// <summary>
        /// 冲撞演出对应的技能行：`S01_A01`「雷角冲撞」—— `active_skill_defs.csv` 里 S01 唯一的
        /// `dash_move`（`distance=6`）正向突进行，即原版 `Eikthyr_charge`（`attack2`，Horizontal 45°/20，
        /// 位移攻击）在 mod 侧的对应形态。真身左键（0.9s CD）。
        ///
        /// <b>与取证表的分歧及理由（重要，别按表改回去）</b>：
        /// `boss-attack-inventory.md` §三 S01② 的对照行写「charge → 雷鹿奔袭 S01_A04」，那是按**技能名**猜的；
        /// 本波按**投送形态**取证后改挂 `S01_A01`，因为：① `S01_A01` 是 S01 里**唯一 `dash_move`**（位移 = 原版
        /// charge 的本体特征，原版 45°/range20 是位移突进攻击）；② `S01_A04` 雷鹿奔袭是
        /// `enemy_circle_point` + `chain_jump`（指定点、最多 5 目标连锁、**零位移、零方向性**），挂冲击波会读成
        /// 「远程雷爆」而不是「撞过去」。监工 2026-12-04 已拍板按本行落，inventory 那句陈旧措辞由监工另单订正。
        /// 锁：`S01A01_RowIsEikthyrDashMove_ChargeShape` + `S01DashMoveRows_AreExactlyA01_…`。
        /// </summary>
        public const string ChargeSkillId = "S01_A02a";

        /// <summary>
        /// 践踏演出对应的技能行：`S01_A09`「雷域」—— 真身槽 2；`persistent_zone` 圆形落点领域，
        /// 即原版 `Eikthyr_stomp`（Area 90°/range3/ray10 圆形多目标 + trigger 演出）在 mod 侧的
        /// 形态近似（取证存档 boss-attack-inventory.md §三 S01 已判「形态近似」）。
        /// </summary>
        public const string StompSkillId = "S01_A09a";

        /// <summary>
        /// 原版冲撞冲击波 prefab 名（`ZNetScene.GetPrefab` 运行时命中，取证 boss-carrier-forensics.md §一：
        /// 根 = ZNetView + TimedDestruction + CamShaker；PS×3（lightning×2 + shockwave_plane）+ 点光
        /// （冰蓝 0.227/0.783/1，LightFlicker）+ ZSFX `sfx_shockwave`）。注意**不是** `vfx_` 前缀——
        /// 原版 Boss 技能 fx 用 `fx_`，别按 `vfx_` 惯例猜名。
        /// </summary>
        public const string ChargeShockwavePrefab = "fx_eikthyr_forwardshockwave";

        /// <summary>
        /// 原版践踏波纹 prefab 名（同上取证：根 = ParticleSystem + ParticleSystemRenderer + ZNetView +
        /// TimedDestruction + CamShaker；PS×6（lightning/shockwave/shockwave_plane/poff_ring/vfx_RockHit）
        /// + 冰蓝点光 range20 + ZSFX×2）。
        /// </summary>
        public const string StompPrefab = "fx_eikthyr_stomp";

        /// <summary>
        /// 克隆实例的存活秒数：**取原版两个 fx 自己的 <c>TimedDestruction.timeout</c> 实测值 10s**
        /// （取证 §一，两者同为 10）。把它当我们的回收时刻有两重好处：① 与「原版自己多久收工」逐秒一致，
        /// 绝不提前把还在飞的粒子一刀切掉；② <c>TimedDestruction</c> 已按范式在 staging 里剥掉（否则它
        /// 会与我们的存活秒数打架），所以这个数字必须由我们接过来——单源就在这里。
        /// </summary>
        public const float OriginalTimedDestructionSeconds = 10f;

        /// <summary>
        /// 施法者是不是赤血灵鹿（门控第一段）。口径：去掉首尾空白后 <b>Ordinal</b> 精确等于
        /// <see cref="EikthyrSoulId"/> —— 不做大小写折叠、不做前缀/包含匹配：宁可「存档里 id 不规范时
        /// 不出原版演出」，也绝不误伤借行的其它武魂。
        /// </summary>
        public static bool IsEikthyr(string casterSoulId)
        {
            if (string.IsNullOrEmpty(casterSoulId)) return false;
            return string.Equals(casterSoulId.Trim(), EikthyrSoulId, StringComparison.Ordinal);
        }

        /// <summary>
        /// 本次施放该演哪一出原版演出。三段门控（施法者 soulId / 技能行 / 真身怪物技施放中）在这里一次判完，
        /// 宿主层只消费返回值，不得自己拼条件。任一段不满足 ⇒ <see cref="EikthyrFxKind.None"/>。
        /// </summary>
        /// <param name="casterSoulId">施法者自己的武魂 id（`ctx.Soul.SoulId`），**不是** `plan.WuhunId`。</param>
        /// <param name="skillId">本次施放的技能行 id（`SoulSkillFx.ResolveSkillId(ctx)` 口径，与表现行同源）。</param>
        /// <param name="trueBodyMonsterCast">
        /// 本次是否处于「真身怪物技 CSV 施放」中（`TrueBodyInput.IsMonsterSkillCastActive`）。
        /// 机制位（雷电齐射等）**不置**该标记，因此借同一行计划的机制落雷不会重复演跺地。
        /// </param>
        public static EikthyrFxKind ResolveFxKind(string casterSoulId, string skillId, bool trueBodyMonsterCast)
        {
            if (!IsEikthyr(casterSoulId)) return EikthyrFxKind.None;
            if (!trueBodyMonsterCast) return EikthyrFxKind.None;
            if (string.IsNullOrEmpty(skillId)) return EikthyrFxKind.None;

            string id = skillId.Trim();
            if (string.Equals(id, ChargeSkillId, StringComparison.Ordinal)) return EikthyrFxKind.ChargeShockwave;
            if (string.Equals(id, StompSkillId, StringComparison.Ordinal)) return EikthyrFxKind.Stomp;
            return EikthyrFxKind.None;
        }

        /// <summary>
        /// 该演出对应的原版 prefab 名；<see cref="EikthyrFxKind.None"/> 返回空串（宿主据此零动作，
        /// 绝不拿空名去 <c>GetPrefab</c>）。
        /// </summary>
        public static string PrefabFor(EikthyrFxKind kind)
        {
            switch (kind)
            {
                case EikthyrFxKind.ChargeShockwave: return ChargeShockwavePrefab;
                case EikthyrFxKind.Stomp: return StompPrefab;
                default: return "";
            }
        }
    }
}
