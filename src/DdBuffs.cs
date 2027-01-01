using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DouluoDalu
{
    public enum DdStat
    {
        DamagePct,
        CritChancePct,
        CritDamagePct,
        AttackSpeedPct,
        ArmorPct,
        BlockValueFlat,
        PhysResPct,
        ElemResPct,
        MoveSpeedPct,
        LifestealPct,
        SpiritMaxFlat,
        CooldownPct,
        ResAllPct,
        NextAttackPct,
        Parry,
        CounterAttack,
        ShieldHP
    }

    public class DdBuffDef
    {
        public string Id;
        public string NameZh;
        public string NameEn;
        public StatusStat Stat;
        public float BaseValue;
        public float BaseSeconds;
        public bool ScaleSpirit = true;
        public int MaxStacks = 1;
    }

    public static class DdBuffs
    {
        private static readonly Dictionary<string, DdBuffDef> s_defs = new Dictionary<string, DdBuffDef>(StringComparer.Ordinal);

        static DdBuffs()
        {
            Add("dmg", "伤害", "Damage", StatusStat.DamagePct, 20f, 12f);
            Add("crit", "暴击", "Crit", StatusStat.CritChancePct, 50f, 10f);
            Add("crit_dmg", "暴击伤害", "Crit dmg", StatusStat.CritDamagePct, 50f, 10f);
            Add("atk_speed", "攻击速度", "Attack speed", StatusStat.AttackSpeedPct, 10f, 10f);
            Add("armor", "护甲", "Armor", StatusStat.ArmorPct, 20f, 10f);
            Add("block", "格挡值", "Block", StatusStat.BlockValueFlat, 500f, 10f);
            Add("phys_res", "物理抗性", "Phys res", StatusStat.PhysResPct, 5f, 10f);
            Add("elem_res", "元素抗性", "Elem res", StatusStat.ElemResPct, 5f, 10f);
            Add("res_all", "全抗性", "All resist", StatusStat.ResAllPct, 15f, 10f);
            Add("move", "移速", "Move speed", StatusStat.MoveSpeedPct, 20f, 10f);
            Add("lifesteal", "吸血", "Lifesteal", StatusStat.LifestealPct, 30f, 10f);
            Add("cdr", "冷却缩减", "Cooldown", StatusStat.CooldownPct, 20f, 10f);
        }

        private static void Add(string id, string zh, string en, StatusStat stat, float value, float seconds)
        {
            s_defs[id] = new DdBuffDef
            {
                Id = id,
                NameZh = zh,
                NameEn = en,
                Stat = stat,
                BaseValue = value,
                BaseSeconds = seconds
            };
        }

        public static IEnumerable<DdBuffDef> Defs { get { return s_defs.Values; } }

        public static DdBuffDef DefOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            DdBuffDef d;
            return s_defs.TryGetValue(id, out d) ? d : null;
        }

        public static float SpiritMul(SoulState soul)
        {
            if (soul == null) return 1f;
            return 1f + Mathf.Max(100f, soul.SpiritMax) / 1000f;
        }

        public static StatusCaps CurrentCaps(Player player)
        {
            return CurrentCaps(player, SoulState.Local);
        }

        public static StatusCaps CurrentCaps(Player player, SoulState soul)
        {
            var resolvedSoul = soul ?? SoulState.Local;
            if (resolvedSoul == null && player != null && player == Player.m_localPlayer)
            {
                resolvedSoul = SoulState.Ensure(player);
            }
            string soulId = resolvedSoul != null ? resolvedSoul.SoulId : null;
            float maxHp = player != null ? Mathf.Max(25f, player.GetMaxHealth()) : 100f;
            float baseShieldPct = DouluoPlugin.CfgShieldMaxPct != null ? Mathf.Max(10f, DouluoPlugin.CfgShieldMaxPct.Value) : 80f;
            float shieldPct = Mathf.Max(10f, ArchetypeRules.ShieldMaxCapPct(soulId, baseShieldPct));
            float baseResCap = DouluoPlugin.CfgResCap != null ? DouluoPlugin.CfgResCap.Value : 60f;
            float resCap = BalanceClampRules.ResistCapPct(ArchetypeRules.ResistCapPct(soulId, baseResCap));
            return new StatusCaps
            {
                AttackSpeedCapPct = DouluoPlugin.CfgBuffAtkSpeedCapPct != null ? DouluoPlugin.CfgBuffAtkSpeedCapPct.Value : 100f,
                CooldownCapPct = StatusLedger.HardCooldownCapPct,
                ResistCapPct = resCap,
                CritChanceCapPct = DouluoPlugin.CfgBuffCritCapPct != null ? DouluoPlugin.CfgBuffCritCapPct.Value : 100f,
                ShieldMaxCap = maxHp * (shieldPct / 100f)
            };
        }

        public static StatusEntry Apply(SoulState soul, string id, string source, float? overrideValue = null, float? overrideSeconds = null, string customSourceKey = null)
        {
            var def = DefOf(id);
            if (soul == null || def == null) return null;
            if (DouluoPlugin.CfgBuffsEnabled != null && !DouluoPlugin.CfgBuffsEnabled.Value) return null;

            float mul = def.ScaleSpirit ? SpiritMul(soul) : 1f;
            float val = overrideValue.HasValue ? overrideValue.Value : def.BaseValue * mul;
            float secs = overrideSeconds.HasValue ? overrideSeconds.Value : def.BaseSeconds * mul;
            string nm = L.UseEnglish ? def.NameEn : def.NameZh;
            string key = string.IsNullOrEmpty(customSourceKey) ? ("buff:" + id) : customSourceKey;

            var entry = soul.Ledger.Apply(new StatusRequest
            {
                SourceKey = key,
                DisplayName = nm,
                SourceLabel = string.IsNullOrEmpty(source) ? nm : source,
                Stat = def.Stat,
                Value = val,
                MaxStacks = def.MaxStacks,
                Duration = secs
            }, Time.time);

            if (def.Stat == StatusStat.MoveSpeedPct && Player.m_localPlayer != null)
            {
                StatusRuntimeAdapter.SyncMoveSpeed(Player.m_localPlayer, soul);
            }
            return entry;
        }

        public static StatusEntry ApplyShield(SoulState soul, Player player, string sourceKey, string displayName, float amount, float seconds)
        {
            return ApplyShield(soul, player, sourceKey, displayName, amount, seconds, ShieldRefreshMode.Add);
        }

        /// <summary>
        /// M8-09：带刷新语义的护盾挂账（`refresh` 键）。缺省 <see cref="ShieldRefreshMode.Add"/> 与原方法逐字段等价；
        /// Refresh/Overwrite 的语义单源在 <see cref="StatusLedger.ApplyShield"/>，此处只负责把参数递进去。
        /// </summary>
        public static StatusEntry ApplyShield(SoulState soul, Player player, string sourceKey, string displayName, float amount, float seconds, ShieldRefreshMode refreshMode)
        {
            return ApplyShield(soul, player, sourceKey, displayName, amount, seconds, refreshMode, 0f);
        }

        /// <summary>
        /// 批 3 · S2 · P1-10：带**上限覆盖**的护盾挂账。
        /// <paramref name="capPct"/> = 上限占最大生命的百分比（>0 时覆盖 archetype 帽；0 = 不覆盖 = 旧行为）。
        ///
        /// <para>**只有** `SkillPayloadExecutor.ExecuteApplyBuff` 的 `stat=shield_hp` 路径会传 >0
        /// （作者写了 `shield_max_cap` 才有值）；「伤害转盾」的调用行**不传**（B2 降级裁决：
        /// 转换出的盾恒吃 archetype 帽 —— 要给转换盾加帽需先给 StatusRequest/StatusEntry 加 cap 字段，归后续单）。</para>
        ///
        /// <para>换算单源在本方法：`maxHp × capPct / 100`；上限百分比的值域（[1,500]）由语法层
        /// `SkillParamRules.CheckPayloadExtensions` 与 `ShieldParams.TryParse` 两道把关，本方法只做
        /// 「≤0 = 不覆盖」的哨兵判定（不重复判值域）。</para>
        /// </summary>
        public static StatusEntry ApplyShield(SoulState soul, Player player, string sourceKey, string displayName, float amount, float seconds, ShieldRefreshMode refreshMode, float capPct)
        {
            if (soul == null || amount <= 0f) return null;
            if (DouluoPlugin.CfgBuffsEnabled != null && !DouluoPlugin.CfgBuffsEnabled.Value) return null;
            var targetPlayer = player != null ? player : Player.m_localPlayer;
            // 27g：试放抑制态跳过本体护盾挂账（目标=本地玩家时；对靶/他人护盾保留）
            if (!ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(targetPlayer))) return null;
            var caps = CurrentCaps(targetPlayer, soul);
            float effectiveAmount = amount * ArchetypeRules.SelfShieldUtilityMultiplier(soul.SoulId);
            float shieldMaxCap = caps.ShieldMaxCap;
            if (capPct > 0f && !float.IsNaN(capPct))
            {
                float maxHp = targetPlayer != null ? Mathf.Max(25f, targetPlayer.GetMaxHealth()) : 100f;
                shieldMaxCap = maxHp * (capPct / 100f);
            }
            return soul.Ledger.Apply(new StatusRequest
            {
                SourceKey = sourceKey,
                DisplayName = string.IsNullOrEmpty(displayName) ? "魂盾" : displayName,
                SourceLabel = string.IsNullOrEmpty(displayName) ? "魂盾" : displayName,
                Stat = StatusStat.ShieldHP,
                Value = effectiveAmount,
                Duration = Mathf.Max(0.5f, seconds),
                ShieldMaxCap = shieldMaxCap,
                ShieldRefresh = refreshMode
            }, Time.time);
        }

        public static float Get(SoulState soul, DdStat stat)
        {
            if (soul == null) return 0f;
            return soul.Ledger.GetStat(MapStat(stat), Time.time, CurrentCaps(Player.m_localPlayer, soul));
        }

        public static float Get(SoulState soul, StatusStat stat)
        {
            if (soul == null) return 0f;
            return soul.Ledger.GetStat(stat, Time.time, CurrentCaps(Player.m_localPlayer, soul));
        }

        /// <summary>
        /// 账本**未封顶**合计（不走 <see cref="StatusLedger.GetStat"/> 的 <c>ApplyStatCaps</c>）。
        /// 仅供属性页显示「未封顶合计」（八系抗性卡 = 单系 + 物理/元素通道 + 全抗，同层相加后与上限对照）；
        /// 战斗/结算等一切数值消费仍走 <see cref="Get(SoulState, StatusStat)"/>。
        /// </summary>
        public static float GetUncapped(SoulState soul, StatusStat stat)
        {
            if (soul == null) return 0f;
            return soul.Ledger.GetStatUncapped(stat, Time.time);
        }

        /// <summary>
        /// 被动单源化（记债①）：常驻被动（passive:perm:）实时值的唯一读取口，替代已删除的
        /// SoulState.Passive* 镜像字段。不含临时 buff / 真身 / 光环（那些走 Get 的全来源合成）。
        /// 账本被单独清空后此读法自然归 0，消灭「探针有值、实际无加成」的双源分叉。
        /// </summary>
        public static float GetPassive(SoulState soul, StatusStat stat)
        {
            if (soul == null) return 0f;
            return soul.Ledger.GetStatBySourcePrefix(stat, PassiveRuntime.PermSourcePrefix, Time.time);
        }

        public static void Clear(SoulState soul)
        {
            if (soul == null) return;
            soul.Ledger.Clear();
            var p = Player.m_localPlayer;
            if (p != null)
            {
                StatusRuntimeAdapter.Tick(p, soul);
            }
        }

        public static string Describe(SoulState soul, bool detailed)
        {
            if (soul == null) return "";
            var entries = soul.Ledger.GetHudEntries(Time.time);
            if (entries.Count == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                // 常驻被动（passive:perm:）在属性面板已有专门汇总，不挤占临时状态栏
                if (e.SourceKey != null && e.SourceKey.StartsWith(PassiveRuntime.PermSourcePrefix, StringComparison.Ordinal)) continue;
                if (sb.Length > 0) sb.Append(detailed ? "\n" : "  ");
                sb.Append(string.IsNullOrEmpty(e.DisplayName) ? e.Stat.ToString() : e.DisplayName);
                if (e.Stat == StatusStat.Parry || e.Stat == StatusStat.CounterAttack)
                {
                    if (e.Stat == StatusStat.CounterAttack && e.Value > 0f)
                        sb.Append(" ").Append(e.Value.ToString("0"));
                    else
                        sb.Append(" 就绪");
                }
                else if (e.Stat == StatusStat.DeathWard)
                {
                    sb.Append(" 护印就绪(").Append(Math.Max(1, e.RemainingCharges)).Append("次)");
                }
                else
                {
                    sb.Append(e.Value >= 0f ? " +" : " ").Append(e.Value.ToString("0")).Append(UnitOf(e.Stat));
                }

                if (e.IsPermanent)
                {
                    if (detailed && !string.IsNullOrEmpty(e.SourceLabel))
                        sb.Append("（常驻 · ").Append(e.SourceLabel).Append("）");
                }
                else if (detailed)
                {
                    sb.Append("（").Append(e.RemainingSeconds.ToString("0")).Append("s");
                    if (!string.IsNullOrEmpty(e.SourceLabel)) sb.Append(" · ").Append(e.SourceLabel);
                    sb.Append("）");
                }
                else
                {
                    sb.Append(" ").Append(e.RemainingSeconds.ToString("0")).Append("s");
                }
            }
            return sb.ToString();
        }

        public static string UnitOf(StatusStat stat)
        {
            // m8-flatmitigation：固定减伤是定值点数（−18 伤/次），不是百分比，不能拼成「18%」
            if (stat == StatusStat.BlockValueFlat
                || stat == StatusStat.SpiritMaxFlat
                || stat == StatusStat.ShieldHP
                || stat == StatusStat.ArmorFlat
                || stat == StatusStat.MaxHpFlat
                || stat == StatusStat.StaminaMax
                || stat == StatusStat.CarryWeight
                || stat == StatusStat.DamageTakenFlat
                || stat == StatusStat.KnockbackImmune)
                return "";
            if (stat == StatusStat.HpRegen || stat == StatusStat.SpiritRegen)
                return "/s";
            // 缺口清账波 3：体力定值直补同样是「点/秒」（照 HpRegen/SpiritRegen 口径，禁拼成「5%」）。
            if (stat == StatusStat.StaminaRegenFlat)
                return "/s";
            return "%";
        }

        public static float RollCritMultiplier(SoulState soul)
        {
            return RollCritMultiplier(soul, 0f, 0f);
        }

        public static float RollCritMultiplier(SoulState soul, float bonusCritChancePct, float bonusCritDamagePct)
        {
            if (soul == null) return 1f;
            var caps = CurrentCaps(Player.m_localPlayer, soul);
            float chance = Mathf.Clamp(Get(soul, StatusStat.CritChancePct) + bonusCritChancePct, 0f, Mathf.Max(0f, caps.CritChanceCapPct));
            if (chance <= 0f) return 1f;
            // M5（P0-7）：crit_chance_pct 的次数核销 = 读到 chance>0 的**本次掷骰**；
            // **无论是否暴击都扣一次**（m6：一次「必暴」机会用掉就是一次，不能因为这次没掷中就保留下次）。
            // 本函数只在出伤事件（本地玩家 Character.Damage）里被调 ⇒ 挥空不扣次。
            SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.CritChancePct, SkillChargeTrigger.OutgoingAttack, Time.time);
            if (UnityEngine.Random.value * 100f >= chance) return 1f;
            float extra = Get(soul, StatusStat.CritDamagePct) + bonusCritDamagePct;
            return 2f + Math.Max(0f, extra) / 100f;
        }

        private static StatusStat MapStat(DdStat stat)
        {
            switch (stat)
            {
                case DdStat.DamagePct: return StatusStat.DamagePct;
                case DdStat.CritChancePct: return StatusStat.CritChancePct;
                case DdStat.CritDamagePct: return StatusStat.CritDamagePct;
                case DdStat.AttackSpeedPct: return StatusStat.AttackSpeedPct;
                case DdStat.ArmorPct: return StatusStat.ArmorPct;
                case DdStat.BlockValueFlat: return StatusStat.BlockValueFlat;
                case DdStat.PhysResPct: return StatusStat.PhysResPct;
                case DdStat.ElemResPct: return StatusStat.ElemResPct;
                case DdStat.MoveSpeedPct: return StatusStat.MoveSpeedPct;
                case DdStat.LifestealPct: return StatusStat.LifestealPct;
                case DdStat.SpiritMaxFlat: return StatusStat.SpiritMaxFlat;
                case DdStat.CooldownPct: return StatusStat.CooldownPct;
                case DdStat.ResAllPct: return StatusStat.ResAllPct;
                case DdStat.NextAttackPct: return StatusStat.NextAttackPct;
                case DdStat.Parry: return StatusStat.Parry;
                case DdStat.CounterAttack: return StatusStat.CounterAttack;
                case DdStat.ShieldHP: return StatusStat.ShieldHP;
                default: return StatusStat.DamagePct;
            }
        }

        // 取一个原版 SE_Stats 作为自建状态效果的模板基座（工单 12 自 SkillCustom 迁入）：
        // 优先 Potion_hasty → Rested → ObjectDB 里第一个 SE_Stats；全部缺失返回 null（调用方跳过创建）。
        public static SE_Stats StatsTemplate()
        {
            try
            {
                var db = ObjectDB.instance;
                if (db == null) return null;
                SE_Stats se = db.GetStatusEffect("Potion_hasty".GetStableHashCode()) as SE_Stats;
                if (se == null) se = db.GetStatusEffect("Rested".GetStableHashCode()) as SE_Stats;
                if (se == null && db.m_StatusEffects != null)
                {
                    for (int i = 0; i < db.m_StatusEffects.Count; i++)
                    {
                        var x = db.m_StatusEffects[i] as SE_Stats;
                        if (x != null) { se = x; break; }
                    }
                }
                return se;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Buffs] StatsTemplate failed: " + e.Message);
                return null;
            }
        }

        // 以 StatsTemplate() 为基座克隆一个"静音"自建 SE（供自建移速等状态效果使用）。
        // 根因：原版 Potion_hasty 模板自带的 m_startEffects/m_stopEffects 会在 AddStatusEffect→Setup→TriggerStartEffects
        // 时播放喝药声+药水VFX，叠播到开魂/挂 buff 上。此处只清克隆体，绝不改 StatsTemplate() 返回的原版资产本体
        // （否则会静默原版药水）。同时统一清空消息字段（原各调用点已清，收进本 helper）。
        // 字段核实（Valheim 1.0.21 assembly_valheim.dll）：EffectList 字段仅 StatusEffect.m_startEffects /
        // StatusEffect.m_stopEffects，以及 SE_Stats.m_tickEffect；不存在 m_applyEffects / m_repeatEffects。
        public static SE_Stats SilentStatsClone()
        {
            var tmpl = StatsTemplate();
            if (tmpl == null) return null;
            var se = UnityEngine.Object.Instantiate(tmpl);
            se.m_startEffects = new EffectList();
            se.m_stopEffects = new EffectList();
            se.m_tickEffect = new EffectList();
            se.m_startMessage = "";
            se.m_stopMessage = "";
            se.m_repeatMessage = "";
            return se;
        }

        // 移除玩家身上的同名自建状态效果（工单 12 自 SkillCustom 迁入，与 DdEnemyDebuffs 同层统一状态清理）；
        // 按名字反向遍历移除（旧剑阵束缚 SE_DdSwordField / SE_DdSlow 等存档残留状态也走这里清理）。
        public static void RemoveSelfStats(Player player, string seName)
        {
            try
            {
                if (player == null) return;
                var sem = player.GetSEMan();
                if (sem == null) return;
                var list = sem.GetStatusEffects();
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    var se = list[i];
                    if (se != null && se.name == seName) sem.RemoveStatusEffect(se);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Buffs] remove self stats failed: " + e.Message);
            }
        }
    }

    // 游戏端统一同步适配器：负责 Animator 单一速度合成、SE_DdSelfSpeed 统一移速同步与账本定时推进
    public static class StatusRuntimeAdapter
    {
        public const string SelfSpeedSeName = "SE_DdSelfSpeed";

        public static void Tick(Player player, SoulState soul)
        {
            if (soul == null) return;
            soul.Ledger.Tick(Time.time);
            if (player == null) return;

            SyncAnimatorSpeed(player, soul);
            SyncMoveSpeed(player, soul);
        }

        public static void SyncAnimatorSpeed(Player player, SoulState soul)
        {
            SyncCharacterAnimatorSpeed(player, soul);
        }

        // 单一动画速度合成入口：统一合成攻速增益、临时动作变速（DdTempoScale）与攻速减益（DdAttackSlow），
        // 供玩家与怪物共用，禁止任何组件 Tick 直接写 Animator.speed。
        public static void SyncCharacterAnimatorSpeed(Character character, SoulState soul = null)
        {
            try
            {
                if (character == null) return;
                var anim = character.GetComponentInChildren<Animator>();
                if (anim == null) return;

                // 尊重 Valheim 原版动作冻结与打击顿帧（0f 冻结及 FreezeFrame 的极小速度如 0.0001）
                if (anim.speed >= 0f && anim.speed < 0.005f) return;

                float slowPct = DdAttackSlow.GetActiveSlowPct(character);
                var localPlayer = Player.m_localPlayer;
                if (localPlayer != null && character == localPlayer)
                {
                    // 攻击剪辑期间不写 Animator.speed：原版 CharacterAnimEvent.CustomFixedUpdate 在 InAttack() 时
                    // 故意不碰 speed，交由攻击剪辑经 AnimationEvent 调 CharacterAnimEvent.Speed(float) 分段设定；
                    // Mod 每个 fixed 步平写会把剪辑速度（徒手三连基线 2.0）盖成 1 + pct/100 导致加攻速反而更慢。
                    // 攻速改由 PatchCharacterAnimEventSpeedEvent 乘法乘进剪辑自己的速度（见下）。
                    if (localPlayer.InAttack()) return;
                    var s = soul ?? SoulState.Local;
                    if (s != null)
                    {
                        var caps = DdBuffs.CurrentCaps(localPlayer);
                        float atkPct = s.Ledger.GetStat(StatusStat.AttackSpeedPct, Time.time, caps);
                        float tempo = DdTempoScale.GetActiveMultiplier(localPlayer);
                        // 零合成值直通：不写 Animator.speed，完全交还原版。
                        // 原版攻击期间故意不碰 speed，由攻击剪辑经 AnimationEvent 调 CharacterAnimEvent.Speed(float)
                        // 自行提速；Mod 每个 fixed 步写回 1.00 会把剪辑提速抹平，导致攻击比原版慢。
                        // 取舍（已知、可接受）：加成在挥砍中途到期时，本刀剩余段保持旧速度，原版会在攻击结束后
                        // 自己复位——不为这个加“过渡写 1.0”逻辑，那会重新引入抢占。
                        if (!CombatPipeline.ShouldWriteAnimatorSpeed(atkPct, tempo, slowPct)) return;
                        anim.speed = CombatPipeline.ComputeAnimatorSpeed(atkPct, caps.AttackSpeedCapPct, tempo, slowPct);
                        return;
                    }
                }

                // 非玩家：攻速减益（DdAttackSlow）或词缀 swift 攻速加成（怪物攻速 ×1.2）任一存在时才改写，
                // 否则同样交还原版（怪物无加成时同样不应被钉在 1.00）。热路径判定用无分配 Contains("swift")。
                float monsterAtkPct = 0f;
                var monsterInfo = character.GetComponent<DdMonsterInfo>();
                if (monsterInfo != null && !string.IsNullOrEmpty(monsterInfo.AffixCsv) && monsterInfo.AffixCsv.Contains("swift"))
                {
                    monsterAtkPct = (MonsterAffixCombatRules.SwiftAtkMult - 1f) * 100f;
                }
                if (slowPct <= 0.01f && monsterAtkPct <= 0.01f) return;
                anim.speed = CombatPipeline.ComputeAnimatorSpeed(monsterAtkPct, 100f, 1f, slowPct);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[StatusAdapter] SyncAnimatorSpeed failed: " + e.Message);
            }
        }

        public static void SyncMoveSpeed(Player player, SoulState soul)
        {
            try
            {
                if (player == null || soul == null) return;
                var sem = player.GetSEMan();
                if (sem == null) return;

                float totalMovePct = soul.BoneMovePct + soul.Ledger.GetStat(StatusStat.MoveSpeedPct, Time.time);
                var list = sem.GetStatusEffects();
                SE_Stats existing = null;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != null && list[i].name == SelfSpeedSeName)
                    {
                        existing = list[i] as SE_Stats;
                        break;
                    }
                }

                // 负移速落地：|totalMovePct| <= 0.01 才摘 SE（负值=减速，m_speedModifier 负值可直接生效，SE_DdSlow 先例）
                if (Mathf.Abs(totalMovePct) <= 0.01f)
                {
                    if (existing != null) sem.RemoveStatusEffect(existing);
                    return;
                }

                float mod = totalMovePct / 100f;
                if (existing != null)
                {
                    existing.m_speedModifier = mod;
                    existing.m_ttl = 3f;
                    existing.ResetTime();
                    return;
                }

                var se = DdBuffs.SilentStatsClone();
                if (se == null) return;
                se.name = SelfSpeedSeName;
                se.m_name = L.T("dd_speed_name");
                se.m_tooltip = "";
                se.m_ttl = 3f;
                se.m_speedModifier = mod;
                sem.AddStatusEffect(se, true, 0, 0f, 0);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[StatusAdapter] SyncMoveSpeed failed: " + e.Message);
            }
        }
    }

    // 可传参的减速状态效果：通过 SetLevel(itemLevel, skillLevel) 跨端传递真实减速百分比与持续秒数
    public class SE_DdSlow : SE_Stats
    {
        [NonSerialized] private bool _configured;
        [NonSerialized] private float _activeSlowPct;
        [NonSerialized] private float _expireAtNet;

        public override void SetLevel(int itemLevel, float skillLevel)
        {
            if (itemLevel <= 0 && skillLevel <= 0f)
            {
                if (!_configured)
                {
                    _configured = true;
                    _activeSlowPct = 50f;
                    m_speedModifier = -0.5f;
                    m_ttl = 4f;
                    _expireAtNet = SoulRing.NetNow() + 4f;
                }
                return;
            }

            float now = SoulRing.NetNow();
            float incomingPct = itemLevel > 0 ? CombatPipeline.DecodeSlowPct(itemLevel) : (_configured ? _activeSlowPct : 50f);
            float incomingDur = skillLevel > 0f ? Mathf.Max(0.5f, skillLevel) : 4f;

            if (!_configured)
            {
                _configured = true;
                _activeSlowPct = incomingPct;
                _expireAtNet = now + incomingDur;
            }
            else
            {
                float nextUntil;
                _activeSlowPct = CombatPipeline.MergeDebuffPctAndExpiry(
                    _activeSlowPct, _expireAtNet, incomingPct, incomingDur, now, out nextUntil);
                _expireAtNet = nextUntil;
            }

            m_speedModifier = -_activeSlowPct / 100f;
            m_ttl = Mathf.Max(0.5f, _expireAtNet - now);
            m_time = 0f;
        }
    }

    public static class DdEnemyDebuffs
    {
        public static void ApplySlow(Character c, float slowPct, float seconds)
        {
            // D27 item10：slow 时长硬帽 10s（与 SkillPayloadExecutor 钳点同源；本口是直接调用/RPC 发送源头的尾门）。
            seconds = SkillControlDurationCaps.ClampSlow(seconds);
            if (c == null || float.IsNaN(slowPct) || slowPct <= 0f || seconds <= 0f) return;
            try
            {
                int encodedLevel = CombatPipeline.EncodeSlowLevel(slowPct);
                if (encodedLevel <= 0) return;
                float appliedPct = CombatPipeline.DecodeSlowPct(encodedLevel);
                float dur = Mathf.Max(0.5f, seconds);
                var nv = c.GetComponent<ZNetView>();
                bool networked = nv != null && nv.IsValid();
                if (networked && !nv.IsOwner())
                {
                    // G-5（联机同步修复）：非 owner 端不再走原版哈希重载（它只在 owner 侧挂 SE、写不了 ZDO，
                    // 失败时还会静默退化成本地对象重载）——一条 RPC 交 owner 挂 SE + 写 ZDO 对。
                    if (!CoopSyncManager.RouteEnemySlow(c, appliedPct, dur))
                    {
                        ApplySlowLocal(c, encodedLevel, dur);
                    }
                }
                else
                {
                    // owner / 离线：本端就是模拟端——本地挂 SE（行为真正生效端），再由 owner 写 ZDO 对。
                    ApplySlowLocal(c, encodedLevel, dur);
                    if (networked) CoopSyncManager.RouteEnemySlow(c, appliedPct, dur);
                }
                ApplyAttackSlow(c, slowPct, seconds);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Debuff] slow failed: " + e.Message);
            }
        }

        /// <summary>
        /// G-5 slow 的**本端挂 SE 体（不路由）**：哈希重载可用走哈希（正常路径），不可用（ObjectDB 未注册 / 目标无有效
        /// ZNetView）走对象重载兜底并一次性 LogWarning（不再静默）。
        /// <para>仅两处调用：<see cref="ApplySlow"/>（owner / 离线 / 无主回落）与 <c>CoopSyncManager.RPC_SlowEnemy</c>
        /// （owner 端收到跨端路由 RPC）。**本函数不调 <see cref="CoopSyncManager.RouteEnemySlow"/>**（防递归/防环）。</para>
        /// </summary>
        internal static void ApplySlowLocal(Character c, int encodedLevel, float dur)
        {
            if (c == null || encodedLevel <= 0) return;
            CoopSyncManager.EnsureStatusEffects();
            var sem = c.GetSEMan();
            if (sem == null) return;
            int hash = CoopSyncManager.SlowStatusEffectName.GetStableHashCode();
            var nv = c.GetComponent<ZNetView>();
            if (ObjectDB.instance != null && ObjectDB.instance.GetStatusEffect(hash) != null
                && nv != null && nv.IsValid())
            {
                sem.AddStatusEffect(hash, true, encodedLevel, dur, 0);
                return;
            }
            WarnSlowSeUnregisteredOnce();
            var se = ScriptableObject.CreateInstance<SE_DdSlow>();
            se.name = CoopSyncManager.SlowStatusEffectName;
            se.m_name = L.T("dd_slow_name");
            se.m_tooltip = "";
            se.m_startMessage = "";
            se.m_stopMessage = "";
            se.m_repeatMessage = "";
            var applied = sem.AddStatusEffect(se, true, encodedLevel, dur, 0);
            if (applied == null)
            {
                var existing = sem.GetStatusEffect(hash);
                if (existing != null) existing.SetLevel(encodedLevel, dur);
            }
        }

        private static bool s_warnedSlowSeUnregistered;

        /// <summary>一次性告警（G-5）：慢速 SE 走对象重载兜底时明说是「仅本端行为」，消除静默假同步。</summary>
        private static void WarnSlowSeUnregisteredOnce()
        {
            if (s_warnedSlowSeUnregistered) return;
            s_warnedSlowSeUnregistered = true;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogWarning("[Debuff] SE_DdSlow 未注册 ObjectDB 或目标无有效 ZNetView，改用本地对象重载 SE（仅本端行为；跨端读取走 ZDO "
                    + EnemyDebuffSyncRules.SlowPctKey + "）");
            }
        }

        public static void ApplyAttackSlow(Character c, float slowPct, float seconds)
        {
            if (c == null || float.IsNaN(slowPct) || slowPct <= 0f || seconds <= 0f) return;
            try
            {
                var comp = c.gameObject.GetComponent<DdAttackSlow>();
                if (comp == null) comp = c.gameObject.AddComponent<DdAttackSlow>();
                comp.Apply(slowPct, seconds);
                CoopSyncManager.RouteEnemyDebuff(c, slowPct, seconds, 0f, 0f);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Debuff] attack slow failed: " + e.Message);
            }
        }

        public static void ApplyVulnerability(Character c, float pct, float seconds)
        {
            if (c == null) return;
            // D27 item10：易伤时长硬帽 10s（同源 SkillControlDurationCaps；先钳再写组件/ZDO/RPC）。
            seconds = SkillControlDurationCaps.ClampVuln(seconds);
            if (seconds <= 0f) return;
            try
            {
                var comp = c.gameObject.GetComponent<DdVulnerable>();
                if (comp == null) comp = c.gameObject.AddComponent<DdVulnerable>();
                comp.Apply(pct, seconds);
                CoopSyncManager.RouteEnemyDebuff(c, 0f, 0f, pct, seconds);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Debuff] vulnerable failed: " + e.Message);
            }
        }

        public static float VulnerabilityOf(Character c)
        {
            if (c == null) return 0f;
            try
            {
                float now = SoulRing.NetNow();
                var comp = c.gameObject.GetComponent<DdVulnerable>();
                float local = comp != null ? comp.CurrentPct : 0f;
                var nv = c.GetComponent<ZNetView>();
                var zdo = (nv != null && nv.IsValid()) ? nv.GetZDO() : null;
                if (zdo != null)
                {
                    float until = zdo.GetFloat("dd_debuff_vuln_until", 0f);
                    if (now < until)
                    {
                        float zdoVuln = zdo.GetFloat("dd_debuff_vuln", 0f);
                        if (zdoVuln > local) local = zdoVuln;
                    }
                }
                return local;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Debuff] VulnerabilityOf failed: " + e.Message);
                return 0f;
            }
        }

        /// <summary>
        /// P2 波 · P2-5：目标侧减益**一次读全（快照）**，供效果块条件
        /// <c>condition{kind:target_debuff, params{name,min}}</c> 的判定用（p2-wave-spec §4.3-4）。
        /// <para>
        /// 为何要快照：<see cref="SkillPayloadExecutor.ExecutePayloads"/> 在**本发第一个效果块之前**对每个目标调一次
        /// 本函数，之后整发共用同一份 —— 否则「同一发先挂减速、后判已减速」会自己满足自己（T5）。
        /// </para>
        /// <para>
        /// 跨端读法（联机同步修复批 · G-4/G-5/G-1 后）：减速/攻速减速/眩晕的幅度均改为「本端组件或 SE 优先 → ZDO
        /// 兜底取大」（键名单源 <see cref="EnemyDebuffSyncRules"/>，由 owner 写入；读点仍各自唯一）；
        /// 易伤/束缚/破甲**转调**各自既有读点（组件优先 → ZDO 兜底，禁第二读点）；硬直/精英**转调**既有单源。
        /// </para>
        /// <para>
        /// 已知限制（如实登记）：减速靠 owner 写回的 ZDO 值，客机读 host-owned 怪的减速可能滞后 ≤1 个网络往返
        /// （规格 T6 允许）；硬直（<c>IsStaggering</c>）仍读本端 animator tag，非 owner 端读别端怪的硬直仍可能不准（同族未修）。
        /// </para>
        /// </summary>
        public static TargetDebuffState Snapshot(Character c)
        {
            if (c == null) return TargetDebuffState.Unknown;
            try
            {
                // legacy 退役批·R2：G18 tag 捕获删除 ⇒ 三目标态直接读各自的既有单源（读点不变）。
                DdMonsterInfo info = c.GetComponent<DdMonsterInfo>();
                return new TargetDebuffState(
                    true,
                    SlowPctOf(c),
                    DdAttackSlow.GetActiveSlowPct(c),
                    VulnerabilityOf(c),
                    RootOf(c),
                    ArmorBreakOf(c),
                    DdEnemyStun.IsStunnedCrossEnd(c),
                    c.IsStaggering(),
                    info != null && info.Elite);
            }
            catch (Exception e)
            {
                // 读不到目标 = 条件不成立（不 fail-open，不把异常吞成「算满足」）
                DouluoPlugin.Log.LogWarning("[Debuff] Snapshot failed: " + e.Message);
                return TargetDebuffState.Unknown;
            }
        }

        /// <summary>
        /// 原版慢速 SE 的当前幅度（%，0 = 未减速）：**唯一读点**。
        /// <para>
        /// 为何不读「等级」：原版 <c>StatusEffect</c> 根本没有 level 字段（只有 <c>m_ttl</c> 等，
        /// 已用 Mono.Cecil 实读确认）——等级只是施加时的**传输参数**（`SEMan.RPC_AddStatusEffect` 携带
        /// <c>itemLevel</c>，接收端 `Internal_AddStatusEffect` 直接调 <c>SetLevel(itemLevel, skillLevel)</c>）。
        /// 所以读回只能看 <c>SE_DdSlow.SetLevel</c> 落下的效果值：<c>m_speedModifier = -pct/100</c>，
        /// 本处取其逆。
        /// </para>
        /// <para>
        /// 跨端读法（G-5 后）：本端 SE（owner 端真挂的 SE / 本端兜底）**优先** → ZDO 值兜底取大
        /// （键名与合并函数单源 <see cref="EnemyDebuffSyncRules"/>，形制照 <see cref="VulnerabilityOf"/>）。
        /// 非 owner 端本就没有 SE（原版哈希重载在非 owner 端返回 null），读值全部来自 owner 写回的 ZDO。
        /// </para>
        /// </summary>
        public static float SlowPctOf(Character c)
        {
            if (c == null) return 0f;
            try
            {
                float local = 0f;
                var sem = c.GetSEMan();
                if (sem != null)
                {
                    StatusEffect se = sem.GetStatusEffect(CoopSyncManager.SlowStatusEffectName.GetStableHashCode());
                    if (se != null && se.m_ttl > 0f)
                    {
                        SE_Stats stats = se as SE_Stats;
                        if (stats != null && stats.m_speedModifier < 0f)
                        {
                            local = Mathf.Clamp(-stats.m_speedModifier * 100f, 0f, 95f);
                        }
                    }
                }
                var nv = c.GetComponent<ZNetView>();
                var zdo = (nv != null && nv.IsValid()) ? nv.GetZDO() : null;
                if (zdo != null)
                {
                    float zdoPct = zdo.GetFloat(EnemyDebuffSyncRules.SlowPctKey, 0f);
                    float zdoUntil = zdo.GetFloat(EnemyDebuffSyncRules.SlowUntilKey, 0f);
                    local = EnemyDebuffSyncRules.ReadActivePct(local, zdoPct, zdoUntil, SoulRing.NetNow());
                }
                return local;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Debuff] SlowPctOf failed: " + e.Message);
                return 0f;
            }
        }

        /// <summary>
        /// 破甲（`armor_break`，机制补齐波 M2 / P0-4）唯一施加口：本机组件 + 跨端路由。
        /// 有甲世界（`Game.m_worldLevel &gt; 0`）由受击 owner 端读组件削 `ac`；无甲世界由攻击方读 ZDO 转易伤，
        /// 故照易伤先例同时写 ZDO 对（owner 写、任意端读）。幅度钳制单源 <see cref="ArmorBreakRules.ClampPct"/>。
        /// </summary>
        public static void ApplyArmorBreak(Character c, float pct, float seconds)
        {
            if (c == null || seconds <= 0f) return;
            // D27 item10：破甲时长硬帽 10s（同源 SkillControlDurationCaps；先钳再写组件/ZDO/RPC）。
            seconds = SkillControlDurationCaps.ClampArmorBreak(seconds);
            if (seconds <= 0f) return;
            float clamped = ArmorBreakRules.ClampPct(pct);
            if (clamped <= 0f) return;
            try
            {
                var comp = c.gameObject.GetComponent<DdArmorBreak>();
                if (comp == null) comp = c.gameObject.AddComponent<DdArmorBreak>();
                comp.Apply(clamped, seconds);
                CoopSyncManager.RouteEnemyArmorBreak(c, clamped, seconds);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Debuff] armor break failed: " + e.Message);
            }
        }

        /// <summary>
        /// 破甲幅度读取（**ZDO 键唯一读点**，与 <see cref="VulnerabilityOf"/> 同款）：取「本机组件」与
        /// 「owner 写进 ZDO 的值」的较大者（组件缺失/客机无组件时仍能读到）。只返回破甲幅度本身，
        /// 与易伤是否取强由消费点转调 <see cref="ArmorBreakRules.EffectiveVulnPct"/> 裁决（本函数不做合并）。
        /// </summary>
        public static float ArmorBreakOf(Character c)
        {
            if (c == null) return 0f;
            try
            {
                float now = SoulRing.NetNow();
                var comp = c.gameObject.GetComponent<DdArmorBreak>();
                float local = comp != null ? comp.CurrentPct : 0f;
                var nv = c.GetComponent<ZNetView>();
                var zdo = (nv != null && nv.IsValid()) ? nv.GetZDO() : null;
                if (zdo != null)
                {
                    float until = zdo.GetFloat("dd_debuff_break_until", 0f);
                    if (now < until)
                    {
                        float zdoBreak = zdo.GetFloat("dd_debuff_break", 0f);
                        if (zdoBreak > local) local = zdoBreak;
                    }
                }
                return local;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Debuff] ArmorBreakOf failed: " + e.Message);
                return 0f;
            }
        }

        public static bool ApplyStun(Character c, Character caster, float seconds)
        {
            if (c == null || c.IsDead() || c is Player || c.IsTamed() || seconds <= 0f) return false;
            Vector3 dir = caster != null ? (c.transform.position - caster.transform.position) : c.transform.forward;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
            return DdEnemyStun.Apply(c, dir.normalized, seconds);
        }

        public static bool ApplyTaunt(Character c, Character taunter, float seconds)
        {
            return DdEnemyTaunt.Apply(c, taunter, seconds);
        }

        /// <summary>
        /// 束缚/定身（`root`，机制补齐波批 3 · P1-4）唯一施加口：本机组件 + 跨端路由（照 <see cref="ApplyArmorBreak"/> 形制）。
        /// 门序（与 ApplyStun 早退口径一致）：player / tamed / dead 不施加（纯函数镜像 <see cref="SkillRootRules.ShouldSkip"/>）。
        /// 调用方约定：只有 <see cref="SkillRootRules.RouteOf"/> = Component（value ≥ 100）的路径会到这里；
        /// value &lt; 100 由 executor 直接走 <see cref="ApplySlow"/> 同通道（禁在组件里做第二次裁决）。
        /// </summary>
        public static void ApplyRoot(Character c, float pct, float seconds)
        {
            // 控制时长帽（2026-12-09 Q9）：本口是唯一源头（executor 直调）——先钳再算已提交值/ZDO/RPC，
            // 否则「钳在组件、ZDO 却写原值」会让 HUD/免控判据与实际停移时长不一致。
            seconds = SkillControlDurationCaps.ClampRoot(seconds);
            if (c == null || SkillRootRules.ShouldSkip(c is Player, c.IsTamed(), c.IsDead()) || seconds <= 0f) return;
            float clamped = SkillRootRules.ClampPct(pct);
            if (clamped <= 0f) return;
            try
            {
                var comp = c.gameObject.GetComponent<DdEnemyRoot>();
                if (comp == null) comp = c.gameObject.AddComponent<DdEnemyRoot>();
                comp.Apply(seconds);
                CoopSyncManager.RouteEnemyRoot(c, clamped, seconds);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Debuff] root failed: " + e.Message);
            }
        }

        /// <summary>
        /// 束缚幅度读取（**ZDO 键 `dd_debuff_root[_until]` 唯一读点**，与 <see cref="ArmorBreakOf"/> 同款）：
        /// 取「本机组件」与「owner 写进 ZDO 的值」的较大者（组件缺失/客机无组件时仍能读到）。
        /// 用于 HUD / 免疫判定；游戏内的停移本体由 <see cref="DdEnemyRoot"/> 在 owner 端执行，不经本函数。
        /// </summary>
        public static float RootOf(Character c)
        {
            if (c == null) return 0f;
            try
            {
                float now = SoulRing.NetNow();
                var comp = c.gameObject.GetComponent<DdEnemyRoot>();
                float local = comp != null ? comp.CurrentPct : 0f;
                var nv = c.GetComponent<ZNetView>();
                var zdo = (nv != null && nv.IsValid()) ? nv.GetZDO() : null;
                if (zdo != null)
                {
                    float until = zdo.GetFloat("dd_debuff_root_until", 0f);
                    if (now < until)
                    {
                        float zdoRoot = zdo.GetFloat("dd_debuff_root", 0f);
                        if (zdoRoot > local) local = zdoRoot;
                    }
                }
                return local;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Debuff] RootOf failed: " + e.Message);
                return 0f;
            }
        }
    }

    /// <summary>
    /// M8-11 驱散标签登记表：把「施加时打在状态上的标签」记在账本源键上，驱散时按标签挑条目。
    /// 只覆盖自定义账本状态（玩家侧 buff/光环）；敌人侧 SE 驱散仍由 <see cref="SkillCleanse"/> 的
    /// scope 路径处理（不与联机 RPC 签名拉扯）。
    /// </summary>
    public static class DdBuffTagRegistry
    {
        /// <summary>
        /// 替换式登记某源键的标签集（多标签全收；空集 = 清除，绝不继承旧标签）。
        /// 真源在纯核心 <see cref="BuffTagRegistry"/>（xUnit 可直断），本类只把 SoulState 翻成账本。
        /// </summary>
        public static void Register(SoulState soul, string sourceKey, IList<string> tags)
        {
            if (soul == null || soul.Ledger == null) return;
            BuffTagRegistry.Register(soul.Ledger, sourceKey, tags);
        }

        /// <summary>已登记的全部（源键, 标签组）。</summary>
        public static List<KeyValuePair<string, List<string>>> Snapshot(SoulState soul)
        {
            if (soul == null || soul.Ledger == null) return new List<KeyValuePair<string, List<string>>>();
            return BuffTagRegistry.Snapshot(soul.Ledger);
        }

        /// <summary>去掉某源键的全部登记（条目被移除时调用）。</summary>
        public static void Forget(SoulState soul, string sourceKey)
        {
            if (soul == null || soul.Ledger == null) return;
            BuffTagRegistry.Forget(soul.Ledger, sourceKey);
        }

        /// <summary>
        /// 懒清理：账本里已不存在的源键登记一并丢掉（refine#8 P0-#4）。
        /// 施加入口与驱散入口各调一次，保证「自然过期后同名源键再施加」不继承旧标签。
        /// </summary>
        public static int Prune(SoulState soul, float now)
        {
            if (soul == null || soul.Ledger == null) return 0;
            var live = new HashSet<string>(StringComparer.Ordinal);
            var entries = soul.Ledger.GetHudEntries(now);
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null || string.IsNullOrEmpty(e.SourceKey)) continue;
                live.Add(e.SourceKey);
            }
            return BuffTagRegistry.Prune(soul.Ledger, live);
        }
    }

    /// <summary>
    /// 统一净化入口（`cleanse` 原语）：按 <see cref="SkillCleanseScope"/> 的五档净化 ——
    /// `all` / `custom` / `vanilla`（旧维度：谁产生的）+ `control` / `dot`（片 4c-2 新维度：效果性质）。
    /// **分类判据单源 = <see cref="SkillCleanseTaxonomy"/>**（Core）：本类只保留「怎么移除」的机械动作，
    /// 以及 <see cref="SkillCleanseTaxonomy.IncludesStagger"/> 为真时的清踉跄。
    /// M8-11 追加：给了 <c>tagFilter</c> 时改走「按标签精确驱散账本状态」（见 <see cref="DdBuffTagRegistry"/>）。
    /// </summary>
    public static class SkillCleanse
    {
        private static readonly int[][] VanillaDebuffHashGroups =
        {
            new[] { SEMan.s_statusEffectPoison, "Poison".GetStableHashCode(), "SE_Poison".GetStableHashCode() },
            new[] { SEMan.s_statusEffectBurning, "Burning".GetStableHashCode(), "SE_Burning".GetStableHashCode() },
            new[] { SEMan.s_statusEffectFrost, "Frost".GetStableHashCode(), "SE_Frost".GetStableHashCode() },
            new[] { SEMan.s_statusEffectTared, "Tared".GetStableHashCode(), "SE_Tared".GetStableHashCode() }
        };

        public static int Apply(Character target, SkillCleanseScope scope, int maxCount = 0, IReadOnlyList<string> tagFilter = null)
        {
            if (target == null || target.IsDead()) return 0;
            int limit = maxCount > 0 ? maxCount : int.MaxValue;
            int removed = 0;

            // M8-11：带标签驱散时走精确路径（只动打了该标签的自定义账本状态），
            // 不兼容入 scope 的“全清”语义，避免服主配了标签却连带清掉无关增益。
            if (tagFilter != null && tagFilter.Count > 0)
            {
                return CleanseLedgerByTags(target, tagFilter, limit);
            }

            try
            {
                var sem = target.GetSEMan();

                // 片 4c-2（Q16/C11）：分类表驱动。旧 `doCustom/doVanilla` 二分再也表达不了「控制」这种
                // **跨** custom/vanilla 的档（冰/焦油是原版、眩晕/定身是自定义，同属控制）⇒ 判据整体搬进 Core 表。
                IReadOnlyList<SkillCleanseEntry> entries = SkillCleanseTaxonomy.Entries;
                for (int i = 0; i < entries.Count && removed < limit; i++)
                {
                    SkillCleanseEntry entry = entries[i];
                    if (!SkillCleanseTaxonomy.Includes(scope, entry)) continue;
                    removed += RemoveTaxonomyEntry(target, sem, entry, limit - removed);
                }

                // 清踉跄（破防）：只 all / control 生效（设计 §16.3）。玩家与敌人都可清。
                // 字段解析失败 ⇒ 降级不生效 + 一次性日志警告（不抛异常打断整条净化，也不哑 catch 吞掉）。
                if (removed < limit && SkillCleanseTaxonomy.IncludesStagger(scope))
                {
                    if (ClearStagger(target)) removed++;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Cleanse] Apply failed: " + e.Message);
                }
            }

            return removed;
        }

        private static int CleanseLedgerByTags(Character target, IReadOnlyList<string> tagFilter, int limit)
        {
            var player = target as Player;
            if (player == null) return 0;
            // 只有本地玩家的账本能被直接写（远端账本走现有 DdCleanseAlly RPC，不扩签名）
            if (player != Player.m_localPlayer) return 0;
            var soul = SoulState.Local ?? SoulState.Ensure(player);
            if (soul == null) return 0;

            int removed = 0;
            // refine#8 P0-#4：驱散前先清「账本里已不存在」的陈旧登记（自然过期的条目不再被误命中）
            DdBuffTagRegistry.Prune(soul, Time.time);
            var registered = DdBuffTagRegistry.Snapshot(soul);
            for (int i = 0; i < registered.Count && removed < limit; i++)
            {
                var kv = registered[i];
                // refine#8 P0-#2：条目可带多标签，任一命中即驱散（不再只看单值覆盖后的那一个）
                if (!BuffTagRegistry.Matches(soul.Ledger, kv.Key, tagFilter)) continue;
                if (soul.Ledger.RemoveBySource(kv.Key)) removed++;
                DdBuffTagRegistry.Forget(soul, kv.Key);
            }
            if (removed > 0) StatusRuntimeAdapter.Tick(player, soul);
            return removed;
        }

        /// <summary>
        /// 单条目移除**分派**（片 4c-2）：按 <see cref="SkillCleanseEntry.Key"/> 穷举，不按序数/文案。
        /// <para>default 分支记一条警告而不是静默：分类表在 Core、移除动作在宿主，新增条目忘了接动作时
        /// 必须有人喊（否则就是「分类表说清了、运行时少清一项」这种最难查的错）。</para>
        /// </summary>
        private static int RemoveTaxonomyEntry(Character target, SEMan sem, SkillCleanseEntry entry, int budget)
        {
            if (budget <= 0) return 0;
            switch (entry.Key)
            {
                case SkillCleanseTaxonomy.KeySlowSe:
                    return RemoveStatusEffectsByName(sem, SkillCleanseTaxonomy.SlowStatusEffectName, null, budget);
                case SkillCleanseTaxonomy.KeySwordField:
                    return RemoveStatusEffectsByName(sem, SkillCleanseTaxonomy.SwordFieldStatusEffectName, null, budget);
                case SkillCleanseTaxonomy.KeyDebuffSePrefix:
                    return RemoveStatusEffectsByName(sem, null, SkillCleanseTaxonomy.DebuffStatusEffectNamePrefix, budget);
                case SkillCleanseTaxonomy.KeyAttackSlow:
                    return RemoveComponentDebuffs<DdAttackSlow>(target, budget);
                case SkillCleanseTaxonomy.KeyVulnerable:
                    return RemoveComponentDebuffs<DdVulnerable>(target, budget);
                case SkillCleanseTaxonomy.KeyStun:
                    return RemoveComponentDebuffs<DdEnemyStun>(target, budget);
                case SkillCleanseTaxonomy.KeyTaunt:
                    return RemoveComponentDebuffs<DdEnemyTaunt>(target, budget);
                case SkillCleanseTaxonomy.KeySkillDot:
                    return RemoveComponentDebuffs<DdPrimitiveDot>(target, budget);
                case SkillCleanseTaxonomy.KeyRoot:
                    // 批 3 · P1-4：束缚随净化一起摘
                    return RemoveComponentDebuffs<DdEnemyRoot>(target, budget);
                case SkillCleanseTaxonomy.KeyVanillaPoison:
                    return RemoveVanillaGroup(sem, 0, budget);
                case SkillCleanseTaxonomy.KeyVanillaBurning:
                    return RemoveVanillaGroup(sem, 1, budget);
                case SkillCleanseTaxonomy.KeyVanillaFrost:
                    return RemoveVanillaGroup(sem, 2, budget);
                case SkillCleanseTaxonomy.KeyVanillaTared:
                    return RemoveVanillaGroup(sem, 3, budget);
                default:
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[Cleanse] 分类表条目「" + entry.Key + "」（" + entry.Label
                            + "）没有宿主动作，本次跳过——补 SkillCleanse.RemoveTaxonomyEntry 的 case");
                    }
                    return 0;
            }
        }

        /// <summary>
        /// 按 SE 名移除（<paramref name="exactName"/> 精确名 或 <paramref name="namePrefix"/> 前缀，二者择一）。
        /// 倒序遍历（移除会改列表），与旧实现同一口径。
        /// </summary>
        private static int RemoveStatusEffectsByName(SEMan sem, string exactName, string namePrefix, int budget)
        {
            if (sem == null || budget <= 0) return 0;
            var list = sem.GetStatusEffects();
            if (list == null) return 0;
            int n = 0;
            for (int i = list.Count - 1; i >= 0 && n < budget; i--)
            {
                var se = list[i];
                if (se == null) continue;
                string name = se.name ?? "";
                bool match = exactName != null
                    ? string.Equals(name, exactName, StringComparison.Ordinal)
                    : name.StartsWith(namePrefix, StringComparison.Ordinal);
                if (!match) continue;
                if (sem.RemoveStatusEffect(se, false)) n++;
            }
            return n;
        }

        /// <summary>原版异常一组（毒/燃烧/霜冻/焦油）：三个候选哈希任一命中即算清掉一个。</summary>
        private static int RemoveVanillaGroup(SEMan sem, int groupIndex, int budget)
        {
            if (sem == null || budget <= 0) return 0;
            if (groupIndex < 0 || groupIndex >= VanillaDebuffHashGroups.Length) return 0;
            int[] hashes = VanillaDebuffHashGroups[groupIndex];
            for (int h = 0; h < hashes.Length; h++)
            {
                int hash = hashes[h];
                if (hash == 0) continue;
                if (sem.RemoveStatusEffect(hash, false)) return 1;
            }
            return 0;
        }

        // ---------------- 片 4c-2：清踉跄（破防） ----------------

        private static System.Reflection.FieldInfo s_staggerField;
        private static bool s_staggerFieldResolved;
        private static bool s_staggerFieldUnavailableLogged;

        /// <summary>
        /// 清踉跄（破防）：把 <see cref="Character"/> 上的踉跄载体字段写 0。
        /// <para><b>为什么字段是候选表</b>：设计 §16.3 写的 `Character.m_staggerT` 在本版程序集**不存在**
        ///（assembly_valheim.dll / Assembly-CSharp.dll 元数据实读 0 命中）。实读验证到的载体是
        /// `Character.m_staggerDamage`（private Single，破防积累；满了走 `Character.Stagger()`）。
        /// 候选顺序 = 设计名 → 实读名（将来的游戏若把计时器加回来会自动接上）。</para>
        /// <para><b>取不到就降级</b>：解析失败 ⇒ 一次日志警告 + 返回 false（不生效），**绝不抛异常打断整条净化**；
        /// 写回异常也只记警告（try/catch + 日志，不是哑 catch）。</para>
        /// <para><b>限制（已登记）</b>：本版已经播起来的踉跄是 animator 状态（`IsStaggering()` 读 animator tag），
        /// 从字段层清不掉 ⇒ 本函数清的是**破防积累**（不会让下一次伤害立刻破防），不是「立刻结束当前踉跄动画」。
        /// 远端目标同此口径：盟友走 RPC 在对方机器上清，敌方远端（他机权威）清不到。</para>
        /// </summary>
        private static bool ClearStagger(Character target)
        {
            if (target == null) return false;
            System.Reflection.FieldInfo field = ResolveStaggerField();
            if (field == null) return false;
            try
            {
                object current = field.GetValue(target);
                if (!(current is float) || (float)current <= 0f) return false;
                field.SetValue(target, 0f);
                return true;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Cleanse] 清踉跄写回失败（降级不生效）：" + e.Message);
                }
                return false;
            }
        }

        /// <summary>
        /// 惰性解析踉跄字段（候选顺序见 <see cref="SkillCleanseTaxonomy.StaggerFieldCandidates"/>）。
        /// 解析结果（含「确实没有」）只探一次；取不到时**一次性**警告，避免每次净化刷屏。
        /// </summary>
        private static System.Reflection.FieldInfo ResolveStaggerField()
        {
            if (s_staggerFieldResolved) return s_staggerField;
            s_staggerFieldResolved = true;

            IReadOnlyList<string> candidates = SkillCleanseTaxonomy.StaggerFieldCandidates;
            for (int i = 0; i < candidates.Count; i++)
            {
                System.Reflection.FieldInfo f = typeof(Character).GetField(candidates[i],
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic);
                if (f == null || f.FieldType != typeof(float)) continue;
                s_staggerField = f;
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[Cleanse] 清踉跄字段 = Character." + f.Name
                        + "（候选序 " + (i + 1) + "/" + candidates.Count + "）");
                }
                return s_staggerField;
            }

            if (!s_staggerFieldUnavailableLogged && DouluoPlugin.Log != null)
            {
                s_staggerFieldUnavailableLogged = true;
                DouluoPlugin.Log.LogWarning("[Cleanse] 清踉跄降级：候选字段（"
                    + string.Join(" / ", candidates) + "）在 Character 上都不存在 ⇒ 本次与后续净化只清负面、不清踉跄");
            }
            return null;
        }

        private static int RemoveComponentDebuffs<T>(Character target, int budget) where T : Component
        {
            if (budget <= 0 || target == null) return 0;
            var comps = target.GetComponents<T>();
            if (comps == null || comps.Length == 0) return 0;
            int n = 0;
            for (int i = 0; i < comps.Length && n < budget; i++)
            {
                if (comps[i] != null)
                {
                    UnityEngine.Object.Destroy(comps[i]);
                    n++;
                }
            }
            return n;
        }
    }

    // 临时动作变速组件：仅记录倍率交由 StatusRuntimeAdapter 单一速度合成器统一输出，不直接写 Animator.speed
    public class DdTempoScale : MonoBehaviour
    {
        private static readonly Dictionary<int, float> s_activeMul = new Dictionary<int, float>();
        private static readonly Dictionary<int, float> s_activeUntil = new Dictionary<int, float>();

        private int targetId;
        private float expireAt;

        public void Init(Player player, float scale, float seconds)
        {
            if (player == null)
            {
                UnityEngine.Object.Destroy(gameObject);
                return;
            }
            targetId = player.GetInstanceID();
            float clamped = Mathf.Clamp(scale, 0.2f, 2f);
            float dur = Mathf.Max(0.2f, seconds);
            expireAt = SoulRing.NetNow() + dur;
            s_activeMul[targetId] = clamped;
            s_activeUntil[targetId] = expireAt;
            StatusRuntimeAdapter.SyncCharacterAnimatorSpeed(player, SoulState.Local);
            UnityEngine.Object.Destroy(gameObject, dur + 0.5f);
        }

        public static float GetActiveMultiplier(Player player)
        {
            if (player == null) return 1f;
            int id = player.GetInstanceID();
            float until;
            if (!s_activeUntil.TryGetValue(id, out until)) return 1f;
            if (SoulRing.NetNow() >= until)
            {
                s_activeUntil.Remove(id);
                s_activeMul.Remove(id);
                return 1f;
            }
            float mul;
            return s_activeMul.TryGetValue(id, out mul) ? mul : 1f;
        }

        public static void ClearAll()
        {
            s_activeUntil.Clear();
            s_activeMul.Clear();
        }

        void Update()
        {
            if (SoulRing.NetNow() >= expireAt)
            {
                s_activeUntil.Remove(targetId);
                s_activeMul.Remove(targetId);
                if (Player.m_localPlayer != null && Player.m_localPlayer.GetInstanceID() == targetId)
                {
                    StatusRuntimeAdapter.SyncCharacterAnimatorSpeed(Player.m_localPlayer, SoulState.Local);
                }
                UnityEngine.Object.Destroy(this);
            }
        }

        void OnDestroy()
        {
            float until;
            if (s_activeUntil.TryGetValue(targetId, out until) && SoulRing.NetNow() >= until)
            {
                s_activeUntil.Remove(targetId);
                s_activeMul.Remove(targetId);
                if (Player.m_localPlayer != null && Player.m_localPlayer.GetInstanceID() == targetId)
                {
                    StatusRuntimeAdapter.SyncCharacterAnimatorSpeed(Player.m_localPlayer, SoulState.Local);
                }
            }
        }
    }

    // 攻速减益组件：仅记录降速百分比与到期时间，由 StatusRuntimeAdapter 单一速度合成器统一写入 Animator.speed
    public class DdAttackSlow : MonoBehaviour
    {
        private static readonly Dictionary<int, DdAttackSlow> s_active = new Dictionary<int, DdAttackSlow>();

        private int characterId;
        private Character targetCharacter;
        private float pct;
        private float expireAt;

        public static bool AnyActive { get { return s_active.Count > 0; } }

        public static bool IsTracked(Character c)
        {
            if (c == null) return false;
            return s_active.ContainsKey(c.GetInstanceID());
        }

        /// <summary>
        /// 攻速降低幅度（%，0 = 无）：**唯一读点**（联机同步修复批 · G-4）。
        /// 本端组件 <see cref="DdAttackSlow"/> 优先 → owner 写进怪物 ZDO 的键（键名单源 <see cref="EnemyDebuffSyncRules"/>）
        /// 兜底取大（形制照 <see cref="DdEnemyDebuffs.VulnerabilityOf"/>）。
        /// </summary>
        public static float GetActiveSlowPct(Character c)
        {
            if (c == null) return 0f;
            int id = c.GetInstanceID();
            float local = 0f;
            DdAttackSlow entry;
            if (s_active.TryGetValue(id, out entry) && entry != null)
            {
                if (SoulRing.NetNow() >= entry.expireAt) s_active.Remove(id);
                else local = entry.pct;
            }
            var nv = c.GetComponent<ZNetView>();
            var zdo = (nv != null && nv.IsValid()) ? nv.GetZDO() : null;
            if (zdo != null)
            {
                float zdoPct = zdo.GetFloat(EnemyDebuffSyncRules.AttackSlowPctKey, 0f);
                float zdoUntil = zdo.GetFloat(EnemyDebuffSyncRules.AttackSlowUntilKey, 0f);
                local = EnemyDebuffSyncRules.ReadActivePct(local, zdoPct, zdoUntil, SoulRing.NetNow());
            }
            return local;
        }

        public static void ClearAll()
        {
            s_active.Clear();
        }

        public void Apply(float slowPct, float seconds)
        {
            if (targetCharacter == null) targetCharacter = GetComponent<Character>();
            if (targetCharacter != null) characterId = targetCharacter.GetInstanceID();
            else characterId = gameObject.GetInstanceID();

            float clampedPct = Mathf.Clamp(slowPct, 0f, 95f);
            float dur = Mathf.Max(0.2f, seconds);
            float nextUntil;
            pct = CombatPipeline.MergeDebuffPctAndExpiry(pct, expireAt, clampedPct, dur, SoulRing.NetNow(), out nextUntil);
            expireAt = nextUntil;

            s_active[characterId] = this;
            if (targetCharacter != null)
            {
                StatusRuntimeAdapter.SyncCharacterAnimatorSpeed(targetCharacter, null);
            }
        }

        void Update()
        {
            if (SoulRing.NetNow() >= expireAt)
            {
                UnityEngine.Object.Destroy(this);
            }
        }

        void OnDestroy()
        {
            DdAttackSlow cur;
            if (characterId != 0 && s_active.TryGetValue(characterId, out cur) && cur == this)
            {
                s_active.Remove(characterId);
            }
            if (targetCharacter != null)
            {
                StatusRuntimeAdapter.SyncCharacterAnimatorSpeed(targetCharacter, null);
            }
        }
    }

    // 统一在 Valheim 原版 CharacterAnimEvent 重置 Animator.speed 之后，由单一合成器维持玩家与受减速怪物的速度
    [HarmonyLib.HarmonyPatch(typeof(CharacterAnimEvent), "CustomFixedUpdate")]
    public static class PatchCharacterAnimEventSpeed
    {
        private static readonly Dictionary<int, Character> s_charCache = new Dictionary<int, Character>();

        static void Postfix(CharacterAnimEvent __instance)
        {
            if (__instance == null) return;
            if (Player.m_localPlayer == null && !DdAttackSlow.AnyActive) return;

            int instId = __instance.GetInstanceID();
            Character ch;
            if (!s_charCache.TryGetValue(instId, out ch) || ch == null)
            {
                ch = __instance.GetComponentInParent<Character>();
                if (ch == null) return;
                if (s_charCache.Count > 512) s_charCache.Clear();
                s_charCache[instId] = ch;
            }

            if (ch == Player.m_localPlayer)
            {
                StatusRuntimeAdapter.SyncCharacterAnimatorSpeed(ch, SoulState.Local);
            }
            else if (DdAttackSlow.IsTracked(ch) || IsSwiftMonster(ch))
            {
                StatusRuntimeAdapter.SyncCharacterAnimatorSpeed(ch, null);
            }
        }

        // swift（迅捷）词缀怪物每固定步也要重写 Animator.speed（原版 CharacterAnimEvent 每步会把它复位）。
        // 热路径：无分配 Contains，不调 MonsterAffixCombatRules.AttackSpeedMultiplier/FromCsv。
        private static bool IsSwiftMonster(Character ch)
        {
            var info = ch.GetComponent<DdMonsterInfo>();
            return info != null && !string.IsNullOrEmpty(info.AffixCsv) && info.AffixCsv.Contains("swift");
        }
    }

    // 攻击剪辑期间原版经 AnimationEvent 调 CharacterAnimEvent.Speed(float) 分段设速（m_animator.speed = speedScale），
    // 此时 SyncCharacterAnimatorSpeed 已因 InAttack() 早退不写；Mod 把攻速等合成乘率在此乘进剪辑值，
    // 使攻速真正作用于挥砍/挥拳动作（2.0 × 1.09 = 2.18）。零合成值原样直通。只做本地玩家；
    // 怪物 DdAttackSlow 的同类平写覆盖属登记债（方案 C 未批），不在此处处理。
    [HarmonyLib.HarmonyPatch(typeof(CharacterAnimEvent), "Speed")]
    public static class PatchCharacterAnimEventSpeedEvent
    {
        private static readonly Dictionary<int, Character> s_charCache = new Dictionary<int, Character>();

        static void Postfix(CharacterAnimEvent __instance, ref float speedScale)
        {
            if (__instance == null) return;
            var localPlayer = Player.m_localPlayer;
            if (localPlayer == null) return;

            int instId = __instance.GetInstanceID();
            Character ch;
            if (!s_charCache.TryGetValue(instId, out ch) || ch == null)
            {
                ch = __instance.GetComponentInParent<Character>();
                if (ch == null) return;
                if (s_charCache.Count > 512) s_charCache.Clear();
                s_charCache[instId] = ch;
            }
            if (ch != localPlayer) return;

            var s = SoulState.Local;
            if (s == null) return;
            var caps = DdBuffs.CurrentCaps(localPlayer);
            float atkPct = s.Ledger.GetStat(StatusStat.AttackSpeedPct, Time.time, caps);
            float tempo = DdTempoScale.GetActiveMultiplier(localPlayer);
            float slowPct = DdAttackSlow.GetActiveSlowPct(localPlayer);
            speedScale = CombatPipeline.ScaleClipSpeed(speedScale, atkPct, caps.AttackSpeedCapPct, tempo, slowPct);
        }
    }

    public class DdVulnerable : MonoBehaviour
    {
        private float pct;
        private float expireAtNet;
        public float CurrentPct { get { return SoulRing.NetNow() < expireAtNet ? pct : 0f; } }

        public void Apply(float vulnerabilityPct, float seconds)
        {
            float now = SoulRing.NetNow();
            float nextUntil;
            pct = CombatPipeline.MergeDebuffPctAndExpiry(pct, expireAtNet, vulnerabilityPct, seconds, now, out nextUntil);
            expireAtNet = nextUntil;
        }

        void Update()
        {
            if (SoulRing.NetNow() >= expireAtNet) UnityEngine.Object.Destroy(this);
        }
    }

    /// <summary>
    /// 破甲状态承载（形制照 <see cref="DdVulnerable"/>）：owner 端合并取强 + 到期自毁。
    /// 有甲世界只在本机生效（受击 owner 端读）；无甲世界另有 ZDO 对供攻击方读，见 `DdEnemyDebuffs.ArmorBreakOf`。
    /// </summary>
    public class DdArmorBreak : MonoBehaviour
    {
        private float pct;
        private float expireAtNet;
        public float CurrentPct { get { return SoulRing.NetNow() < expireAtNet ? pct : 0f; } }

        public void Apply(float armorBreakPct, float seconds)
        {
            float now = SoulRing.NetNow();
            float nextUntil;
            pct = ArmorBreakRules.MergePct(pct, expireAtNet, ArmorBreakRules.ClampPct(armorBreakPct), seconds, now, out nextUntil);
            expireAtNet = nextUntil;
        }

        void Update()
        {
            if (SoulRing.NetNow() >= expireAtNet) UnityEngine.Object.Destroy(this);
        }
    }
}
