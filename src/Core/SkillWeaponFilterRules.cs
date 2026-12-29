using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 批 3 · S3 · P1-13：武器种类 / 单双手过滤（weapon_filter 块扩展）。
    //
    // 结构（M8 定死）：
    //   · `hands`（any / one / two）：单双手门，读原版 `ItemDrop.ItemData.ItemType`（宿主传入 int）；
    //   · `skill_types`（10 词闭集，逗号串）：武器**技能**门，词 = Skills.SkillType 的技能线名；
    //   · 三条件 AND（filter ∧ hands ∧ skill_types）；全缺省 ⇒ 逐字节旧行为（WeaponFilterSpec.IsAny）。
    //
    // 单源纪律：
    //   · 词表唯一真源 = <see cref="SkillTypeNames"/>（10 词；= 近战 7 词 ∪ {bows, crossbows} ∪ {unarmed}，
    //     刻意不含 elemental_magic/blood_magic/none）；
    //   · `unarmed`（兽武魂赋能前置小片）= 徒手/爪击（Skills.SkillType.Unarmed=11）的**唯一显式通道**：
    //     兽武魂爪击走 player.m_unarmedWeapon ⇒ 命中 hit.m_skill 恒 11，旧三态（Any「有武器」/melee_only
    //     近战闭集）对它恒 false ⇒ 不显式写 `unarmed` 的赋能对爪击永不触发；
    //   · 判定唯一真源 = <see cref="Match"/>；<see cref="SkillEmpowerRules.WeaponQualifies"/> 只做薄包装转调；
    //   · ItemType 整数值（取证 E:/tools/dd-backlog/recipe-ilspy/full/ItemDrop.cs:16-39，Valheim 1.0.21）：
    //     OneHandedWeapon=3 / TwoHandedWeapon=14 / Torch=15 / TwoHandedWeaponLeft=22。
    //     单手 = {3, 15}（火把 Torch=15 是原版 IsWeapon 认的单手武器，clubs ∧ hands=one 会放行火把——已登记）；
    //     双手 = {14, 22}（战锤/长柄斧/戟类与左手位双手武器）。
    // ============================================================================================

    /// <summary>单双手过滤（weapon_filter.hands；缺省 Any = 不按手过滤）。</summary>
    public enum SkillWeaponHands
    {
        /// <summary>`any`：不按单双手过滤（旧行为）。</summary>
        Any = 0,
        /// <summary>`one`：只认单手武器（OneHandedWeapon / Torch）。</summary>
        One = 1,
        /// <summary>`two`：只认双手武器（TwoHandedWeapon / TwoHandedWeaponLeft）。</summary>
        Two = 2
    }

    /// <summary>
    /// 归一后的武器过滤快照（运行期唯一读取形态）：Kind 门（旧三态）+ hands 门 + skill_types 位掩码门。
    /// <see cref="IsAny"/> 为真 ⇒ 与旧行为逐位等价（不过滤；「有武器」语义由 Kind 门承载）。
    /// </summary>
    public readonly struct WeaponFilterSpec
    {
        public readonly SkillDefWeaponFilter Kind;
        public readonly SkillWeaponHands Hands;
        /// <summary>skill_types 词的位掩码（bit = Skills.SkillType 值）；0 = 未声明（不按技能种类过滤）。</summary>
        public readonly int SkillTypeMask;

        public WeaponFilterSpec(SkillDefWeaponFilter kind, SkillWeaponHands hands, int skillTypeMask)
        {
            Kind = kind;
            Hands = hands;
            SkillTypeMask = skillTypeMask;
        }

        public bool HasHands { get { return Hands != SkillWeaponHands.Any; } }

        public bool HasSkillTypes { get { return SkillTypeMask != 0; } }

        /// <summary>三条件全缺省（= 旧行为：只有 kind 门，且 kind = Any）。</summary>
        public bool IsAny { get { return Kind == SkillDefWeaponFilter.Any && !HasHands && !HasSkillTypes; } }

        /// <summary>
        /// 旧枚举 → 快照的隐式桥（kind-only 退化路径）：既有直构 <c>Arm/OnTrigger/State</c> 的用例与
        /// swing-launch 侧零改。判定语义 = 「只有 kind 门」= 旧行为。
        /// </summary>
        public static implicit operator WeaponFilterSpec(SkillDefWeaponFilter filter)
        {
            return SkillWeaponFilterRules.LegacySpec(filter);
        }
    }

    /// <summary>武器种类 / 单双手过滤纯规则（Core 零 Unity；判定单源 <see cref="Match"/>）。</summary>
    public static class SkillWeaponFilterRules
    {
        // ---------------- 闭集常量（单源；禁在 JSON 读侧 / lint / 编辑器另写第二份） ----------------

        /// <summary>
        /// `skill_types` 10 词闭集（兽武魂小片把原 9 词 + unarmed）：swords/knives/clubs/polearms/spears/axes/pickaxes
        /// （近战 7 词）+ bows/crossbows + unarmed。刻意不含 elemental_magic(9) / blood_magic(10) / none(0)。
        /// 值 = 原版 Skills.SkillType（Swords=1/Knives=2/Clubs=3/Polearms=4/Spears=5/Axes=7/Pickaxes=12/
        /// Bows=8/Crossbows=14/Unarmed=11），与 <see cref="SkillEmpowerRules"/> 的既有常量同源口径。
        /// `unarmed` 在词表**尾部**追加（旧 9 词的相对顺序不变 ⇒ 错误文案/文档里既有词序零漂移）。
        /// </summary>
        public static readonly IReadOnlyList<string> SkillTypeNames = new[]
        {
            "swords", "knives", "clubs", "polearms", "spears", "axes", "pickaxes", "bows", "crossbows", "unarmed"
        };

        /// <summary>hands 三态线名（JSON / 编辑器下拉 / lint 共用）。</summary>
        public static readonly IReadOnlyList<string> HandsWireNames = new[] { "any", "one", "two" };

        // ---------------- ItemType 数值常量（取证见文件头） ----------------

        /// <summary>原版 ItemDrop.ItemData.ItemType.OneHandedWeapon = 3。</summary>
        public const int ItemTypeOneHandedWeapon = 3;
        /// <summary>原版 ItemDrop.ItemData.ItemType.TwoHandedWeapon = 14。</summary>
        public const int ItemTypeTwoHandedWeapon = 14;
        /// <summary>原版 ItemDrop.ItemData.ItemType.Torch = 15（IsWeapon 认的单手武器）。</summary>
        public const int ItemTypeTorch = 15;
        /// <summary>原版 ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft = 22。</summary>
        public const int ItemTypeTwoHandedWeaponLeft = 22;

        // ---------------- 解析 ----------------

        public static string ToWire(SkillWeaponHands hands)
        {
            switch (hands)
            {
                case SkillWeaponHands.Any: return "any";
                case SkillWeaponHands.One: return "one";
                case SkillWeaponHands.Two: return "two";
                default: throw new ArgumentOutOfRangeException("hands");
            }
        }

        public static bool TryParseHands(string raw, out SkillWeaponHands hands)
        {
            hands = SkillWeaponHands.Any;
            if (string.IsNullOrEmpty(raw)) return false;
            switch (raw.Trim().ToLowerInvariant())
            {
                case "any": hands = SkillWeaponHands.Any; return true;
                case "one": hands = SkillWeaponHands.One; return true;
                case "two": hands = SkillWeaponHands.Two; return true;
                default: return false;
            }
        }

        /// <summary>
        /// 解析 `skill_types` 逗号串（宽容口径：剥空格、大小写不敏感）。空串/全空白 ⇒ 成功、mask=0（未声明）。
        /// 任一非法词 ⇒ 返回 false + 人话 error（含非法词本身；JSON 读侧据此硬拒整条定义，T6）。
        /// </summary>
        public static bool TryParseSkillTypes(string raw, out int mask, out string error)
        {
            mask = 0;
            error = null;
            if (string.IsNullOrEmpty(raw)) return true;
            string[] parts = raw.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string word = (parts[i] ?? "").Trim().ToLowerInvariant();
                if (word.Length == 0) continue;
                int skillType;
                if (!TryMapSkillType(word, out skillType))
                {
                    error = "武器种类 '" + parts[i].Trim() + "' 不在 10 词闭集内（合法值："
                        + string.Join(", ", SkillTypeNames) + "）";
                    return false;
                }
                mask |= 1 << skillType;
            }
            return true;
        }

        /// <summary>单词 → Skills.SkillType 值（词表外 false；单源映射表）。</summary>
        public static bool TryMapSkillType(string wire, out int skillType)
        {
            skillType = 0;
            if (string.IsNullOrEmpty(wire)) return false;
            switch (wire.Trim().ToLowerInvariant())
            {
                case "swords": skillType = 1; return true;
                case "knives": skillType = 2; return true;
                case "clubs": skillType = 3; return true;
                case "polearms": skillType = 4; return true;
                case "spears": skillType = 5; return true;
                case "axes": skillType = 7; return true;
                case "pickaxes": skillType = 12; return true;
                case "bows": skillType = 8; return true;
                case "crossbows": skillType = 14; return true;
                // 兽武魂小片：徒手/爪击（= SkillEmpowerRules.WeaponSkillUnarmed = 11），唯一走此词的技能线
                case "unarmed": skillType = SkillEmpowerRules.WeaponSkillUnarmed; return true;
                default: return false;
            }
        }

        /// <summary>
        /// 定义层 <c>weapon_filter</c> 容器 → 运行期快照。null / 空容器 ⇒ <see cref="WeaponFilterSpec.IsAny"/>
        /// （旧行为）。越界枚举 / 非法 hands / 非法词在**读者面**一律回中性方向（Kind⇒Any、hands⇒Any、
        /// mask⇒0 = 不按该维过滤），不因脏定义打死赋能——与 <see cref="SkillEmpowerRules.WeaponFilterOf"/>
        /// 同一口径；JSON 读侧与 lint 负责把脏值在**作者面**拦下来（T6 编译硬拒 / 红码）。
        /// </summary>
        public static WeaponFilterSpec Resolve(SkillDefWeaponFilterV3 filter)
        {
            if (filter == null) return new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0);

            SkillDefWeaponFilter kind = filter.Filter;
            if (kind != SkillDefWeaponFilter.Any
                && kind != SkillDefWeaponFilter.BowOnly
                && kind != SkillDefWeaponFilter.MeleeOnly)
            {
                kind = SkillDefWeaponFilter.Any;   // 越界枚举 ⇒ 不过滤（读者面）
            }

            SkillWeaponHands hands = filter.Hands;
            if (hands != SkillWeaponHands.Any && hands != SkillWeaponHands.One && hands != SkillWeaponHands.Two)
            {
                hands = SkillWeaponHands.Any;
            }

            int mask;
            string error;
            if (!TryParseSkillTypes(filter.SkillTypes, out mask, out error)) mask = 0;   // 非法词 ⇒ 不按种类过滤（读者面）

            return new WeaponFilterSpec(kind, hands, mask);
        }

        /// <summary>旧枚举 → 快照（hands=Any、无 skill_types；薄包装 <see cref="WeaponQualifies"/> 用）。</summary>
        public static WeaponFilterSpec LegacySpec(SkillDefWeaponFilter filter)
        {
            return new WeaponFilterSpec(filter, SkillWeaponHands.Any, 0);
        }

        // ---------------- 判定（唯一真源） ----------------

        /// <summary>
        /// 三条件 AND 判定：kind 门（沿用旧 <see cref="SkillEmpowerRules.WeaponQualifies"/> 语义，但允许
        /// 「显式声明 unarmed」的 Any 通道，见 <see cref="KindMatches"/>）∧ hands 门（<paramref name="itemType"/>）∧
        /// skill_types 门（<paramref name="attackSkillType"/> 位）。
        /// </summary>
        public static bool Match(WeaponFilterSpec spec, int attackSkillType, int itemType)
        {
            if (!KindMatches(spec.Kind, spec.SkillTypeMask, attackSkillType)) return false;
            if (spec.HasHands && !HandsMatch(spec.Hands, itemType)) return false;
            if (spec.HasSkillTypes && !SkillTypesMatch(spec.SkillTypeMask, attackSkillType)) return false;
            return true;
        }

        /// <summary>
        /// kind 门（旧三态语义）——**唯一例外**：Any 的「有武器」语义仍排 None 与 Unarmed，
        /// 但 skill_types **显式写了 unarmed** 时放行 Unarmed（兽武魂爪击的唯一通道）。
        /// <para>
        /// 为何要这条例外（而不是只把词表加长）：<see cref="Match"/> 是 AND，Any 的「有武器」子句先拦掉
        /// Unarmed ⇒ 光加词等于兽武魂永远不触发（功能死路）。本条把“该子句”的解除权交给**显式声明**：
        /// mask=0（旧路径、三态薄包装、未写 skill_types）逐字未变，只有作者主动写 `unarmed` 才开闸。
        /// melee_only / bow_only 是显式白名单，unarmed 不在其中 ⇒ 恒 false（lint 红 weapon_filter_contradiction 同源）。
        /// </para>
        /// </summary>
        private static bool KindMatches(SkillDefWeaponFilter kind, int skillTypeMask, int attackSkillType)
        {
            switch (kind)
            {
                case SkillDefWeaponFilter.BowOnly:
                    return attackSkillType == SkillEmpowerRules.WeaponSkillBows
                        || attackSkillType == SkillEmpowerRules.WeaponSkillCrossbows;
                case SkillDefWeaponFilter.MeleeOnly:
                    return SkillEmpowerRules.IsMeleeWeaponSkill(attackSkillType);
                default:   // Any（越界枚举已被 Resolve 归一成 Any）
                    if (attackSkillType == SkillEmpowerRules.WeaponSkillUnarmed) return DeclaresUnarmed(skillTypeMask);
                    return attackSkillType != SkillEmpowerRules.WeaponSkillNone;
            }
        }

        /// <summary>skill_types 掩码里是否显式声明了 unarmed（Any 的徒手例外开关）。</summary>
        private static bool DeclaresUnarmed(int skillTypeMask)
        {
            return skillTypeMask != 0
                && SkillTypesMatch(skillTypeMask, SkillEmpowerRules.WeaponSkillUnarmed);
        }

        /// <summary>
        /// 作者面判据（lint 红 `weapon_filter_contradiction` 专用）：给定 kind 与已声明的 skill_types 掩码，
        /// 该技能值能否过 kind 门。与运行时 <see cref="Match"/> 同源（转调 <see cref="KindMatches"/>），
        /// 禁在 lint 里另写一份「melee_only 排 bows/crossbows」式的第二份规则。
        /// 越界枚举按读者面归一成 Any（与 <see cref="Resolve"/> 同口径）。
        /// </summary>
        public static bool KindAllows(SkillDefWeaponFilter kind, int skillTypeMask, int attackSkillType)
        {
            if (kind != SkillDefWeaponFilter.Any
                && kind != SkillDefWeaponFilter.BowOnly
                && kind != SkillDefWeaponFilter.MeleeOnly)
            {
                kind = SkillDefWeaponFilter.Any;
            }
            return KindMatches(kind, skillTypeMask, attackSkillType);
        }

        /// <summary>hands 门：one ⇒ 单手（3/15）；two ⇒ 双手（14/22）；itemType=0（无武器）恒 false。</summary>
        private static bool HandsMatch(SkillWeaponHands hands, int itemType)
        {
            switch (hands)
            {
                case SkillWeaponHands.One:
                    return itemType == ItemTypeOneHandedWeapon || itemType == ItemTypeTorch;
                case SkillWeaponHands.Two:
                    return itemType == ItemTypeTwoHandedWeapon || itemType == ItemTypeTwoHandedWeaponLeft;
                default:
                    return true;
            }
        }

        /// <summary>skill_types 门：attackSkillType 的位在掩码内。</summary>
        private static bool SkillTypesMatch(int mask, int attackSkillType)
        {
            if (attackSkillType < 0 || attackSkillType >= 32) return false;
            return (mask & (1 << attackSkillType)) != 0;
        }
    }
}
