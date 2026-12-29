using System;

namespace DouluoDalu
{
    // ============================================================================================
    // A-1（联机表现 A · 缺陷1 残余）：远端施放时要「附加原版演出」的纯规则组合单源。
    //
    // 本地链路（SoulSkillFx.SpawnPresentationVfx:470-510）在 SpawnPresetVfx 之前挂 4 个原版附加演出：
    //   ① DdDragonBreathFx.Play（S04 吐息 cone，门控 DragonBreathFxRules.ShouldPlayBreath）
    //   ② DdEikthyrFx.PlayForSkill（S01 冲撞/践踏，门控 EikthyrFxRules.ResolveFxKind 三段：soulId + 技能行 + 真身怪物技施放中）
    //   ③ DdElderSkillFx.PlayStomp（S02 缠绕践踏，门控 ElderSkillFxRules.ShouldPlayStomp：soulId + 技能行 + 真身态）
    //   ④ BossRoarRuntime.PlaySkillRow（S05/S02 咆哮音效，门控 BossRoarRules.RoarSfxFor：soulId + 技能行 + 真身态）
    //
    // 本文件**只做组合与判定顺序**（零 Unity，xUnit 直测），不重写任何既有 Core 谓词的条件——
    // 四条门控仍各自调用原单源（改门控只改那边一处，禁同语义两处各写）。
    // 空/脏输入一律 fail-closed 返回 None（宁可不播，绝不误播）。
    //
    // 顺序（由宿主按本地顺序执行）：breath → eikthyr(charge/stomp) → elder → roar → SpawnPresetVfx。
    // ============================================================================================

    /// <summary>远端附加原版演出的位标志（一次施放可同时命中多项；0 = 无附加演出）。</summary>
    [Flags]
    public enum RemoteAttachedFxKind
    {
        None = 0,
        /// <summary>S04 龙母吐息原版冰雾/音效（DdDragonBreathFx.Play）。</summary>
        Breath = 1 << 0,
        /// <summary>S01 赤血灵鹿冲撞冲击波（DdEikthyrFx.Play(ChargeShockwave, ...)）。</summary>
        EikthyrCharge = 1 << 1,
        /// <summary>S01 赤血灵鹿践踏波纹（DdEikthyrFx.Play(Stomp, ...)）。</summary>
        EikthyrStomp = 1 << 2,
        /// <summary>S02 古树长老践踏（DdElderSkillFx.PlayStomp）。</summary>
        ElderStomp = 1 << 3,
        /// <summary>S05/S02 咆哮原版音效（BossRoarRuntime.PlaySkillRow）。</summary>
        RoarRow = 1 << 4,
    }

    /// <summary>
    /// 远端施放附加原版演出的纯组合单源（宿主 CoopSyncManager.PlayRemoteCastVisual 消费）。
    /// </summary>
    public static class RemoteCastAttachedFxRules
    {
        /// <summary>
        /// 组合本次远端施放应播的附加演出。
        /// <paramref name="casterSoulId"/> 取施法者自己的武魂 id（远端起自 ZDO 视觉镜像 <c>ReadVisualZdo(caster).SoulId</c>，
        /// <b>禁用</b>载荷 <c>WuhunId</c>：借行技能里恒为原行武魂，会误伤）；空/全是空白 ⇒ 不播任何附加演出。
        /// <paramref name="skillId"/> 空/全是空白 ⇒ None（远端 Ex 包 skill_id 本就非空，见 TryParse 拒收）。
        /// </summary>
        public static RemoteAttachedFxKind Plan(string casterSoulId, string skillId, string preset,
            bool trueBodyActive, bool trueBodyMonsterCast)
        {
            if (string.IsNullOrWhiteSpace(casterSoulId)) return RemoteAttachedFxKind.None;
            if (string.IsNullOrWhiteSpace(skillId)) return RemoteAttachedFxKind.None;

            string soul = casterSoulId.Trim();
            string sid = skillId.Trim();
            RemoteAttachedFxKind plan = RemoteAttachedFxKind.None;

            if (DragonBreathFxRules.ShouldPlayBreath(soul, preset))
                plan |= RemoteAttachedFxKind.Breath;

            switch (EikthyrFxRules.ResolveFxKind(soul, sid, trueBodyMonsterCast))
            {
                case EikthyrFxKind.ChargeShockwave:
                    plan |= RemoteAttachedFxKind.EikthyrCharge;
                    break;
                case EikthyrFxKind.Stomp:
                    plan |= RemoteAttachedFxKind.EikthyrStomp;
                    break;
            }

            if (ElderSkillFxRules.ShouldPlayStomp(soul, sid, trueBodyActive))
                plan |= RemoteAttachedFxKind.ElderStomp;

            if (!string.IsNullOrEmpty(BossRoarRules.RoarSfxFor(soul, sid, trueBodyActive)))
                plan |= RemoteAttachedFxKind.RoarRow;

            return plan;
        }

        /// <summary>组合结果里是否含某一项（None 恒 false）。</summary>
        public static bool Has(RemoteAttachedFxKind plan, RemoteAttachedFxKind kind)
        {
            if (kind == RemoteAttachedFxKind.None) return false;
            return (plan & kind) == kind;
        }
    }
}
