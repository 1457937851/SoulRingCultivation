using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // M5-05 切片 A：六类虚弱模板真源（纯 Core，零 Unity / BepInEx 依赖，可离线单测）。
    //
    // 权威数值 = m5-proposal-tables.md §P5 定档表（尘 2026-11-25 确认）+ issue 05 监工拍板 9 条。
    // 真身结束施加对应虚弱（限时 + HUD 图标灰），宿主（TrueBodyWeakness.OnEnded）禁止散写数字。
    // 查表严格按 weakness_profile（B20 壁虱后 profile=坦克 / weakness=毒虫，刻意分离，虚弱按毒虫）。
    // 所有账本源键一律 `form:weak:<suffix>`（独立前缀，避免被 StatusGridFormatter 误涂真身橙框）。
    // 六类剖面按 weakness_profile；器/辅助（category=weapon，weakness_profile 空）→ 通用轻度虚弱
    // （切片 F，尘拍板补轻度：攻速 -15%）；兽/Boss 空/未知 weakness_profile 仍返回 null（不施加）。
    // T4-a（需求 truebody-v1 §E2，尘 2026-12-07 拍板）：虚弱**时长**不再是每剖面一个常量，
    // 统一为 10s + 本次真身时长 × 3%（六类剖面与器/辅助同一公式，300s 真身 ⇒ 19s）。

    /// <summary>虚弱特殊机制标记位（引擎钩子切片 C 消费；本切片只登记语义真源）。</summary>
    [Flags]
    public enum WeaknessMechanic
    {
        None = 0,
        /// <summary>毒虫：间歇锁输入（0.5s 锁 / 1.5s 周期，共 3 次）。</summary>
        Stun = 1 << 0,
        /// <summary>毒虫：潜行失效（Character.IsSneaking prefix false）。</summary>
        Reveal = 1 << 1,
        /// <summary>飞行：过热（攻速 -20%）；禁飞/滑翔由真身结束 glide 卸载自然解除，留 API 注释。</summary>
        Overheat = 1 << 2,
        /// <summary>特殊·机动：移速锁。</summary>
        MoveLock = 1 << 3,
        /// <summary>特殊·水：脱水耐力锁（空档，§P5 无兽对应，留 API）。</summary>
        WaterStaminaLock = 1 << 4
    }

    /// <summary>单条虚弱账本规格：StatusStat 键 + 值 + 源键后缀 + 显示名。</summary>
    public readonly struct WeaknessStatSpec
    {
        public WeaknessStatSpec(StatusStat stat, float value, string sourceSuffix, string displayName)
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

        /// <summary>完整账本源键（form:weak:<suffix>）。</summary>
        public string SourceKey => TrueBodyWeaknessRules.SourcePrefix + SourceSuffix;
    }

    /// <summary>虚弱规格：键集 + 时长 + 特殊机制标记。null = 该武魂无虚弱。</summary>
    public readonly struct WeaknessSpec
    {
        public WeaknessSpec(IReadOnlyList<WeaknessStatSpec> stats, float durationSeconds, WeaknessMechanic mechanic)
        {
            Stats = stats ?? Array.Empty<WeaknessStatSpec>();
            DurationSeconds = durationSeconds;
            Mechanic = mechanic;
        }

        public IReadOnlyList<WeaknessStatSpec> Stats { get; }
        public float DurationSeconds { get; }
        public WeaknessMechanic Mechanic { get; }

        public bool HasMechanic(WeaknessMechanic flag) => (Mechanic & flag) != 0;
    }

    public static class TrueBodyWeaknessRules
    {
        // ---------- 源键前缀 ----------
        public const string SourcePrefix = "form:weak:";

        // ---------- 源键后缀 ----------
        public const string SuffixMove = "move";
        public const string SuffixArmor = "armor";
        public const string SuffixAttackSpeed = "atkspd";
        public const string SuffixStamina = "stamina";
        public const string SuffixSpirit = "spirit";

        // ---------- 数值定档（m5-proposal-tables.md §P5 + issue 05 拍板 + T4-a 时长公式） ----------
        // 敏攻
        public const float AgileMoveSpeedPct = -40f;
        public const float AgileArmorPct = -30f;              // 护甲-30%（ArmorPct，非 ResAll，见拍板 P1）
        // 坦克
        public const float TankAttackSpeedPct = -35f;
        public const float TankStaminaRegenPct = -50f;        // StaminaRegen 乘率百分点（严禁新建 StaminaRegenPct）
        // 飞行
        public const float FlightOverheatAttackSpeedPct = -20f;
        // 毒虫
        public const float VenomStunLockSeconds = 0.5f;        // 每次锁输入 0.5s
        public const float VenomStunPeriodSeconds = 1.5f;      // 每 1.5s 一次
        public const int VenomStunMaxPulses = 3;               // 共 3 次脉冲（首次 0s 起，之后每 1.5s）——E7 拍板：不随窗长缩放
        // 法伤
        public const float CasterSpiritRegenPct = -50f;        // 魂力透支（魂力回复 -50%）
        // 特殊
        public const float SpecialMoveLockPct = -40f;          // 移速锁（与敏攻同口径；「更锁」备选 -50）
        // 器/辅助通用轻度虚弱（切片 F：尘拍板「补轻度虚弱」，监工定档攻速 -15%）
        public const float UniversalLightAttackSpeedPct = -15f;

        // ---------- 结束虚弱时长：唯一公式（需求 truebody-v1 §E2，尘 2026-12-07 拍板） ----------
        // 虚弱 = 10s + **本次真身时长** × 3%（300s -> 19s / 25s -> 10.75s / 60s -> 11.8s）。
        // 六类剖面 + 器/辅助**统一**走这一条：旧的「敏攻/坦克/法伤 = 8s、飞行/毒虫 = 6s、器/辅助通用轻档 = 5s」
        // 全部作废（尘拍板：修正旧「器/辅助无虚弱」口径，也修正每剖面各自一个秒数）。
        // **为什么把旧剖面时长常量（AgileDurationSeconds 等 8 个）直接删掉而不是留作基准**：
        //   T4-a 前 `WeaknessControl` 正是拿 `VenomDurationSeconds = 6f` 当「虚弱窗长」反推 elapsed，
        //   才导致了「公式改 19s ⇒ elapsed 算成 −13 ⇒ 整段锁输入」这个反向损坏。常量一旦留着，
        //   下一个人仍会把它当窗长读（名字就叫 DurationSeconds）；删掉后唯一窗长真源 = 实际施加的
        //   `WeaknessSpec.DurationSeconds`（WeaknessControl 侧的 `TrueBodyWeakness.WeaknessDurationSeconds`）。
        public const float WeaknessBaseSeconds = 10f;
        public const float WeaknessDurationPct = 3f;

        /// <summary>
        /// 结束虚弱窗时长唯一公式：<c>10 + 本次真身时长 × 3%</c>（E2，零 Unity，可离线单测）。
        /// 非有限入参回落 canon 真身时长（<see cref="TrueBodyRules.DurationSeconds"/>）对应值；负时长按 0 算。
        /// </summary>
        public static float WeaknessDurationSecondsFor(float trueBodyDurationSeconds)
        {
            float d = trueBodyDurationSeconds;
            if (float.IsNaN(d) || float.IsInfinity(d)) d = TrueBodyRules.DurationSeconds;
            if (d < 0f) d = 0f;
            return WeaknessBaseSeconds + d * (WeaknessDurationPct / 100f);
        }

        // ---------- 各档静态只读键集（零分配负担可忽略） ----------

        private static readonly WeaknessStatSpec[] s_agileStats =
        {
            new WeaknessStatSpec(StatusStat.MoveSpeedPct, AgileMoveSpeedPct, SuffixMove, "虚弱·移速"),
            new WeaknessStatSpec(StatusStat.ArmorPct, AgileArmorPct, SuffixArmor, "虚弱·护甲")
        };

        private static readonly WeaknessStatSpec[] s_tankStats =
        {
            new WeaknessStatSpec(StatusStat.AttackSpeedPct, TankAttackSpeedPct, SuffixAttackSpeed, "虚弱·攻速"),
            new WeaknessStatSpec(StatusStat.StaminaRegen, TankStaminaRegenPct, SuffixStamina, "虚弱·耐力")
        };

        private static readonly WeaknessStatSpec[] s_flightStats =
        {
            new WeaknessStatSpec(StatusStat.AttackSpeedPct, FlightOverheatAttackSpeedPct, SuffixAttackSpeed, "过热·攻速")
        };

        private static readonly WeaknessStatSpec[] s_venomStats = Array.Empty<WeaknessStatSpec>();

        private static readonly WeaknessStatSpec[] s_casterStats =
        {
            new WeaknessStatSpec(StatusStat.SpiritRegenPct, CasterSpiritRegenPct, SuffixSpirit, "虚弱·魂回")
        };

        private static readonly WeaknessStatSpec[] s_specialMoveStats =
        {
            new WeaknessStatSpec(StatusStat.MoveSpeedPct, SpecialMoveLockPct, SuffixMove, "虚弱·移速锁")
        };

        private static readonly WeaknessStatSpec[] s_universalLightStats =
        {
            new WeaknessStatSpec(StatusStat.AttackSpeedPct, UniversalLightAttackSpeedPct, SuffixAttackSpeed, "虚弱·攻速")
        };

        /// <summary>器/辅助通用轻度虚弱属性集（切片 F）：攻速 -15%，时长走统一公式（E2）。
        /// 注：不对外暴露副本（T4-a R1 清理：曾开过 `UniversalLightStats` 只读属性，全仓零消费，属死 API，已删）。</summary>

        /// <summary>
        /// 按 weakness_profile（+ profile 供「特殊」子类判定，+ category 供器/辅助轻度虚弱分流）返回虚弱规格；
        /// 空/未知 weakness_profile 且 category=weapon → 通用轻度虚弱；否则 null（不施加）。
        /// <para><b>T4-a（需求 truebody-v1 §E2/E5）</b>：<paramref name="trueBodyDurationSeconds"/> = **本次真身时长快照**
        /// （由 <c>TrueBodyInput.Begin</c> 快照、<c>TrueBodyWeakness.OnEnded</c> 传入）；六类剖面 + 器/辅助
        /// 统一走 <see cref="WeaknessDurationSecondsFor"/>（10 + d×3%），不再有「每剖面一个固定秒数」。</para>
        /// <para><b>四个参数全部**必填**（T4-a R1 修正）</b>：上一版给后三个写了缺省值
        /// （<c>profile="" / category="" / duration=TrueBodyRules.DurationSeconds</c>），那是个静默陷阱——
        /// 未来任何运行时调用方漏传时长，就会不报错地按 canon 300s 算出 19s 虚弱窗，而不是本次快照。
        /// “必填”是本层的唯一保护（C# 不允许必填参数排在可选参数后，所以三个一起拿掉缺省）。</para>
        /// </summary>
        public static WeaknessSpec? WeaknessFor(string weaknessProfile, string profile, string category,
            float trueBodyDurationSeconds)
        {
            float duration = WeaknessDurationSecondsFor(trueBodyDurationSeconds);
            switch (BeastProfileRules.Normalize(weaknessProfile))
            {
                case "敏攻":
                    return new WeaknessSpec(s_agileStats, duration, WeaknessMechanic.None);
                case "坦克":
                    return new WeaknessSpec(s_tankStats, duration, WeaknessMechanic.None);
                case "飞行":
                    return new WeaknessSpec(s_flightStats, duration, WeaknessMechanic.Overheat);
                case "毒虫":
                    return new WeaknessSpec(s_venomStats, duration, WeaknessMechanic.Stun | WeaknessMechanic.Reveal);
                case "法伤":
                    return new WeaknessSpec(s_casterStats, duration, WeaknessMechanic.None);
                case "特殊":
                    return SpecialSpec(profile, duration);
                default:
                    // 空/未知 weakness_profile：仅器/辅助（category=weapon，含 SupportTool/SupportFood）给
                    // 通用轻度虚弱（切片 F）：**时长同样走 10 + d×3%**（E2：器/辅助不特殊）。
                    return IsWeaponCategory(category)
                        ? new WeaknessSpec(s_universalLightStats, duration, WeaknessMechanic.None)
                        : (WeaknessSpec?)null;
            }
        }

        private static bool IsWeaponCategory(string category)
        {
            return string.Equals((category ?? string.Empty).Trim(), ArchetypeRules.CategoryWeapon, StringComparison.OrdinalIgnoreCase);
        }

        private static WeaknessSpec SpecialSpec(string profile, float duration)
        {
            var p = BeastProfileRules.Normalize(profile);
            if (p.Contains("水"))
            {
                // 水→脱水耐力锁：空档（§P5 无兽对应，留 API 供未来接入）
                return new WeaknessSpec(Array.Empty<WeaknessStatSpec>(), duration, WeaknessMechanic.WaterStaminaLock);
            }
            // 机动（B04 灵鹿）→ 移速锁；其余特殊子类回落移速锁
            return new WeaknessSpec(s_specialMoveStats, duration, WeaknessMechanic.MoveLock);
        }

        // ---------- 间歇眩晕脉冲纯函数（切片 C 消费；零 Unity/时间依赖，可离线单测） ----------

        /// <summary>
        /// elapsedSeconds 时刻是否处于「锁输入」脉冲内。脉冲 i（i 从 0 起）起始 = i*periodSeconds，
        /// 每次持续 lockSeconds，共 maxPulses 次；elapsedSeconds 为负或参数非法 → false。
        /// </summary>
        public static bool IsStunPulseActive(float elapsedSeconds, float lockSeconds, float periodSeconds, int maxPulses)
        {
            if (elapsedSeconds < 0f || lockSeconds <= 0f || periodSeconds <= 0f || maxPulses <= 0) return false;
            for (int i = 0; i < maxPulses; i++)
            {
                float start = i * periodSeconds;
                if (elapsedSeconds < start) break;              // 已越过所有脉冲
                if (elapsedSeconds < start + lockSeconds) return true;
            }
            return false;
        }

        /// <summary>
        /// 毒虫虚弱窗内的眩晕脉冲（定档常量：0.5s 锁 / 1.5s 周期 / **共 3 次**）。
        /// <para>E7 拍板（需求 truebody-v1）：脉冲次数**不随窗长缩放**。300s 真身 ⇒ 19s 虚弱窗，
        /// 但只在前 4.5s 有三次高压锁输入，后 14.5s 只剩「显形」无压制。</para>
        /// </summary>
        public static bool IsStunPulseActive(float elapsedSeconds)
            => IsStunPulseActive(elapsedSeconds, VenomStunLockSeconds, VenomStunPeriodSeconds, VenomStunMaxPulses);
    }
}
