using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // 兽武魂附体：开关式，提供体型/肤色/护甲/生命/移速加成
    // 护甲补丁已统一收口至 CombatPatches.cs (PatchCombatBodyArmor)
    // 附体属性增益（伤害 / 固定护甲 / 生命上限）全部注册进 StatusLedger（源前缀 form:beast:），
    // 不再保留散装静态字段，避免账本与旧字段双重叠加或绕过账本。
    public static class BeastForm
    {
        public static bool Active;
        public static float EndsAt;
        public static float ReadyAt;
        public static float TrueBodyScale = 1f;

        private static Scale3 s_origScale = Scale3.One;
        private static bool s_origSampled;
        private static string s_lastSoul = "";
        private static float s_formScale = 1f;
        private static StatusLedger s_ledger;
        // M8 点数池波：附体 vitals 源键全部上提到 Core（BeastFormRules.Source*），宿主不再持有第二份常量表；
        // 池内写入单源走 Core 的 SoulGrowthRules.ApplyBonusToLedger（m8-vitalguard 护栏波，form:beast: 前缀内逐维），
        // 移速固定 10% 仍留宿主写入；撤销仍按前缀整体清。

        public static void Toggle(Player player, SoulState soul)
        {
            if (player == null || player.IsDead() || soul == null) return;
            // M5-03 S2 拍板 3：真身期禁附体切换（避免附体缩放/染色与真身形态叠加冲突）。
            if (Time.time < soul.TrueBodyUntil)
            {
                DouluoPlugin.ShowMsg("真身期无法切换附体");
                return;
            }
            if (!soul.IsAwakened || !BeastFormRules.IsBeastLike(soul.SoulCategory))
            {
                DouluoPlugin.ShowMsg("当前武魂不是兽武魂或 Boss 武魂");
                return;
            }
            // 切片十e：收放冷却双向门禁——切换（开→关、关→开）后 CD 内再切换一律拒绝（Enter/Exit 均置 ReadyAt=now+cd）。
            if (BalanceClampRules.InCooldown(Time.time, ReadyAt))
            {
                DouluoPlugin.ShowMsg("兽武魂收放冷却中（" + (ReadyAt - Time.time).ToString("0") + " 秒）");
                return;
            }
            if (Active)
            {
                Exit(player, "取消附体");
                return;
            }
            Enter(player, soul);
        }

        // silent（truebody-forceform ①，尘 2026-12-07 拍板）：true = 只跳过末尾那条 Center 提示，
        // 冲击波双环 / 幻觉吼叫 / 附体爪 / 属性账本一律照旧。默认 false，历史调用点零改动。
        public static void Enter(Player player, SoulState soul, bool silent = false)
        {
            if (player == null || player.IsDead() || soul == null) return;
            // M5-03 S2 拍板 3：真身期禁附体开启（避免与真身形态叠加冲突）。
            if (Time.time < soul.TrueBodyUntil)
            {
                DouluoPlugin.ShowMsg("真身期无法开启附体");
                return;
            }
            // 双保险：附体只对兽武魂 / Boss 武魂开放（器武魂走 ActivateSoulWeapon 召唤）
            if (!BeastFormRules.IsBeastLike(soul.SoulCategory)) return;
            try
            {
                float secs = DouluoPlugin.CfgBeastFormSeconds.Value;
                if (secs < 0f) secs = 0f;
                float cd = BalanceClampRules.BeastFormCooldown(DouluoPlugin.CfgBeastFormCooldown != null ? DouluoPlugin.CfgBeastFormCooldown.Value : 1f);

                bool wasActive = Active;
                bool trueBodyActive = TrueBodyScale > 1.0001f;
                Active = true;
                EndsAt = secs > 0f ? Time.time + secs : float.MaxValue;
                ReadyAt = Time.time + cd;

                // 仅在「既未附体也未开真身」的自然状态下采样原始体型基准：
                // 重复 Enter 绝不把已经放大的体型覆盖成基准（否则越开越大），
                // 未采样或数值不可用时由 SanitizeOrigin 回落 1 倍。
                if (BeastScaleRules.ShouldSampleOrigin(wasActive, trueBodyActive))
                {
                    s_origScale = SampleLocalScale(player);
                    s_origSampled = true;
                }
                s_formScale = BeastFormRules.FormScale(soul.SoulId);
                RefreshScale(player);

                float duration = secs > 0f ? secs : float.PositiveInfinity;
                ApplyBonus(player, soul, duration, DouluoPlugin.BuildSoulGrowthConfig());

                ApplyTint(player, soul.SoulId);
                // 三态模式（本地玩家自身表现）：phantom 态不挂部件（只显虚影），parts/both 态才挂；
                // 远端玩家渲染统一新语义：附体不挂部件（染色+放大走 SyncRemoteVisual，虚影走 SpiritPhantom.SyncRemote），不受本地 mode 影响。
                if (PhantomRules.ModeShowsParts(SpiritPhantom.CurrentMode))
                {
                    BeastMorph.ApplyPartial(player, soul);
                }
                else
                {
                    // 防御：模式切到 phantom 时若残留部件（如未走 Exit 的异常路径），确保清除零残留
                    BeastMorph.ClearPartial(player);
                }

                // 本地仪式感（m4-02 切片 C1）：程序化冲击波双环（爆发+扩散）。
                // M7-05 精修 r1：兽武魂开魂音效改由怪物本体吼叫（SpiritPhantom.Show → PlayRoar 播 m_roarClip）；
                // 冲击波双环视觉保留，不再播通用仪式声。
                // 仅本地玩家执行：远端形态重建（SyncRemoteVisual / SpiritPhantom.SyncRemote）绝不播声音/粒子。
                if (player == Player.m_localPlayer)
                {
                    try
                    {
                        Color tint = TintColor(soul.SoulId);
                        DdNovaRing.Spawn(player.transform.position + Vector3.up * 0.9f, tint, 1.85f, 0.38f);
                        DdNovaRing.Spawn(player.transform.position + Vector3.up * 0.9f, tint, 2.6f, 0.62f);
                    }
                    catch (Exception e) { DouluoPlugin.Log.LogWarning("BeastForm morph fx failed: " + e.Message); }
                }

                SkillSystem.ActivateFormClaws(soul, player);
                s_lastSoul = soul.SoulId;
                // 武魂拟态（虚影替身）：开魂亮相数秒后消散（mode=parts 时 SpiritPhantom.Show 内部无操作）
                SpiritPhantom.Show(soul.SoulId);
                // 提示可静默（truebody-forceform ①）：真身强制开启附体时传 silent=true，
                // 避开与紧随其后的「武魂真身！…」连弹两条 Center 提示（原版 Center 消息排队，真身文案会被推迟）。
                // **只静默文案**：上面的冲击波双环、SpiritPhantom.Show 的幻想吼叫、爪与账本均不受影响。
                if (!silent)
                {
                    DouluoPlugin.ShowMsg("兽武魂附体：" + soul.SoulName + "（" + (secs > 0f ? (secs.ToString("0") + " 秒") : "开关式") + "，收放冷却 " + cd.ToString("0.0") + " 秒）");
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("BeastForm enter failed: " + e.Message); }
        }

        public static void Exit(Player player, string reason)
        {
            if (!Active) return;
            Active = false;
            EndsAt = 0f;
            try
            {
                var soul = SoulState.Local;
                var ledger = s_ledger ?? (soul != null ? soul.Ledger : null);
                if (ledger != null) ledger.RemoveBySourcePrefix(BeastFormRules.SourcePrefix);
                if (player != null && soul != null) StatusRuntimeAdapter.SyncMoveSpeed(player, soul);
                s_formScale = 1f;
                // 真身仍在时保持「原始体型 × 真身增幅」，绝不缩回 1 倍
                if (player != null) RefreshScale(player);
                // 只释放附体爪所有权：30 秒限时爪仍在有效期内时不会被误清
                SkillSystem.ReleaseFormClaws(player);
                ClearTint(player);
                BeastMorph.ClearPartial(player);
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("BeastForm exit failed: " + e.Message); }
            // 关魂即清虚影（幂等，无虚影时不报错）
            SpiritPhantom.Dismiss();
            ReadyAt = Time.time + BalanceClampRules.BeastFormCooldown(DouluoPlugin.CfgBeastFormCooldown != null ? DouluoPlugin.CfgBeastFormCooldown.Value : 1f);
            if (!string.IsNullOrEmpty(reason)) DouluoPlugin.ShowMsg("兽武魂附体结束：" + reason);
        }

        // 附体加值写入（M8 点数池波）：维度集随模板变化（敏攻/坦克/法伤/毒虫/飞行/机动 + B05/B20 微调）。
        // 逐维口径与写入门禁（0/NaN/±Inf 不入库，避免 HUD 出现 +0 格）单源在 Core：
        // SoulGrowthRules.ApplyBonusToLedger（m8-vitalguard 护栏波上提，宿主不再自写循环；
        // duration = 形参 = RemainingDuration 产物，兽侧条目 ExpiresAt 由行为测试接生产 helper 钉死）。
        // 生命走**定值** MaxHpFlat（MaxHpPct 只在 form:truebody:hp 保留）。
        private static void ApplyBonus(Player player, SoulState soul, float duration, SoulGrowthConfig config)
        {
            if (soul == null) return;
            s_ledger = soul.Ledger;
            var lockedConfig = config ?? DouluoPlugin.BuildSoulGrowthConfig();
            SoulGrowthBonus growth = BeastFormRules.BonusFor(soul.SoulCategory, soul.SoulId, soul.Level, lockedConfig);
            if (!string.IsNullOrEmpty(growth.FallbackNote))
            {
                DouluoPlugin.Log.LogWarning("[SoulGrowth] 附体 " + soul.SoulId + "（Lv" + soul.Level + "，环 " + soul.RingsAbsorbed + "）：" + growth.FallbackNote);
            }

            // 逐维写入走 Core 单源 helper：duration 只能透传形参（宿主方法体内不得出现其它
            // float 字面量，源码锁正向扫描钉死；器侧永久、兽侧剩余时长的语义由调用点锁保证）。
            // 拒写（-1）不得静默：否则附体期间账本零条目且日志无痕迹（与器侧同口径）。
            int written = SoulGrowthRules.ApplyBonusToLedger(
                soul.Ledger, growth, BeastFormRules.SourcePrefix, duration, soul.SoulName, Time.time);
            if (written < 0)
            {
                DouluoPlugin.Log.LogError("[SoulGrowth] 附体加值被 Core 写入入口拒收（前缀/时长/模板口径不符）："
                    + soul.SoulId + " 模板 " + growth.Template + "，本次写入 0 条");
            }

            // 移速例外：兽/Boss 附体恒 +10%，**不进池、不随等级成长**（器武魂无移速；真身 +30% 另层）
            float movePct = SoulGrowthRules.MoveSpeedPctFor(growth.Template);
            if (movePct > 0f)
            {
                soul.Ledger.Apply(new StatusRequest
                {
                    SourceKey = BeastFormRules.SourceMove,
                    DisplayName = "附体移速",
                    SourceLabel = soul.SoulName,
                    Stat = StatusStat.MoveSpeedPct,
                    Value = movePct,
                    Duration = duration
                }, Time.time);
            }

            // 物种被动（附体期先天特质）：表、通道白名单与写入门禁单源在 Core（BeastSpeciesTraitRules），
            // 宿主只留这一处调用点；源键沿用 form:beast:spp_* 前缀 ⇒ Exit / ReapplyBonus / ResetOnExitWorld
            // 的 RemoveBySourcePrefix(BeastFormRules.SourcePrefix) 自动撤销，不另开前缀。
            int traitsWritten = BeastSpeciesTraitRules.WriteToLedger(
                soul.Ledger, soul.SoulId, duration, soul.SoulName, Time.time);
            if (traitsWritten < 0)
            {
                DouluoPlugin.Log.LogError("[SpeciesTrait] 物种特质被 Core 写入入口拒收：" + soul.SoulId + "，本次写入 0 条");
            }

            if (player != null)
            {
                StatusRuntimeAdapter.SyncMoveSpeed(player, soul);
            }
        }

        // 点数池重算（升级/吸环/cfg 变更/60 帧 reconciler 共用）：
        // 先按前缀清（不动爪击/真身前缀），再用**剩余时长**重写。
        // 剩余时长契约单源在 Core：BeastFormRules.RemainingDuration（永久 → PositiveInfinity；否则 max(0, EndsAt-now)）。
        // 宿主**不再内联**该表达式——内联则「尾 +5f」类变异可绕过文本锁（对抗找茬 4 变异全绿）；
        // 现在数值由 RemainingDurationTests 直接断言，宿主只留调用点锁。
        // 绝不重传满时长：StatusLedger 同源条目的 ExpiresAt 取 Max，重传满时长会把到期时间往后推（重算不应延长附体）。
        public static void ReapplyBonus(Player player, SoulState soul, SoulGrowthConfig config)
        {
            if (!Active || soul == null) return;
            try
            {
                float duration = BeastFormRules.RemainingDuration(EndsAt, Time.time);
                soul.Ledger.RemoveBySourcePrefix(BeastFormRules.SourcePrefix);
                ApplyBonus(player, soul, duration, config);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("BeastForm reapply bonus failed: " + soul.SoulId + "（Lv" + soul.Level + "，环 " + soul.RingsAbsorbed + "） -> " + e.Message);
            }
        }

        public static Color TintColor(string soulId) { return TintFor(soulId); }

        public static void ApplyPartialParts(Player p, SoulState soul) { BeastMorph.ApplyPartial(p, soul); }

        private static Color TintFor(string soulId)
        {
            BeastTint t = BeastFormRules.TintFor(soulId);
            return new Color(t.R, t.G, t.B, t.A);
        }

        // 染色统一收口至 BeastTintFx（HasProperty 守卫 + MPB 登记/还原，0 空 catch）
        private static void ApplyTint(Player player, string soulId)
        {
            if (player == null) return;
            var color = TintFor(soulId);
            BeastTintFx.ApplyFor(player, color);
        }

        private static void ClearTint(Player player)
        {
            BeastTintFx.ClearFor(player);
        }

        private static Scale3 SampleLocalScale(Player player)
        {
            if (player == null) return Scale3.One;
            var s = player.transform.localScale;
            return new Scale3(s.x, s.y, s.z);
        }

        // 真身开始前确保已采样原始体型基准（否则真身结束会缩回 1 倍）
        public static void EnsureOriginScale(Player player)
        {
            if (player == null || s_origSampled) return;
            if (Active || TrueBodyScale > 1.0001f) return;
            s_origScale = SampleLocalScale(player);
            s_origSampled = true;
        }

        public static void ResetOriginScale()
        {
            s_origScale = Scale3.One;
            s_origSampled = false;
        }

        /// <summary>
        /// 清空收放冷却（M7-06 卫生债 c：dd_clearcd 扩清 BeastForm CD，调试连切便利+回归节奏）。
        /// 只清 ReadyAt（开关双向 CD 唯一真源），不动 Active/EndsAt/TrueBodyScale，与 ResetOnExitWorld 的全量重置严格区分。
        /// </summary>
        public static void ClearCooldown()
        {
            ReadyAt = 0f;
        }

        public static void ResetOnExitWorld(Player player)
        {
            bool hadScale = Active || TrueBodyScale > 1.0001f;
            Active = false;
            EndsAt = 0f;
            ReadyAt = 0f;
            TrueBodyScale = 1f;
            s_formScale = 1f;
            if (player != null && hadScale)
            {
                RefreshScale(player);
            }
            ResetOriginScale();
            s_lastSoul = "";
            var soul = SoulState.Local;
            var ledger = s_ledger ?? (soul != null ? soul.Ledger : null);
            if (ledger != null) ledger.RemoveBySourcePrefix(BeastFormRules.SourcePrefix);
            if (player != null && soul != null) StatusRuntimeAdapter.SyncMoveSpeed(player, soul);
            s_ledger = null;
            ClearTint(player);
            // 真身武器光膜：换世界/登出兜底还原（与 SkillSystem.ResetOnExitWorld 双挂点，幂等；带日志对标 EndTrueBody）
            try { WeaponGlowFx.Clear(); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("BeastForm reset clear weapon glow failed: " + e.Message); }
            // 换世界/登出清虚影（幂等）
            SpiritPhantom.Dismiss();
            if (player != null)
            {
                BeastMorph.ClearPartial(player);
                BeastMorph.ClearTrueForm(player);
            }
        }

        public static void RefreshScale(Player player)
        {
            if (player == null) return;
            try
            {
                Scale3 composed = BeastScaleRules.Compose(
                    BeastScaleRules.SanitizeOrigin(s_origScale, s_origSampled), s_formScale, TrueBodyScale, Active);
                player.transform.localScale = new Vector3(composed.X, composed.Y, composed.Z);
                // 同步补偿真身视觉子节点缩放，消除玩家根体型与真身模型的双乘漂移
                BeastMorph.SyncTrueFormScale(player);
                // A3（需求 §A3 / 总则 4-c）：真身期把胶囊按根缩放反除回本体世界尺寸（模型是装饰层，碰撞体恒为玩家本体）。
                // 挂点选这里的理由：本函数是**本地玩家根 localScale 的唯一写点**（远端玩家根由
                // BeastMorph.cs:672/680 的镜像路径写，归 C6），开身/收身/附体开关/退世界
                // 全经过它 ⇒ 反除与还原不会漏路径。必须在写完 localScale 之后调用（反除要读最新的 lossyScale）。
                // TrueBodyCollider 内部自带账本门禁与 catch（失败只警告、真身继续），不会把异常抛回本 try。
                TrueBodyCollider.Sync(player);
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("BeastForm scale failed: " + e.Message); }
        }

        public static void Tick(Player player, SoulState soul)
        {
            if (player == null || player.IsDead())
            {
                if (Active) Exit(player, "死亡");
                if (TrueBodyScale <= 1.0001f) ResetOriginScale();
                return;
            }
            if (!Active) return;
            if (soul == null || !BeastFormRules.IsBeastLike(soul.SoulCategory) || soul.SoulId != s_lastSoul) { Exit(player, "切换武魂"); return; }
            // truebody-forceform ②（尘 2026-12-07）：真身期不因附体时限到期而退出——真身就是武魂强化态，
            // 不存在「真身还在、武魂先掉」的半态。默认配置（附体持续秒数 = 0 = 永久）下本分支永不触发。
            // 判定走 Core 纯函数（可离线单测）；**不顺延 EndsAt**：真身一结束这一行立刻恢复 true，
            // 下一帧就按原到期时刻退出，不会变成永久，也不会出现「真身提前解除后附体还多活一段」。
            if (BeastFormRules.ShouldExpireForm(Time.time, EndsAt, SkillTrueBodyState.IsActive(soul))) Exit(player, "时间到");
            // A05：换装/换模型后补染（事件钩子打标记，这里每帧 O(1) 查标记；无标记直接早退不遍历，
            // 有标记也只补未染色的新 renderer，不重写已染过的 MPB —— 回应尘的性能顾虑）。
            BeastTintFx.DrainPendingFor(player, BeastTintRules.IsTintModeActive(Active, TrueBodyScale > 1.0001f));
        }
    }
}
