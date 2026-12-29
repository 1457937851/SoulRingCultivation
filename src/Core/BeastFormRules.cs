using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // 体型三元组：把 UnityEngine.Vector3 挡在核心层之外，便于离线单测体型合成规则
    public readonly struct Scale3
    {
        public const float MinUsableScale = 0.01f;

        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public Scale3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static Scale3 One { get { return new Scale3(1f, 1f, 1f); } }

        // 可用于当「原始体型基准」：三轴均为有限正数且不小于 MinUsableScale
        public bool IsUsable
        {
            get
            {
                return IsFinite(X) && IsFinite(Y) && IsFinite(Z)
                    && X >= MinUsableScale && Y >= MinUsableScale && Z >= MinUsableScale;
            }
        }

        public static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        public override string ToString()
        {
            return X.ToString("0.00") + "x" + Y.ToString("0.00") + "x" + Z.ToString("0.00");
        }
    }

    // 附体/真身配色（0~1 浮点，转 UnityEngine.Color 由宿主层完成）
    public readonly struct BeastTint
    {
        public readonly float R;
        public readonly float G;
        public readonly float B;
        public readonly float A;

        public BeastTint(float r, float g, float b, float a)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }

        private static int ToByte(float c)
        {
            if (!Scale3.IsFinite(c)) return 0;
            double scaled = Math.Round(c * 255.0, MidpointRounding.AwayFromZero);
            if (scaled <= 0.0) return 0;
            if (scaled >= 255.0) return 255;
            return (int)scaled;
        }

        // 24-bit RGB 打包（0xRRGGBB）：ZDO 染色通道的稳定整数形态，与 UnityEngine.Color 完全解耦
        public int ToColor24()
        {
            return (ToByte(R) << 16) | (ToByte(G) << 8) | ToByte(B);
        }

        // 从 24-bit RGB 解包：A 恒为 1（染色永为不透明）
        public static BeastTint FromColor24(int packed)
        {
            int r = (packed >> 16) & 0xFF;
            int g = (packed >> 8) & 0xFF;
            int b = packed & 0xFF;
            return new BeastTint(r / 255f, g / 255f, b / 255f, 1f);
        }

        // #RRGGBB / RRGGBB 6 位十六进制解析（大小写不敏感，允许外围空白）：
        // 解析失败返回 false（tint 为默认值）；成功时 Alpha 恒 1f。
        // 与 FourCsvValidator.IsHexColor 的合法格式完全对齐，wuhun.csv tint_rgb 列即本函数的输入。
        public static bool TryParseHex(string hex, out BeastTint tint)
        {
            tint = default(BeastTint);
            if (string.IsNullOrEmpty(hex)) return false;
            string s = hex.Trim();
            if (s.Length == 7 && s[0] == '#') s = s.Substring(1);
            if (s.Length != 6) return false;
            int r = ParseHexByte(s, 0);
            int g = ParseHexByte(s, 2);
            int b = ParseHexByte(s, 4);
            if (r < 0 || g < 0 || b < 0) return false;
            tint = new BeastTint(r / 255f, g / 255f, b / 255f, 1f);
            return true;
        }

        private static int ParseHexByte(string s, int offset)
        {
            int hi = HexNibble(s[offset]);
            int lo = HexNibble(s[offset + 1]);
            return hi >= 0 && lo >= 0 ? (hi << 4) | lo : -1;
        }

        private static int HexNibble(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        // #RRGGBB 大写十六进制（诊断/日志/断言用，InvariantCulture 保证无本地化漂移）
        public string ToHexRgb()
        {
            int packed = ToColor24();
            int r = (packed >> 16) & 0xFF;
            int g = (packed >> 8) & 0xFF;
            int b = packed & 0xFF;
            return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", r, g, b);
        }
    }

    // 武魂附体的属性增益（M8 点数池波）：**结构体 BeastFormBonus 已退役**——兽/Boss 附体现在和器武魂走同一个出口
    // SoulGrowthRules 的 11 维点数池（SoulGrowthBonus；兽只用其中 10 个账本维），不再有单独的「伤害/护甲/生命」三字段副本，
    // 从构造上就消灭了「同一语义两处各写」的断环可能。

    // 兽武魂附体 / Boss 武魂附体 / 武魂真身的纯规则表（零 Unity/BepInEx 依赖）
    //
    // 分类口径：`beast`（B01~B28 兽武魂）与 `boss`（S01~S08 Boss 武魂）共用同一套附体与真身流程，
    // 因此所有形态判断统一走 IsBeastLike，禁止再散落 `SoulCategory != "beast"` 的硬判断。
    public static class BeastFormRules
    {
        public const string CategoryBeast = "beast";
        public const string CategoryBoss = "boss";

        // StatusLedger 源前缀：附体属性增益（Exit 时按前缀整体撤销，绝不误伤爪击/真身条目）
        public const string SourcePrefix = "form:beast:";
        public const string SourceDamage = SourcePrefix + "dmg";
        public const string SourceArmor = SourcePrefix + "armor";
        // M8 点数池波：hp 键保持原名但**换通道**——由 MaxHpPct 换为 MaxHpFlat（定值），见 SoulGrowthBonus.MaxHpFlat
        public const string SourceHp = SourcePrefix + "hp";
        // 工单 07 起的 vitals 专精键（点数池波沿用，另补 spirit / block）
        public const string SourceStaminaMax = SourcePrefix + "stam";
        public const string SourceStaminaRegen = SourcePrefix + "stamregen";
        public const string SourceHpRegen = SourcePrefix + "hpregen";
        public const string SourceSpirit = SourcePrefix + "spirit";
        public const string SourceSpiritRegen = SourcePrefix + "spiritregen";
        public const string SourceBlock = SourcePrefix + "block";
        public const string SourceMove = SourcePrefix + "move";

        /// <summary>
        /// F2（附体增伤条件化，2026-12-06 尘拍板）：本次攻击乘区读取是否要**排除** `form:beast:dmg`。
        /// <para>纯函数（零状态 / 零 Unity / 零分配）：宿主只把两个真值传进来，判定口径不在宿主另写一份——</para>
        /// <para>· <paramref name="beastActive"/> = 附体是否生效（宿主真值 <c>BeastForm.Active</c>）；</para>
        /// <para>· <paramref name="wieldingNonUnarmedWeapon"/> = 当前手持的是不是「非徒手武器」
        ///   （空手/拳/爪 ⇒ false）。</para>
        /// <para>真值表：仅「附体中 ∧ 手持武器」⇒ true（排除）；其余三种组合一律 false（照常计入）。</para>
        /// <para>**账本写入不因此改变**：`form:beast:dmg` 条目照旧写入与撤销，属性面板/HUD 加值照旧显示，
        /// 只是手持武器时这一维不进攻击乘区；换回空手立即恢复。</para>
        /// </summary>
        public static bool ShouldExcludeFormDamage(bool beastActive, bool wieldingNonUnarmedWeapon)
        {
            return beastActive && wieldingNonUnarmedWeapon;
        }

        // 兽/Boss 模板维度 → 源键（全部在 form:beast: 前缀内；未知维度返回前缀本身，宿主按 v<=0 跳过写入）
        public static string SourceKeyFor(SoulGrowthDim dim)
        {
            switch (dim)
            {
                case SoulGrowthDim.Hp: return SourceHp;
                case SoulGrowthDim.StaminaMax: return SourceStaminaMax;
                case SoulGrowthDim.SpiritMax: return SourceSpirit;
                case SoulGrowthDim.Armor: return SourceArmor;
                case SoulGrowthDim.DamagePct: return SourceDamage;
                case SoulGrowthDim.BlockValue: return SourceBlock;
                case SoulGrowthDim.StaminaRegen: return SourceStaminaRegen;
                case SoulGrowthDim.SpiritRegen: return SourceSpiritRegen;
                case SoulGrowthDim.HpRegen: return SourceHpRegen;
                // 固定减伤维：兽/Boss 模板永不使用（只属甲类 W11-W13 与 W18 盾）⇒ 无源键，返空串 fail-loud
                // （ApplyBonusToLedger 对空键 return -1，防「前缀本体」脏条目）。
                case SoulGrowthDim.DamageTakenFlat: return "";
                // 弹反维不进账本（仅器武魂弹反盾的武器字段通道），兽侧永不使用 ⇒ 无源键，返空串 fail-loud
                // （ApplyBonusToLedger 对空键 return -1，防「前缀本体」脏条目）。
                case SoulGrowthDim.Parry: return "";
                default: return SourcePrefix;
            }
        }

        // 兽/Boss 模板维度 → HUD/日志显示名（十一维各一条，测试锁「无缺失、无重复」；弹反/固定减伤两维兽侧永不使用）
        public static string BeastDisplayNameFor(SoulGrowthDim dim)
        {
            switch (dim)
            {
                case SoulGrowthDim.Hp: return "附体生命";
                case SoulGrowthDim.StaminaMax: return "附体体力";
                case SoulGrowthDim.SpiritMax: return "附体魂力";
                case SoulGrowthDim.Armor: return "附体护甲";
                case SoulGrowthDim.DamagePct: return "武魂附体";
                case SoulGrowthDim.BlockValue: return "附体格挡";
                case SoulGrowthDim.StaminaRegen: return "附体体力回复";
                case SoulGrowthDim.SpiritRegen: return "附体魂力回复";
                case SoulGrowthDim.HpRegen: return "附体生命回复";
                // 兽/Boss 永不使用固定减伤维（它只给甲类 W11-W13 与 W18 盾）。与弹反维同口径：
                // 给一个不重名的名字，只为满足「十一维显示名单射」的唯一性锁；实际无任何 HUD 条目用到它。
                case SoulGrowthDim.DamageTakenFlat: return "附体固定减伤（未使用）";
                // 兽/Boss 永不使用弹反维（弹反只属于 W18 弹反底座）。这里给一个不重名的名字，
                // 只为满足「十一维显示名单射」测试的唯一性锁；实际无任何 HUD 条目会用到它。
                case SoulGrowthDim.Parry: return "附体弹反（未使用）";
                default: return "武魂附体";
            }
        }

        // 限时爪击（ActivateSoulWeapon 的 30 秒窗口）账本源前缀，与附体爪击分属不同所有权
        public const string ClawSourcePrefix = "form:claws:";
        public const string ClawSourceDamage = ClawSourcePrefix + "dmg";

        // 武魂真身账本源前缀（与附体互不踩踏）
        public const string TrueBodySourcePrefix = "form:truebody:";
        public const string TrueBodySourceDamage = TrueBodySourcePrefix + "dmg";

        public const float BossFormScale = 1.42f;
        public const float BossClawDamageMultiplier = 1.15f;
        public const float LargeBeastFormScale = 1.30f;
        public const float DefaultFormScale = 1.15f;
        public const float DefaultClawDamageMultiplier = 0.95f;
        public const float ClawTimedSeconds = 30f;

        // ---------- 附体「剩余时长」契约（M8 点数池清尾波，纯函数单源）----------
        //
        // 重算（升级 / 吸环 / cfg 变更 / 60 帧 reconciler）**绝不重传满时长**：
        // StatusLedger 同源条目的 ExpiresAt 取 Max，重传满时长会把到期时间往后推 ⇒ 重算等于延长附体。
        // 契约：永久附体（EndsAt == float.MaxValue，即 cfg 持续=0 的开关式）→ PositiveInfinity；
        //       其余 → max(0, EndsAt - now)（已过期立即为 0，绝不返回负时长）。
        //
        // 为什么必须抽成 Core 纯函数：宿主内联表达式只能靠源码文本锁，而文本锁挡不住「表达式尾 +5f」
        // 这类仍含被锁子串的变异（对抗找茬实证 4 个变异编译通过且 6063 条单测全绿）。抽到此处的价值是
        // **数值可被单测直接断言**（RemainingDuration_*），文本锁只做「宿主确实调用本函数」的调用点锁。
        public static float RemainingDuration(float endsAt, float now)
        {
            if (endsAt >= float.MaxValue) return float.PositiveInfinity;
            return Math.Max(0f, endsAt - now);
        }

        // 爪击武器名标识：用于识别「当前徒手数据已被爪击克隆替换」，避免把克隆体当原始数据快照
        public const string ClawNamePrefix = "武魂·";
        public const string ClawNameSuffix = "爪";

        public static string ClawNameFor(string soulName)
        {
            return ClawNamePrefix + (soulName ?? "") + ClawNameSuffix;
        }

        public static bool IsClawName(string sharedName)
        {
            return !string.IsNullOrEmpty(sharedName)
                && sharedName.StartsWith(ClawNamePrefix, StringComparison.Ordinal);
        }

        public static bool IsBeastLike(string category)
        {
            return string.Equals(category, CategoryBeast, StringComparison.Ordinal)
                || string.Equals(category, CategoryBoss, StringComparison.Ordinal);
        }

        /// <summary>
        /// truebody-forceform（尘 2026-12-07 拍板）：「真身本来就是武魂强化态，怎么能因为不开武魂就只有真身效果」。
        /// 开真身时是否需要先强制开启附体：**兽/Boss 武魂 + 当前未附体** ⇒ 需要。
        /// 器/辅助武魂没有附体态（走召唤武器 / 光膜路线），恒 false——宿主据此连提示与 warning 都不发，
        /// 否则每一个器魂真身都会刷一条「强制附体未生效」。
        /// 纯函数（零 Unity 依赖），宿主接线由 tests/TrueBodyForceFormTests.cs 的源码锁钉死。
        /// </summary>
        public static bool ShouldForceFormOnTrueBody(bool beastFormActive, bool beastLike)
        {
            return !beastFormActive && beastLike;
        }

        /// <summary>
        /// truebody-forceform ②（尘 2026-12-07）：附体是否该因自己的时限到期而退出。
        /// 真身期恒 false——真身就是武魂强化态，不存在「真身还在、武魂先掉」的半态。
        /// 宿主**不顺延**附体的到期时刻：真身一结束（窗口归 0/过期）本函数立即恢复 true，
        /// 下一帧就按原到期时刻退出，绝不把附体变成永久，也不会出现「真身提前解除后附体还多活一段」的悬空时限。
        /// endsAt 的永久/无效口径与历史内联表达式逐字一致：仅 「> 0 且 &lt; float.MaxValue」 视为有限时刻。
        /// </summary>
        public static bool ShouldExpireForm(float now, float endsAt, bool trueBodyActive)
        {
            if (trueBodyActive) return false;
            if (!(endsAt > 0f) || !(endsAt < float.MaxValue)) return false;
            return now >= endsAt;
        }

        public static bool IsBossSoul(string soulId)
        {
            return !string.IsNullOrEmpty(soulId) && soulId.StartsWith("S0", StringComparison.Ordinal);
        }

        // 大型兽判定（B08/B11/B17/B27）：统一真源在 SoulGrowthRules（体型增幅与点数池额外甲共用同一名单）
        public static bool IsLargeBeast(string soulId)
        {
            return SoulGrowthRules.IsLargeBeast(soulId);
        }

        // 局部变形（开武魂）的体型增幅：把「大变化」留给武魂真身
        public static float FormScale(string soulId)
        {
            if (IsBossSoul(soulId)) return BossFormScale;
            if (IsLargeBeast(soulId)) return LargeBeastFormScale;
            return DefaultFormScale;
        }

        // 爪击伤害类型：必须与魂技元素通道一致（fire/frost/poison 走原版异常，lightning 供 Boss 雷电爪）
        public static string ClawDamageType(string soulId)
        {
            switch (soulId)
            {
                case "B01": case "B02": case "B10": case "B13": case "B18": return "slash";
                case "B03": case "B04": case "B12": case "B16": case "B21": return "pierce";
                case "B07": case "B08": case "B09": case "B11": case "B22": case "B27": return "blunt";
                case "B19": case "B25": case "B26": case "B28": return "fire";
                case "B06": case "B15": case "B20": case "B23": return "poison";
                case "B05": case "B14": case "B17": case "B24": return "frost";
                case "S01": return "lightning";   // 赤血灵鹿：雷电
                case "S02": return "blunt";       // 古树长老：钝击
                case "S03": return "blunt";       // 邪骨恶灵：钝击
                case "S04": return "frost";       // 冰霜龙母：冰霜
                case "S05": return "fire";        // 亚格鲁斯：火焰
                case "S06": return "pierce";      // 蜂后：穿刺
                case "S07": return "fire";        // 青焰龙王：火焰
                case "S08": return "frost";       // 冰霜之王：冰霜
            }
            return "slash";
        }

        // 爪击伤害倍率：ADR-0007 取消 v0.81.1 的 1.3/1.4/1.5 逐武魂阶梯，
        // 常规兽爪统一 0.95×、Boss 爪 1.15×；体型差异改由固定护甲（15~25 甲）与附体体型承担。
        public static float ClawDamageMultiplier(string soulId)
        {
            return IsBossSoul(soulId) ? BossClawDamageMultiplier : DefaultClawDamageMultiplier;
        }

        private static readonly BeastTint s_defaultTint = new BeastTint(0.95f, 0.55f, 0.45f, 1f);

        // 附体配色唯一真源：data/wuhun.csv 的 tint_rgb 列（经 WuhunData 落地）。
        // M4-02 切片 A2 起不再维护散装 switch 色值：查不到武魂、tint_rgb 缺失或解析失败才回落默认暖沙色。
        public static BeastTint TintFor(string soulId)
        {
            WuhunDef def = WuhunData.ById(soulId);
            if (def != null && !string.IsNullOrEmpty(def.TintRgb))
            {
                BeastTint tint;
                if (BeastTint.TryParseHex(def.TintRgb, out tint)) return tint;
            }
            return s_defaultTint;
        }

        // 附体属性增益（M8 点数池波）：本方法是兽/Boss 侧的**唯一出口**，直接转调 ArchetypeRules.VitalBonusFor
        // 取 9 个账本维点数池（含生命定值 MaxHpFlat）。移速不入池，由 SoulGrowthRules.MoveSpeedPctFor 恒定给值。
        // 跨表锁：BonusFor 与 VitalBonusFor 必须逐维恒等（tests/ArchetypeRulesTests.cs）。
        public static SoulGrowthBonus BonusFor(string category, string soulId, int level, SoulGrowthConfig config)
        {
            return ArchetypeRules.VitalBonusFor(soulId, category, level, config);
        }

        // 局部变形的耳朵/爪挂件尺寸档（Boss 更粗壮）
        public static bool UsesBossMorphParts(string soulId)
        {
            return IsBossSoul(soulId);
        }

        // ---------- 变形预制体映射 ----------
        // wuhun.csv 的 alias 列对 S01~S08 填的是「原版首领名」，与真实 prefab 名并不一致
        // （如 The Elder -> gd_king、Moder -> Dragon、Yagluth -> GoblinKing、Jotnar -> FrozenKing_p3；
        //  其中 S08 自 m16 起对象换成 FrozenKing_p3，JotunWarrior 只剩「历史 prefab 名直通」那一条），
        // 因此统一在此表里做「武魂 ID / CSV alias -> 真实 prefab」的归一映射。
        private static readonly Dictionary<string, string> s_prefabs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // 兽武魂（B01~B17 alias 为空，只能按 ID 映射）
            { "B01", "Wolf" },
            { "B02", "Bjorn" },
            { "B03", "Boar" },
            { "B04", "Deer" },
            { "B05", "Hatchling" },
            { "B06", "Serpent" },
            { "B07", "Lox" },
            { "B08", "Troll" },
            { "B09", "Greydwarf" },
            { "B10", "Skeleton" },
            { "B11", "StoneGolem" },
            { "B12", "Deathsquito" },
            { "B13", "Bat" },
            { "B14", "Wraith" },
            { "B15", "Blob" },
            { "B16", "Seeker" },
            // F-23（2026-12-20）：原版冰霜巨魔是独立 prefab TrollFrost（HP 3000，极北 DeepNorth 刷怪）；
            // 与 B08 山岳巨魔的 Troll（HP 600，黑森林）不是同一只，此前两者都映到 Troll 属映射缺口。
            { "B17", "TrollFrost" },
            { "B18", "Fenring" },
            { "B19", "Asksvin" },
            { "B20", "Gjall" },
            { "B21", "Tick" },
            { "B22", "Dverger" },
            { "B23", "BonemawSerpent" },
            { "B24", "Elaking" },
            { "B25", "Unbjorn" },
            { "B26", "Volture" },
            { "B27", "Barka" },
            { "B28", "Charred_Melee" },
            // 兽武魂 CSV alias（与 prefab 同名，仅 Charred 需要补全为 Charred_Melee）
            { "Fenring", "Fenring" },
            { "Asksvin", "Asksvin" },
            { "Gjall", "Gjall" },
            { "Tick", "Tick" },
            { "Dverger", "Dverger" },
            { "BonemawSerpent", "BonemawSerpent" },
            { "Elaking", "Elaking" },
            { "Unbjorn", "Unbjorn" },
            { "Volture", "Volture" },
            { "Barka", "Barka" },
            { "Charred", "Charred_Melee" },
            // Boss 武魂（S01~S08）：ID -> prefab
            { "S01", "Eikthyr" },
            { "S02", "gd_king" },
            { "S03", "Bonemass" },
            { "S04", "Dragon" },
            { "S05", "GoblinKing" },
            { "S06", "SeekerQueen" },
            { "S07", "Fader" },
            // m16 S08 立项（2026-12-04 尘裁决）：对象从 JotunWarrior（纯物理 Charrded 剑斧战士）换成
            // **FrozenKing_p3**（真正的冰霜 Boss 三阶段完全体，HP30000 / 8 武器 / 锁链+冰刺+触手全套）。
            // 取证：克隆链路全通（`[TrueForm] S08 -> FrozenKing_p3 h=11.00 k=1` 原大，无需尺寸特判）、
            // P3 override 控制器不替换任何攻击 clip（29 clips 全同名）、攻击白名单 14 个 trigger 实测可用。
            // 换对象**零 CSV 新行**（CSV 的 prefab 列写的是 alias `Jotnar`，alias 单源在本表重定向）、
            // 魂 id 仍是 S08 ⇒ 存档零影响、非换包边界。
            { "S08", "FrozenKing_p3" },
            // Boss 武魂 CSV alias（原版首领显示名）-> prefab
            { "Eikthyr", "Eikthyr" },
            { "TheElder", "gd_king" },
            { "The Elder", "gd_king" },
            { "Bonemass", "Bonemass" },
            { "Moder", "Dragon" },
            { "Yagluth", "GoblinKing" },
            { "SeekerQueen", "SeekerQueen" },
            { "Fader", "Fader" },
            // S08 的 CSV alias 仍是 `Jotnar`（wuhun.csv prefab 列），重定向到新对象；
            // `JotunWarrior` 这一条保留为**历史 prefab 名直通**（该 prefab 仍存在于 znetscene，
            // 但 S08 已不再映射它——别拿它当 S08 的回落，回落对象是 FrozenKing_p3）。
            { "Jotnar", "FrozenKing_p3" },
            { "JotunWarrior", "JotunWarrior" }
        };

        // 武魂 ID 或 CSV alias -> Valheim 真实 prefab 名；未收录返回 null（宿主层据此回落程序化虚影）
        public static string SpiritPrefab(string soulIdOrAlias)
        {
            if (string.IsNullOrEmpty(soulIdOrAlias)) return null;
            string key = soulIdOrAlias.Trim();
            if (key.Length == 0) return null;
            string prefab;
            return s_prefabs.TryGetValue(key, out prefab) ? prefab : null;
        }

        // ---------- 武魂真身尺寸（m8-trueform-native-size，2026-12-02 尘拍板） ----------
        // 规则：按「模型原始包围盒高度 h」自适应分流，不再按 soulId 分档、不再做倍数钳制——
        //   h >= 3.0m（大兽 / Boss）      ⇒ k = 1，保持原大（原版模型本身体型已足够撑起真身压迫感）；
        //   0.2m < h < 3.0m（小兽）        ⇒ k = 2，放大两倍才有真身的存在感；
        //   h 不可测（非有限 / h <= 0.2m）  ⇒ k = 1 回落（沿用现行口径，测量面不动）。
        // 旧「目标高 2.0/2.2/2.4m + 硬上限 2.6/2.8/3.0」机制已整体退役：新规则下 k 只有 1 与 2 两个取值。
        // 端内实测原始包围盒高（对照用）：S01 7.66 / S02 13.82 / S03 17.47 / S04 龙母 15.20（翼展 38.09）/
        // S07 10.97 米 ⇒ 全部 >= 3.0m，保持原大。B 系 28 只无逐只实测，靠高度自适应分流，无需逐只表。
        // 注：阈值两侧天然不连续（2.99m→5.98m vs 3.0m→3.0m），是规则本性，虚影同款。
        public const float TrueFormNativeLargeThreshold = 3.0f;
        public const float SmallTrueFormScaleFactor = 2.0f;
        public const float TrueFormMinMeasurableHeight = 0.2f;

        // 由包围盒实测高度推导真身视觉缩放系数（大兽 k=1 / 小兽 k=2 / 不可测回落 k=1）。
        // soulId 形参保留只为调用点签名稳定（本地与远端镜像共用一处调用），新规则不再按武魂分档。
        public static float TrueFormScaleFactor(float boundsHeight, string soulId)
        {
            if (!Scale3.IsFinite(boundsHeight) || boundsHeight <= TrueFormMinMeasurableHeight) return 1f;
            if (boundsHeight >= TrueFormNativeLargeThreshold) return 1f;
            return SmallTrueFormScaleFactor;
        }
    }

    // 远端视觉计划：PlanRemoteVisual 的纯产物，宿主层（工单 01 切片 B/C）照单机械执行。
    // 自带签名：远端缓存闸门据此判断「形态无变化可跳过」还是「任一维度变化必须重放」。
    public readonly struct RemoteVisualPlan
    {
        public readonly bool ClearOnly;
        public readonly int MorphMode;
        public readonly string SoulId;
        public readonly float WorldScale;
        public readonly bool HasTint;
        public readonly BeastTint Tint;
        public readonly string Signature;

        public RemoteVisualPlan(bool clearOnly, int morphMode, string soulId, float worldScale, bool hasTint, BeastTint tint, string signature)
        {
            ClearOnly = clearOnly;
            MorphMode = morphMode;
            SoulId = soulId ?? "";
            WorldScale = worldScale;
            HasTint = hasTint;
            Tint = tint;
            Signature = signature ?? "";
        }
    }

    // 体型缩放生命周期规则：原始体型基准采样、附体/真身合成与回弹防护
    public static class BeastScaleRules
    {
        // 只有在「既未附体也未开真身」的自然状态下才允许把当前 localScale 当成基准，
        // 否则重复 Enter 会把已经放大的体型覆盖成基准，导致越开越大的膨胀。
        public static bool ShouldSampleOrigin(bool formActive, bool trueBodyActive)
        {
            return !formActive && !trueBodyActive;
        }

        // 未采样或数值不可用时回落 1 倍
        public static Scale3 SanitizeOrigin(Scale3 sampled, bool sampledBefore)
        {
            if (!sampledBefore) return Scale3.One;
            return sampled.IsUsable ? sampled : Scale3.One;
        }

        // 最终体型 = 原始体型 ×（附体中 ? 附体增幅 : 1）× 真身增幅
        // 真身结束（trueBodyScale 归 1）时若仍在附体中，结果必须保持 原始体型 × 附体增幅，绝不缩回 1 倍。
        public static Scale3 Compose(Scale3 origin, float formScale, float trueBodyScale, bool formActive)
        {
            Scale3 o = origin.IsUsable ? origin : Scale3.One;
            float f = formActive ? Math.Max(Scale3.MinUsableScale, formScale) : 1f;
            float t = Scale3.IsFinite(trueBodyScale) ? Math.Max(Scale3.MinUsableScale, trueBodyScale) : 1f;
            float m = f * t;
            return new Scale3(o.X * m, o.Y * m, o.Z * m);
        }

        // 从受父级缩放影响的世界包围盒高度反推「未缩放自然高度」
        public static float UnscaledHeight(float worldBoundsHeight, float parentScaleY)
        {
            if (!Scale3.IsFinite(worldBoundsHeight) || worldBoundsHeight <= 0f) return 0f;
            float py = Scale3.IsFinite(parentScaleY) ? Math.Abs(parentScaleY) : 1f;
            if (py < Scale3.MinUsableScale) py = 1f;
            return worldBoundsHeight / py;
        }

        // 计算挂在玩家子节点上的真身模型所需的 localScale，使其世界缩放恒等于 desiredWorldScale，
        // 从而消除「玩家根 localScale（附体×真身）与真身子模型 localScale 双乘漂移」。
        public static Scale3 CompensateChildScale(Scale3 desiredWorldScale, Scale3 parentLossyScale)
        {
            float dx = Scale3.IsFinite(desiredWorldScale.X) && desiredWorldScale.X > 0f ? desiredWorldScale.X : 1f;
            float dy = Scale3.IsFinite(desiredWorldScale.Y) && desiredWorldScale.Y > 0f ? desiredWorldScale.Y : 1f;
            float dz = Scale3.IsFinite(desiredWorldScale.Z) && desiredWorldScale.Z > 0f ? desiredWorldScale.Z : 1f;
            float px = Scale3.IsFinite(parentLossyScale.X) ? Math.Max(Scale3.MinUsableScale, Math.Abs(parentLossyScale.X)) : 1f;
            float py = Scale3.IsFinite(parentLossyScale.Y) ? Math.Max(Scale3.MinUsableScale, Math.Abs(parentLossyScale.Y)) : 1f;
            float pz = Scale3.IsFinite(parentLossyScale.Z) ? Math.Max(Scale3.MinUsableScale, Math.Abs(parentLossyScale.Z)) : 1f;
            return new Scale3(dx / px, dy / py, dz / pz);
        }

        // ---------- 联机远端视觉量化与规划（M4 工单 01 切片 A，纯函数，离线单测全覆盖） ----------

        // 视觉缩放量化域：8-bit 覆盖 1.0~2.0（含 1.42×1.3=1.846 复合真身倍率）；
        // 0 字节即 ZDO 缺省哨兵（与 ZDO GetInt 的 0 默认值天然一致）。
        public const float VisualScaleMin = 1.0f;
        public const float VisualScaleMax = 2.0f;
        public const int VisualScaleMaxByte = 255;

        // 真身视觉附加倍率：**仅兽/Boss 档**口径（拍拍板 A 后辅助四档已归入器档 = 1.0，不再用本常量）。
        // 宿主 SkillSystem 真身开启时写 BeastForm.TrueBodyScale，远端兜底 CoopSyncManager 与
        // PlanRemoteVisual 降级路径同源取本常量 → 单源，禁各处再写 1.3f。
        public const float TrueBodyVisualScale = 1.3f;

        // 器武魂真身视觉附加倍率（器武魂 + 辅助四档共 9 档；拍拍板 A 2026-12-01）：器真身期间人与手持物都不放大，
        // 根节点保持原体型；视觉改为武器/实体防具覆武魂色光膜（WeaponGlowFx）。仅兽/Boss 保留 ×1.3 放大。
        public const float VesselTrueBodyVisualScale = 1f;

        // 器武魂真身武器光膜自发光强度（A 材质自发光路线，量级参照 ProcAssets.GetMaterial 的 color*0.8f）：
        // 唯一真源，宿主 WeaponGlowFx 只读消费，禁在 src/WeaponGlowFx.cs 再写一份字面量。
        public const float WeaponGlowEmissionIntensity = 0.8f;

        // 真身视觉倍率按武魂类别解析的唯一出口（宿主写入点 / 远端兜底 / 远端规划三处共用）：
        //  - 器档（9 个器档：单手/双手/弓/弩/法杖/护甲/盾 + 辅助工具/辅助食物）→ VesselTrueBodyVisualScale（1.0，不放大）
        //  - 兽 / Boss → TrueBodyVisualScale（1.3，原观感零改动）
        // 类别判定复用 ArchetypeRules.Classify + ArchetypeRules.IsVessel（流派枚举唯一真源），禁新造分类逻辑。
        public static float TrueBodyVisualScaleFor(string soulId, string category)
        {
            return IsVesselArchetype(soulId, category) ? VesselTrueBodyVisualScale : TrueBodyVisualScale;
        }

        // 器档判定：转调 ArchetypeRules.IsVessel（9 个器档，含辅助工具/食物两档；仅兽/Boss 为 false）。
        // Classify 对未收录武魂回落单手近战，因此未知武魂同样按器档处理——与宿主
        // 「非 IsBeastLike 即走器武魂路径」的口径一致；远端路径（PlayerVisualState 无 category）
        // 依赖 Classify 的 id 白名单/前缀判定（W01~W22 全覆盖，无需 category）。
        public static bool IsVesselArchetype(string soulId, string category)
        {
            return ArchetypeRules.IsVessel(ArchetypeRules.Classify(soulId, category));
        }

        // 清场签名：缓存闸门据此区分「无形态」与「形态未变」，防止清场被误判吞掉
        public const string PlanSignatureClear = "clear";

        // 量化：非有限值或 <=1.0 归 0；其余归一化到 [0,1] 钳制后四舍五入到 0..255 字节
        public static int QuantizeScale(float scale)
        {
            if (!Scale3.IsFinite(scale) || scale <= VisualScaleMin) return 0;
            float t = (scale - VisualScaleMin) / (VisualScaleMax - VisualScaleMin);
            t = Math.Clamp(t, 0f, 1f);
            return (int)Math.Round(t * 255.0, MidpointRounding.AwayFromZero);
        }

        // 解包：钳 [0,255] 后线性映射回 1.0~2.0（Quantize(Dequantize(q)) == q，防 ZDO 脏标记抖动）
        public static float DequantizeScale(int q)
        {
            if (q < 0) q = 0;
            if (q > VisualScaleMaxByte) q = VisualScaleMaxByte;
            return VisualScaleMin + q * (VisualScaleMax - VisualScaleMin) / VisualScaleMaxByte;
        }

        // 远端视觉规划：双端共用的纯决策，把 ZDO 视觉状态翻译成远端要应用的形态/体型/染色。
        // - 死亡 / 未开武魂 / 无武魂 ID：强清场（形态清零、缩放倍率归 1、无染色）
        // - ScaleByte > 0：直接解包（新版双端路径）；<= 0：回落本端 Compose 合成口径（旧存档/缺字段降级）
        // - TintPacked > 0：直接解包；<= 0：回落 TintFor(soulId)
        // ClearOnly 时 WorldScale=1f 表示「形态倍率归 1」，宿主层再与远端玩家原始基准合成恢复原缩放。
        public static RemoteVisualPlan PlanRemoteVisual(PlayerVisualState state, bool isDead, Scale3 originScale)
        {
            if (state == null || isDead || state.MorphMode <= 0 || string.IsNullOrEmpty(state.SoulId))
            {
                return new RemoteVisualPlan(true, 0, "", 1f, false, default(BeastTint), PlanSignatureClear);
            }

            // 形态位归一：>=2 一律按真身（2）处理，未知高位绝不让远端收到异常模式
            int morphMode = state.MorphMode >= 2 ? 2 : 1;

            float worldScale;
            if (state.ScaleByte > 0)
            {
                worldScale = DequantizeScale(state.ScaleByte);
            }
            else
            {
                Scale3 origin = SanitizeOrigin(originScale, true);
                // 类别感知：器真身在本地不放大，降级路径也必须用同一规则函数，否则远端会凭空放大器真身。
                // PlayerVisualState 不带 category，Classify 按 id 白名单/前缀判定（W01~W22 全覆盖，无需类别）。
                // 器档另需不吃附体 FormScale：器武魂没有附体形态（morphMode=1 对器只能是限时兽魂爪，本地缩放仍 1.0），
                // 否则器真身降级路径会算出 1.15×1.0 的虚假放大（旧代码 1.15×1.3 的同类偏差）。
                bool vessel = IsVesselArchetype(state.SoulId, null);
                float formScale = vessel ? 1f : BeastFormRules.FormScale(state.SoulId);
                float trueBodyScale = morphMode == 2 ? TrueBodyVisualScaleFor(state.SoulId, null) : 1f;
                worldScale = Compose(origin, formScale, trueBodyScale, true).Y;
            }

            int tintPacked = state.TintPacked;
            BeastTint tint = tintPacked > 0 ? BeastTint.FromColor24(tintPacked) : BeastFormRules.TintFor(state.SoulId);

            // 签名 = soulId:morphMode:量化目标缩放:tintPacked。缩放取「目标世界缩放的量化字节」而非原始
            // ScaleByte，确保降级路径下原始基准漂移导致的体型变化同样会改变签名，不被缓存闸门吞掉。
            int scaleByte = QuantizeScale(worldScale);
            string signature = string.Format(CultureInfo.InvariantCulture, "{0}:{1}:{2}:{3}",
                state.SoulId, morphMode, scaleByte, tintPacked);

            return new RemoteVisualPlan(false, morphMode, state.SoulId, worldScale, true, tint, signature);
        }
    }

    // 爪击所有权协调：附体爪（form）与 30 秒限时爪（timed）各自持有一份所有权，
    // 任一方向结束都不得清掉另一方仍然有效的爪击；只有双方都释放时才真正恢复徒手。
    public sealed class ClawOwnership
    {
        public bool FormHeld { get; private set; }
        public bool TimedHeld { get; private set; }
        public float TimedUntil { get; private set; } = float.PositiveInfinity;

        public bool Active { get { return FormHeld || TimedHeld; } }

        public bool TimedValid(float now)
        {
            return TimedHeld && (float.IsPositiveInfinity(TimedUntil) || now < TimedUntil);
        }

        private void ClearTimed()
        {
            TimedHeld = false;
            TimedUntil = float.PositiveInfinity;
        }

        // 返回 true 表示调用方需要先快照「原始徒手数据」（仅在首次进入激活态时需要）
        public bool BeginForm()
        {
            bool wasActive = Active;
            FormHeld = true;
            return !wasActive;
        }

        // 返回 true 表示调用方需要先快照「原始徒手数据」
        public bool BeginTimed(float now, float duration)
        {
            bool wasActive = Active;
            TimedHeld = true;
            TimedUntil = now + Math.Max(0f, duration);
            return !wasActive;
        }

        // 附体结束：返回 true 表示需要恢复徒手（仍有限时爪生效时返回 false，绝不误清）
        public bool EndForm(float now)
        {
            if (!FormHeld) return false;
            FormHeld = false;
            if (TimedValid(now)) return false;
            ClearTimed();
            return true;
        }

        // 限时爪结束：返回 true 表示需要恢复徒手（仍在附体中时返回 false）
        public bool EndTimed(float now)
        {
            bool had = TimedHeld;
            ClearTimed();
            if (!had) return false;
            return !FormHeld;
        }

        // 每帧推进：返回 true 表示所有权已全部释放，调用方应恢复徒手
        public bool Tick(float now, bool formActive, bool categoryAllowsForm)
        {
            if (TimedHeld && !TimedValid(now))
            {
                ClearTimed();
            }
            if (FormHeld && (!formActive || !categoryAllowsForm))
            {
                FormHeld = false;
            }
            return !Active;
        }

        // 硬清场（换武魂/死亡/调试命令）：无条件放弃全部所有权
        public void Reset()
        {
            FormHeld = false;
            ClearTimed();
        }
    }
}
