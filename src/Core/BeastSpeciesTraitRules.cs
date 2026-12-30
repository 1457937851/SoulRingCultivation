using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // 兽武魂「物种被动」真源（附体期先天特质，纯 Core，零 Unity / BepInEx 依赖，可离线单测）。
    //
    // 口径（尘 2026-12-2x 拍板，设计台账 .scratch/beast-species-traits/design-proposal.md）：
    //   · 生效时机：仅附体期间（U 附体 / 真身强制开附体 => 真身期同样生效）；收起/死亡/换魂/退世界即撤。
    //     撤销链复用附体前缀 `form:beast:`（Exit / ReapplyBonus / ResetOnExitWorld / 洗练 的
    //     RemoveBySourcePrefix(BeastFormRules.SourcePrefix) 自动覆盖），**不另开前缀**。
    //   · 源键命名空间：`form:beast:` + `spp_` + 通道 wire 名（SkillBuffVocabulary.ToWire，禁新造第二套名），
    //     与现有 10 个附体键（dmg/armor/hp/stam/stamregen/hpregen/spirit/spiritregen/block/move）零交集。
    //   · 覆盖 28 兽（B01~B28）+ 8 Boss（S01~S08）= 36 只；每只 1~2 条正面特质 + 恰好 1 条小负面（禁全正面）。
    //     例外（2026-12-30 尘拍板）：带翅膀魀兽 B05 霜龙 / B16 邪蛛探索者 / B20 壁虱后 / B26 灰烬之鸫
    //     补一条物种被动 FallDmgReducePct 20（“物种·霜翼 / 浮翼 / 囊翼 / 铁翼”，原定 50% 方案取消）
    //     ⇒ 这 4 只变成 **3 正面 + 1 阴性 = 4 条**；B13 夜蝠（20）与 S04 冰霜龙母（28）原本已有，不动；
    //     无翼的其余 4 只 Boss/兽不加。tests/BeastSpeciesTraitRulesTests 的条数/正面数锁同口径放宽到这几只。
    //     Boss 与兽同档（不再 ×1.5，单系抗性兽 15~25 / Boss 25~35，远低于 60% 抗性帽）。
    //   · 通道只用 StatusStat 既有且有运行期消费点的属性；**禁 DamagePct**（form:beast: 前缀在持械时会被
    //     战斗管道的「排除来源前缀」查询整段排除 => 同前缀的物种增伤会静默失效）、禁 ResAllPct（独立乘区叠太强）、
    //     禁 DamageTakenFlat/DamageTakenPct（真身/盾约定通道）、禁 StaminaRegen。
    //   · 负面只选「负值真的会生效」的通道：单系抗性/CritChance/CritDamage/Cooldown 的负值会被
    //     StatusLedger.ApplyStatCaps 钳回 0（等于假负面），故负面只用移速/攻速/护甲/负重/泳速/生命/
    //     体力或魂力消耗等会真实下行的通道。注意符号约定两例外：
    //       - StaminaCostPct：负值 = 省体力（正面），**正值 = 更费体力（负面）**；
    //       - SpiritCostPct：正值 = 省魂（正面），负值 = 加价（负面）。
    //     IsDownside(spec) 是「该条按通道符号约定是否为负面」的唯一判据（测试/探针共用）。
    //   · HUD：状态方格阵按 SourcePrefix 跳过（属性面板汇总照常读账本，无需单独做行）。

    /// <summary>单条物种被动账本规格：StatusStat 键 + 值（按通道符号约定定正负）+ 源键后缀 + 显示名。</summary>
    public readonly struct SpeciesTraitSpec
    {
        public SpeciesTraitSpec(StatusStat stat, float value, string sourceSuffix, string displayName)
        {
            Stat = stat;
            Value = value;
            SourceSuffix = sourceSuffix ?? "";
            DisplayName = displayName ?? "";
        }

        public StatusStat Stat { get; }
        public float Value { get; }
        public string SourceSuffix { get; }
        public string DisplayName { get; }

        /// <summary>完整账本源键（form:beast:spp_&lt;suffix&gt;）。</summary>
        public string SourceKey { get { return BeastSpeciesTraitRules.SourcePrefix + SourceSuffix; } }
    }

    public static class BeastSpeciesTraitRules
    {
        // ---------- 源键 ----------
        // 命名空间段：与 BeastFormRules 的 10 个既有附体键彻底隔离（同键会走「刷新/取大」而不是新增）。
        public const string TraitKeyNamespace = "spp_";
        // 完整源键前缀 = form:beast:spp_（仍落在 form:beast: 前缀内 => 按前缀撤销自动覆盖）。
        public const string SourcePrefix = BeastFormRules.SourcePrefix + TraitKeyNamespace;

        // KnockbackImmune 是布尔语义（>0 免疫），唯一合法值 = 1。
        public const float KnockbackImmuneValue = 1f;

        // ---------- 通道白名单（design-proposal §2 已逐条核实运行期消费点） ----------
        private static readonly StatusStat[] s_allowedStats = new[]
        {
            StatusStat.MoveSpeedPct,
            StatusStat.AttackSpeedPct,
            StatusStat.CritChancePct,
            StatusStat.CritDamagePct,
            StatusStat.LifestealPct,
            StatusStat.ArmorFlat,
            StatusStat.ArmorPct,
            StatusStat.PhysResPct,
            StatusStat.FireResPct,
            StatusStat.FrostResPct,
            StatusStat.LightningResPct,
            StatusStat.PoisonResPct,
            StatusStat.CarryWeight,
            StatusStat.SwimSpeedPct,
            StatusStat.StaminaMax,
            StatusStat.StaminaCostPct,
            StatusStat.StaggerPct,
            StatusStat.KnockbackPct,
            StatusStat.KnockbackImmune,
            StatusStat.FallDmgReducePct,
            StatusStat.MaxHpFlat,
            StatusStat.MaxHpPct,
            StatusStat.HpRegen,
            StatusStat.HpRegenPct,
            StatusStat.SpiritMaxFlat,
            StatusStat.SpiritRegenPct,
            StatusStat.SpiritCostPct,
            StatusStat.CooldownPct
        };

        public static IReadOnlyList<StatusStat> AllowedStats { get { return s_allowedStats; } }

        public static bool IsAllowedStat(StatusStat stat)
        {
            for (int i = 0; i < s_allowedStats.Length; i++)
            {
                if (s_allowedStats[i] == stat) return true;
            }
            return false;
        }

        /// <summary>
        /// 该条按通道符号约定是否为「正面」：
        /// 除 StaminaCostPct（正值 = 更费体力 = 负面）外，其余白名单通道一律正值 = 正面、负值 = 负面。
        /// </summary>
        public static bool IsBeneficial(StatusStat stat, float value)
        {
            if (stat == StatusStat.StaminaCostPct) return value < 0f;
            return value > 0f;
        }

        public static bool IsDownside(SpeciesTraitSpec spec)
        {
            return !IsBeneficial(spec.Stat, spec.Value);
        }

        /// <summary>账本源键（form:beast:spp_&lt;wire&gt;）：wire 名唯一真源 = SkillBuffVocabulary.ToWire。</summary>
        public static string SourceKeyFor(StatusStat stat)
        {
            return SourcePrefix + SkillBuffVocabulary.ToWire(stat);
        }

        // ---------- 36 只名单（顺序 = PhantomRules.KnownSoulIds 的 B/S 段） ----------
        private static readonly string[] s_soulIds =
        {
            "B01","B02","B03","B04","B05","B06","B07","B08","B09","B10","B11","B12","B13","B14","B15","B16","B17",
            "B18","B19","B20","B21","B22","B23","B24","B25","B26","B27","B28",
            "S01","S02","S03","S04","S05","S06","S07","S08"
        };

        public static IReadOnlyList<string> AllSoulIds { get { return s_soulIds; } }

        // ---------- 物种特质表（最终 36 只；与 build-report 同源） ----------
        // 每条 = 正面 1~2 条（数值比 design-proposal §3 整体降一档）+ 小负面恰好 1 条（与物种主题匹配）。
        private static readonly Dictionary<string, SpeciesTraitSpec[]> s_traits = BuildTable();

        private static SpeciesTraitSpec T(StatusStat stat, float value, string displayName)
        {
            return new SpeciesTraitSpec(stat, value, SkillBuffVocabulary.ToWire(stat), displayName);
        }

        private static Dictionary<string, SpeciesTraitSpec[]> BuildTable()
        {
            var map = new Dictionary<string, SpeciesTraitSpec[]>(StringComparer.Ordinal);

            // ---- 兽武魂 B01~B28 ----
            map["B01"] = new[] {
                T(StatusStat.MoveSpeedPct, 7f, "物种·迅足"),
                T(StatusStat.AttackSpeedPct, 5f, "物种·迅爪"),
                T(StatusStat.MaxHpFlat, -10f, "物种·薄皮")
            };
            map["B02"] = new[] {
                T(StatusStat.CarryWeight, 50f, "物种·负重"),
                T(StatusStat.MaxHpFlat, 20f, "物种·厚躯"),
                T(StatusStat.MoveSpeedPct, -5f, "物种·笨重")
            };
            map["B03"] = new[] {
                T(StatusStat.MoveSpeedPct, 5f, "物种·直冲"),
                T(StatusStat.StaggerPct, 8f, "物种·猛撞"),
                T(StatusStat.StaminaCostPct, 8f, "物种·冲耗")
            };
            map["B04"] = new[] {
                T(StatusStat.StaminaCostPct, -8f, "物种·省力"),
                T(StatusStat.StaminaMax, 15f, "物种·长气"),
                T(StatusStat.ArmorFlat, -3f, "物种·无甲")
            };
            // 带翅膀翼兽补坠落减伤 20（2026-12-30 尘拍板，见本表下方「翼兽坠落减伤」注）：
            // 原 50% 方案取消，改为照 B13 夜蝠「物种·轻翼」口径补一条 FallDmgReducePct 20（B05/B16/B20/B26 四只）。
            map["B05"] = new[] {
                T(StatusStat.FrostResPct, 20f, "物种·寒息"),
                T(StatusStat.SpiritMaxFlat, 15f, "物种·龙脉"),
                T(StatusStat.FallDmgReducePct, 20f, "物种·霜翼"),
                T(StatusStat.AttackSpeedPct, -5f, "物种·幼龙迟缓")
            };
            map["B06"] = new[] {
                T(StatusStat.SwimSpeedPct, 20f, "物种·海游"),
                T(StatusStat.PoisonResPct, 18f, "物种·耐毒"),
                T(StatusStat.MoveSpeedPct, -6f, "物种·陆行慢")
            };
            map["B07"] = new[] {
                T(StatusStat.CarryWeight, 70f, "物种·驮运"),
                T(StatusStat.ArmorFlat, 6f, "物种·铁背"),
                T(StatusStat.MoveSpeedPct, -6f, "物种·牛步")
            };
            map["B08"] = new[] {
                T(StatusStat.ArmorPct, 6f, "物种·山甲"),
                T(StatusStat.KnockbackImmune, KnockbackImmuneValue, "物种·不移"),
                T(StatusStat.MoveSpeedPct, -6f, "物种·沉重")
            };
            map["B09"] = new[] {
                T(StatusStat.SpiritRegenPct, 10f, "物种·灵泉"),
                T(StatusStat.CooldownPct, 4f, "物种·疾咒"),
                T(StatusStat.MaxHpFlat, -10f, "物种·矮躯")
            };
            map["B10"] = new[] {
                T(StatusStat.CritChancePct, 6f, "物种·骨刃"),
                T(StatusStat.AttackSpeedPct, 4f, "物种·连击"),
                T(StatusStat.ArmorFlat, -3f, "物种·无肉")
            };
            map["B11"] = new[] {
                T(StatusStat.ArmorFlat, 8f, "物种·岩躯"),
                T(StatusStat.StaggerPct, 10f, "物种·重拳"),
                T(StatusStat.MoveSpeedPct, -6f, "物种·石步")
            };
            map["B12"] = new[] {
                T(StatusStat.LifestealPct, 2f, "物种·吮血"),
                T(StatusStat.AttackSpeedPct, 7f, "物种·疾叮"),
                T(StatusStat.MaxHpFlat, -12f, "物种·纤体")
            };
            map["B13"] = new[] {
                T(StatusStat.FallDmgReducePct, 20f, "物种·轻翼"),
                T(StatusStat.MoveSpeedPct, 6f, "物种·夜飞"),
                T(StatusStat.MaxHpFlat, -8f, "物种·薄翼")
            };
            map["B14"] = new[] {
                T(StatusStat.FrostResPct, 15f, "物种·阴寒"),
                T(StatusStat.SpiritCostPct, 9f, "物种·轻耗"),
                T(StatusStat.MaxHpFlat, -10f, "物种·虚体")
            };
            map["B15"] = new[] {
                T(StatusStat.PoisonResPct, 25f, "物种·毒胎"),
                T(StatusStat.HpRegen, 0.4f, "物种·缓愈"),
                T(StatusStat.MoveSpeedPct, -6f, "物种·黏滞")
            };
            map["B16"] = new[] {
                T(StatusStat.CritDamagePct, 12f, "物种·毒颚"),
                T(StatusStat.AttackSpeedPct, 6f, "物种·六足"),
                T(StatusStat.FallDmgReducePct, 20f, "物种·浮翼"),
                T(StatusStat.SwimSpeedPct, -12f, "物种·畏水")
            };
            map["B17"] = new[] {
                T(StatusStat.FrostResPct, 22f, "物种·冻骨"),
                T(StatusStat.ArmorFlat, 7f, "物种·冰皮"),
                T(StatusStat.AttackSpeedPct, -5f, "物种·僵肢")
            };
            map["B18"] = new[] {
                T(StatusStat.MoveSpeedPct, 6f, "物种·扑猎"),
                T(StatusStat.CritChancePct, 7f, "物种·裂喉"),
                T(StatusStat.ArmorFlat, -3f, "物种·轻身")
            };
            map["B19"] = new[] {
                T(StatusStat.FireResPct, 20f, "物种·火肤"),
                T(StatusStat.KnockbackPct, 10f, "物种·蛮撞"),
                T(StatusStat.SwimSpeedPct, -10f, "物种·惧水")
            };
            map["B20"] = new[] {
                T(StatusStat.PoisonResPct, 25f, "物种·毒巢"),
                T(StatusStat.MaxHpFlat, 28f, "物种·母体"),
                T(StatusStat.FallDmgReducePct, 20f, "物种·囊翼"),
                T(StatusStat.AttackSpeedPct, -5f, "物种·臃肿")
            };
            map["B21"] = new[] {
                T(StatusStat.PoisonResPct, 15f, "物种·小毒"),
                T(StatusStat.MoveSpeedPct, 5f, "物种·窜行"),
                T(StatusStat.MaxHpFlat, -8f, "物种·微躯")
            };
            map["B22"] = new[] {
                T(StatusStat.SpiritCostPct, 9f, "物种·精算"),
                T(StatusStat.ArmorFlat, 4f, "物种·轻甲"),
                T(StatusStat.MoveSpeedPct, -5f, "物种·短腿")
            };
            map["B23"] = new[] {
                T(StatusStat.SwimSpeedPct, 15f, "物种·潜游"),
                T(StatusStat.LifestealPct, 3f, "物种·噬血"),
                T(StatusStat.MoveSpeedPct, -5f, "物种·陆笨")
            };
            map["B24"] = new[] {
                T(StatusStat.FrostResPct, 18f, "物种·寒躯"),
                T(StatusStat.MaxHpFlat, 28f, "物种·巨躯"),
                T(StatusStat.AttackSpeedPct, -5f, "物种·冻迟")
            };
            map["B25"] = new[] {
                T(StatusStat.LifestealPct, 3f, "物种·食腐"),
                T(StatusStat.HpRegenPct, 8f, "物种·死愈"),
                T(StatusStat.MoveSpeedPct, -5f, "物种·沉尸")
            };
            map["B26"] = new[] {
                T(StatusStat.FireResPct, 18f, "物种·烬羽"),
                T(StatusStat.CritChancePct, 7f, "物种·啄睛"),
                T(StatusStat.FallDmgReducePct, 20f, "物种·铁翼"),
                T(StatusStat.MaxHpFlat, -10f, "物种·轻骨")
            };
            map["B27"] = new[] {
                T(StatusStat.ArmorPct, 7f, "物种·树皮"),
                T(StatusStat.KnockbackPct, 12f, "物种·横扫"),
                T(StatusStat.MoveSpeedPct, -6f, "物种·盘根")
            };
            map["B28"] = new[] {
                T(StatusStat.FireResPct, 20f, "物种·焦骨"),
                T(StatusStat.StaggerPct, 8f, "物种·重劈"),
                T(StatusStat.MoveSpeedPct, -6f, "物种·僵步")
            };

            // ---- Boss 武魂 S01~S08（与兽同档：单系抗性 25~35，不再 ×1.5） ----
            map["S01"] = new[] {
                T(StatusStat.MoveSpeedPct, 9f, "物种·雷驰"),
                T(StatusStat.LightningResPct, 30f, "物种·引雷"),
                T(StatusStat.ArmorFlat, -4f, "物种·瘦骨")
            };
            map["S02"] = new[] {
                T(StatusStat.PhysResPct, 25f, "物种·木石"),
                T(StatusStat.ArmorPct, 7f, "物种·根皮"),
                T(StatusStat.MoveSpeedPct, -6f, "物种·根固")
            };
            map["S03"] = new[] {
                T(StatusStat.PoisonResPct, 28f, "物种·毒胞"),
                T(StatusStat.MaxHpPct, 7f, "物种·腐胀"),
                T(StatusStat.MoveSpeedPct, -6f, "物种·泥滞")
            };
            map["S04"] = new[] {
                T(StatusStat.FrostResPct, 28f, "物种·极寒"),
                T(StatusStat.FallDmgReducePct, 28f, "物种·展翼"),
                T(StatusStat.AttackSpeedPct, -6f, "物种·巨翼迟")
            };
            map["S05"] = new[] {
                T(StatusStat.FireResPct, 28f, "物种·炎骸"),
                T(StatusStat.SpiritCostPct, 10f, "物种·驭焰"),
                T(StatusStat.MoveSpeedPct, -6f, "物种·巨骸")
            };
            map["S06"] = new[] {
                T(StatusStat.CritChancePct, 9f, "物种·蜂针"),
                T(StatusStat.AttackSpeedPct, 8f, "物种·群舞"),
                T(StatusStat.MaxHpFlat, -18f, "物种·壳薄")
            };
            map["S07"] = new[] {
                T(StatusStat.FireResPct, 32f, "物种·青焰"),
                T(StatusStat.CooldownPct, 7f, "物种·轮回"),
                T(StatusStat.StaminaCostPct, 10f, "物种·龙息耗")
            };
            map["S08"] = new[] {
                T(StatusStat.FrostResPct, 28f, "物种·冰封"),
                T(StatusStat.ArmorFlat, 10f, "物种·冰甲"),
                T(StatusStat.AttackSpeedPct, -6f, "物种·冰僵")
            };

            return map;
        }

        /// <summary>该武魂的物种特质列表；未知 / 空 id 返回空数组（不抛）。</summary>
        public static IReadOnlyList<SpeciesTraitSpec> TraitsFor(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return Array.Empty<SpeciesTraitSpec>();
            SpeciesTraitSpec[] specs;
            return s_traits.TryGetValue(soulId, out specs) ? specs : Array.Empty<SpeciesTraitSpec>();
        }

        /// <summary>
        /// 把某武魂的物种特质写入账本（唯一写入口，宿主只调一次）。
        /// <para>护栏（整次原子校验后再写，绝不半写）：</para>
        /// <para>· 通道必须在 <see cref="AllowedStats"/> 白名单内（禁 DamagePct / ResAllPct / DamageTaken* / StaminaRegen 等）；</para>
        /// <para>· 值必须有限且非 0（正负均合法，负值仅用于已核实会真实生效的下行通道）；源键后缀不得为空。</para>
        /// <para>返回实际写入条数（0 = 未知 id / 过期时长 / ledger 为空）；-1 = 表条目违反护栏（宿主必须 LogError，不得静默）。</para>
        /// </summary>
        public static int WriteToLedger(StatusLedger ledger, string soulId, float duration, string sourceLabel, float now)
        {
            if (ledger == null) return 0;
            if (string.IsNullOrEmpty(soulId)) return 0;
            IReadOnlyList<SpeciesTraitSpec> specs = TraitsFor(soulId);
            if (specs.Count == 0) return 0;

            for (int i = 0; i < specs.Count; i++)
            {
                SpeciesTraitSpec s = specs[i];
                if (!IsAllowedStat(s.Stat)) return -1;
                if (!FiniteGuardRules.IsFinite(s.Value) || s.Value == 0f) return -1;
                if (string.IsNullOrEmpty(s.SourceSuffix)) return -1;
            }

            int written = 0;
            for (int i = 0; i < specs.Count; i++)
            {
                SpeciesTraitSpec s = specs[i];
                StatusEntry entry = ledger.Apply(new StatusRequest
                {
                    SourceKey = s.SourceKey,
                    DisplayName = s.DisplayName,
                    SourceLabel = sourceLabel,
                    Stat = s.Stat,
                    Value = s.Value,
                    Duration = duration
                }, now);
                if (entry != null) written++;
            }
            return written;
        }
    }
}
