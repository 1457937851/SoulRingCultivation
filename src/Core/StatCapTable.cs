using System;

namespace DouluoDalu
{
    // ============================================================================================
    // StatCapTable —— 属性源「9 环满配峰值」估值表（player-forge build 路线 v3.2 前置校准单）
    //
    // 用途（设计稿 §2）：`base` 属性源技能的实际强度随玩家属性走，预算分必须按「该属性的可达峰值」估值，
    // 否则「分低实际强」的漏子就开了。分不随玩家当前值动（入池分稳定、全端一致）；
    // 估值表变化 → 分重算 → 注册表清单聚合哈希变 → 全端自动重拉（13a 链路，无新机制）。
    //
    // 校准口径（本单定死；端内实测归尘回归窗口统一跑）：
    //   「9 环满配」= 玩家等级 Lv99（cfg [成长]魂力等级上限默认 99，DouluoDalu.cs:629 绑定处）
    //     + 已吸满 9 环（第 9 环门槛 Lv90，SoulProgression「第 N 环需 10N 级」口径）。
    //   表值 = 该属性「特化 build」的常驻合计（等级基线 + 原版满级装备 + 原版顶级食物 + 对应武魂点数池 Lv99
    //     + 该 build 武魂技能池的官方常驻被动——`permanent` 与 `true_body_link` 的平时基线都计入，
    //     被动数值一律经 PassiveEngine 单源公式（Base × 年份倍率 × 同槽衰减 × 词缀衰减 × valueScale），
    //     校准口径 = 环年份 10 年（年份倍率 ×1.0）+ 无词缀 AffixCount=1 + cfg 默认 ValueScale=1），
    //   四舍五入到整数。真身（300s/600s 临时层，`true_body_link` 翻倍增量同属临时层）/
    //   魂骨（随机研磨层）/ 魂肴（mod 食物层）/ 官方技能限时 buff / 环年份红利（百万年 ×1.6）
    //   一律**不进表**，归「极限堆叠」压测（设计稿 §11），超峰值比例见本文件尾注释与校准测试。
    //
    // 零 Unity / BepInEx 依赖；推导链测试 = tests/StatCapBudgetCalibrationTests.cs（每值一条论证测试，
    // 输入口径 → 推导 → 等于表值）。
    // ============================================================================================

    /// <summary>
    /// 属性源词表键（与设计稿 §1.2 词表一致；第 2 步语法 / lint / 预算 / StatResolver 接线复用本常量，禁散写）。
    /// `power`（官方锚点，缺省零回归）不进本表——第 2 步预算公式沿用现状系数口径，用 <see cref="PowerAnchor"/> 做归一化参考。
    /// </summary>
    public static class StatCapTable
    {
        public const string KeyArmor = "armor";
        public const string KeyBlockPower = "block_power";
        public const string KeyMaxHp = "max_hp";
        public const string KeyCurHp = "cur_hp";
        public const string KeySpirit = "spirit";
        public const string KeySpeed = "speed";

        // ---------- 校准口径常量（cfg 默认值 / 推导基准，引用锚点见各注释） ----------

        /// <summary>校准等级 = 99（cfg [成长]魂力等级上限默认值；DouluoDalu.cs:629 `BindRule("成长", "魂力等级上限", 99, …)`）。</summary>
        public const int CalibrationLevel = 99;

        /// <summary>校准环数 = 9（魂环上限；第 9 环等级门槛 Lv90，SoulProgression 同源口径）。</summary>
        public const int CalibrationRings = 9;

        // ---------- 推导组分 · 武魂侧公式系数（cfg 默认口径，引用锚点见各注释） ----------

        /// <summary>武魂护甲单件基础值（cfg [武魂武器]「护甲基础值」默认 4；DouluoDalu.cs:763）。</summary>
        public const float SoulArmorPieceBase = 4f;

        /// <summary>武魂护甲单件每级加成（cfg [武魂武器]「每级护甲」默认 0.5；DouluoDalu.cs:764）。</summary>
        public const float SoulArmorPiecePerLevel = 0.5f;

        /// <summary>武魂护甲单件每环加成（cfg [武魂武器]「每环护甲」默认 1.5；DouluoDalu.cs:765）。</summary>
        public const float SoulArmorPiecePerRing = 1.5f;

        // ---------- 推导组分 · 原版常数（Valheim 1.0.21，wiki 已核值；端内对证归回归窗口） ----------

        /// <summary>原版玩家基础生命 25。</summary>
        public const float VanillaBaseHp = 25f;

        /// <summary>
        /// 原版顶级三生命食物合计 325（深北档，1.0 新增）：Meat In Bread 110 + Seal Meat Soup 110 +
        /// Smoked Moose Meat 105（盾坦三槽套餐 350 含 25 基线 ⇒ 食物侧 325；Ashlands 顶配 300 为次档）。
        /// </summary>
        public const float VanillaDeepNorthTop3FoodHp = 325f;

        /// <summary>原版火金（Ashlands）头盔满级（q4）护甲 44（全套 38/件 q1 → 44/件 q4，全套 114→132）。</summary>
        public const float VanillaFlametalQ4HelmetArmor = 44f;

        /// <summary>原版火金（Ashlands）腿甲满级（q4）护甲 44（同头盔档；胸甲槽被武魂护甲占用，不进推导）。</summary>
        public const float VanillaFlametalQ4GreavesArmor = 44f;

        /// <summary>原版火金塔盾（Flametal Tower Shield）满级（q4）格挡 152（q1 140，每级 +4，q2→q4 三级共 +12）。</summary>
        public const float VanillaFlametalTowerShieldQ4Block = 152f;

        // ---------- 表值（「9 环满配峰值」常量；推导见下方注释，锁 = StatCapBudgetCalibrationTests） ----------

        /// <summary>
        /// 护甲峰值 188。
        /// 推导 = 武魂护甲单件（W11 头 / W12 胸 / W13 腿，公式 4 + 0.5×Lv + 1.5×环，
        /// 消费点 SkillSystem.cs:3374-3376，cfg 默认 DouluoDalu.cs:763-765；设计文档 0.5.0 实测
        /// Lv.62 胸甲 = 47 = 4+31+12 与公式吻合）@Lv99/9环 = 4 + 49.5 + 13.5 = 67
        ///   + 原版火金满级头/腿 44+44 = 88（胸甲槽被武魂甲占用；wiki 1.0.21 火金套 38→44/件）
        ///   → 装备侧 155（GetBodyArmor 原版通道）
        ///   + WeaponArmor 模板点数池护甲 @Lv99 = 10×(1+0.02×99)=29.8 × (1/10) × 5 = 14.9
        ///   （SoulGrowthRules：PoolFor / 比例「5:3:1:1」（Hp:固定减伤:护甲:生命回复，护甲占 1/10）/ DefaultArmorPerPoint=5；池走 ArmorFlat 通道）
        ///   + 官方常驻被动（W12 胸甲 build；PassiveEngine 单源：W12_P01 铁鳞重甲 armor_pct=8/armor_flat=3
        ///     + W12_P03 减伤成长 armor_flat=2×0.7=1.4（ArmorFlat 同槽第 2 次 ×0.7 衰减））
        ///   → ArmorFlat 4.4、ArmorPct 8
        /// 合计 = GetBodyArmor 通道（CombatPipeline.ComputeBodyArmor，CombatPatches.cs:463-465）：
        ///   (155 + 14.9 + 4.4) × (1 + 8/100) = 174.3 × 1.08 = 188.244 → 188（四舍五入）。
        /// 2026-12-19 StatCap 重标定：表值 204→188（m8-flatmitigation 改甲类比例 7:2:1→5:3:1:1、护甲份额 2/10→1/10）。
        /// 极限堆叠压测（设计稿 §11，超出表值）：大型兽（B08/B11/B17/B27）BeastTank 池含额外甲 = 74.5
        ///   （模板 29.8×0.3×5 = 44.7（比例「5:3:1:1」甲占 3/10）+ 大型兽额外 2×(1+0.02×99) 点×5 = 29.8；
        ///   旧注「29.8×0.5×5=74.5 再加额外 29.8」把额外池双算成 104.3，已修）+ 火金全套 132
        ///   + B27 被动（P01 灰岩皮壳 armor 8/3 + P08 真身灰巨 armor_pct 6×0.7=4.2）
        ///   → (132+74.5+3)×1.122 = 235.1（+24.9%，对未舍入表值 188.244）；盾模板池 22.9（比例「5:4:2:2」甲占 2/13）
        ///   + 全套 132 + W18_P04 被动 → (132+22.9+3)×1.08 = 170.6（低于表值 188.244）；深北 Vanguard 套 102→120 低于火金 132；
        ///   真身护甲档 = 承伤 −30%（独立乘区，不叠护甲值）；被动环年份红利（百万年 ×1.6）同归压测。
        /// </summary>
        public const float Armor = 188f;

        /// <summary>
        /// 格挡峰值 397。
        /// 推导 = W18 盾 build 峰值口径（同槽共存核实：武魂盾与塔盾同为副手槽，W18 build 拿魂盾时
        ///   塔盾不可同时拿——旧口径「塔盾 152 + WeaponShield 池」的共存不成立，已修；
        ///   2026-12-02 盾弹反分化波裁决⑥ 格挡兑换率 8→40 后重推导；
        ///   2026-12-19 StatCap 重标定：m8-flatmitigation 改无弹反盾比例 5:3:2→5:4:2:2（和 13、格挡占 2/13））：
        ///   魂盾 ShieldBlockPower(99,9) = 20 + 0.6×99 + 5×9 = 124.4（ArchetypeRules 单源）
        ///   × 底座系数 1.5（无弹反塔盾底座 DefaultNoParryBlockMultiplier=1.5，钳 [1,3]；弹反底座恒 ×1.0；
        ///     消费点 SkillSystem.cs:3319-3322 顺序 = 底座系数先乘、真身因子最后叠乘，真身因子
        ///     非真身期恒 (1,1) 不进表——SkillSystem.cs:2517/2565/2669/2765 复位链）
        ///   = 186.6（原版格挡通道，m_blockPower）
        ///   + WeaponShield 模板点数池格挡 @Lv99 = 29.8 × (2/13) × 40 = 183.3846
        ///   （比例「5:4:2:2」/ DefaultBlockPerPoint=40；BlockValueFlat 独立通道，不吃底座系数）
        ///   + 官方常驻被动（W18 build；PassiveEngine 单源：W18_P01 格挡值强化 block_value=20
        ///     + W18_P08 真身盾域 block_value=10×0.7=7（BlockValue 同槽第 2 次 ×0.7 衰减））→ 27
        /// 合计 186.6 + 183.3846 + 27 = 396.9846 → 397（四舍五入）。
        /// 旧口径（裁决⑥前）= 124.4 + 47.68 + 27 = 199.08 → 199：兑换率 ×5（池格挡 47.68→238.4）与
        ///   底座系数 ×1.5（只乘 m_blockPower）是两条独立变化，勿混；再经 2026-12-19 比例改（5:3:2→5:4:2:2）
        ///   池格挡 238.4→183.3846、表值 452→397。
        /// 弹反底座路径 = 124.4×1.0 + 183.3846 + 27 = 334.7846 &lt; 397——弹反强度已给在弹反维
        ///   （0.05/点只写弹反底座 m_timedBlockBonus，SkillSystem.cs:3327-3334，武器字段通道不进账本，
        ///   与本表格挡维不同通道，勿混）；峰值取 W18 无弹反底座 build。
        /// 非 W18 build 路径 = 副手塔盾 152 + WeaponArmor 模板无格挡维（0）+ W12_P04 被动 15 = 167 &lt; 397。
        /// 口径注：点数池「格挡」维与被动 block_value 都走 BlockValueFlat 独立减伤通道（cut=v/(v+1000)，
        ///   不写入武魂盾 m_blockPower，参数契约 §8.5 ①）；表值 = 原版格挡通道（魂盾满级×底座系数）+
        ///   BlockValueFlat 通道（点数池 + 被动同账本求和）的常驻合计，与「举盾时两通道先后生效」的受击链口径一致。
        /// 极限堆叠压测：原版格挡技能满级 ×(1+0.5×skill/100)（GetBlockPower，反编译已核，只乘 m_blockPower）→
        ///   186.6×1.5 = 279.9 + 183.3846 + 27 = 490.2846（+23.5%）；真身盾 ×1.5（TrueBodyRules.BlockPowerMultiplier，
        ///   底座系数之后叠乘）= 279.9 + 183.3846 + 27 = 490.2846（+23.5%）；真身再叠技能 279.9×1.5 = 419.85
        ///   + 183.3846 + 27 = 630.2346（+58.8%）；Nord 大盾 170×1.5 = 255 + W12_P04 15 = 270
        ///   （-32.0%，非 W18 路径极限，低于表值）；官方技能「铁壁」限时 buff 固定 +500 格挡
        ///   （W02_A07 apply_buff:stat=block_value,value=500,duration=10 → SkillPayloadExecutor
        ///   ApplySingleBuffEntry 直写账本，**不乘 SpiritMul**——DdBuffs.Apply 的 SpiritMul 只作用于
        ///   BaseValue 路径、overrideValue 优先不乘，铁壁走的是 value 直写路径；旧注释 599 误按
        ///   500×SpiritMul 且沿用 198 魂力旧前提，已核修。限时 10s，不常驻）。
        /// </summary>
        public const float BlockPower = 397f;

        /// <summary>
        /// 最大生命峰值 540。
        /// 推导 = 原版基线 25 + 原版顶级三生命食物 325 = 350（GetMaxHealth 原版通道）
        ///   + WeaponArmor 模板点数池生命 @Lv99 = 29.8 × (5/10) × 10 = 149
        ///   （比例「5:3:1:1」血占 5/10 / DefaultHpPerPoint=10；MaxHpFlat 通道）
        ///   + 官方常驻被动（W12 胸甲 build；PassiveEngine 单源：W12_P02 生命成长 hp_max_pct=6/hp_max_flat=15
        ///     + W12_P08 真身胸铠 hp_max_pct=2×0.7=1.4（HpMaxPct 同槽第 2 次 ×0.7 衰减））
        ///   → HpMaxPct 7.4、HpMaxFlat 15
        /// 合计 = ComputePlayerMaxHealth(350, 0, 7.4, 149+15)（vanilla×(1+pct/100) 先乘 + flat 后加，
        ///   MonsterYear.cs PatchGetMaxHealth 消费点）= 350×1.074 + 164 = 539.9 → 540（四舍五入）。
        /// 2026-12-19 StatCap 重标定：表值 600→540（m8-flatmitigation 改甲类比例 7:2:1→5:3:1:1、血份额 7/10→5/10）。
        /// 极限堆叠压测：魂肴主食替换一槽（Lv99×百万年 mul = LevelMultiplier 2.5 × YearMultiplier 1.6 = 4.0，
        ///   SoulFoodRules.ComputeStats）高血肉肠 55×4 = 220 → 食物 440（vanilla 465）→ 465×1.074+164
        ///   = 663.4（+22.9%）；兽/Boss 真身 MaxHpPct +50% 先乘后加（CombatPipeline.ComputePlayerMaxHealth：
        ///   vanilla×(1+pct/100)+flat，端内已验 25×1.5+145=183 口径）→ 350×1.5×1.074+164 = 727.9（+34.8%）；
        ///   两层同叠 465×1.5×1.074+164 = 913.1（+69.1%）。
        /// </summary>
        public const float MaxHp = 540f;

        /// <summary>
        /// 当前生命峰值 540 = <see cref="MaxHp"/>（当前生命峰值即最大生命；战斗中递减，残血自爆流的
        /// 实际基数只会更低——预算按峰值口径估值，即 MaxHp 表值）。
        /// </summary>
        public const float CurHp = 540f;

        /// <summary>
        /// 魂力峰值 484。
        /// 推导 = 等级基线（M2 口径，SpiritRules.BaseMax）：80 + 2.5×99 = 327.5
        ///   × W07 弓 / W08 弩专享魂力上限倍率 1.3（SpiritRules.BowCrossbowMaxMultiplier，ADR-0007；
        ///     宿主 SpiritMax getter 先乘基线再加 Flat 的口径，DouluoDalu.cs:2143-2155）
        ///   = 425.75 + WeaponBow 模板点数池魂力 @Lv99 = 29.8 × (9/20) × 4 = 53.64
        ///   （比例「9:9:2」/ DefaultSpiritPerPoint=4；池走 SpiritMaxFlat 通道后加）
        ///   + 官方常驻被动（W07 弓 build；PassiveEngine 单源：W07_P04 魂力效率 spirit_max=5，
        ///     SpiritMaxFlat 通道后加）
        /// 合计 425.75 + 53.64 + 5 = 484.39 → 484（四舍五入）。
        /// 实证锚：Tester 终态 Lv95/W12（无魂力池、无弓弩倍率）= 80+2.5×95 = 317.5 ≈ 318，与端内
        ///   满魂力 318 逐点吻合——实证锁定的是基线公式本身，不是表值（表值取「魂力特化 build」峰值口径）。
        /// 备选口径（W10 法杖）= 327.5 + 29.8×0.7×4 = 410.94 + W10 被动（P02 15 + P07 真身法域
        ///   10×0.7=7 → 22）= 432.94，低于 W07 口径——表值取峰值。
        /// 极限堆叠压测：魂骨「灵韵」12×年份倍率 2×6 槽 = 144（RingArchiveAndBoneTabRules.MaxBoneSlots=6，
        ///   BoneSpecial.Build 灵韵 12 基础 × 2 封顶）→ 628.4（+29.7%）；魂肴回魂抗性炖菜 40×4 = 160
        ///   → 644.4（+33.0%）；被动 spirit_max 已入表值；真身不叠魂力。
        /// </summary>
        public const float Spirit = 484f;

        /// <summary>
        /// 移速峰值 20。
        /// 推导 = 兽/Boss 附体移速 +10%（SoulGrowthRules.BeastFormMoveSpeedPct，恒量不进池不成长；
        ///   器武魂 0——表值取兽/Boss 附体口径的常驻峰值）
        ///   + 官方常驻被动（B16 邪蛛探索者 build，PassiveEngine 单源：B16_P01 蛛步敏捷 move_speed_pct=6
        ///     + B16_P05 缚丝疾步 4×0.7=2.8 + B16_P08 真身蛛王 3×0.49=1.47
        ///     （MoveSpeedPct 同槽第 2/3 次 ×0.7/×0.49 衰减））→ 10.27
        ///     （次优 B14 怨灵 7+4×0.7 = 9.8 &lt; 10.27——B16 为峰值 build）
        /// 合计 10 + 10.27 = 20.27 → 20（四舍五入）。
        /// 表值口径 = 移速加成「百分点」通道（本 mod 的 canonical 移速数值）；若第 2 步 StatResolver 决定
        ///   返回绝对速度 m/s（原版跑速量级 ≈ 5-6 m/s），本表 speed 条目必须同步换口径（交接注）。
        /// 极限堆叠压测：真身（兽/Boss）+30%（TrueBodyRules.BeastMoveSpeedPct）→ 20.27+30 = 50.3（+148%）；
        ///   魂骨「疾风」4×年份 2×6 槽 = 48 → 68.3（+237%）；鞋子武魂 30 秒限时移速强化（限时不常驻）；
        ///   被动环年份红利（百万年 ×1.6）同归压测。
        /// </summary>
        public const float Speed = 20f;

        /// <summary>
        /// 归一化参考锚（非表条目）：base=power 的「9 环满配」基数 = SkillPower(99, 9) = 250.2，
        /// 单源派生自 <see cref="SkillDamageCalculator.SkillPower"/>（不另写字面量）。
        /// 用途：第 2 步预算公式若要把属性源 cap 折算成「相对 power 基数的倍率」，用本锚做分母。
        /// 校准单发现的设计稿 §2 公式归一化缺口（「cap 原始值 × scale × 10」会让属性源技能分值数量级
        /// 与阈值 30 完全脱节），随简报交第 2 步拍板——本锚为拍板预留的唯一数值入口。
        /// </summary>
        public static readonly float PowerAnchor = SkillDamageCalculator.SkillPower(CalibrationLevel, CalibrationRings);

        /// <summary>
        /// 按词表键取表值（第 2 步预算接线入口）。未知键 / null 一律 false（禁静默兜底——词表扩展
        /// 必须同步加表项 + 推导 + 校准测试，见本文件头部说明）。
        /// </summary>
        public static bool TryGet(string key, out float cap)
        {
            switch (key)
            {
                case KeyArmor: cap = Armor; return true;
                case KeyBlockPower: cap = BlockPower; return true;
                case KeyMaxHp: cap = MaxHp; return true;
                case KeyCurHp: cap = CurHp; return true;
                case KeySpirit: cap = Spirit; return true;
                case KeySpeed: cap = Speed; return true;
                default: cap = 0f; return false;
            }
        }
    }
}
