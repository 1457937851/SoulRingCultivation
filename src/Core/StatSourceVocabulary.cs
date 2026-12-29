using System;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // StatSourceVocabulary —— `base` 伤害基数属性源词表单源（player-forge build 路线 v3.2 第 2 步）
    //
    // 七词：power（官方锚点，缺省 = 现状零回归）/ armor / block_power / max_hp / cur_hp / spirit / speed。
    // 五个消费链共用本文件（禁散写词表副本，新增属性源须五链 + 测试同步）：
    //   语法层  SkillParamRules.CheckStatBase              —— 词表外硬拒（红）
    //   lint    SkillDefV3Lint.RParamValueInvalid          —— 非法属性源红字（说人话 + 合法值建议）
    //   预算    SkillForgeBudget.Compute                   —— 归一化口径 A（StatResolver.NormalizedBaseValue）
    //   描述    SkillForgeDescription.TryGetStatBaseLabel  —— 「护甲 × 3」人话
    //   运行时  SkillPayloadExecutor.ApplyStatBaseRatio    —— StatResolver 单源求值（宿主只喂数据不喂公式）
    //
    // 与 StatCapTable 六值单源派生：六个非 power 词的 wire 字面量取 StatCapTable.Key* 常量、
    // 归一化分母取 StatCapTable.PowerAnchor（SkillPower(99,9)=250.2 单源派生）、cap 值取
    // StatCapTable.TryGet——本文件不另写任何表值/词表字面量副本。新增属性源 =
    // 加表项（StatCapTable）+ 加枚举值 + 加 Wires 表项 + 加 LabelOf 分支 + 加测试，缺一即红。
    // 零 Unity / BepInEx 依赖；锁 = tests/StatSourceBaseTests.cs（词表/解析/四链存在性/变异自证）。
    // ============================================================================================

    /// <summary>属性源枚举（顺序与 <see cref="StatSourceVocabulary.Wires"/> 逐位对齐，对齐锁在 xUnit）。</summary>
    public enum StatSourceKind
    {
        Power = 0,
        Armor = 1,
        BlockPower = 2,
        MaxHp = 3,
        CurHp = 4,
        Spirit = 5,
        Speed = 6
    }

    /// <summary>
    /// 运行时属性快照（宿主喂数据的唯一载体）：施放时由宿主读玩家当前属性值填好，
    /// 公式全部在 <see cref="StatResolver"/>——宿主只喂数据不喂公式。
    /// </summary>
    public struct StatSourceSnapshot
    {
        public int Level;
        public int RingsAbsorbed;
        public float Armor;
        public float BlockPower;
        public float MaxHp;
        public float CurHp;
        public float Spirit;
        public float Speed;
    }

    /// <summary>
    /// `base` 属性源词表（七词）与运行时求值单源。语法/lint/预算/描述/运行时五链共用。
    /// </summary>
    public static class StatSourceVocabulary
    {
        /// <summary>payload 内联键名（damage/dot 效果块；`base`）。</summary>
        public const string ParamKey = "base";

        /// <summary>power 的 wire 字面量（官方锚点，缺省 = 现状零回归）。</summary>
        public const string WirePower = "power";

        /// <summary>
        /// 七词 wire 表：下标 = <see cref="StatSourceKind"/> 枚举值（对齐锁在 xUnit）。
        /// 非 power 六词的字面量取 StatCapTable.Key* 常量（与估值表同一份，禁另写字面量）。
        /// </summary>
        public static readonly string[] Wires = new[]
        {
            WirePower,
            StatCapTable.KeyArmor,
            StatCapTable.KeyBlockPower,
            StatCapTable.KeyMaxHp,
            StatCapTable.KeyCurHp,
            StatCapTable.KeySpirit,
            StatCapTable.KeySpeed
        };

        /// <summary>
        /// 词表解析（trim + 小写，宽容大小写；与 SkillCostRules.Norm 同族口径）。
        /// 空串 = 未设 → false（调用点按缺省 power 处置），解析层面空串不算合法词。
        /// </summary>
        public static bool TryParse(string wire, out StatSourceKind kind)
        {
            kind = StatSourceKind.Power;
            if (string.IsNullOrEmpty(wire)) return false;
            string v = wire.Trim().ToLowerInvariant();
            for (int i = 0; i < Wires.Length; i++)
            {
                if (string.Equals(Wires[i], v, StringComparison.Ordinal))
                {
                    kind = (StatSourceKind)i;
                    return true;
                }
            }
            return false;
        }

        /// <summary>枚举 → wire 名（序列化/日志用；越界防御回落 power）。</summary>
        public static string ToWire(StatSourceKind kind)
        {
            int i = (int)kind;
            return i >= 0 && i < Wires.Length ? Wires[i] : WirePower;
        }

        /// <summary>人话名（描述/报错/编辑器共用，禁第二套 switch）。</summary>
        public static string LabelOf(StatSourceKind kind)
        {
            switch (kind)
            {
                case StatSourceKind.Armor: return "护甲";
                case StatSourceKind.BlockPower: return "格挡值";
                case StatSourceKind.MaxHp: return "最大生命";
                case StatSourceKind.CurHp: return "当前生命";
                case StatSourceKind.Spirit: return "魂力";
                case StatSourceKind.Speed: return "移速";
                default: return "武器伤害";   // power
            }
        }

        /// <summary>词表人话清单（报错/建议共用）："power（武器伤害）、armor（护甲）、…"。</summary>
        public static string Choices()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < Wires.Length; i++)
            {
                if (sb.Length > 0) sb.Append('、');
                sb.Append(Wires[i]).Append('（').Append(LabelOf((StatSourceKind)i)).Append('）');
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// 属性源求值单源：运行时（施放时取玩家当前属性值）与预算归一化（口径 A）两条路径都只在此处一份公式。
    /// </summary>
    public static class StatResolver
    {
        /// <summary>
        /// 运行时求值：base 缺省 / 空 / 词表外（语法层已硬拒，防御路径）→ power = SkillPower(等级,环数)，
        /// 与现状逐位等价（零基线漂移）。
        /// </summary>
        public static float Resolve(string wire, StatSourceSnapshot snap)
        {
            StatSourceKind kind;
            return StatSourceVocabulary.TryParse(wire, out kind)
                ? Resolve(kind, snap)
                : SkillDamageCalculator.SkillPower(snap.Level, snap.RingsAbsorbed);
        }

        /// <summary>按枚举求值：power（或缺省落点）→ 官方锚点；其余 → 快照对应属性当前值。</summary>
        public static float Resolve(StatSourceKind kind, StatSourceSnapshot snap)
        {
            switch (kind)
            {
                case StatSourceKind.Armor: return snap.Armor;
                case StatSourceKind.BlockPower: return snap.BlockPower;
                case StatSourceKind.MaxHp: return snap.MaxHp;
                case StatSourceKind.CurHp: return snap.CurHp;
                case StatSourceKind.Spirit: return snap.Spirit;
                case StatSourceKind.Speed: return snap.Speed;
                default: return SkillDamageCalculator.SkillPower(snap.Level, snap.RingsAbsorbed);
            }
        }

        /// <summary>
        /// 预算归一化口径 A（2026-12-02 尘拍板）：BaseValue(base) = StatCap / PowerAnchor；
        /// base=power（或空/词表外，语法层已拒的防御路径）→ 1f（=现状系数口径，零基线漂移）。
        /// 单源：cap 取 <see cref="StatCapTable.TryGet"/>、分母取 <see cref="StatCapTable.PowerAnchor"/>，
        /// 本函数不另写任何表值字面量。护甲≈0.82 / 格挡≈1.81 / 生命≈2.40 / 魂力≈1.93 / 移速≈0.08。
        /// </summary>
        public static float NormalizedBaseValue(string wire)
        {
            if (wire == null) return 1f;
            float cap;
            if (StatCapTable.TryGet(wire.Trim().ToLowerInvariant(), out cap) && StatCapTable.PowerAnchor > 0f)
            {
                return cap / StatCapTable.PowerAnchor;
            }
            return 1f;
        }
    }
}
