using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    /// <summary>
    /// <see cref="PassiveSlot"/> 与 <see cref="StatusStat"/> 的 1:1 映射及 <see cref="StatusLedger"/> 同步桥（纯核心层，零 Unity 依赖）。
    /// </summary>
    public static class PassiveSlotLedgerMap
    {
        public static bool TryToStatusStat(PassiveSlot slot, out StatusStat stat)
        {
            switch (slot)
            {
                case PassiveSlot.HpMaxPct: stat = StatusStat.MaxHpPct; return true;
                case PassiveSlot.HpMaxFlat: stat = StatusStat.MaxHpFlat; return true;
                case PassiveSlot.DamagePct: stat = StatusStat.DamagePct; return true;
                case PassiveSlot.SpiritMax: stat = StatusStat.SpiritMaxFlat; return true;
                case PassiveSlot.SpiritRegen: stat = StatusStat.SpiritRegen; return true;
                case PassiveSlot.HpRegen: stat = StatusStat.HpRegen; return true;
                case PassiveSlot.ResAllPct: stat = StatusStat.ResAllPct; return true;
                case PassiveSlot.PhysResPct: stat = StatusStat.PhysResPct; return true;
                case PassiveSlot.ElemResPct: stat = StatusStat.ElemResPct; return true;
                case PassiveSlot.FireResPct: stat = StatusStat.FireResPct; return true;
                case PassiveSlot.FrostResPct: stat = StatusStat.FrostResPct; return true;
                case PassiveSlot.LightningResPct: stat = StatusStat.LightningResPct; return true;
                case PassiveSlot.PoisonResPct: stat = StatusStat.PoisonResPct; return true;
                case PassiveSlot.LifestealPct: stat = StatusStat.LifestealPct; return true;
                case PassiveSlot.CritChancePct: stat = StatusStat.CritChancePct; return true;
                case PassiveSlot.CritDamagePct: stat = StatusStat.CritDamagePct; return true;
                case PassiveSlot.AttackSpeedPct: stat = StatusStat.AttackSpeedPct; return true;
                case PassiveSlot.MoveSpeedPct: stat = StatusStat.MoveSpeedPct; return true;
                case PassiveSlot.CooldownPct: stat = StatusStat.CooldownPct; return true;
                case PassiveSlot.NextAttackPct: stat = StatusStat.NextAttackPct; return true;
                case PassiveSlot.ShieldHp: stat = StatusStat.ShieldHP; return true;
                case PassiveSlot.StaminaMax: stat = StatusStat.StaminaMax; return true;
                case PassiveSlot.StaminaRegen: stat = StatusStat.StaminaRegen; return true;
                case PassiveSlot.StaminaCostPct: stat = StatusStat.StaminaCostPct; return true;
                case PassiveSlot.CarryWeight: stat = StatusStat.CarryWeight; return true;
                case PassiveSlot.SwimSpeedPct: stat = StatusStat.SwimSpeedPct; return true;
                case PassiveSlot.StaggerPct: stat = StatusStat.StaggerPct; return true;
                case PassiveSlot.KnockbackPct: stat = StatusStat.KnockbackPct; return true;
                case PassiveSlot.Affinity: stat = StatusStat.AffinityGainPct; return true;
                case PassiveSlot.ArmorFlat: stat = StatusStat.ArmorFlat; return true;
                case PassiveSlot.ArmorPct: stat = StatusStat.ArmorPct; return true;
                case PassiveSlot.BlockValue: stat = StatusStat.BlockValueFlat; return true;
                case PassiveSlot.BlockReducePct: stat = StatusStat.BlockReducePct; return true;
                case PassiveSlot.FallDmgReducePct: stat = StatusStat.FallDmgReducePct; return true;
                // 对敌槽位：故意无 StatusStat。`hit_slow_pct` 的作用在**命中目标**身上，
                // 映射到任何玩家属性都会造成「自己减速自己」的回退（历史 `move_speed_pct` 负值歧义）。
                // 新增对敌槽位时同步登记到 `PassiveSlotKeys.IsTargetSide`，两处必须一致。
                case PassiveSlot.HitSlowPct: stat = StatusStat.DamagePct; return false;
                default: stat = StatusStat.DamagePct; return false;
            }
        }

        public static string DisplayNameOf(PassiveSlot slot)
        {
            switch (slot)
            {
                case PassiveSlot.HpMaxPct:
                case PassiveSlot.HpMaxFlat: return "生命上限";
                case PassiveSlot.DamagePct: return "伤害加成";
                case PassiveSlot.SpiritMax: return "魂力上限";
                case PassiveSlot.SpiritRegen: return "魂力回复";
                case PassiveSlot.HpRegen: return "生命回复";
                case PassiveSlot.ResAllPct: return "全抗性";
                case PassiveSlot.PhysResPct: return "物理抗性";
                case PassiveSlot.ElemResPct: return "元素抗性";
                case PassiveSlot.FireResPct: return "火抗";
                case PassiveSlot.FrostResPct: return "冰抗";
                case PassiveSlot.LightningResPct: return "雷抗";
                case PassiveSlot.PoisonResPct: return "毒抗";
                case PassiveSlot.LifestealPct: return "吸血";
                case PassiveSlot.CritChancePct: return "暴击率";
                case PassiveSlot.CritDamagePct: return "暴击伤害";
                case PassiveSlot.AttackSpeedPct: return "攻击速度";
                case PassiveSlot.MoveSpeedPct: return "移动速度";
                case PassiveSlot.CooldownPct: return "冷却缩减";
                case PassiveSlot.NextAttackPct: return "下次攻击";
                case PassiveSlot.ShieldHp: return "护盾";
                case PassiveSlot.StaminaMax: return "耐力上限";
                case PassiveSlot.StaminaRegen: return "耐力回复";
                case PassiveSlot.StaminaCostPct: return "耐力消耗";
                case PassiveSlot.CarryWeight: return "负重上限";
                case PassiveSlot.SwimSpeedPct: return "游泳速度";
                case PassiveSlot.StaggerPct: return "削韧";
                case PassiveSlot.KnockbackPct: return "击退";
                case PassiveSlot.Affinity: return "契合获取";
                case PassiveSlot.ArmorFlat:
                case PassiveSlot.ArmorPct: return "护甲";
                case PassiveSlot.BlockValue: return "格挡值";
                case PassiveSlot.BlockReducePct: return "格挡减伤";
                case PassiveSlot.FallDmgReducePct: return "坠落减伤";
                // 对敌槽位（命中减速）：展示名只看不用——它在账本映射里恒 false，不会进玩家增益列表
                case PassiveSlot.HitSlowPct: return "命中减速（对敌）";
                default: return "被动增益";
            }
        }
    }

    /// <summary>将 <see cref="PassiveAggregateResult"/> 与 <see cref="StatusLedger"/> 同步的纯核心助手。</summary>
    public static class PassiveLedgerBridge
    {
        public static void SyncAggregate(
            StatusLedger ledger,
            string sourcePrefix,
            PassiveAggregateResult aggregate,
            float duration,
            float now,
            string displayPrefix,
            string sourceLabel,
            bool includeShield = false,
            float shieldMaxCap = float.PositiveInfinity)
        {
            if (ledger == null || string.IsNullOrEmpty(sourcePrefix)) return;

            ledger.RemoveBySourcePrefix(sourcePrefix);
            if (aggregate == null || aggregate.IsEmpty) return;

            for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
            {
                var slot = (PassiveSlot)i;
                if (!includeShield && slot == PassiveSlot.ShieldHp) continue;

                float val = aggregate.Get(slot);
                if (Math.Abs(val) <= 0.0001f) continue;

                StatusStat stat;
                if (!PassiveSlotLedgerMap.TryToStatusStat(slot, out stat)) continue;

                string wire = PassiveSlotKeys.WireName(slot);
                string disp = string.IsNullOrEmpty(displayPrefix)
                    ? PassiveSlotLedgerMap.DisplayNameOf(slot)
                    : (displayPrefix + "·" + PassiveSlotLedgerMap.DisplayNameOf(slot));

                ledger.Apply(new StatusRequest
                {
                    SourceKey = sourcePrefix + wire,
                    DisplayName = disp,
                    SourceLabel = sourceLabel ?? "",
                    Stat = stat,
                    Value = val,
                    Duration = duration,
                    ShieldMaxCap = slot == PassiveSlot.ShieldHp ? shieldMaxCap : 0f
                }, now);
            }
        }

        public static void SyncShieldSlot(
            StatusLedger ledger,
            string sourcePrefix,
            PassiveAggregateResult aggregate,
            float duration,
            float now,
            string displayPrefix,
            string sourceLabel,
            float shieldMaxCap)
        {
            if (ledger == null || string.IsNullOrEmpty(sourcePrefix)) return;
            string key = sourcePrefix + PassiveSlotKeys.WireName(PassiveSlot.ShieldHp);
            ledger.RemoveBySource(key);
            if (aggregate == null) return;
            float val = aggregate.ShieldHp;
            if (val <= 0.0001f) return;

            string disp = string.IsNullOrEmpty(displayPrefix)
                ? PassiveSlotLedgerMap.DisplayNameOf(PassiveSlot.ShieldHp)
                : (displayPrefix + "·" + PassiveSlotLedgerMap.DisplayNameOf(PassiveSlot.ShieldHp));

            ledger.Apply(new StatusRequest
            {
                SourceKey = key,
                DisplayName = disp,
                SourceLabel = sourceLabel ?? "",
                Stat = StatusStat.ShieldHP,
                Value = val,
                Duration = duration,
                ShieldMaxCap = shieldMaxCap
            }, now);
        }

        /// <summary>
        /// 计算「70 级真身联动」相对于平时常驻的精确增量（含跨行衰减），并产出光环规格列表。
        /// </summary>
        public static PassiveAggregateResult ComputeTrueBodyDelta(
            IReadOnlyList<PassiveSkillEntry> entries,
            PassiveContext baseContext,
            out IReadOnlyList<PassiveTrueBodyAuraSpec> auras)
        {
            auras = Array.Empty<PassiveTrueBodyAuraSpec>();
            if (entries == null || entries.Count == 0) return PassiveAggregateResult.Empty;

            PassiveContext src = baseContext ?? new PassiveContext();
            if (!PassiveEngineRules.SupportsTrueBodyLink(src.SoulId)) return PassiveAggregateResult.Empty;

            var idleCtx = CloneContext(src, isTrueBodyActive: false);
            var activeCtx = CloneContext(src, isTrueBodyActive: true);

            var idle = PassiveEngine.Compute(entries, idleCtx);
            var active = PassiveEngine.Compute(entries, activeCtx);
            auras = active.TrueBodyAuras ?? Array.Empty<PassiveTrueBodyAuraSpec>();

            float[] delta = new float[PassiveSlotKeys.SlotCount];
            bool any = false;
            for (int i = 0; i < delta.Length; i++)
            {
                var slot = (PassiveSlot)i;
                float d = active.Get(slot) - idle.Get(slot);
                delta[i] = d;
                if (Math.Abs(d) > 0.0001f) any = true;
            }
            if (!any) return PassiveAggregateResult.Empty;

            return new PassiveAggregateResult(
                delta,
                active.AppliedResistCapPct,
                active.AppliedCooldownCapPct,
                true,
                Array.Empty<PassiveTrueBodyAuraSpec>());
        }

        private static PassiveContext CloneContext(PassiveContext src, bool isTrueBodyActive)
        {
            return new PassiveContext
            {
                SoulId = src.SoulId,
                HpRatio = src.HpRatio,
                IsOutOfCombat = src.IsOutOfCombat,
                IsTrueBodyActive = isTrueBodyActive,
                HasFriendlyAlliesInAura = src.HasFriendlyAlliesInAura,
                ResistCapPct = src.ResistCapPct,
                ValueScale = src.ValueScale,
                TypeDiminish = src.TypeDiminish,
                AffixDiminish = src.AffixDiminish,
                PlayerLevel = src.PlayerLevel
            };
        }
    }

    /// <summary>脱战判定纯规则（无 Unity 依赖）。</summary>
    public static class PassiveOutOfCombatRules
    {
        public const float DefaultCooldownSeconds = 6f;

        public static bool IsOutOfCombat(float now, float lastCombatAt, float cooldownSeconds, bool hasAlertedHostileNear)
        {
            if (hasAlertedHostileNear) return false;
            if (lastCombatAt < 0f) return true;
            float delay = Math.Max(0f, cooldownSeconds);
            return (now - lastCombatAt) >= delay;
        }
    }

    /// <summary>组队光环 RPC 载荷编解码（纯核心层，零 Unity 依赖）。</summary>
    public static class PassiveAuraCodec
    {
        private const string VersionTag = "v1";

        public static string Encode(PassiveAggregateResult agg, string casterName, float durationSeconds, bool clear = false)
        {
            return Encode(agg, casterName, durationSeconds, clear, "");
        }

        public static string Encode(PassiveAggregateResult agg, string casterName, float durationSeconds, bool clear, string channel)
        {
            string escapedName = SoulSaveCodec.Escape(casterName ?? "");
            string escapedChannel = string.IsNullOrEmpty(channel) ? "" : SoulSaveCodec.Escape(channel.Trim());
            string tail = escapedChannel.Length > 0 ? ("|" + escapedChannel) : "";
            if (clear || agg == null || agg.IsEmpty)
            {
                return VersionTag + "|1|" + escapedName + "|0|" + tail;
            }

            var sb = new StringBuilder();
            bool first = true;
            for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
            {
                var slot = (PassiveSlot)i;
                if (slot == PassiveSlot.ShieldHp) continue;
                float v = agg.Get(slot);
                if (Math.Abs(v) <= 0.0001f || float.IsNaN(v) || float.IsInfinity(v)) continue;
                if (!first) sb.Append(';');
                first = false;
                sb.Append(i.ToString(CultureInfo.InvariantCulture))
                  .Append('=')
                  .Append(v.ToString("0.###", CultureInfo.InvariantCulture));
            }
            if (first)
            {
                return VersionTag + "|1|" + escapedName + "|0|" + tail;
            }
            float dur = Math.Max(0.2f, durationSeconds);
            return VersionTag + "|0|" + escapedName + "|" + dur.ToString("0.##", CultureInfo.InvariantCulture) + "|" + sb.ToString() + tail;
        }

        public static bool TryDecode(
            string payload,
            out bool clear,
            out string casterName,
            out float durationSeconds,
            out List<KeyValuePair<PassiveSlot, float>> stats)
        {
            string unusedChannel;
            return TryDecode(payload, out clear, out casterName, out durationSeconds, out stats, out unusedChannel);
        }

        public static bool TryDecode(
            string payload,
            out bool clear,
            out string casterName,
            out float durationSeconds,
            out List<KeyValuePair<PassiveSlot, float>> stats,
            out string channel)
        {
            clear = false;
            casterName = "";
            durationSeconds = 0f;
            stats = new List<KeyValuePair<PassiveSlot, float>>();
            channel = "";
            if (string.IsNullOrEmpty(payload)) return false;

            var parts = SoulSaveCodec.SplitRaw(payload, '|');
            if (parts.Count < 5) return false;
            if (!string.Equals(parts[0], VersionTag, StringComparison.Ordinal)) return false;

            clear = parts[1] == "1";
            casterName = SoulSaveCodec.Unescape(parts[2]);
            if (parts.Count >= 6 && !string.IsNullOrEmpty(parts[5]))
            {
                channel = SoulSaveCodec.Unescape(parts[5]);
            }

            float dur;
            if (!float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out dur) || float.IsNaN(dur) || float.IsInfinity(dur))
            {
                dur = 0f;
            }
            durationSeconds = Math.Max(0f, dur);
            if (clear) return true;

            if (string.IsNullOrEmpty(parts[4])) return true;
            string[] items = parts[4].Split(';');
            for (int i = 0; i < items.Length; i++)
            {
                string item = items[i];
                if (string.IsNullOrEmpty(item)) continue;
                int eq = item.IndexOf('=');
                if (eq <= 0 || eq >= item.Length - 1) continue;

                int slotIdx;
                if (!int.TryParse(item.Substring(0, eq), NumberStyles.Integer, CultureInfo.InvariantCulture, out slotIdx)) continue;
                if (slotIdx < 0 || slotIdx >= PassiveSlotKeys.SlotCount) continue;

                float val;
                if (!float.TryParse(item.Substring(eq + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out val)) continue;
                if (float.IsNaN(val) || float.IsInfinity(val) || Math.Abs(val) <= 0.0001f) continue;

                stats.Add(new KeyValuePair<PassiveSlot, float>((PassiveSlot)slotIdx, val));
            }
            return true;
        }
    }
}
