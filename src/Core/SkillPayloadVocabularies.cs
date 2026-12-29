using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-R2-D1（工单 28 的 C18 / C19 / C25）：两个「以前根本没有词表」的 payload 取值域单源化。
    //
    // 为什么要有这个文件：
    //  1. **C19**：`set_cooldown_or_flag:flag=` 的四个冷却字面量（设 CD / 改写 / 兼容别名 / 清 CD）
    //     此前只活在消费点（`SkillPayloadExecutor.ExecuteSetCooldownOrFlag` 的字符串比较）与
    //     描述层回显（`SkillForgeDescription.ResolveCdOp`）里 —— 没有词表、没有下拉、lint 不查，
    //     于是**拼错一个字就静默变成「存了个没人读的标记」**（技能照样能存档、试放时毫无提示）。
    //  2. **C18**：`break_terrain:type=` 的取值域来自伤害类型（10 项），但地形消费端只认 4 项
    //     （`SkillTargetProvider.BuildTerrainHit` 的 chop/pickaxe/slash/pierce 四分支 + `default: blunt`）
    //     ⇒ 写 `fire`/`frost`/`blunt` 等其余 6 项都静默落成钝击（合法伤害类型，在这里却是没人读的键）。
    //
    // 单源纪律（M8 三大断环根因之「同语义两处各写」）：
    //   - 冷却 flag 的字面量**只许**出现在 <see cref="SkillCooldownFlagVocabulary.Names"/>；
    //     lint 值域、编辑器下拉、运行时判定、描述层推断、种子缺省全部从这张表读。
    //   - 破土类型**不新造第二套伤害类型表**：解析直接复用 <see cref="SkillDamageTypeVocabulary"/>，
    //     本类只声明「哪 4 个是地形能吃的」（接受集），与消费端 switch 由测试逐值锁定。
    // ============================================================================================

    /// <summary>
    /// `set_cooldown_or_flag:flag=` 的**冷却语义**子集（四个线名，见 <see cref="SkillCooldownFlagVocabulary"/>）。
    /// 语义只有两档：SetCd / OverrideCd / Cooldown 都是「设 CD」，ResetCd 是「清 CD」。
    /// </summary>
    public enum SkillCooldownFlag
    {
        /// <summary>`set_cd`（docs/参数契约.md §8.3 的正式写法，隐含 `cd_op=set`）。</summary>
        SetCd,
        /// <summary>`override_cd`（运行时兼容别名，与 `set_cd` 同义）。</summary>
        OverrideCd,
        /// <summary>`cooldown`（运行时兼容别名，与 `set_cd` 同义）。</summary>
        Cooldown,
        /// <summary>`reset_cd`（清掉该槽位冷却，立即可以再放）。</summary>
        ResetCd
    }

    /// <summary>
    /// `flag` 键的**冷却语义**词表（单源）。仿 <see cref="SkillBuffVocabulary"/> 范式：`Names` / `TryParse` / `ToWire`。
    ///
    /// 重要边界：`flag` 不只有冷却语义 —— 它同时是**自由的世界钩子标记名**（基线 15 行全是
    /// `w15_ore_bonus` / `w16_repair` / `w17_harvest` / 食物名这类名字，由各自系统消费）。
    /// 所以词表**不能**收成封闭枚举去拦一切取值，只能：认得的四值按冷却处理；认不得但形似拼错的
    /// （见 <see cref="LooksLikeCooldownAttempt"/>）报红；其余自由标记名放行（缺省=旧行为）。
    ///
    /// **刻意大小写敏感**：运行期是 `flag == "set_cd"` 的精确比较，校验绝不比运行时更宽 ——
    /// 宽一格就造出「lint 绿、运行时按自由标记处理」的假通过。
    /// </summary>
    public static class SkillCooldownFlagVocabulary
    {
        /// <summary>线名单一真源（顺序与 <see cref="SkillCooldownFlag"/> 枚举成员一一对应）。</summary>
        public static readonly IReadOnlyList<string> Names = new[]
        {
            "set_cd", "override_cd", "cooldown", "reset_cd"
        };

        // 由 Names 反查（Ordinal = 大小写敏感，与运行期精确比较同口径）。
        private static readonly Dictionary<string, SkillCooldownFlag> s_byWire = BuildWireMap();

        private static Dictionary<string, SkillCooldownFlag> BuildWireMap()
        {
            var map = new Dictionary<string, SkillCooldownFlag>(StringComparer.Ordinal);
            for (int i = 0; i < Names.Count; i++) map[Names[i]] = (SkillCooldownFlag)i;
            return map;
        }

        public static string WireList { get { return SkillVocabularyFormat.Join(Names); } }

        /// <summary>解析冷却 flag 线名（大小写敏感；首尾空白容忍 —— 运行期先 Trim 再比较）。词表外返回 false。</summary>
        public static bool TryParse(string raw, out SkillCooldownFlag flag)
        {
            flag = SkillCooldownFlag.SetCd;
            if (string.IsNullOrEmpty(raw)) return false;
            SkillCooldownFlag found;
            if (s_byWire.TryGetValue(raw.Trim(), out found))
            {
                flag = found;
                return true;
            }
            return false;
        }

        /// <summary>枚举 → 线名（单源：直接取 <see cref="Names"/> 下标，与枚举顺序一一对应）。</summary>
        public static string ToWire(SkillCooldownFlag flag)
        {
            int i = (int)flag;
            if (i < 0 || i >= Names.Count) throw new ArgumentOutOfRangeException("flag");
            return Names[i];
        }

        /// <summary>是否「设 CD」档（运行时 `isSet`：写 `cooldown=` 的绝对值 / 跨技走 <c>cd_op=set</c>）。</summary>
        public static bool IsSet(SkillCooldownFlag flag)
        {
            return flag == SkillCooldownFlag.SetCd
                || flag == SkillCooldownFlag.OverrideCd
                || flag == SkillCooldownFlag.Cooldown;
        }

        /// <summary>是否「清 CD」档（运行时 `isReset`：删掉该槽位的冷却键）。</summary>
        public static bool IsReset(SkillCooldownFlag flag)
        {
            return flag == SkillCooldownFlag.ResetCd;
        }

        /// <summary>
        /// flag 隐含的冷却动作：设档 → <c>Set</c>、清档 → <c>Reset</c>。
        /// 单源 = <see cref="SkillCostRules.CdOp"/>（描述层推断与运行时跨技路径同一口径）。
        /// 只对冷却档有意义，调用方先用 <see cref="TryParse"/> 挡掉自由标记名。
        /// </summary>
        public static SkillCostRules.CdOp ImpliedCdOp(SkillCooldownFlag flag)
        {
            return IsReset(flag) ? SkillCostRules.CdOp.Reset : SkillCostRules.CdOp.Set;
        }

        /// <summary>
        /// 形似「想写冷却 flag 但拼错了」的判据（只服务 lint 报红，不参与运行时）。
        /// 规则：归一成小写后含 `cd` 或 `cool` ⇒ 视为冷却语义意图。
        /// 依据：四个合法线名全部含 `cd` 或 `cooldown`；而基线 15 行世界钩子旗标（`w15_ore_bonus` /
        /// `w16_repair` / `blood_sausage` …）**一个都不含**，所以这条判据对存量零命中（缺省=旧行为）。
        /// 玩家若确实要一个含 `cd` 字样的自由标记名，报红文案会请他改名 —— 那是可执行的建议，不是死路。
        /// </summary>
        public static bool LooksLikeCooldownAttempt(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return false;
            string lower = raw.Trim().ToLowerInvariant();
            if (lower.Length == 0) return false;
            return lower.IndexOf("cd", StringComparison.Ordinal) >= 0
                || lower.IndexOf("cool", StringComparison.Ordinal) >= 0;
        }
    }

    /// <summary>
    /// `break_terrain:type=` 的取值域词表（单源，接受集 = 4 项）。
    ///
    /// 为什么不直接用 <see cref="SkillDamageTypeVocabulary"/> 的 10 项：地形伤害的消费端
    /// （`SkillTargetProvider.BuildTerrainHit`）只认 chop / pickaxe / slash / pierce 四个分支，
    /// 其余一律落到 `default: blunt` —— 写 `fire` 不会烧、写 `blunt` 不是「不加成」而是被当成显式钝击。
    /// 所以「合法伤害类型」≠「合法破土类型」，本类只声明后者，解析仍复用伤害类型词表（不造第二套 10 项表）。
    ///
    /// 单源边界：接受集只在这里声明一次；消费端四个 `case` 由测试逐值锁定（<c>SkillPayloadVocabDisclosureTests</c>），
    /// 增删一项必须同时改消费端，否则测试红。
    /// </summary>
    public static class SkillBreakTerrainTypeVocabulary
    {
        /// <summary>线名单一真源（= 消费端 switch 的四个分支，顺序只影响下拉展示顺序）。</summary>
        public static readonly IReadOnlyList<string> Names = new[]
        {
            "chop", "pickaxe", "slash", "pierce"
        };

        private static readonly HashSet<SkillDamageType> s_supported = new HashSet<SkillDamageType>
        {
            SkillDamageType.Chop,
            SkillDamageType.Pickaxe,
            SkillDamageType.Slash,
            SkillDamageType.Pierce
        };

        private static readonly string s_rejectedList = BuildRejectedList();

        /// <summary>
        /// 其余伤害类型（会被消费端当成钝击的 6 项）。由「伤害类型词表 ∖ 接受集」现算，
        /// 不在文案里手抄名单（手抄就是第二套表）。
        /// </summary>
        public static string RejectedWireList { get { return s_rejectedList; } }

        public static string WireList { get { return SkillVocabularyFormat.Join(Names); } }

        /// <summary>
        /// 解析破土类型线名：先走 <see cref="SkillDamageTypeVocabulary.TryParse"/>（解析单源、大小写不敏感，
        /// 与消费端 `ToLowerInvariant` 同口径），再判是否在 4 项接受集内。词表外/非法项返回 false。
        /// </summary>
        public static bool TryParse(string raw, out SkillDamageType type)
        {
            type = SkillDamageType.Chop;
            if (string.IsNullOrEmpty(raw)) return false;
            SkillDamageType parsed;
            if (!SkillDamageTypeVocabulary.TryParse(raw, out parsed)) return false;
            if (!s_supported.Contains(parsed)) return false;
            type = parsed;
            return true;
        }

        /// <summary>枚举 → 线名（只对接受集内的类型有意义；其余返回 null，调用方不应把它写进配置）。</summary>
        public static string ToWire(SkillDamageType type)
        {
            return s_supported.Contains(type) ? SkillDamageTypeVocabulary.ToWire(type) : null;
        }

        private static string BuildRejectedList()
        {
            var rejected = new List<string>();
            for (int i = 0; i < SkillDamageTypeVocabulary.Names.Count; i++)
            {
                string wire = SkillDamageTypeVocabulary.Names[i];
                SkillDamageType parsed;
                if (!SkillDamageTypeVocabulary.TryParse(wire, out parsed)) continue;
                if (s_supported.Contains(parsed)) continue;
                rejected.Add(wire);
            }
            return SkillVocabularyFormat.Join(rejected);
        }
    }
}
