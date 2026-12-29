using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// S04 冰霜龙母「咆哮」演出运行时（m14 S04 片 2）。
    ///
    /// <para>
    /// 原版事实（取证见 <see cref="BossRoarRules"/> 文件头与 boss-carrier-forensics.md §四）：
    /// dragon_taunt 是 <c>type=None / damages=0</c> 的纯演出攻击，sharedFx 只有
    /// <c>trigger=[sfx_dragon_scream]</c>，**没有任何视觉 prefab**，原版演出 = 角色动画 attack_taunt + 一声龙吼。
    /// 所以 mod 侧「原版对齐」= 播原版音效 + 触发动画，**不自产视觉**（自造冰雾环之类反而是自创演出）。
    /// </para>
    ///
    /// <para>
    /// 动画触发两路按档内候选序试（谁有参数谁响应，都没有就只出声），**克隆体优先**：
    /// ① 真身克隆体（<c>DdTrueFormAnimDriver</c>）的 <c>attack_taunt</c> —— 真身期玩家本体模型被隐藏、观感全由克隆体承担，
    ///    顺序反了会把 trigger 打在看不见的骨架上（命中成功但屏幕无变化）；
    /// ② 玩家人形 Animator 的 <c>emote_roar</c>（Valheim 表情动作白名单内，PresentationResourceCatalog 已锁）——
    ///    非真身期（没有克隆体）自然回落到这一路。
    /// 两路参数集不同，故逐个试、全部落空就只保留音效（诚实，不假装播了动作）；
    /// 候选序的单源在 <see cref="BossRoarRules.RoarFor"/> 返回的档里，本类**不硬写顺序**。
    /// </para>
    ///
    /// <para>
    /// 远端可见性：与全仓其它 Boss 机制演出同口径 —— 仅本机（<c>BroadcastSkillCastVisual</c> 仍是 M7-05 的空接口）。
    /// 机制键轴音效走 <c>DdVanillaFxClone.SpawnAt</c>（staged 克隆 + 三级回落取件 + 剥离 ZNetView/ZSyncTransform/
    /// TimedDestruction/CamShaker），与技能行轴 <see cref="PlaySkillRow"/> 同一条播放路径：实例不建 ZDO，队友听不到。
    /// 双人联机时队友听不到这声吼，归 M7-05 广播出口统一收口，本波不新增 RPC（红线）。
    /// </para>
    /// </summary>
    public static class BossRoarRuntime
    {
        /// <summary>
        /// 按机制键播一次咆哮演出。未登记咆哮档的机制键（绝大多数）直接返回 false 且**零日志零开销**——
        /// 这个调用点位于机制分派主链上，绝不能给无关机制刷日志。
        /// 返回 true = 至少播出了音效或触发了一个动画。
        /// </summary>
        public static bool TryPlay(Player caster, string mechanicKey)
        {
            BossRoarProfile profile = BossRoarRules.RoarFor(mechanicKey);
            if (!profile.Enabled || caster == null) return false;

            bool played = false;

            if (!string.IsNullOrEmpty(profile.SoundPrefab))
            {
                // 走既有 staged 克隆（三级回落取件 + 剥离联网/限时/震屏），与技能行轴 PlaySkillRow 同路径、确定仅本机。
                // 不注入音量/音高 ⇒ 保留原版 prefab 作者设定（S04 档值本为 1/1 = 原样，无听感损失）。
                // 先取件判空再生成：保留 played |= 的失败诚实（取不到 prefab 不虚报 true，技能本体行为零变化）。
                if (VanillaAssetLookup.Resolve(profile.SoundPrefab) != null)
                {
                    DdVanillaFxClone.SpawnAt(profile.SoundPrefab,
                        caster.transform.position + Vector3.up * BossRoarRules.DragonRoarSfxUpMeters,
                        caster.transform.rotation,
                        BossRoarRules.TauntSfxLifetimeSeconds);
                    played = true;
                }
            }

            bool animFired = false;
            for (int i = 0; i < profile.AnimTriggers.Count && !animFired; i++)
            {
                string trigger = profile.AnimTriggers[i];
                if (string.IsNullOrEmpty(trigger)) continue;
                animFired = TriggerOnTrueFormClone(trigger) || TriggerOnPlayer(caster, trigger);
            }
            played |= animFired;

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Roar] key=" + mechanicKey + " sound=" + profile.SoundPrefab
                    + " anim=" + (animFired ? "on" : "none"));
            }
            return played;
        }

        /// <summary>
        /// 按 CSV 技能行播一次咆哮音效（m14 S05 合并协调：技能行轴入口，与 <see cref="TryPlay"/> 机制键轴
        /// 同表 BossRoarRules、同一语义的两个触发路径）。门控（真身态 ∧ 施法者 soulId ∧ skillId）全在
        /// Core 单一谓词 <see cref="BossRoarRules.RoarSfxFor"/>；未登记行零日志零开销返回。
        /// 播放走 <c>DdVanillaFxClone.SpawnAt</c>（staged 克隆 + 三级回落取件 + 剥离联网/限时/震屏）：
        /// 部分原版咆哮 sfx 属「被引用但未注册」资产，走 SkillSounds.PlayPrefab 的注册表取件会漏；
        /// 动画面由 CSV 表现行 anim_spec 承担（S05_A07=emote_roar），本入口不打动画 trigger（与机制键轴不同）。
        /// 音效按原版 prefab 自身音量/音高播放（不注入），故无第二份钳制；机制键轴自 2026-12-16 起同样走
        /// staged 克隆（A3 方案 B），两轴都不再消费档值 Volume/Pitch（钳制单源仍留在 SkillCastVisualRules，
        /// 经 BossRoarRules.ClampVolume/ClampPitch 转发，供档表口径/单测断言）。
        /// </summary>
        public static void PlaySkillRow(Player caster, string casterSoulId, string skillId, bool trueBodyActive)
        {
            string sfx = BossRoarRules.RoarSfxFor(casterSoulId, skillId, trueBodyActive);
            if (sfx.Length == 0 || caster == null) return;

            DdVanillaFxClone.SpawnAt(sfx,
                caster.transform.position + Vector3.up * BossRoarRules.TauntSfxUpMeters,
                caster.transform.rotation,
                BossRoarRules.TauntSfxLifetimeSeconds);

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Roar] row=" + casterSoulId + "|" + skillId + " sound=" + sfx);
            }
        }

        /// <summary>真身克隆体上试打 trigger（真身期观感主体；没有激活克隆体/没有该参数 → false）。</summary>
        private static bool TriggerOnTrueFormClone(string trigger)
        {
            try
            {
                return DdTrueFormAnimDriver.TriggerAllActive(trigger);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Roar] 克隆体动画触发失败：" + e.Message);
                return false;
            }
        }

        /// <summary>玩家人形 Animator 上试打 trigger（参数不存在就不打，绝不硬 SetTrigger 触发 Unity 警告刷屏）。</summary>
        private static bool TriggerOnPlayer(Player caster, string trigger)
        {
            try
            {
                var anim = caster.GetComponentInChildren<Animator>();
                if (anim == null) return false;
                var ps = anim.parameters;
                for (int i = 0; i < ps.Length; i++)
                {
                    if (ps[i].type != AnimatorControllerParameterType.Trigger) continue;
                    if (!string.Equals(ps[i].name, trigger, StringComparison.Ordinal)) continue;
                    anim.SetTrigger(trigger);
                    return true;
                }
                return false;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Roar] 玩家动画触发失败：" + e.Message);
                return false;
            }
        }
    }
}
