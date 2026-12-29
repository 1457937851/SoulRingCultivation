using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace DouluoDalu
{
    // 工单 cfg-zh：BepInEx 配置「节名 + 键名」全中文化 + 老玩家旧键自动搬迁（纯规则，零 Unity / BepInEx 依赖）
    //
    // 为什么需要这一层：
    // BepInEx 的 cfg 是「节名/键名即身份」的文本文件。把 [Soul] BeastFormSeconds 改名成 [武魂] 附体持续秒数后，
    // 老玩家文件里的旧键对新代码来说完全陌生 —— 新键不存在 → BepInEx 写代码默认值，旧值等于静默丢失。
    // 所以宿主在 BindConfig 之前先读原始 cfg 文本快照（IO 在宿主），再按本表的「旧→新」映射把值搬过去：
    //   旧键有值 & 新键不在文件里 → 搬值（MoveValue）
    //   新旧都在                → 新值优先，旧键清除（PreferNewAndDropOld）
    //   只有新键 / 两者都无      → 不动（None，新键交给 BepInEx 写默认值）
    //
    // 表的两个用途（同一份真源，不可能各自漂移）：
    //   1) 宿主按它搬值/清旧键；
    //   2) xUnit 源码锁按它核对 DouluoDalu.cs 里每一条 BindRule/BindLocal 用的都是新名（防漏改/防回归）。
    //
    // 条目数 = 185：DouluoDalu.cs 里 173 条 Bind 调用行，其中 3 条是循环族
    // （魂技键 9 + 食物快捷 3 + 箭矢快捷 3 = 15 键），展开后 (173 - 3) + 15 = 185 个唯一 (节, 键)。
    // 185 = 181（ee029d76 终态）+ 3（超限强吸溢出波 [魂环] 三个全新键）+ 1（C 波 S4/C3 [魂技] 伤害重定向：全新键无旧值可搬）。
    // 181 = 182（上上终态）− 1（器武魂留包波 F1：兽武魂放开武器，[调试]「停用兽武魂装备补丁」随附体禁装备补丁一并退场，老 cfg 里该键已无绑定，按既有孤儿清理（PruneOrphanedConfigEntries）下次启动一并剔出，玩家无需手改）。
    // 182 = 136（既有终态：cfg-zh 132 + [魂环] 显示风格 1 + M8-16 [等阶] 2 + M8-17 [魂环] 最大魂环数 1）
    //     + 32（M8 点数池波 [武魂成长]：池 5 + 兑换率 9 + 比例 18，全新键无旧值可搬）
    //     + 1（T-lang 界面语言开关：[界面]语言，全新节全新键）
    //     + 1（低环数腰位波：[魂环] 开魂悬浮中心高度，全新键无旧值可搬）
    //     + 3（M8 盾弹反分化波 [武魂成长]：弹反兑换率 / 比例·盾·弹反 / 无弹反底座格挡系数，全新键无旧值可搬）
    //     + 1（M8 固定减伤维波 [武魂成长]：减伤兑换率，全新键无旧值可搬）
    //     + 1（M8 真身飞行波 [按键]：飞行键，全新键无旧值可搬）
    //     + 1（词缀分档帽波 [词缀]：各档词缀帽，全新键无旧值可搬，BepInEx 首绑写出厂 6,6,6,6,6,7）。
    //     + 1（伤害范围可视化波 G8 [范围可视化]：自身增益光环显示，全新节全新键，BepInEx 首绑写出厂 false（默认关，2026-12-04 追加片 C 翻转））。
    //     + 1（伤害范围可视化波 G3 [范围可视化]：施法瞄准模式，同节第二键，BepInEx 首绑写出厂 true）。
    //     + 3（伤害范围可视化波 G2 [范围可视化]：范围余留秒数 / 范围余留并发上限 / 领域边界显示，
    //        同节新增三键，全本地视觉，BindLocal 绑定；出厂 1.8 / 8 / true 取自 Core RangeVfxBudgetRules）。
    //     + 1（机制补齐波批 1 M1-b [魂技] 年份质量：全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动，BepInEx 首绑写出厂 true）。
    //     + 1（C 波 S4/C3 [魂技] 伤害重定向：全新键，老 cfg 里不存在 ⇒ 同上，出厂 true）。
    //     + 1（单 C3 [魂技] 精调面板键：全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动，BepInEx 首绑写出厂 T）。
    //   最新实测（2026-12-07 单 C3 落地）= 191 条（上面逐项累加到 190，再 + 本次精调面板键）。
    //   2026-12-17 S17 实测 = 193 条（+1 单 C05/S8 [成长] Boss经验倍率，+1 S17 [怪物年份] 年份体型上限）；
    //   2026-12-17 S18 实测 = 201 条（+8：弩每次射击魂耗 + W10 七档各自的施法魂耗，全是全新键、都进已有节 [武魂武器]）。
    //   2026-12-17 S19 实测 = 203 条（+2：S19 ② [怪物年份] 精英生命倍率 / 精英伤害倍率，全新键、进已有节 [怪物年份]）。
    //   2026-12-17 旋转法阵 Slice 4a 实测 = 204 条（+1：[范围可视化] 领域法阵粒子，全新键、进已有节 [范围可视化]，节数仍 25）。
    //   2026-12-17 F13 伤害数字分色实测 = 205 条（+1：[战斗界面] 伤害数字分色，全新键、进已有节 [战斗界面]，节数仍 25）。
    //   2026-12-18 小地图年份显示实测 = 206 条（+1：[战斗界面] 小地图年份显示，全新键、进已有节 [战斗界面]，节数仍 25）。
    //   2026-12-19 前期升级经验折扣实测 = 208 条（+2：[成长] 前期等级阈值 / 前期经验倍率，全新键、进已有节 [成长]，节数仍 25）。
    //   2026-12-20 采集经验实测 = 212 条（+4：[成长] 砍树经验 / 采石经验 / 矿脉经验 / 采摘经验，全新键、进已有节 [成长]，节数仍 25）。
    //   W13 裤腿体力模板实测 = 213 条（+1：[武魂成长] 比例·甲·裤腿，全新键、进已有节 [武魂成长]，节数仍 25）。
    // 节数 25 = 22 + 1（[武魂成长]）+ 1（[界面]）+ 1（[范围可视化]）。
    // ⚠ 多片并行合入时（本波次：G8 +1 / G3 +1 / G2 +3 键，同批进 [范围可视化]）：上面的条目数与 Bind 行数
    //   一律以实测为准重算——`grep -c 'BindLocal(\|BindRule(' src/DouluoDalu.cs` 与
    //   `grep -c 'new ConfigLocalizationMapping(' src/Core/ConfigLocalizationRules.cs`，别照抄注释里的数字。
    //   注意：本注释块自身含上面那串 grep 示例字样，映射 grep 原始结果会比真实条数多 1（自计），核对时减掉本行。
    // 魂技键循环族默认仍 9 键（最大魂环数默认 9）；玩家调低后绑定行展开数减少但映射表保留 9 键身份。
    public static class ConfigLocalizationRules
    {
        // 快照键的分隔符：用不可能出现在节名/键名里的控制字符，避免 "A" + "B" 与 "AB" + "" 撞车
        public const char SnapshotSeparator = '\u0001';

        // 旧节名在 dev/regression.ps1 与玩家文档里仍会以「英文节名」出现（历史记录），但新代码只认这些中文节名
        private static readonly ConfigLocalizationMapping[] s_mappings =
        {
            // ---------- 常规（原 General）----------
            new ConfigLocalizationMapping("General", "Enabled", "常规", "总开关"),
            new ConfigLocalizationMapping("General", "BalanceDefaultsVersion", "常规", "默认值迁移版本"),

            // ---------- 成长（原 Leveling）----------
            new ConfigLocalizationMapping("Leveling", "MaxLevel", "成长", "魂力等级上限"),
            new ConfigLocalizationMapping("Leveling", "XpKillBase", "成长", "击杀基础经验"),
            new ConfigLocalizationMapping("Leveling", "XpPerLogYear", "成长", "击杀经验对数系数"),
            new ConfigLocalizationMapping("Leveling", "XpEliteMult", "成长", "精英经验倍率"),
            // C05/S8：全新键（老 cfg 里不存在）⇒ 旧侧只作规划身份登记，迁移判定恒为不动，BepInEx 首绑写出厂 3。
            new ConfigLocalizationMapping("Leveling", "XpBossMult", "成长", "Boss经验倍率"),
            new ConfigLocalizationMapping("Leveling", "XpCurveBase", "成长", "升级经验基数"),
            new ConfigLocalizationMapping("Leveling", "XpCurvePow", "成长", "升级经验指数"),
            // 前期升级经验折扣：全新键（老 cfg 里不存在）⇒ 旧侧只作规划身份登记，迁移判定恒为不动。
            new ConfigLocalizationMapping("Leveling", "XpEarlyLevelThreshold", "成长", "前期等级阈值"),
            new ConfigLocalizationMapping("Leveling", "XpEarlyMult", "成长", "前期经验倍率"),
            // 2026-12-20 采集也给斗罗等级经验：4 个全新键（老 cfg 里不存在）⇒ 旧侧只作规划身份登记，迁移判定恒为不动，进已有节 [成长]，节数仍 25。
            new ConfigLocalizationMapping("Leveling", "XpGatherTree", "成长", "砍树经验"),
            new ConfigLocalizationMapping("Leveling", "XpGatherStone", "成长", "采石经验"),
            new ConfigLocalizationMapping("Leveling", "XpGatherVein", "成长", "矿脉经验"),
            new ConfigLocalizationMapping("Leveling", "XpGatherPick", "成长", "采摘经验"),

            // ---------- 等阶（M8-16 新节：老 cfg 无旧键，旧侧仅作规划身份登记，迁移判定恒为不动）----------
            new ConfigLocalizationMapping("Rank", "Titles", "等阶", "各阶称号"),
            new ConfigLocalizationMapping("Rank", "Thresholds", "等阶", "各阶阈值"),

            // ---------- 魂力（原 Spirit）----------
            new ConfigLocalizationMapping("Spirit", "SpiritBase", "魂力", "基础上限"),
            new ConfigLocalizationMapping("Spirit", "SpiritPerLevel", "魂力", "每级上限"),
            new ConfigLocalizationMapping("Spirit", "SpiritRegen", "魂力", "每秒回复"),
            new ConfigLocalizationMapping("Spirit", "SpiritRegenPerLevel", "魂力", "每级回复加成"),
            new ConfigLocalizationMapping("Spirit", "SpiritRegenPerRing", "魂力", "每环回复加成"),

            // ---------- 战斗界面（原 HUD：主 HUD 布局）----------
            new ConfigLocalizationMapping("HUD", "Show", "战斗界面", "显示等级HUD"),
            new ConfigLocalizationMapping("HUD", "SpiritBarBottom", "战斗界面", "魂力条底距"),
            new ConfigLocalizationMapping("HUD", "Scale", "战斗界面", "整体缩放"),
            new ConfigLocalizationMapping("HUD", "OffsetX", "战斗界面", "水平偏移"),
            new ConfigLocalizationMapping("HUD", "OffsetY", "战斗界面", "垂直偏移"),
            new ConfigLocalizationMapping("HUD", "SpiritBarAlwaysShow", "战斗界面", "魂力条常驻"),
            // F13 伤害数字分色：全新键（老 cfg 里不存在）⇒ 旧侧只作规划身份登记，迁移判定恒为不动。
            new ConfigLocalizationMapping("HUD", "DamageNumberColor", "战斗界面", "伤害数字分色"),
            // 小地图年份显示（2026-12-18）：全新键（老 cfg 里不存在）⇒ 旧侧只作规划身份登记，迁移判定恒为不动；进已有节 [战斗界面]，节数仍 25。
            new ConfigLocalizationMapping("HUD", "BiomeYearHud", "战斗界面", "小地图年份显示"),

            // ---------- 面板界面（原 UI：属性面板/预览面板）----------
            new ConfigLocalizationMapping("UI", "ShowCharSheet", "面板界面", "显示魂师面板"),
            new ConfigLocalizationMapping("UI", "HideHudInInventory", "面板界面", "背包内隐藏HUD"),
            new ConfigLocalizationMapping("UI", "AnimBrowserKey", "面板界面", "动作预览热键"),
            new ConfigLocalizationMapping("UI", "AnimBrowserScale", "面板界面", "动作预览缩放"),
            new ConfigLocalizationMapping("UI", "SoundBrowserKey", "面板界面", "声音预览热键"),
            new ConfigLocalizationMapping("UI", "SoundBrowserScale", "面板界面", "声音预览缩放"),

            // ---------- 魂环（原 Rings）----------
            new ConfigLocalizationMapping("Rings", "Caps", "魂环", "各槽吸收上限"),
            // 新增键（M8-17）：老 cfg 不存在 [Rings] MaxRings → 迁移判定第一分支为假（旧键无值）→ 不搬不动，BepInEx 写缺省 9。
            new ConfigLocalizationMapping("Rings", "MaxRings", "魂环", "最大魂环数"),
            new ConfigLocalizationMapping("Rings", "PhysiqueBonus", "魂环", "体质魂环加成"),
            // 超限强吸溢出波（本单）：三个全新键，老 cfg 里从未存在 [Rings] OverflowSpiritRate / OverflowRatioCap /
            // OverflowSpiritTotalCap（旧侧仅作身份登记，迁移判定恒为不动），BepInEx 启动时自动写缺省 60 / 1 / 180。
            new ConfigLocalizationMapping("Rings", "OverflowSpiritRate", "魂环", "溢出年份魂力换算"),
            new ConfigLocalizationMapping("Rings", "OverflowRatioCap", "魂环", "溢出比例封顶"),
            new ConfigLocalizationMapping("Rings", "OverflowSpiritTotalCap", "魂环", "溢出魂力合计封顶"),
            new ConfigLocalizationMapping("Rings", "OrbitHoldSeconds", "魂环", "悬浮秒数"),
            // 低环数腰位波（1~3 环开魂悬浮锥顶改为腰位对称分层）：全新键，老 cfg 里不存在（旧侧仅作身份登记，迁移判定恒为不动），
            // 照 M8-17「最大魂环数」/「显示风格」/ M8 点数池波 [武魂成长] 的占位旧键先例。
            new ConfigLocalizationMapping("Rings", "OrbitFloatCenter", "魂环", "开魂悬浮中心高度"),
            // 新增键（本单）：从未存在过的英文键名给一个从未用过的占位旧键，只为让「映射表覆盖全部 Bind」这把锁依然闭合；
            // 老 cfg 里不存在 [Rings] VisualStyle → 迁移判定第一分支为假（旧键无值）→ 不搬不动，BepInEx 自动写缺省「新版」。
            new ConfigLocalizationMapping("Rings", "VisualStyle", "魂环", "显示风格"),
            new ConfigLocalizationMapping("Rings", "EliteChance", "魂环", "精英怪概率"),
            new ConfigLocalizationMapping("Rings", "ShowLabels", "魂环", "头顶年份标签"),
            new ConfigLocalizationMapping("Rings", "HudScale", "魂环", "血条缩放"),
            new ConfigLocalizationMapping("Rings", "HudBarWidth", "魂环", "血条加宽"),
            new ConfigLocalizationMapping("Rings", "HudNameLift", "魂环", "名字上移像素"),
            new ConfigLocalizationMapping("Rings", "HudIconLift", "魂环", "图标上移像素"),
            new ConfigLocalizationMapping("Rings", "LootProtectSeconds", "魂环", "掉落保护秒数"),
            new ConfigLocalizationMapping("Rings", "RingDespawnSeconds", "魂环", "魂环消散秒数"),

            // ---------- 词缀（原 Affixes）----------
            new ConfigLocalizationMapping("Affixes", "MaxAffixes", "词缀", "最大词缀数"),
            new ConfigLocalizationMapping("Affixes", "ResistCap", "词缀", "单系抗性上限"),
            new ConfigLocalizationMapping("Affixes", "CountsByTier", "词缀", "各档词缀数量"),
            new ConfigLocalizationMapping("Affixes", "EliteBonus", "词缀", "精英额外词缀"),
            // 词缀分档帽波（year2/affix-tiercap）：档帽键为全新键，老 cfg 里不存在 [Affixes] CapsByTier
            // → 迁移判定第一分支为假（旧键无值）→ 不搬不动，BepInEx 自动写缺省 6,6,6,6,6,7。
            // 旧侧占位名只为让「映射表覆盖全部 Bind」两把源码锁（正向/反向）依然闭合。
            new ConfigLocalizationMapping("Affixes", "CapsByTier", "词缀", "各档词缀帽"),

            // ---------- 武魂武器（原 SoulWeapon）----------
            new ConfigLocalizationMapping("SoulWeapon", "CrossbowIntervalLow", "武魂武器", "弩低级射击间隔"),
            new ConfigLocalizationMapping("SoulWeapon", "CrossbowIntervalHigh", "武魂武器", "弩满级射击间隔"),
            new ConfigLocalizationMapping("SoulWeapon", "CrossbowSingleClick", "武魂武器", "弩需单击射击"),
            new ConfigLocalizationMapping("SoulWeapon", "BowDrawFactor", "武魂武器", "拉弓时间系数"),
            new ConfigLocalizationMapping("SoulWeapon", "BowHastePerRing", "武魂武器", "每环射速加成"),
            new ConfigLocalizationMapping("SoulWeapon", "BowHastePerLevel", "武魂武器", "每级射速加成"),
            new ConfigLocalizationMapping("SoulWeapon", "BowSpiritCost", "武魂武器", "每次射击魂耗"),
            // S18（2026-12-17 尘拍板 B07）：弩魂耗从弓拆出（新键）+ 法杖 W10 七档各一个独立魂耗键，共 8 个全新键。
            // 老 cfg 里不存在 [SoulWeapon] 这些旧键 ⇒ 迁移判定第一分支为假（不搬不动），BepInEx 首绑写出厂值；
            // 同节 [武魂武器] 新增 ⇒ 节数仍 25。旧侧给从未用过的占位名，只为让「映射表覆盖全部 Bind」两把源码锁闭合。
            new ConfigLocalizationMapping("SoulWeapon", "CrossbowSpiritCost", "武魂武器", "弩每次射击魂耗"),
            new ConfigLocalizationMapping("SoulWeapon", "StaffFireballSpiritCost", "武魂武器", "火球杖施法魂耗"),
            new ConfigLocalizationMapping("SoulWeapon", "StaffIceShardsSpiritCost", "武魂武器", "冰锥杖施法魂耗"),
            new ConfigLocalizationMapping("SoulWeapon", "StaffLightningSpiritCost", "武魂武器", "雷电杖施法魂耗"),
            new ConfigLocalizationMapping("SoulWeapon", "StaffClusterbombSpiritCost", "武魂武器", "集束杖施法魂耗"),
            new ConfigLocalizationMapping("SoulWeapon", "StaffFrostOrbsSpiritCost", "武魂武器", "霜球杖施法魂耗"),
            new ConfigLocalizationMapping("SoulWeapon", "StaffThunderBloodSpiritCost", "武魂武器", "雷血杖施法魂耗"),
            new ConfigLocalizationMapping("SoulWeapon", "StaffSpiritCallerSpiritCost", "武魂武器", "唤灵杖施法魂耗"),
            new ConfigLocalizationMapping("SoulWeapon", "DmgBase", "武魂武器", "基础伤害"),
            new ConfigLocalizationMapping("SoulWeapon", "DmgPerLevel", "武魂武器", "每级伤害"),
            new ConfigLocalizationMapping("SoulWeapon", "DmgPerRing", "武魂武器", "每环伤害"),
            new ConfigLocalizationMapping("SoulWeapon", "DmgPerMastery", "武魂武器", "每点契合度伤害"),
            new ConfigLocalizationMapping("SoulWeapon", "ArmorBase", "武魂武器", "护甲基础值"),
            new ConfigLocalizationMapping("SoulWeapon", "ArmorPerLevel", "武魂武器", "每级护甲"),
            new ConfigLocalizationMapping("SoulWeapon", "ArmorPerRing", "武魂武器", "每环护甲"),
            new ConfigLocalizationMapping("SoulWeapon", "W16BuildWoodStoneScale", "武魂武器", "天工锤省材系数"),
            new ConfigLocalizationMapping("SoulWeapon", "W16BuildBuffSeconds", "武魂武器", "天工锤省材秒数"),
            // D 波 · S1（共享骨架）：制作工坊四键全是全新键，老 cfg 里不存在 ⇒ 迁移判定第一分支为假
            //（不搬不动，BepInEx 自动写缺省）。旧侧给从未用过的占位名，只为让「映射表覆盖全部 Bind」两把源码锁闭合。
            new ConfigLocalizationMapping("SoulWeapon", "CraftMasterSwitch", "武魂武器", "天工锤制作总开关"),
            new ConfigLocalizationMapping("SoulWeapon", "CraftUpgradeBonus", "武魂武器", "天工锤升级上限"),
            new ConfigLocalizationMapping("SoulWeapon", "CraftDurabilityMultiplier", "武魂武器", "天工锤耐久倍率"),
            new ConfigLocalizationMapping("SoulWeapon", "CraftCostScale", "武魂武器", "天工锤制作省材系数"),

            // ---------- 魂骨（原 SoulBone）----------
            new ConfigLocalizationMapping("SoulBone", "UnequipLockSeconds", "魂骨", "剥离重装锁秒数"),
            new ConfigLocalizationMapping("SoulBone", "OverweightSeconds", "魂骨", "剥离后超重秒数"),
            new ConfigLocalizationMapping("SoulBone", "HpBasePerSlot", "魂骨", "每部位基础生命"),
            new ConfigLocalizationMapping("SoulBone", "DmgBasePerSlot", "魂骨", "每部位基础伤害"),
            new ConfigLocalizationMapping("SoulBone", "HpPerYear", "魂骨", "每年生命加成"),
            new ConfigLocalizationMapping("SoulBone", "DmgPerYear", "魂骨", "每年伤害加成"),
            new ConfigLocalizationMapping("SoulBone", "DropRate10k", "魂骨", "万年掉落率"),
            // 怪物年份二期 issue 03（魂骨三段掉率）：旧 [SoulBone] DropMinYear / DropRate9k 两键随 9 千档退役整体删除，
            // 表中行同删——行还在就会让「每个映射目标都被宿主绑定」这把锁指向已不存在的键。
            // 新增两键从未有过英文身份：给一个从未用过的占位旧键，只为让「映射表覆盖全部 Bind」两把源码锁依然闭合
            //（照 M8-17「最大魂环数」/「显示风格」/ M8 点数池波 [武魂成长] 先例）；老 cfg 里不存在
            // [SoulBoneDrop] → 迁移判定第一分支为假 → 不搬不动，BepInEx 自动写缺省值（1.0 / 0.10）。
            new ConfigLocalizationMapping("SoulBoneDrop", "Rate100k", "魂骨", "十万年掉落率"),
            new ConfigLocalizationMapping("SoulBoneDrop", "RateBeastKing", "魂骨", "魂兽王掉落率"),

            // ---------- 魂技（原 Skills）----------
            new ConfigLocalizationMapping("Skills", "YearMulStepPct", "魂技", "年限倍率步长"),
            new ConfigLocalizationMapping("Skills", "YearMulMaxPct", "魂技", "年限倍率上限"),
            // M1-b 年份质量总开关：全新键（老 cfg 里不存在 [Skills] QualityYear）⇒ 迁移判定第一分支为假
            // ⇒ 不搬不动，BepInEx 首绑写出厂 true（照 [范围可视化] 占位先例）。
            new ConfigLocalizationMapping("Skills", "QualityYear", "魂技", "年份质量"),
            // C 波 S4（C3）伤害重定向总开关：全新键（老 cfg 里不存在 [Skills] DamageRedirect）⇒ 迁移判定第一分支
            // 为假 ⇒ 不搬不动，BepInEx 首绑写出厂 true（照上面 QualityYear 同款先例）。
            new ConfigLocalizationMapping("Skills", "DamageRedirect", "魂技", "伤害重定向"),
            new ConfigLocalizationMapping("Skills", "PassiveDiminish", "魂技", "词缀被动衰减"),
            new ConfigLocalizationMapping("Skills", "PassiveValueScale", "魂技", "被动数值总倍率"),
            new ConfigLocalizationMapping("Skills", "PassiveTypeDiminish", "魂技", "多类型被动衰减"),
            new ConfigLocalizationMapping("Skills", "ElementBonusPct", "魂技", "元素附加伤害"),
            new ConfigLocalizationMapping("Skills", "PersistCooldowns", "魂技", "冷却跨世界保留"),
            // C 波 · S6（C6）：全新键（老 cfg 里不存在 [Skills] FootPlatformVfx）⇒ 迁移判定第一分支为假
            // ⇒ 不搬不动，BepInEx 首绑写出厂 true（照「年份质量」先例）。
            new ConfigLocalizationMapping("Skills", "FootPlatformVfx", "魂技", "脚下平台小环"),
            // 单 C3 精调面板热键：全新键（老 cfg 里不存在 [Skills] TunePanelKey）⇒ 迁移判定恒为不动，
            // BepInEx 首绑写出厂 T（2026-12-07，与面板同一波落地）。
            new ConfigLocalizationMapping("Skills", "TunePanelKey", "魂技", "精调面板键"),

            // ---------- 武魂（原 Soul）----------
            new ConfigLocalizationMapping("Soul", "TrueBodySpirit", "武魂", "真身魂兽虚影"),
            new ConfigLocalizationMapping("Soul", "BeastFormSeconds", "武魂", "附体持续秒数"),
            new ConfigLocalizationMapping("Soul", "BeastFormCooldown", "武魂", "附体收放冷却"),
            new ConfigLocalizationMapping("Soul", "TrueBodySeconds", "武魂", "真身持续秒数"),
            new ConfigLocalizationMapping("Soul", "TrueBodyCooldownSeconds", "武魂", "真身冷却秒数"),

            // ---------- 武魂成长（M8 点数池波，全新节；原占位节 SoulGrowth 从未用过，与旧节名无冲突）----------
            // 全新键无旧值可搬：老 cfg 里不存在 [SoulGrowth] → 迁移判定第一分支为假 → 不搬不动，BepInEx 写缺省值。
            // 占位旧键仅为了让「映射表覆盖全部 Bind」两把源码锁（正向/反向）依然闭合，照 M8-17「最大魂环数」与
            // 「显示风格」的先例；节名选 SoulGrowth 是因为它从未在任何历史 cfg 版本中出现过。
            new ConfigLocalizationMapping("SoulGrowth", "WeaponBase", "武魂成长", "器武魂基础点数"),
            new ConfigLocalizationMapping("SoulGrowth", "BeastBase", "武魂成长", "兽基础点数"),
            new ConfigLocalizationMapping("SoulGrowth", "BossBase", "武魂成长", "Boss基础点数"),
            new ConfigLocalizationMapping("SoulGrowth", "LargeBeastExtra", "武魂成长", "大型兽额外点数"),
            new ConfigLocalizationMapping("SoulGrowth", "GrowthPerLevel", "武魂成长", "每级成长率"),
            new ConfigLocalizationMapping("SoulGrowth", "HpPerPoint", "武魂成长", "生命兑换率"),
            new ConfigLocalizationMapping("SoulGrowth", "StaminaPerPoint", "武魂成长", "体力兑换率"),
            new ConfigLocalizationMapping("SoulGrowth", "SpiritPerPoint", "武魂成长", "魂力兑换率"),
            new ConfigLocalizationMapping("SoulGrowth", "ArmorPerPoint", "武魂成长", "护甲兑换率"),
            new ConfigLocalizationMapping("SoulGrowth", "DamagePerPoint", "武魂成长", "伤害兑换率"),
            new ConfigLocalizationMapping("SoulGrowth", "BlockPerPoint", "武魂成长", "格挡兑换率"),
            new ConfigLocalizationMapping("SoulGrowth", "StaminaRegenPerPoint", "武魂成长", "体力回复兑换率"),
            new ConfigLocalizationMapping("SoulGrowth", "SpiritRegenPerPoint", "武魂成长", "魂力回复兑换率"),
            new ConfigLocalizationMapping("SoulGrowth", "HpRegenPerPoint", "武魂成长", "生命回复兑换率"),
            // M8 盾弹反分化波（m8-shieldparry）：3 个全新键，同上无旧值可搬。
            new ConfigLocalizationMapping("SoulGrowth", "ParryPerPoint", "武魂成长", "弹反兑换率"),
            // m8-flatmitigation：固定减伤兑换率（全新键，老 cfg 里不存在 ⇒ 自动落默认 2）
            new ConfigLocalizationMapping("SoulGrowth", "DamageReductionPerPoint", "武魂成长", "减伤兑换率"),
            new ConfigLocalizationMapping("SoulGrowth", "NoParryBlockMultiplier", "武魂成长", "无弹反底座格挡系数"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioMelee", "武魂成长", "比例·近战"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioBow", "武魂成长", "比例·弓弩"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioStaff", "武魂成长", "比例·法杖"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioArmor", "武魂成长", "比例·甲"),
            // W13 裤腿专用模板（生命维→体力维）的独立比例键：全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动，BepInEx 落默认 5:3:1:1。
            new ConfigLocalizationMapping("SoulGrowth", "RatioArmorLegs", "武魂成长", "比例·甲·裤腿"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioShield", "武魂成长", "比例·盾"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioShieldParry", "武魂成长", "比例·盾·弹反"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioSupport", "武魂成长", "比例·辅助"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioBeastAgile", "武魂成长", "比例·兽敏攻"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioBeastTank", "武魂成长", "比例·兽坦克"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioBeastCaster", "武魂成长", "比例·兽法伤"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioBeastVenom", "武魂成长", "比例·兽毒虫"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioBeastFlyer", "武魂成长", "比例·兽飞行"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioBeastMobile", "武魂成长", "比例·兽机动"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioBeastFrostDragon", "武魂成长", "比例·B05霜龙"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioBeastGjall", "武魂成长", "比例·B20壁虱后"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioBossAgile", "武魂成长", "比例·Boss敏攻"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioBossTank", "武魂成长", "比例·Boss坦克"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioBossFlyer", "武魂成长", "比例·Boss飞行"),
            new ConfigLocalizationMapping("SoulGrowth", "RatioBossCaster", "武魂成长", "比例·Boss法伤"),

            // ---------- 武魂洗练（原 Awaken）----------
            new ConfigLocalizationMapping("Awaken", "AllowRerollAfterRing", "武魂洗练", "吸环后允许洗练"),

            // ---------- 增益效果（原 Buffs）----------
            new ConfigLocalizationMapping("Buffs", "Enabled", "增益效果", "自定义增益开关"),
            new ConfigLocalizationMapping("Buffs", "CritCapPct", "增益效果", "暴击率上限"),
            new ConfigLocalizationMapping("Buffs", "AttackSpeedCapPct", "增益效果", "攻速上限"),
            new ConfigLocalizationMapping("Buffs", "ShieldMaxPct", "增益效果", "护盾上限占比"),

            // ---------- 契合度（原 Mastery）----------
            new ConfigLocalizationMapping("Mastery", "PerHit", "契合度", "每次命中"),
            new ConfigLocalizationMapping("Mastery", "PerKill", "契合度", "每次击杀"),

            // ---------- 演出（原 Presentation）----------
            new ConfigLocalizationMapping("Presentation", "TuningAdminOnly", "演出", "精调面板限管理员"),

            // ---------- 魂技工坊（原 Forge）----------
            new ConfigLocalizationMapping("Forge", "TrialCastVisible", "魂技工坊", "显示试放按钮"),

            // ---------- 怪物年份（原 Years）----------
            new ConfigLocalizationMapping("Years", "Skew", "怪物年份", "年份随机偏向"),
            new ConfigLocalizationMapping("Years", "Meadows", "怪物年份", "青青草原"),
            new ConfigLocalizationMapping("Years", "BlackForest", "怪物年份", "黑森林"),
            new ConfigLocalizationMapping("Years", "Swamp", "怪物年份", "沼泽"),
            new ConfigLocalizationMapping("Years", "Mountain", "怪物年份", "高山"),
            new ConfigLocalizationMapping("Years", "Plains", "怪物年份", "平原"),
            new ConfigLocalizationMapping("Years", "Mistlands", "怪物年份", "迷雾之地"),
            new ConfigLocalizationMapping("Years", "AshLands", "怪物年份", "灰烬之地"),
            new ConfigLocalizationMapping("Years", "DeepNorth", "怪物年份", "极北之地"),
            new ConfigLocalizationMapping("Years", "Ocean", "怪物年份", "海洋"),
            new ConfigLocalizationMapping("Years", "HpLogFactor", "怪物年份", "生命对数系数"),
            new ConfigLocalizationMapping("Years", "DmgLogFactor", "怪物年份", "伤害对数系数"),
            // S17 ③：全新键「怪物年份.年份体型上限」（老 cfg 里不存在 ⇒ 迁移判定恒为不动，BepInEx 首绑写出厂 1.25）。
            new ConfigLocalizationMapping("Years", "YearScaleMax", "怪物年份", "年份体型上限"),
            // S19 ②：全新键「精英生命倍率 / 精英伤害倍率」（老 cfg 里不存在 ⇒ 迁移判定恒为不动，BepInEx 首绑写出厂 1.5 / 1.3）。
            new ConfigLocalizationMapping("Years", "EliteHpMult", "怪物年份", "精英生命倍率"),
            new ConfigLocalizationMapping("Years", "EliteDmgMult", "怪物年份", "精英伤害倍率"),

            // ---------- 联机（原 Coop）----------
            new ConfigLocalizationMapping("Coop", "SharedXpRadius", "联机", "经验共享半径"),

            // ---------- 按键（原 Controls）----------
            new ConfigLocalizationMapping("Controls", "SkillSlot1", "按键", "魂技键1"),
            new ConfigLocalizationMapping("Controls", "SkillSlot2", "按键", "魂技键2"),
            new ConfigLocalizationMapping("Controls", "SkillSlot3", "按键", "魂技键3"),
            new ConfigLocalizationMapping("Controls", "SkillSlot4", "按键", "魂技键4"),
            new ConfigLocalizationMapping("Controls", "SkillSlot5", "按键", "魂技键5"),
            new ConfigLocalizationMapping("Controls", "SkillSlot6", "按键", "魂技键6"),
            new ConfigLocalizationMapping("Controls", "SkillSlot7", "按键", "魂技键7"),
            new ConfigLocalizationMapping("Controls", "SkillSlot8", "按键", "魂技键8"),
            new ConfigLocalizationMapping("Controls", "SkillSlot9", "按键", "魂技键9"),
            new ConfigLocalizationMapping("Controls", "SoulActivateKey", "按键", "开启武魂键"),
            new ConfigLocalizationMapping("Controls", "AbsorbKey", "按键", "吸收魂环键"),
            new ConfigLocalizationMapping("Controls", "AbandonLootKey", "按键", "放弃归属键"),
            // M8 真身飞行波片（m8-truebodyflight）：飞行键为全新键，老 cfg 里不存在 [Controls] FlightKey
            // → 迁移判定第一分支为假（旧键无值）→ 不搬不动，BepInEx 自动写缺省 Y。
            // 旧侧占位名只为让「映射表覆盖全部 Bind」两把源码锁（正向/反向）依然闭合。
            new ConfigLocalizationMapping("Controls", "FlightKey", "按键", "飞行键"),
            new ConfigLocalizationMapping("Controls", "FoodQuick1", "按键", "食物快捷1"),
            new ConfigLocalizationMapping("Controls", "FoodQuick2", "按键", "食物快捷2"),
            new ConfigLocalizationMapping("Controls", "FoodQuick3", "按键", "食物快捷3"),
            new ConfigLocalizationMapping("Controls", "ArrowQuick1", "按键", "箭矢快捷1"),
            new ConfigLocalizationMapping("Controls", "ArrowQuick2", "按键", "箭矢快捷2"),
            new ConfigLocalizationMapping("Controls", "ArrowQuick3", "按键", "箭矢快捷3"),

            // ---------- 虚影视觉（原 Visual）----------
            new ConfigLocalizationMapping("Visual", "SpiritPhantomMode", "虚影视觉", "拟态模式"),
            new ConfigLocalizationMapping("Visual", "PhantomHoldSeconds", "虚影视觉", "虚影驻留秒数"),
            new ConfigLocalizationMapping("Visual", "PhantomVolume", "虚影视觉", "虚影音量"),
            new ConfigLocalizationMapping("Visual", "PhantomSoundThrottleSeconds", "虚影视觉", "叫声间隔秒数"),
            new ConfigLocalizationMapping("Visual", "PhantomAlpha", "虚影视觉", "虚影透明度"),
            new ConfigLocalizationMapping("Visual", "PhantomMaterialOverride", "虚影视觉", "材质覆盖开关"),
            new ConfigLocalizationMapping("Visual", "PhantomForceFallbackShader", "虚影视觉", "强制备胎着色器"),
            new ConfigLocalizationMapping("Visual", "SmallBeastPlayerFactor", "虚影视觉", "小型兽放大系数"),
            new ConfigLocalizationMapping("Visual", "PhantomRingFloatHeight", "虚影视觉", "魂环浮起高度"),
            new ConfigLocalizationMapping("Visual", "PhantomRingFloatRadius", "虚影视觉", "魂环浮起半径"),
            new ConfigLocalizationMapping("Visual", "PhantomRingFloatHoldSeconds", "虚影视觉", "魂环浮起驻留"),
            new ConfigLocalizationMapping("Visual", "PhantomRingGlowPulse", "虚影视觉", "魂环浮起脉冲"),

            // ---------- 调试（原 Debug）----------
            new ConfigLocalizationMapping("Debug", "RunSelfTest", "调试", "启动自检"),
            new ConfigLocalizationMapping("Debug", "HudForceShow", "调试", "强制显示血条"),

            // ---------- 界面（T-lang 界面语言开关，全新节）----------
            // 全新键无旧值可搬：老 cfg 里不存在 [UiLanguage] → 迁移判定第一分支为假 → 不搬不动，BepInEx 写缺省 auto。
            // 旧侧用从未在历史 cfg 版本出现过的占位节名 UiLanguage，只为让「映射表覆盖全部 Bind」两把源码锁
            // 依然闭合（照 M8-17「最大魂环数」/ 点数池波 [武魂成长] 的 SoulGrowth 占位先例）。
            new ConfigLocalizationMapping("UiLanguage", "Language", "界面", "语言"),

            // ---------- 范围可视化（伤害范围可视化波 G8 开节，G3 同节第二键，G2 同节再 +3 键）----------
            // 全新键无旧值可搬：老 cfg 里不存在 [RangeVfx] BuffHaloShow → 迁移判定第一分支为假 → 不搬不动，
            // BepInEx 首绑写出厂值：光环键为 false（2026-12-04 追加片 C 翻默认关），G3 瞄准模式仍为 true。
            // 「映射表覆盖全部 Bind」两把源码锁依然闭合（照 [界面]语言 / [词缀]各档词缀帽 的占位先例）。
            new ConfigLocalizationMapping("RangeVfx", "BuffHaloShow", "范围可视化", "自身增益光环显示"),
            // G3 施法瞄准模式：同为全新键，老 cfg 里不存在 [RangeVfx] AimCastMode → 不搬不动，BepInEx 首绑写出厂 true。
            // 旧侧同样用占位节名 RangeVfx（照 [UiLanguage] / [SoulGrowth] 占位先例），与 G8 共用 [范围可视化] 节。
            new ConfigLocalizationMapping("RangeVfx", "AimCastMode", "范围可视化", "施法瞄准模式"),
            // G2（伤害范围可视化波）：同节的 3 个本地视觉键。旧侧同样用占位节名 RangeVfx（从未在历史 cfg 出现 ⇒
            // 迁移判定第一分支恒假 ⇒ 不搬不动，BepInEx 首绑写出厂值）。节名/键名在宿主 DouluoDalu.cs 里是
            // **字面量**（本表与宿主绑定由 ConfigLocalizationRulesTests 的两把双向闭合锁互审）。
            new ConfigLocalizationMapping("RangeVfx", "LingerSeconds", "范围可视化", "范围余留秒数"),
            new ConfigLocalizationMapping("RangeVfx", "LingerMaxConcurrent", "范围可视化", "范围余留并发上限"),
            new ConfigLocalizationMapping("RangeVfx", "BoundaryVisible", "范围可视化", "领域边界显示"),
            // 旋转法阵粒子开关（Slice 4a）：全新键，老 cfg 里不存在 [RangeVfx] ZoneCircleParticles → 不搬不动，
            // BepInEx 首绑写出厂 true（取自 Core RangeVfxBudgetRules.DefaultParticlesEnabled），进已有节 [范围可视化]。
            new ConfigLocalizationMapping("RangeVfx", "ZoneCircleParticles", "范围可视化", "领域法阵粒子"),
        };

        // 映射总条数（宿主日志与测试对账用）
        public static int Count => s_mappings.Length;

        public static IReadOnlyList<ConfigLocalizationMapping> Mappings { get; } =
            new ReadOnlyCollection<ConfigLocalizationMapping>(s_mappings);

        // 快照字典的键：节名 + 分隔符 + 键名
        public static string SnapshotKey(string section, string key)
        {
            return (section ?? string.Empty) + SnapshotSeparator + (key ?? string.Empty);
        }

        // 按旧键反查「新节名.新键名」全名（NewFullKey）。供宿主诊断/审计把旧身份翻成新身份，
        // 避免在别处硬编码中文节名/键名（改名会静默漏判假阴性）。找不到返回 null。
        public static string NewFullKeyOf(string oldSection, string oldKey)
        {
            for (int i = 0; i < s_mappings.Length; i++)
            {
                ConfigLocalizationMapping mapping = s_mappings[i];
                if (mapping.OldSection == oldSection && mapping.OldKey == oldKey) return mapping.NewFullKey;
            }
            return null;
        }

        // 迁移判定（四分支，纯函数）：
        //   旧有新无 → MoveValue（把旧值搬到新键）
        //   新旧都有 → PreferNewAndDropOld（玩家已经在新键上改过值，新值优先，旧键清掉）
        //   只新/都无 → None（新键交给 BepInEx 写代码默认值）
        public static ConfigKeyMigrateAction Decide(bool oldKeyPresent, bool newKeyPresent)
        {
            if (!oldKeyPresent) return ConfigKeyMigrateAction.None;
            return newKeyPresent ? ConfigKeyMigrateAction.PreferNewAndDropOld : ConfigKeyMigrateAction.MoveValue;
        }

        // 旧 cfg 文本解析：逐行读成「节 + 键 → 原始值字符串」。只做 BepInEx INI 的最小必要语法
        // （[节] 行、key = value 行、# / ; 注释行、空行），值保留原文（不 trim 内部空格、不做类型转换），
        // 搬值时由宿主交给 ConfigEntryBase.SetSerializedValue 反序列化，因此 float/bool/键位/字符串一视同仁。
        // 同一键重复出现时后者覆盖前者（与 BepInEx 读文件的行为一致）。
        public static Dictionary<string, string> ParseRawValues(IEnumerable<string> lines)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (lines == null) return result;

            string section = string.Empty;
            foreach (string rawLine in lines)
            {
                if (rawLine == null) continue;
                string line = rawLine.Trim();
                if (line.Length == 0) continue;
                if (line[0] == '#' || line[0] == ';') continue;

                // 节头必须以 ']' 收尾才算节（与 BepInEx 的 INI 解析对齐）：
                // "[Soul] junk" 这种尾随文本行 BepInEx 不认作节，而是把它当普通行解析（无 '=' 则整行丢弃）。
                // 若这里只取第一个 ']' 就提前认节，后面的键会被错挂到该节上，旧值搬家就会搬错对象。
                if (line[0] == '[' && line[line.Length - 1] == ']')
                {
                    section = line.Substring(1, line.Length - 2).Trim();
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                if (key.Length == 0) continue;
                string value = line.Substring(eq + 1).Trim();
                result[SnapshotKey(section, key)] = value;
            }
            return result;
        }
    }

    // 单个键的迁移动作
    public enum ConfigKeyMigrateAction
    {
        // 不动：文件里没有旧键（只有新键或两者都没有）
        None = 0,

        // 把旧键的值搬到新键，然后清掉旧键
        MoveValue = 1,

        // 新旧键都在文件里：新值优先，仅清掉旧键
        PreferNewAndDropOld = 2,
    }

    // 一条「旧节名/旧键名 → 新中文节名/新中文键名」映射
    public sealed class ConfigLocalizationMapping
    {
        public ConfigLocalizationMapping(string oldSection, string oldKey, string newSection, string newKey)
        {
            OldSection = oldSection ?? string.Empty;
            OldKey = oldKey ?? string.Empty;
            NewSection = newSection ?? string.Empty;
            NewKey = newKey ?? string.Empty;
        }

        public string OldSection { get; }

        public string OldKey { get; }

        public string NewSection { get; }

        public string NewKey { get; }

        public string OldFullKey => OldSection + "." + OldKey;

        public string NewFullKey => NewSection + "." + NewKey;
    }
}
