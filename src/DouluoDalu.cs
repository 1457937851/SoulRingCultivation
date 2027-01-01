using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    [BepInPlugin(Guid, "魂环修炼", Version)]
    [BepInDependency("com.jotunn.jotunn")]
    public class DouluoPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.douluodalu.valheim";
        public const string Version = BuildInfo.Version;

        public static DouluoPlugin Instance;
        public static ManualLogSource Log;

        // N1 读失败哨兵：旧 cfg 快照不可信（读失败或迁移中途抛异常）时置真。
        // 真 = 本次会话任何配置落盘都会把「新键默认值 + 旧英文键玩家值」混合写盘，
        //     下次启动判成「新旧都有 → 新值优先」而灭光玩家旧值，故整个会话禁止落盘。
        public static bool ConfigMigrationFailed;

        public static ConfigEntry<bool> CfgEnabled;
        // 一次性默认值迁移版本（内部记账，不是玩法数值）：0/1/2/3 = 老 cfg 尚未评估最新项，
        // 4 = 已按 M2 + 怪物年份二期波 A 评估过；5 = 已含「词缀扩 6 档」（档位串 6 段 + 总数帽 7，2026-12-03）；
        // 6 = 已含「降回复方案 B」（魂力每级回复 0.015 / 每环回复 0.04，2026-12-07）；
        // 7 = 已含「武魂真身默认时长 25 -> 300 秒」（需求 truebody-v1 §B1/E6，2026-12-07）；
        // 8 = 已含「食物/箭矢快捷默认键 F1~F6 -> Alt+1~6」（2026-12-16 尘直接要求）；
        // 9 = 已含 S17 生态批（精英怪概率 0.08->0.01 / 年份随机偏向 2.2->3.0）；
        // 10 = 已含 S19 生态二批（八大生态普通档下限重构）；
        // 11 = 已含魂力回速①（每级回复加成 0.015 -> 0.005，2026-12-17 尘批准 · F9）
        public static ConfigEntry<int> CfgBalanceDefaultsVersion;
        public static ConfigEntry<int> CfgMaxLevel;
        // M8-16 等阶称号（房主同步）：绑定默认值由 Core 出厂表拼接派生，杜绝默认值与 Core 常量两处各写
        public static ConfigEntry<string> CfgRankTitles;
        public static ConfigEntry<string> CfgRankThresholds;
        public static ConfigEntry<float> CfgXpBase;
        public static ConfigEntry<float> CfgXpPerLogYear;
        public static ConfigEntry<float> CfgXpEliteMult;
        public static ConfigEntry<float> CfgBossXpMult;
        public static ConfigEntry<float> CfgXpCurveBase;
        public static ConfigEntry<float> CfgXpCurvePow;
        public static ConfigEntry<int> CfgXpEarlyLevelThreshold;
        public static ConfigEntry<float> CfgXpEarlyMult;
        // 2026-12-20 采集也给斗罗等级经验（BindRule 房主规则锁，[成长] 节；默认值取 Core 单源 GatheringXpRules，禁宿主写字面量）
        public static ConfigEntry<float> CfgXpGatherTree;
        public static ConfigEntry<float> CfgXpGatherStone;
        public static ConfigEntry<float> CfgXpGatherVein;
        public static ConfigEntry<float> CfgXpGatherPick;
        public static ConfigEntry<float> CfgSpiritBase;
        public static ConfigEntry<float> CfgSpiritPerLevel;
        public static ConfigEntry<float> CfgSpiritRegen;
        public static ConfigEntry<float> CfgSpiritRegenPerLevel;
        public static ConfigEntry<float> CfgSpiritRegenPerRing;
        public static ConfigEntry<bool> CfgHud;
        public static ConfigEntry<bool> CfgShowCharSheet;
        public static ConfigEntry<bool> CfgHideHudInInventory;
        public static ConfigEntry<float> CfgSpiritBarBottom;
        // 工单 02：主 HUD 个人本地偏好（BindLocal，不受房主规则锁覆盖；消费端经 HudViewModel 钳制）
        public static ConfigEntry<float> CfgHudScaleLocal;
        public static ConfigEntry<float> CfgHudOffsetX;
        public static ConfigEntry<float> CfgHudOffsetY;
        public static ConfigEntry<bool> CfgSpiritBarAlwaysShow;
        // F13 伤害数字分色（BindLocal：每人自选、只影响自己的画面；纯视觉，不广播不落 ZDO）。
        // 节/键身份与出厂默认值单源在 Core（DamageNumberColorRules.CfgSection/CfgKeyEnabled/CfgDefaultEnabled），
        // 宿主绑定行仍用**字面量**节名/键名（ConfigLocalizationRules 两把源码锁按字面量匹配）。
        public static ConfigEntry<bool> CfgDamageNumberColor;
        // 小地图/大地图「当前地区年份」（BindLocal 纯本机视觉：每人自选、不广播不落 ZDO）。
        // 节/键身份写字面量（ConfigLocalizationRules 源码锁按字面量匹配）；出厂默认值取 Core 单源 BiomeYearHudRules.DefaultEnabled。
        public static ConfigEntry<bool> CfgBiomeYearHud;
        public static ConfigEntry<string> CfgRingCaps;
        // M8-17 最大魂环数（BindRule 房主同步；1..9 越界收敛，禁 >9；<7 时第 7 环武魂真身不可达并告警）
        public static ConfigEntry<int> CfgMaxRings;
        public static ConfigEntry<float> CfgPhysiqueBonus;
        // 超限（越级强吸）溢出年份 → 魂力上限（BindRule 房主同步；出厂参数与 SoulProgression.DefaultOverflow* 同源）：
        //   每 1.0 溢出比例折算的魂力上限（0 = 关闭本机制）/ 单环溢出比例封顶 / 全部魂环合计封顶。
        public static ConfigEntry<float> CfgOverflowSpiritRate;
        public static ConfigEntry<float> CfgOverflowRatioCap;
        public static ConfigEntry<float> CfgOverflowSpiritTotalCap;
        public static ConfigEntry<float> CfgOrbitHoldSeconds;
        // 低环数（1~3 环）开魂悬浮锥顶的「腰位中心」高度（BindLocal 每人自选；4 环及以上不参与，见 SoulRingOrbitTimeline.ConeTargetHeight）
        public static ConfigEntry<float> CfgOrbitFloatCenter;
        // 魂环显示风格（BindLocal：每人自选自看；悬浮族 + 落地族三套（新版/经典/素阵）一起切，取值见 SoulRingVisualStyleRules）
        public static ConfigEntry<string> CfgRingVisualStyle;
        // G8 自身增益常驻光环（BindLocal：每人自选自看；纯视觉，关掉 = 不画，不影响账本与结算）。
        // 节/键身份与出厂默认值的单一真源在 Core（BuffHaloRules.CfgSection/CfgKeyShowHalo/CfgDefaultShowHalo），
        // 宿主绑定行仍用**字面量**节名/键名（ConfigLocalizationRules 两把源码锁按字面量匹配）。
        public static ConfigEntry<bool> CfgBuffHalo;
        // 伤害范围可视化波次 G3：施法瞄准模式（BindLocal 每人自选；开 = 长按瞄准·松手施法，关 = 逐字节旧路径按键直发）
        public static ConfigEntry<bool> CfgAimCastMode;
        // T-lang 界面语言（BindLocal：每人自选、不参与房主规则锁）：auto = 跟随 Valheim 游戏语言，zh / en = 强制。
        // 消费端仍是全仓双语开关 L.UseEnglish（Localization.cs 的 zh/en 成对键表），本键只负责给它赋值；
        // 解析逻辑全在 Core 的 UiLanguageRules（纯函数，可直接单测），宿主不做字符串比较。
        public static ConfigEntry<string> CfgUiLanguage;
        public static ConfigEntry<bool> CfgSelfTest;
        public static ConfigEntry<float> CfgEliteChance;
        public static ConfigEntry<bool> CfgRingLabels;
        public static ConfigEntry<float> CfgHudScale;
        public static ConfigEntry<float> CfgHudBarWidth;
        public static ConfigEntry<float> CfgHudNameLift;
        public static ConfigEntry<float> CfgHudIconLift;
        public static ConfigEntry<bool> CfgHudForceShow;
        // ---- 操控热键（BindLocal：本地个人配置，不参与房主规则锁同步） ----
        public static ConfigEntry<KeyboardShortcut>[] CfgSkillSlotKeys;
        public static ConfigEntry<KeyboardShortcut> CfgSoulActivateKey;
        public static ConfigEntry<KeyboardShortcut> CfgAbsorbKey;
        public static ConfigEntry<KeyboardShortcut> CfgAbandonLootKey;
        // M8 真身飞行波片 2：飞行键（BindLocal 本地键位，不进房主规则锁）。
        // 默认 Y 的依据：核过 ZInput 默认键表与本文件热键段后，Y 是唯一空闲的字母键 ——
        // 原版占 F/G/V/C/X（交互/轮盘/自动拾取/切换行走/坐下），我方占 Z/B/N/J/K/L/I/O/P（魂技九槽）
        // + U（开启武魂）+ H（吸收），Alt+1~Alt+6 已被食物/箭矢快捷占用（F1~F6 旧默认已退役，避开 ConfigurationManager 的 F1）。
        public static ConfigEntry<KeyboardShortcut> CfgFlightKey;
        public static ConfigEntry<KeyboardShortcut> CfgAnimBrowserKey;
        public static ConfigEntry<float> CfgAnimBrowserScale;
        // 单 C3 精调面板键（BindLocal 本地键位）。默认 T 的依据：原版占 F/G/V/C/X（交互/轮盘/自动拾取/
        // 切换行走/坐下）+ E/Shift/Ctrl/Tab/M/Esc 等，我方占 Z/B/N/J/K/L/I/O/P（魂技九槽）+ U/H/Y
        // + Alt+1~Alt+6；剩下的常用字母键里 T（Tune 首字母）在两边都未占用，且不与快捷键相邻误触。
        public static ConfigEntry<KeyboardShortcut> CfgTunePanelKey;
        public static ConfigEntry<KeyboardShortcut> CfgSoundBrowserKey;
        public static ConfigEntry<float> CfgSoundBrowserScale;
        // 食物快捷栏 3 键（M6-04：默认 Alt+1/Alt+2/Alt+3 吃；BindLocal 本地键位）
        public static ConfigEntry<KeyboardShortcut>[] CfgFoodQuickKeys;
        // 箭矢快捷栏 3 键（M6-05：默认 Alt+4/Alt+5/Alt+6 切箭；BindLocal 本地键位）
        public static ConfigEntry<KeyboardShortcut>[] CfgArrowQuickKeys;
        // ---- 房主规则锁：洗练放宽（已弃用）/ W16 天工锤建造 ====
        // 已弃用：洗练 v2 起恒允许已吸环玩家洗练（2026-12-17 尘拍板）——键保留绑定不删（不动 Bind/展开键计数），
        // 消费点（AwakenRerollRules.CanReroll）已不再拦；保留仅为兼容旧 cfg / dd_rerollcheck 探针签名。
        public static ConfigEntry<bool> CfgAllowRerollAfterRing;
        public static ConfigEntry<float> CfgW16BuildWoodStoneScale;
        public static ConfigEntry<float> CfgW16BuildBuffSeconds;
        // ---- D 波 · S1（共享骨架）：制作工坊四键 ----
        // 值域钳制与「哪个键驱动哪个能力」单源 = Core CraftAutomationRules（NaN/越界一律落回默认，方向保守）。
        public static ConfigEntry<bool> CfgCraftMasterSwitch;
        public static ConfigEntry<int> CfgCraftUpgradeBonus;
        public static ConfigEntry<float> CfgCraftDurabilityMultiplier;
        public static ConfigEntry<float> CfgCraftCostScale;
        public static ConfigEntry<int> CfgAffixMax;
        public static ConfigEntry<float> CfgResCap;
        public static ConfigEntry<float> CfgBowSpiritCost;
        // S18（B07）：弩从弓拆出独立魂耗键 + 法杖 W10 七档各一个独立魂耗键（全部 BindRule：数值类跟房主同步）
        public static ConfigEntry<float> CfgCrossbowSpiritCost;
        public static ConfigEntry<float> CfgStaffFireballSpiritCost;
        public static ConfigEntry<float> CfgStaffIceShardsSpiritCost;
        public static ConfigEntry<float> CfgStaffLightningSpiritCost;
        public static ConfigEntry<float> CfgStaffClusterbombSpiritCost;
        public static ConfigEntry<float> CfgStaffFrostOrbsSpiritCost;
        public static ConfigEntry<float> CfgStaffThunderBloodSpiritCost;
        public static ConfigEntry<float> CfgStaffSpiritCallerSpiritCost;
        public static ConfigEntry<float> CfgBowHastePerRing;
        public static ConfigEntry<float> CfgBowDrawFactor;
        public static ConfigEntry<float> CfgCrossbowLow;
        public static ConfigEntry<float> CfgCrossbowHigh;
        public static ConfigEntry<bool> CfgCrossbowSingleClick;
        public static ConfigEntry<float> CfgBowHastePerLevel;
        public static ConfigEntry<float> CfgBoneLock;
        public static ConfigEntry<float> CfgBoneOverweight;
        // ---- 生成数值配置（年份/词缀/武魂装备/魂骨/魂技/契合度） ----
        public static ConfigEntry<float> CfgYearSkew;
        public static ConfigEntry<string> CfgYearRangeMeadows;
        public static ConfigEntry<string> CfgYearRangeBlackForest;
        public static ConfigEntry<string> CfgYearRangeSwamp;
        public static ConfigEntry<string> CfgYearRangeMountain;
        public static ConfigEntry<string> CfgYearRangePlains;
        public static ConfigEntry<string> CfgYearRangeMistlands;
        public static ConfigEntry<string> CfgYearRangeAshlands;
        public static ConfigEntry<string> CfgYearRangeDeepNorth;
        public static ConfigEntry<string> CfgYearRangeOcean;
        public static ConfigEntry<float> CfgHpCurve;
        public static ConfigEntry<float> CfgDmgCurve;
        public static ConfigEntry<float> CfgYearScaleMax;
        public static ConfigEntry<float> CfgEliteHpMult;
        public static ConfigEntry<float> CfgEliteDmgMult;
        public static ConfigEntry<string> CfgAffixTiers;
        public static ConfigEntry<string> CfgAffixElite;
        public static ConfigEntry<string> CfgAffixTierCaps;
        public static ConfigEntry<float> CfgSwDmgBase;
        public static ConfigEntry<float> CfgSwDmgPerLevel;
        public static ConfigEntry<float> CfgSwDmgPerRing;
        public static ConfigEntry<float> CfgSwDmgPerMastery;
        public static ConfigEntry<float> CfgArmorBase;
        public static ConfigEntry<float> CfgArmorPerLevel;
        public static ConfigEntry<float> CfgArmorPerRing;
        public static ConfigEntry<float> CfgBoneHpBase;
        public static ConfigEntry<float> CfgBoneDmgBase;
        public static ConfigEntry<float> CfgBoneHpPerYear;
        public static ConfigEntry<float> CfgBoneDmgPerYear;
        public static ConfigEntry<float> CfgSkillYearStepPct;
        public static ConfigEntry<float> CfgSkillYearMaxPct;
        // 机制补齐波 · 批 1 · M1-b：年份 = 质量总开关（BindRule 房主规则锁；默认 true）
        public static ConfigEntry<bool> CfgSkillQualityYear;
        // C 波 · S4 · C3：伤害重定向（荆棘领域 / 工坊领域）总开关（BindRule 房主规则锁；默认 true）
        // 为何放房主规则锁：拆家是玩法后果（A2 已拍）⇒ 是否接受这个玩法属于**服务器规则**，不是个人视觉偏好。
        public static ConfigEntry<bool> CfgDamageRedirectEnabled;
        public static ConfigEntry<float> CfgPassiveDiminish;
        public static ConfigEntry<float> CfgPassiveValueScale;
        public static ConfigEntry<float> CfgPassiveTypeDiminish;
        public static ConfigEntry<float> CfgElementBonusPct;
        public static ConfigEntry<bool> CfgPersistCooldowns;
        // 27 隐藏闸（尘拍板 2026-11-29）：魂技工坊「试放」按钮本地可见性——玩家包默认关（隐藏），dev 验证置 true
        public static ConfigEntry<bool> CfgForgeTrialCastVisible;
        // M8-03 ui3：演出精调面板管理员门禁（默认房主/管理员，与 02 单门禁同源）
        public static ConfigEntry<bool> CfgPresTuningAdminOnly;
        public static ConfigEntry<bool> CfgBuffsEnabled;
        public static ConfigEntry<float> CfgBuffCritCapPct;
        public static ConfigEntry<float> CfgBuffAtkSpeedCapPct;
        public static ConfigEntry<float> CfgShieldMaxPct;
        public static ConfigEntry<float> CfgMasteryHit;
        public static ConfigEntry<float> CfgMasteryKill;
        public static ConfigEntry<bool> CfgSpiritVfx;
        // C 波 · S6（C6）：脚下平台的小环视觉开关（关 = 板本体照常工作，只是不再每 0.5s 冒圈）
        public static ConfigEntry<bool> CfgFootPlatformVfx;
        public static ConfigEntry<float> CfgBeastFormSeconds;
        public static ConfigEntry<float> CfgBeastFormCooldown;
        // 工单 truebody-cfg：武魂真身时长/冷却（方案 A：只进 cfg，不进 4CSV/魂技工坊）
        public static ConfigEntry<float> CfgTrueBodySeconds;
        public static ConfigEntry<float> CfgTrueBodyCooldownSeconds;
        // M8 武魂成长点数池（[武魂成长]，全 BindRule 房主锁）：
        //   池 5 项标量 + 兑换率 11 项（下标 = SoulGrowthDim）+ 比例串 20 项（下标 = SoulGrowthTemplate）
        //   + 盾底座格挡系数 1 项 = **37 键**。
        // 比例键名/默认值一律从 SoulGrowthRules 取（CfgKeyFor / DefaultRatiosFor），保证代码与配置说明零漂移。
        public static ConfigEntry<float> CfgSgWeaponBase;
        public static ConfigEntry<float> CfgSgBeastBase;
        public static ConfigEntry<float> CfgSgBossBase;
        public static ConfigEntry<float> CfgSgLargeBeastExtra;
        public static ConfigEntry<float> CfgSgGrowthPerLevel;
        public static ConfigEntry<float>[] CfgSgExchangeRate;
        public static ConfigEntry<string>[] CfgSgRatios;
        // m8-shieldparry：无弹反底座（骨塔盾/铁塔盾/黑金属塔盾/蛇鳞盾）的 m_blockPower 系数，钳 [1,3]（钳在 Core）。
        public static ConfigEntry<float> CfgSgNoParryBlockMultiplier;
        // M7-05 武魂拟态（虚影替身）：本地视觉配置（BindLocal，各人本地偏好，不参与房主规则锁）
        public static ConfigEntry<string> CfgSpiritPhantomMode;
        public static ConfigEntry<float> CfgPhantomHoldSeconds;
        public static ConfigEntry<float> CfgPhantomVolume;
        public static ConfigEntry<float> CfgPhantomSoundThrottleSeconds;
        // M7-05 切片六：虚影目标 alpha（单一全局变量驱动，随生命周期渐变乘算）
        public static ConfigEntry<float> CfgPhantomAlpha;
        // M7-05 切片九：材质覆盖 A/B 开关（false=保留原版材质，仅挂生命周期/锚点，渲染根因定位工装）
        public static ConfigEntry<bool> CfgPhantomMaterialOverride;
        // M7-05 切片十b：透明主体 shader 强制备胎开关（false=auto Standard 优先；true=强制 Sprites/Default，供 A/B 诊断）
        public static ConfigEntry<bool> CfgPhantomForceFallbackShader;
        // M7-05 切片十d：小型兽放大系数（默认 3.0；worldH = 玩家参考身高 1.8m × 此值，仅对本体小于玩家身高的小型兽生效）
        public static ConfigEntry<float> CfgPhantomSmallBeastPlayerFactor;
        // M7-05 切片三：魂技魂环浮起本地视觉配置（BindLocal）
        public static ConfigEntry<float> CfgPhantomRingFloatHeight;
        public static ConfigEntry<float> CfgPhantomRingFloatRadius;
        public static ConfigEntry<float> CfgPhantomRingFloatHoldSeconds;
        public static ConfigEntry<bool> CfgPhantomRingGlowPulse;
        // ---- P2P 联机与唯一掉落配置（房主规则锁） ----
        public static ConfigEntry<float> CfgSharedXpRadius;
        public static ConfigEntry<float> CfgLootProtectSeconds;
        public static ConfigEntry<float> CfgRingDespawnSeconds;
        // 魂骨掉落：三段掉率（万年 / 十万年 / 魂兽王）均 BindRule 房主锁；门槛已并入 Core 档位判据（不再可配）。
        public static ConfigEntry<float> CfgBoneDropRate10k;
        public static ConfigEntry<float> CfgBoneDropRate100k;
        public static ConfigEntry<float> CfgBoneDropRateBeastKing;

        // 魂环各槽吸收上限（出厂默认与 Core 单源同源：第 9 槽 = 极北精英上限 150 万年）。
        // Clone 一份，避免任何就地改写污染 SoulProgression.DefaultRingCaps；运行期按 [魂环] 各槽吸收上限 重新解析覆盖。
        public static int[] RingCaps = (int[])SoulProgression.DefaultRingCaps.Clone();

        // 身周魂环升空后顶点最佳位置 HOLD 悬浮秒数（本地配置，越界自动收敛到 [0,10]；0 = 到位立即收拢）
        public static float OrbitHoldSeconds
        {
            get
            {
                if (CfgOrbitHoldSeconds == null) return SoulRingOrbitTimeline.DefaultHoldDuration;
                return Mathf.Clamp(CfgOrbitHoldSeconds.Value, 0f, 10f);
            }
        }

        // 身周魂环升空悬浮锥顶的「腰位中心」高度（[魂环] 开魂悬浮中心高度）：只对 1~3 环生效
        //（n 环时各环以本值为中心按 0.22m 层距对称分层，i=0 最低）；4 环及以上仍走原公式，9 环玩家零感知变化。
        // 钳制/NaN 防护收口在 Core 的 SanitizeFloatCenter（访问器与 ConeTargetHeight 共用一处，不写第二份）。
        // 不缓存：控制器每帧现读 → F1 改完下一次开魂立即生效（演出中改也由控制器平滑过渡，不瞬移）。
        public static float OrbitFloatCenter
        {
            get
            {
                if (CfgOrbitFloatCenter == null) return SoulRingOrbitTimeline.LowRingFloatCenterDefaultMeters;
                return SoulRingOrbitTimeline.SanitizeFloatCenter(CfgOrbitFloatCenter.Value);
            }
        }

        // 魂环显示风格（本地配置；未初始化/空值一律回落新版缺省）——原值透传，不做缓存也不做规范化：
        // 判定收口在 SoulRingVisualStyleRules.ResolveStyle（三态纯函数，手改 cfg 写坏值只会回落新版，不会让魂环消失）。
        // 不缓存的理由与 [武魂] 真身时长一致：cfg 无热重载，但这里每次取用都现读 Value，F1 改完下一帧即生效。
        public static string RingVisualStyle
        {
            get
            {
                if (CfgRingVisualStyle == null || string.IsNullOrEmpty(CfgRingVisualStyle.Value))
                    return SoulRingVisualStyleRules.DefaultToken;
                return CfgRingVisualStyle.Value;
            }
        }

        private Harmony harmony;
        private float hudTimer;
        private static float s_altarRetryAt = -99f;
        private static bool s_readOnlyAlertShown;
        private ItemDrop.ItemData s_absorbRing;
        private ItemDrop s_absorbGroundDrop;
        private long s_absorbGroundPeerId;

        // m18-V5：真身相机抬高静态态的退世界兜底靠「世界态跳变」独立检测（见 Update 里 CfgEnabled 早退之前），
        // 记上一帧是否在世界；与 CfgEnabled 无关，总开关关掉时照样清。
        private static bool s_cameraLiftInWorld;
        private DdRingItemDecorator s_ringDecorator;

        // 工单 03：吸收主循环由纯核心 SoulAbsorbStateMachine 统一决策（起吸/两段确认/读条/全阶段断锁）
        private static readonly SoulAbsorbStateMachine s_absorbMachine = new SoulAbsorbStateMachine();

        // ---------- T-lang：[界面]语言 求值状态（唯一写 L.UseEnglish 的地方）----------
        // 缓存「上次求值用的输入签名」：mode + 游戏语言两串都没变就整段跳过（帧循环按秒复查，不得每帧重算）。
        private static float s_nextUiLangRefreshAt;
        private static bool s_uiLangApplied;
        private static string s_uiLangAppliedMode = string.Empty;
        private static string s_uiLangAppliedGameLanguage = string.Empty;
        private static bool s_gameLanguageWarned;

        void Awake()
        {
            Instance = this;
            Log = Logger;
            // B6（spec §5.2 / §5.5）：物品世界出生证的世界 uid 宿主注入点——全 src 唯一 GetWorldUID() 取值口径。
            // Core 不碰 ZNet（静态注入模式，仿 SkillSlotRules.ConfiguredMaxSlots）；SoulFoodRuntime.CurrentWorldUid 亦转调此单源。
            ItemWorldStampRules.CurrentWorldUidProvider = () => ZNet.instance != null ? ZNet.instance.GetWorldUID() : 0L;
            // 选项3 兜底白名单：在任何可能触发读档入包之前把「本 mod 物品哈希」钉好（只算名字哈希，不碰游戏状态）
            ItemLoadReplay.Initialize();
            BindConfig();
            // 治理配置（SkillGovernanceConfig.Bind / BindIntegralDenominators / BindPassiveRates）现在由
            // BindConfigEntries 在 PruneOrphanedConfigEntries **之前**统一调用（2026-12-22 v12 批）：
            // ① 旧顺序「先 Prune 后绑」会把 115 个治理键当孤儿清掉（参数契约 §1024 灭值债）；
            // ② 积分额度/分母 6 键的 v12 默认值迁移必须在它们绑定之后、同一迁移窗口内跑才看得到真实旧值。
            WarnFoodQuickKeyDuplicates();
            WarnArrowQuickKeyDuplicates();
            try
            {
                harmony = new Harmony(Guid);
                // 逐个补丁类应用，单个失败不影响其它补丁
                int ok = 0, fail = 0;
                foreach (var t in System.Reflection.Assembly.GetExecutingAssembly().GetTypes())
                {
                    if (t.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0) continue;
                    try { harmony.CreateClassProcessor(t).Patch(); ok++; }
                    catch (Exception pe) { fail++; Log.LogWarning("patch class failed: " + t.Name + " -> " + pe.Message); }
                }
                Log.LogInfo("Harmony patches applied: " + ok + " ok, " + fail + " failed.");
            }
            catch (Exception e)
            {
                Log.LogError("Harmony patch failed: " + e);
            }

            // 双层 Esc 仲裁第二层：只读反射核实 Menu.Show 后动态挂接 Prefix（失败仅降级，见 MenuInputPatches）
            try { MenuInputPatches.Install(harmony); }
            catch (Exception e) { Log.LogWarning("MenuInputPatches install failed: " + e.Message); }
            // M8 S07 重定位波片 1：大地图中键选点入口（Postfix 挂 Minimap.OnMapMiddleClick；失败仅降级不抛）
            try { MapPointPickRuntime.Install(harmony); }
            catch (Exception e) { Log.LogWarning("MapPointPickRuntime install failed: " + e.Message); }
            Log.LogInfo("DouluoDalu " + Version + " loaded. Game=" + Application.version
                + " BepInEx=" + typeof(BaseUnityPlugin).Assembly.GetName().Version);

            if (CfgSelfTest.Value)
            {
                try { SelfTest.Run(); }
                catch (Exception e) { Log.LogError("SelfTest crashed: " + e); }
            }

            try { JotunnItems.Ensure(); } catch (Exception je) { Log.LogWarning("JotunnItems.Ensure failed: " + je.Message); }

            // M9 裁决 3：全域清扫器常驻挂载（DdBossSummonSweeper，所有客户端；幂等）
            try { DdBossSummonSweeper.EnsureAttached(); }
            catch (Exception se) { Log.LogWarning("DdBossSummonSweeper attach failed: " + se.Message); }
            try { CoopSyncManager.EnsureInitialized(); } catch (Exception ce) { Log.LogWarning("CoopSyncManager.EnsureInitialized failed: " + ce.Message); }
            try { SkillSpecialHooks.EnsureRegistered(); } catch (Exception he) { Log.LogWarning("SkillSpecialHooks.EnsureRegistered failed: " + he.Message); }

            try { ConsoleCommands.Register(); ConsoleCommands.RegisterWorldAdminCommands(); }
            catch (Exception e) { Log.LogWarning("Console commands failed: " + e.Message); }

            try
            {
                var cursorGo = new GameObject("DouluoDalu_CursorHost");
                UnityEngine.Object.DontDestroyOnLoad(cursorGo);
                cursorGo.AddComponent<CursorFreedom>();
            }
            catch (Exception e) { Log.LogWarning("Cursor host failed: " + e.Message); }
        }

        // B4（spec §2.6）：插件退出最后强制落盘世界档案（5s 脏窗口内退出不丢进度）。
        void OnApplicationQuit()
        {
            try
            {
                WorldProfileRuntime.FlushOnQuit();
            }
            catch (Exception e)
            {
                // D23 裁决（2026-12-18，唯一豁免）：退出路径无既有 try/catch 可复用，全仓仅此一处新增 catch；
                // 必须带日志 + 审计（禁 empty/silent）。FlushOnQuit 内已 Mark/ClearFlushAttempt 包裹，
                // HandleHostCatch 据此记 world_flush_failed 审计并清标志。
                WorldProfileRuntime.HandleHostCatch(e);
                DouluoPlugin.Log.LogWarning("world profile flush on quit failed: " + e.Message);
            }
        }

        private ConfigEntry<T> BindRule<T>(string section, string key, T defaultValue, string desc)
        {
            return Config.Bind(section, key, defaultValue, new ConfigDescription(desc, null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
        }

        private ConfigEntry<T> BindLocal<T>(string section, string key, T defaultValue, string desc)
        {
            return Config.Bind(section, key, defaultValue, new ConfigDescription(desc, null, new ConfigurationManagerAttributes { IsAdminOnly = false }));
        }

        // 本地键 + 候选值列表：F1 配置管理器把 AcceptableValueList 渲染成下拉/循环按钮，玩家不用手打中文值。
        // 只约束 UI 侧写入，手改 cfg 仍可能写进任意串 —— 消费端一律走 Core 纯函数解析（未知值回落缺省）。
        private ConfigEntry<T> BindLocal<T>(string section, string key, T defaultValue, string desc, AcceptableValueBase acceptableValues)
        {
            return Config.Bind(section, key, defaultValue, new ConfigDescription(desc, acceptableValues, new ConfigurationManagerAttributes { IsAdminOnly = false }));
        }

        // ---------- T-lang：[界面]语言 求值（全仓唯一写 L.UseEnglish 的地方）----------
        // 输入：cfg 三态（含越界收敛）+ 游戏语言串；输出：L.UseEnglish（全仓双语文本开关，语义不变）。
        // allowGameQuery=false 只用在启动那一发：此时 Valheim 的 Localization 可能还没初始化，
        // 早读会拿到「默认 English」（游戏侧 language 偏好还没写入），把中文玩家刷成英文。
        // 宁可先按中文落地（任何界面都还没构建），等帧循环首次可查时再纠正。
        private static void RefreshUiLanguage(bool allowGameQuery)
        {
            string mode = UiLanguageRules.Normalize(CfgUiLanguage != null ? CfgUiLanguage.Value : null);
            // zh / en 强制档不必问游戏（也就不需要在 Awake 早期碰 Localization.instance）
            string gameLanguage = (allowGameQuery && mode == UiLanguageRules.ModeAuto)
                ? ReadGameLanguage()
                : string.Empty;

            // 输入签名没变就整段跳过：帧循环按秒复查，正常情况每秒只付一次字符串比较
            if (s_uiLangApplied
                && mode == s_uiLangAppliedMode
                && string.Equals(gameLanguage, s_uiLangAppliedGameLanguage, StringComparison.Ordinal)) return;

            bool useEnglish = UiLanguageRules.ResolveUseEnglish(mode, gameLanguage);
            s_uiLangApplied = true;
            s_uiLangAppliedMode = mode;
            s_uiLangAppliedGameLanguage = gameLanguage;
            if (L.UseEnglish == useEnglish) return;
            L.UseEnglish = useEnglish;
            Log.LogInfo("[界面]语言=" + mode + "（游戏语言 " + (string.IsNullOrEmpty(gameLanguage) ? "未读到" : gameLanguage)
                + "）→ 界面文本 " + (useEnglish ? "英文" : "中文"));
        }

        // 读 Valheim 当前语言：Localization.instance.GetSelectedLanguage() 是游戏自己的读数口径
        // （反编译核实：它就是 PlatformPrefs.GetString("language", "English")，而 SetLanguage / SetLanguageFromLocale
        // 两条路径都会先 PlatformPrefs.SetString("language", …) 再载入 CSV，所以它反映的是游戏真实选择）。
        // 不自己拼 PlatformPrefs 键：键名是游戏私有实现细节，跟版本走会静默错判。
        //
        // 为什么先回报「游戏没起来」：Localization.instance 的 getter 会**当场 new 出单例**，
        // 构造器里就要 Resources 取 LocalizationSettings 并跑 SetStartupLanguage（已反编译核实）。
        // 如果我们比游戏自己更早碰它，就可能把游戏整个本地化链拉着去做过早初始化——我们只想读一个语言名，
        // 犯不上担这个风险。所以主菜单控制器（FejdStartup）或世界 HUD 都还没起来时，直接当作「读不到」。
        //
        // 读失败（还没起来 / 平台层异常）只告警一次并返回 null —— 调用方落回中文，绝不静默谎报。
        private static string ReadGameLanguage()
        {
            if (FejdStartup.instance == null && Hud.instance == null) return null;
            try
            {
                var loc = Localization.instance;
                return loc != null ? loc.GetSelectedLanguage() : null;
            }
            catch (Exception e)
            {
                if (!s_gameLanguageWarned)
                {
                    s_gameLanguageWarned = true;
                    Log.LogWarning("[界面]语言：读不到 Valheim 游戏语言设置（" + e.Message + "），auto 按中文处理。");
                }
                return null;
            }
        }

        // ---------- M8 武魂成长点数池 cfg（[武魂成长]，全 BindRule 房主锁）----------
        // 37 键 = 池 5 + 兑换率 11 + 比例 20 + 盾底座格挡系数 1。
        // 节名/键名**一律写字符串字面量**（不用 const 变量）：ConfigLocalizationRules 的两把源码锁
        // （正向：每条 Bind 必须被映射表覆盖；反向：映射表每条新键必须真被 Bind）都只认字面量，
        // 用变量传节名会把 37 条 Bind 全部变成锁的盲区（Standards 审查 M1 的病灶）。
        // 默认值从 Core 单源取（SoulGrowthRules.Default* 常量 / DefaultRatiosFor），不在宿主写第二份数字与比例串。
        // cfg 无热重载（既有事实）：本波只保证「房主改完约 1 秒内，下一次重算用新值」（reconciler 每秒比 cfg 签名），
        // 不做全网广播（联机其它客户端仍以各自的本地账本为准，登出/重进自然同步）。
        private void BindSoulGrowthConfig()
        {
            CfgSgWeaponBase = BindRule("武魂成长", "器武魂基础点数", SoulGrowthRules.DefaultWeaponBasePoints,
                "器武魂开武魂时的点数池基数（实际池 = 基数 ×（1 + 每级成长率 × 等级））");
            CfgSgBeastBase = BindRule("武魂成长", "兽基础点数", SoulGrowthRules.DefaultBeastBasePoints,
                "兽武魂附体时的点数池基数（实际池 = 基数 ×（1 + 每级成长率 × 等级））");
            CfgSgBossBase = BindRule("武魂成长", "Boss基础点数", SoulGrowthRules.DefaultBossBasePoints,
                "Boss 武魂附体时的点数池基数（实际池 = 基数 ×（1 + 每级成长率 × 等级））");
            CfgSgLargeBeastExtra = BindRule("武魂成长", "大型兽额外点数", SoulGrowthRules.DefaultLargeBeastExtraPoints,
                "大型兽（B08/B11/B17/B27）额外点数，同样随等级成长，**全部加在护甲**上（叠加在模板分配之上）");
            CfgSgGrowthPerLevel = BindRule("武魂成长", "每级成长率", SoulGrowthRules.DefaultGrowthPerLevel,
                "每级成长率（0.02 = Lv100 是 Lv1 的 3 倍；越界自动收敛到 0~0.05）");

            CfgSgExchangeRate = new ConfigEntry<float>[SoulGrowthRules.DimCount];
            CfgSgExchangeRate[(int)SoulGrowthDim.Hp] = BindRule("武魂成长", "生命兑换率", SoulGrowthRules.DefaultHpPerPoint,
                "每 1 点换多少生命值（定值通道 MaxHpFlat）");
            CfgSgExchangeRate[(int)SoulGrowthDim.StaminaMax] = BindRule("武魂成长", "体力兑换率", SoulGrowthRules.DefaultStaminaPerPoint,
                "每 1 点换多少体力上限");
            CfgSgExchangeRate[(int)SoulGrowthDim.SpiritMax] = BindRule("武魂成长", "魂力兑换率", SoulGrowthRules.DefaultSpiritPerPoint,
                "每 1 点换多少魂力上限");
            CfgSgExchangeRate[(int)SoulGrowthDim.Armor] = BindRule("武魂成长", "护甲兑换率", SoulGrowthRules.DefaultArmorPerPoint,
                "每 1 点换多少护甲（定值）");
            CfgSgExchangeRate[(int)SoulGrowthDim.DamagePct] = BindRule("武魂成长", "伤害兑换率", SoulGrowthRules.DefaultDamagePerPoint,
                "每 1 点换多少伤害百分比");
            CfgSgExchangeRate[(int)SoulGrowthDim.BlockValue] = BindRule("武魂成长", "格挡兑换率", SoulGrowthRules.DefaultBlockPerPoint,
                "每 1 点换多少格挡值（BlockValueFlat：格挡时按 v/(v+1000) 独立减伤；40/点 ⇒ 盾模板 Lv100 弹反底座 +200≈16.7%、无弹反底座 +184.6≈15.6%）");
            CfgSgExchangeRate[(int)SoulGrowthDim.StaminaRegen] = BindRule("武魂成长", "体力回复兑换率", SoulGrowthRules.DefaultStaminaRegenPerPoint,
                "每 1 点换多少体力回复速率百分点（Rested 式乘率，只放大已有回复）");
            CfgSgExchangeRate[(int)SoulGrowthDim.SpiritRegen] = BindRule("武魂成长", "魂力回复兑换率", SoulGrowthRules.DefaultSpiritRegenPerPoint,
                "每 1 点换多少魂力回复速率百分点（Rested 式乘率）");
            CfgSgExchangeRate[(int)SoulGrowthDim.HpRegen] = BindRule("武魂成长", "生命回复兑换率", SoulGrowthRules.DefaultHpRegenPerPoint,
                "每 1 点换多少生命回复速率百分点（Rested 式乘率）");
            // 弹反兑换率（m8-shieldparry）：只对弹反底座的 W18 生效，单位 = 倍率（0.05/点 ⇒ 弹反盾模板份额 3/12 ⇒ Lv100 +0.375x）。
            CfgSgExchangeRate[(int)SoulGrowthDim.Parry] = BindRule("武魂成长", "弹反兑换率", SoulGrowthRules.DefaultParryPerPoint,
                "每 1 点换多少弹反倍率（只对可弹反底座的盾生效：加到底座招架倍率上，Lv100 默认 +0.375x）");
            // 固定减伤兑换率（m8-flatmitigation）：定值通道（每点 2 点减伤），只对甲类 W11-W13 与 W18 两套盾模板生效。
            CfgSgExchangeRate[(int)SoulGrowthDim.DamageTakenFlat] = BindRule("武魂成长", "减伤兑换率", SoulGrowthRules.DefaultDamageReductionPerPoint,
                "每 1 点换多少固定减伤（定值）：受击时**先于抗性/护甲/格挡**抵扣，例：甲类 Lv100 −18 伤/次）");

            // 盾底座格挡系数（m8-shieldparry）：乘在 ShieldBlockPower 上，钳 [1,3]。
            CfgSgNoParryBlockMultiplier = BindRule("武魂成长", "无弹反底座格挡系数", SoulGrowthRules.DefaultNoParryBlockMultiplier,
                "无弹反底座（骨塔盾/铁塔盾/黑金属塔盾/蛇鳞盾）的格挡值系数（越界自动收敛到 1~3；可弹反底座恒 1.0）");

            // 比例串：字符串顺序 = 该模板的维度顺序（与手册 3.1.6 表逐格对应）。
            // 非法串（维数不符/负数/非数字/全零/空串）由 Core 整串回退出厂默认并写日志，绝不半格生效。
            CfgSgRatios = new ConfigEntry<string>[SoulGrowthRules.TemplateCount];
            CfgSgRatios[(int)SoulGrowthTemplate.WeaponMelee] = BindRule("武魂成长", "比例·近战", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponMelee),
                "W01-W06/W19-W21：体力:体力回复（冒号分隔，非法串整串回退默认）");
            CfgSgRatios[(int)SoulGrowthTemplate.WeaponBow] = BindRule("武魂成长", "比例·弓弩", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponBow),
                "W07/W08：体力:魂力:魂力回复");
            CfgSgRatios[(int)SoulGrowthTemplate.WeaponStaff] = BindRule("武魂成长", "比例·法杖", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponStaff),
                "W10：魂力:魂力回复");
            CfgSgRatios[(int)SoulGrowthTemplate.WeaponArmor] = BindRule("武魂成长", "比例·甲", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponArmor),
                "W11/W12：生命:固定减伤:护甲:生命回复");
            CfgSgRatios[(int)SoulGrowthTemplate.WeaponArmorLegs] = BindRule("武魂成长", "比例·甲·裤腿", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponArmorLegs),
                "W13 裤腿：体力:固定减伤:护甲:生命回复");
            CfgSgRatios[(int)SoulGrowthTemplate.WeaponShield] = BindRule("武魂成长", "比例·盾", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponShield),
                "W18 无弹反底座（骨塔盾/铁塔盾/黑金属塔盾/蛇鳞盾）：生命:护甲:格挡");
            CfgSgRatios[(int)SoulGrowthTemplate.WeaponShieldParry] = BindRule("武魂成长", "比例·盾·弹反", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponShieldParry),
                "W18 弹反底座（木盾/铁箍盾/青铜圆盾…金盾 共 10 档）：生命:护甲:格挡:弹反");
            CfgSgRatios[(int)SoulGrowthTemplate.WeaponSupport] = BindRule("武魂成长", "比例·辅助", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponSupport),
                "W15-W17/W22：魂力:魂力回复:体力");

            CfgSgRatios[(int)SoulGrowthTemplate.BeastAgile] = BindRule("武魂成长", "比例·兽敏攻", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastAgile),
                "B01/B03/B10/B12/B16/B18/B19：伤害:体力:体力回复:生命");
            CfgSgRatios[(int)SoulGrowthTemplate.BeastTank] = BindRule("武魂成长", "比例·兽坦克", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastTank),
                "B02/B07/B24/B25/B28（大型兽同模板+额外甲）：生命:护甲:伤害:体力");
            CfgSgRatios[(int)SoulGrowthTemplate.BeastCaster] = BindRule("武魂成长", "比例·兽法伤", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastCaster),
                "B09/B14/B22：魂力:魂力回复:伤害:生命");
            CfgSgRatios[(int)SoulGrowthTemplate.BeastVenom] = BindRule("武魂成长", "比例·兽毒虫", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastVenom),
                "B06/B15/B21/B23：伤害:生命:护甲:魂力");
            CfgSgRatios[(int)SoulGrowthTemplate.BeastFlyer] = BindRule("武魂成长", "比例·兽飞行", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastFlyer),
                "B13/B26：体力:伤害:生命:体力回复");
            CfgSgRatios[(int)SoulGrowthTemplate.BeastMobile] = BindRule("武魂成长", "比例·兽机动", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastMobile),
                "B04：体力:生命:伤害:体力回复（注意与飞行不同序）");
            CfgSgRatios[(int)SoulGrowthTemplate.BeastFrostDragon] = BindRule("武魂成长", "比例·B05霜龙", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastFrostDragon),
                "B05 显式微调：魂力:体力:伤害:生命");
            CfgSgRatios[(int)SoulGrowthTemplate.BeastGjall] = BindRule("武魂成长", "比例·B20壁虱后", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastGjall),
                "B20 显式微调：生命:护甲:伤害:魂力");

            CfgSgRatios[(int)SoulGrowthTemplate.BossAgile] = BindRule("武魂成长", "比例·Boss敏攻", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BossAgile),
                "S01/S06：伤害:体力:体力回复:生命");
            CfgSgRatios[(int)SoulGrowthTemplate.BossTank] = BindRule("武魂成长", "比例·Boss坦克", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BossTank),
                "S02/S03/S08：生命:护甲:伤害:体力");
            CfgSgRatios[(int)SoulGrowthTemplate.BossFlyer] = BindRule("武魂成长", "比例·Boss飞行", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BossFlyer),
                "S04：体力:伤害:生命:体力回复");
            CfgSgRatios[(int)SoulGrowthTemplate.BossCaster] = BindRule("武魂成长", "比例·Boss法伤", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BossCaster),
                "S05/S07：魂力:魂力回复:伤害:生命");
        }

        // 点数池参数快照：宿主每次重算/每次签名比对现读一遍（Core 不读 cfg）。
        // 读不到（未初始化/初始化失败）一律回落代码默认值，绝不让未初始化的 cfg 把加值清成 0。
        public static SoulGrowthConfig BuildSoulGrowthConfig()
        {
            var c = new SoulGrowthConfig();
            c.WeaponBasePoints = ReadFloatEntry(CfgSgWeaponBase, c.WeaponBasePoints);
            c.BeastBasePoints = ReadFloatEntry(CfgSgBeastBase, c.BeastBasePoints);
            c.BossBasePoints = ReadFloatEntry(CfgSgBossBase, c.BossBasePoints);
            c.LargeBeastExtraPoints = ReadFloatEntry(CfgSgLargeBeastExtra, c.LargeBeastExtraPoints);
            c.GrowthPerLevel = ReadFloatEntry(CfgSgGrowthPerLevel, c.GrowthPerLevel);

            if (CfgSgExchangeRate != null)
            {
                c.HpPerPoint = ReadFloatEntry(AtIndex(CfgSgExchangeRate, (int)SoulGrowthDim.Hp), c.HpPerPoint);
                c.StaminaPerPoint = ReadFloatEntry(AtIndex(CfgSgExchangeRate, (int)SoulGrowthDim.StaminaMax), c.StaminaPerPoint);
                c.SpiritPerPoint = ReadFloatEntry(AtIndex(CfgSgExchangeRate, (int)SoulGrowthDim.SpiritMax), c.SpiritPerPoint);
                c.ArmorPerPoint = ReadFloatEntry(AtIndex(CfgSgExchangeRate, (int)SoulGrowthDim.Armor), c.ArmorPerPoint);
                c.DamagePerPoint = ReadFloatEntry(AtIndex(CfgSgExchangeRate, (int)SoulGrowthDim.DamagePct), c.DamagePerPoint);
                c.BlockPerPoint = ReadFloatEntry(AtIndex(CfgSgExchangeRate, (int)SoulGrowthDim.BlockValue), c.BlockPerPoint);
                c.StaminaRegenPerPoint = ReadFloatEntry(AtIndex(CfgSgExchangeRate, (int)SoulGrowthDim.StaminaRegen), c.StaminaRegenPerPoint);
                c.SpiritRegenPerPoint = ReadFloatEntry(AtIndex(CfgSgExchangeRate, (int)SoulGrowthDim.SpiritRegen), c.SpiritRegenPerPoint);
                c.HpRegenPerPoint = ReadFloatEntry(AtIndex(CfgSgExchangeRate, (int)SoulGrowthDim.HpRegen), c.HpRegenPerPoint);
                c.ParryPerPoint = ReadFloatEntry(AtIndex(CfgSgExchangeRate, (int)SoulGrowthDim.Parry), c.ParryPerPoint);
                c.DamageReductionPerPoint = ReadFloatEntry(AtIndex(CfgSgExchangeRate, (int)SoulGrowthDim.DamageTakenFlat), c.DamageReductionPerPoint);
            }
            c.NoParryBlockMultiplier = ReadFloatEntry(CfgSgNoParryBlockMultiplier, c.NoParryBlockMultiplier);

            c.RatioWeaponMelee = ReadStringEntry(SoulGrowthTemplate.WeaponMelee);
            c.RatioWeaponBow = ReadStringEntry(SoulGrowthTemplate.WeaponBow);
            c.RatioWeaponStaff = ReadStringEntry(SoulGrowthTemplate.WeaponStaff);
            c.RatioWeaponArmor = ReadStringEntry(SoulGrowthTemplate.WeaponArmor);
            c.RatioWeaponArmorLegs = ReadStringEntry(SoulGrowthTemplate.WeaponArmorLegs);
            c.RatioWeaponShield = ReadStringEntry(SoulGrowthTemplate.WeaponShield);
            c.RatioWeaponShieldParry = ReadStringEntry(SoulGrowthTemplate.WeaponShieldParry);
            c.RatioWeaponSupport = ReadStringEntry(SoulGrowthTemplate.WeaponSupport);
            c.RatioBeastAgile = ReadStringEntry(SoulGrowthTemplate.BeastAgile);
            c.RatioBeastTank = ReadStringEntry(SoulGrowthTemplate.BeastTank);
            c.RatioBeastCaster = ReadStringEntry(SoulGrowthTemplate.BeastCaster);
            c.RatioBeastVenom = ReadStringEntry(SoulGrowthTemplate.BeastVenom);
            c.RatioBeastFlyer = ReadStringEntry(SoulGrowthTemplate.BeastFlyer);
            c.RatioBeastMobile = ReadStringEntry(SoulGrowthTemplate.BeastMobile);
            c.RatioBeastFrostDragon = ReadStringEntry(SoulGrowthTemplate.BeastFrostDragon);
            c.RatioBeastGjall = ReadStringEntry(SoulGrowthTemplate.BeastGjall);
            c.RatioBossAgile = ReadStringEntry(SoulGrowthTemplate.BossAgile);
            c.RatioBossTank = ReadStringEntry(SoulGrowthTemplate.BossTank);
            c.RatioBossFlyer = ReadStringEntry(SoulGrowthTemplate.BossFlyer);
            c.RatioBossCaster = ReadStringEntry(SoulGrowthTemplate.BossCaster);

            // 钳位（成长率 0~0.05、其余 ≥0）在 Core 统一做，避免宿主与测试两套口径。
            return c.Sanitized();
        }

        private static ConfigEntry<float> AtIndex(ConfigEntry<float>[] array, int index)
        {
            return array != null && index >= 0 && index < array.Length ? array[index] : null;
        }

        private static float ReadFloatEntry(ConfigEntry<float> entry, float fallback)
        {
            return entry != null ? entry.Value : fallback;
        }

        // 比例串读取：**不在这里静默回落默认**（那会绕过 Core 的「空串/非法串 → 整串回退默认 + 告警」诊断），
        // 原串（含空串）一律交给 SoulGrowthRules.ParseRatios 判定与告警。
        // entry 为空（绑定尚未执行/数组没建）也返回空串：语义上是「未知」，同样让 Core 走回退+告警路径。
        private static string ReadStringEntry(SoulGrowthTemplate template)
        {
            int index = (int)template;
            if (CfgSgRatios == null || index < 0 || index >= CfgSgRatios.Length) return "";
            ConfigEntry<string> entry = CfgSgRatios[index];
            return entry != null ? (entry.Value ?? "") : "";
        }

        private void BindConfig()
        {
            // 工单 cfg-zh：节名/键名/说明全中文化，老玩家旧键里的值必须搬过来（否则改名=值丢）。
            // 绑定前先读原始 cfg 文本快照（IO 在宿主，解析/判定全在 ConfigLocalizationRules 纯函数）。
            // null（读失败）与空数组（文件不存在/首次启动）必须分开：读失败时本次启动既不能搬值也不能清旧键，
            // 否则玩家改过的旧值会连键一起被清（就是本单要防的那类灭值事故）。
            string[] legacyCfgLines = ReadConfigFileLines();
            bool legacyReadFailed = legacyCfgLines == null;
            // N1 读失败哨兵：旧 cfg 快照不可信时，本次会话任何配置落盘都会把「新键默认值 + 旧英文键玩家值」
            // 混合写盘，下次启动判成「新旧都有 → 新值优先」而灭光玩家旧值。所以读失败后本会话禁止一切落盘。
            ConfigMigrationFailed = legacyReadFailed;
            IDictionary<string, string> legacyRawValues = ConfigLocalizationRules.ParseRawValues(legacyCfgLines);
            // 首次升级的原子性（工单 cfg-zh r2 P2）：从第一条 Bind 起就关掉 BepInEx 的自动落盘，
            // 等「绑定 + 搬旧键值 + 默认值迁移 + 孤儿清理」全部算完，最后统一 Save 一次再恢复开关。
            // 若不关：Bind 会立刻把「新键 + 代码默认值」写进文件，绑定窗口中途崩溃/被强杀就会留下
            // 「新键=默认值 且 旧键仍在」的假阳性状态 —— 下次启动判成「新旧都有 → 新值优先」，玩家旧值全灭。
            bool saveOnConfigSetBeforeMigration = Config.SaveOnConfigSet;
            Config.SaveOnConfigSet = false;
            bool bindCompleted = false;
            try
            {
                BindConfigEntries(legacyRawValues, legacyReadFailed);
                bindCompleted = true;
            }
            finally
            {
                // N1/N2：迁移窗口的成功之外只有两种结局——读失败（旗标已在前面置真）或中途抛异常（这里补置）。
                // 这两种情况下 SaveOnConfigSet 整个会话保持关闭，禁止把混合状态写盘灭值；恢复只走成功路径。
                if (!bindCompleted)
                {
                    ConfigMigrationFailed = true;
                }
                if (!ConfigMigrationFailed)
                {
                    Config.SaveOnConfigSet = saveOnConfigSetBeforeMigration;
                }
            }
        }

        // M8-17 最大魂环数：写 Core 注入点 SkillSlotRules.ConfiguredMaxSlots（访问器自身把越界收敛到 1..9）。
        // 绑定后与 CoopSyncManager.OnConfigSynced 各调一次（仿 RingCaps 先例）；魂技键数组长度只在启动绑定时读一次。
        // 告警两条：越界收敛（手改 cfg 写出 0/10+ 时）与 MaxRings<7 真身不可达（吸收闸挡住第 7 环）。
        public static void ApplyMaxRingsConfig()
        {
            int raw = CfgMaxRings != null ? CfgMaxRings.Value : SkillSlotRules.DefaultMaxSlots;
            SkillSlotRules.ConfiguredMaxSlots = raw;
            int effective = SkillSlotRules.MaxSlots;
            if (raw != effective)
            {
                Log.LogWarning("[Config] 最大魂环数 " + raw + " 越界（允许 " + SkillSlotRules.MinMaxSlots + "-" + SkillSlotRules.DefaultMaxSlots + "），已收敛为 " + effective + "。");
            }
            if (effective < SkillSlotRules.TrueBodySlot)
            {
                Log.LogWarning("[Config] 最大魂环数 " + effective + " 低于第 " + SkillSlotRules.TrueBodySlot + " 环：武魂真身（固定第 7 魂技位）不可达。");
            }
        }

        // M8-16 等阶称号：解析配置表 → 写入 Core 注入点（绑定后与 CoopSyncManager.OnConfigSynced 各调一次，仿 RingCaps 先例）。
        // 坏表回落出厂默认；阈值超过魂力等级上限的档位逐条告警（房主表本身不改，同步语义不歧义）。
        public static void ApplyRankTitleConfig()
        {
            string[] titles = SoulProgression.ParseTitles(CfgRankTitles != null ? CfgRankTitles.Value : null);
            int[] thresholds = SoulProgression.ParseTitleThresholds(CfgRankThresholds != null ? CfgRankThresholds.Value : null);
            SoulProgression.ConfiguredTitles = titles != null ? titles : SoulProgression.DefaultTitles;
            SoulProgression.ConfiguredTitleThresholds = thresholds != null ? thresholds : SoulProgression.DefaultTitleThresholds;
            int maxLevel = SoulState.ConfiguredMaxLevel;
            int[] unreachable = SoulProgression.UnreachableThresholds(thresholds, maxLevel);
            for (int i = 0; i < unreachable.Length; i++)
            {
                Log.LogWarning("[Config] 等阶阈值 " + unreachable[i] + " 超过魂力等级上限 " + maxLevel + "：该档称号永不触发。");
            }
        }

        // N1 配置写入门禁：旧 cfg 快照不可信时拒绝落盘并打日志；成功路径返回 true（调用方照常 Save）。
        // 双浏览器显式 ConfigFile.Save() 会绕过 SaveOnConfigSet 开关，必须在这里统一收口；
        // dd_setdespawn 的 .Value= 走 SaveOnConfigSet，这里仅补日志明示「本次改动不持久化」。
        public static bool TryPersistConfig()
        {
            if (ConfigMigrationFailed)
            {
                Log.LogWarning("[Config] 本次启动读不到旧 cfg：本次会话配置改动不持久化，下次启动重试迁移。");
                return false;
            }
            return true;
        }

        // 工单 cfg-zh：全部配置项绑定 + 旧键搬迁 + 默认值迁移 + 孤儿清理（由 BindConfig 在关掉自动落盘的窗口内调用）。
        // 拆成独立方法只为让「关自动落盘 → 绑定+迁移 → 统一 Save → 恢复开关」这一整段能用一个 try/finally 兜住。
        private void BindConfigEntries(IDictionary<string, string> legacyRawValues, bool legacyReadFailed)
        {
            CfgEnabled = BindRule("常规", "总开关", true, "总开关");
            // 内部记账键：BepInEx 不会覆盖老 cfg 的旧值，所以这份版本号决定是否要跑一次性迁移（见 MigrateLegacyConfigDefaults）
            CfgBalanceDefaultsVersion = BindLocal("常规", "默认值迁移版本", 0,
                "内部记账：一次性默认值迁移版本（13 = 已按当前默认值评估过）。一般无需手动修改；改回 0 会在下次启动时重新评估一遍");
            CfgMaxLevel = BindRule("成长", "魂力等级上限", 99, "魂力等级上限（1-99）");
            CfgRankTitles = BindRule("等阶", "各阶称号", string.Join(",", SoulProgression.DefaultTitles),
                "各阶称号表（从高到低，逗号分隔；末项 = 未达最低阈值时的兜底称号）");
            CfgRankThresholds = BindRule("等阶", "各阶阈值", string.Join(",", SoulProgression.DefaultTitleThresholds),
                "各阶称号的等级阈值（从高到低，逗号分隔，1-99；超过魂力等级上限的档位永不触发并告警）");
            // M2 Scheme A：击杀经验按怪物年份对数成长（30 + 120 × log10(年份/10)），旧 XpPerMonsterLevel 已退役
            // 下列默认值统一取自 Core 迁移规则表的 CurrentValue：迁移目标与出厂默认值只能有一份，杜绝两处各写一遍而漂移
            CfgXpBase = BindRule("成长", "击杀基础经验", ConfigDefaultMigrationRules.XpKillBase.CurrentValue, "击杀基础经验（怪物年份 ≤ 10 时直接取该值）");
            CfgXpPerLogYear = BindRule("成长", "击杀经验对数系数", 120f, "击杀经验对数系数：年份每翻 10 倍 +120 经验");
            CfgXpEliteMult = BindRule("成长", "精英经验倍率", 2.5f, "精英怪击杀经验倍率");
            // C05/S8：全新键（老 cfg 里不存在）⇒ BepInEx 首绑写出厂值，无需迁移规则、不必升默认值迁移版本。
            // 与精英倍率相乘、不设上限：Boss 且精英 = 3.0 × 2.5 = 7.5 倍；设 1 = 关闭（回到旧公式）；0 时仍受 max(1,…) 兜底。
            CfgBossXpMult = BindRule("成长", "Boss经验倍率", 3f, "世界 Boss 击杀经验倍率（与原版精英倍率相乘：Boss 精英 = 3.0×2.5=7.5 倍；1=不改动）");
            CfgXpCurveBase = BindRule("成长", "升级经验基数", ConfigDefaultMigrationRules.XpCurveBase.CurrentValue, "升级经验公式基数（升级需求 = 基数 × lv^指数）");
            CfgXpCurvePow = BindRule("成长", "升级经验指数", ConfigDefaultMigrationRules.XpCurvePow.CurrentValue, "升级经验公式指数");
            // 全新键（老 cfg 里不存在）⇒ BepInEx 首绑写出厂值，无需迁移规则、不必升默认值迁移版本（同 Boss经验倍率 先例）。
            CfgXpEarlyLevelThreshold = BindRule("成长", "前期等级阈值", SoulProgression.DefaultEarlyLevelThreshold, "前期等级阈值：等级低于该值时升级所需经验按倍率打折（默认 20 = 1~19 级打折，20 级起恢复原价）");
            CfgXpEarlyMult = BindRule("成长", "前期经验倍率", SoulProgression.DefaultEarlyMult, "前期经验倍率：前期等级内升级经验倍率（默认 0.45 = 只花 45% 经验；1 = 关闭折扣）");
            // 2026-12-20 采集也给斗罗等级经验：4 个全新键（老 cfg 里不存在）⇒ 首绑写出厂值，不进迁移表、不升默认值迁移版本。
            // 节名/键名必须是**字面量**（ConfigLocalizationRules 两把源码锁按字面量匹配）；默认值取 Core 单源 GatheringXpRules，不在宿主写数字。
            CfgXpGatherTree = BindRule("成长", "砍树经验", GatheringXpRules.DefaultTreeXp, "一整棵树能给的斗罗等级经验总量（按每次命中有效扣血比例分摊；≤0 = 关闭砍树经验）");
            CfgXpGatherStone = BindRule("成长", "采石经验", GatheringXpRules.DefaultStoneXp, "一整块石头（全部片区合计）能给的斗罗等级经验总量（按有效扣血比例分摊；≤0 = 关闭采石经验）");
            CfgXpGatherVein = BindRule("成长", "矿脉经验", GatheringXpRules.DefaultVeinXp, "一整条矿脉（全部片区合计）能给的斗罗等级经验总量（按有效扣血比例分摊；≤0 = 关闭矿脉经验）");
            CfgXpGatherPick = BindRule("成长", "采摘经验", GatheringXpRules.DefaultPickXp, "每次成功收获（耕地成熟作物 / 野果等可采摘植物）给的斗罗等级经验（≤0 = 关闭采摘经验）");
            CfgSpiritBase = BindRule("魂力", "基础上限", ConfigDefaultMigrationRules.SpiritBase.CurrentValue, "魂力基础上限");
            CfgSpiritPerLevel = BindRule("魂力", "每级上限", ConfigDefaultMigrationRules.SpiritPerLevel.CurrentValue, "每级魂力上限");
            CfgSpiritRegen = BindRule("魂力", "每秒回复", ConfigDefaultMigrationRules.SpiritRegen.CurrentValue, "魂力每秒回复（基础值）");
            CfgSpiritRegenPerLevel = BindRule("魂力", "每级回复加成", SpiritRules.DefaultRegenPerLevel, "每级额外提升的魂力回复（0.005 = 每级 +0.5%，99 级 +49.5%）");
            CfgSpiritRegenPerRing = BindRule("魂力", "每环回复加成", SpiritRules.DefaultRegenPerRing, "每个魂环额外提升的魂力回复（0.04 = 每个 +4%）");
            CfgHud = BindLocal("战斗界面", "显示等级HUD", true, "显示魂力等级 HUD");
            CfgShowCharSheet = BindLocal("面板界面", "显示魂师面板", true, "打开背包/制作界面（Tab）时在右侧显示魂师属性面板");
            CfgHideHudInInventory = BindLocal("面板界面", "背包内隐藏HUD", true, "打开背包时隐藏右下角 HUD 技能栏与经验条（魂力条与六格快捷栏豁免）");
            CfgSpiritBarBottom = BindLocal("战斗界面", "魂力条底距", 152f, "魂力条距屏幕下边的像素（默认贴在原版快捷栏上方）");
            CfgHudScaleLocal = BindLocal("战斗界面", "整体缩放", 1.0f, "主 HUD（右下技能栏/徽章/状态方格阵/魂力条）个人缩放倍率（0.5~2.0，越界值自动收敛；与怪物血条 [魂环] 血条缩放 互不影响）");
            CfgHudOffsetX = BindLocal("战斗界面", "水平偏移", 0f, "主 HUD 水平偏移（像素，右为正，越界值自动收敛到 ±1000）");
            CfgHudOffsetY = BindLocal("战斗界面", "垂直偏移", 0f, "主 HUD 垂直偏移（像素，上为正，越界值自动收敛到 ±1000）");
            CfgSpiritBarAlwaysShow = BindLocal("战斗界面", "魂力条常驻", false, "魂力条常驻显示（false = 默认仅消耗时显示，回满 1.5 秒后自动隐藏）");
            // F13 伤害数字分色（BindLocal 纯本机视觉，2026-12-17 尘批准全按推荐）：只染原版白数字，保留自伤红/弱点黄/抗性灰。
            // 2026-12-19（伤害数字分色·多人全端同步保底版乙）：旧描述句「多人时只有本机结算的伤害在本机分色」已不准确（新增 DdDamageNumberTint 后队友端也按元素分色），按尘拍板改文案。
            // 节名/键名必须是**字面量**（ConfigLocalizationRules 源码锁按字面量匹配）；出厂默认取自 Core 单源。
            CfgDamageNumberColor = BindLocal("战斗界面", "伤害数字分色", DamageNumberColorRules.CfgDefaultEnabled,
                "伤害飘字按主元素分色（物理白 / 火红 / 冰蓝 / 雷紫 / 毒绿 / 精神银；只染原版白数字，保留原版自伤红/弱点黄/抗性灰）。关掉 = 全部保持原版原色；多人时队友端同样按元素分色（每人各管自己的开关）。");
            // 小地图/大地图「当前地区年份」（BindLocal 纯本机视觉，2026-12-18 尘拍板：两态都显示、默认开；关闭后两处一起隐藏）。
            // 节名/键名必须是**字面量**（ConfigLocalizationRules 源码锁按字面量匹配）；出厂默认取 Core 单源。
            // 如实性说明（审察 B2，禁写成「显示＝实际掷年区间」）：本行是地区级近似，不是每只怪的精确值——
            //   ① 17 条怪种锚点（Boss/极北残影/狼等）不论出现在哪都按老家生态区间掷年；
            //   ② 掷年用怪自己坐标的精确生态，显示用玩家/光标所在扇区生态，边界处可能不同。
            // 知情说明（B7）：海洋与平原普通区间相同（12000-20000）；1% 精英走更高区间，看到超过本行的精英不矛盾。
            CfgBiomeYearHud = BindLocal("战斗界面", "小地图年份显示", BiomeYearHudRules.DefaultEnabled,
                "在小地图下方与大地图内显示当前地区普通怪物年份区间与九成上限（纯本机显示；关闭后两处一起隐藏）。这是地区级近似，不是每只怪的精确值：17 条怪种锚点（Boss/极北残影/狼等）不论出现在哪都按老家生态掷年；掷年按怪自己坐标的精确生态、显示按玩家/光标所在扇区生态，边界处可能不同。海洋与平原普通区间相同（12000-20000）；1% 精英走更高区间，看到超过本行的精英不矛盾。");
            CfgRingCaps = BindRule("魂环", "各槽吸收上限", ConfigDefaultMigrationRules.RingCaps.CurrentValue, "9 个魂环槽的理论吸收上限（年），逗号分隔（第 9 槽 = 极北精英上限 150 万年，百万年魂环可吸）");
            CfgMaxRings = BindRule("魂环", "最大魂环数", SkillSlotRules.DefaultMaxSlots, "最大魂环数（1-9，超出自动收敛到 1..9；低于 7 时第 7 环武魂真身不可达，联机由房主统一）");
            // M8-17：绑定完立刻把注入点写进 Core（魂技键数组长度 = MaxSlots 必须在绑定魂技键之前生效），
            // 越界收敛与真身不可达告警在 ApplyMaxRingsConfig 内完成。
            ApplyMaxRingsConfig();
            CfgPhysiqueBonus = BindRule("魂环", "体质魂环加成", 0f, "体质魂环带来的上限加成（0.15 = +15%）");
            // 超限强吸溢出波：越级吸收的溢出年份 → 魂力上限（BindRule 房主统一，客户端跟随）。
            // 默认值直接取 Core 出厂常量（单真源，不在绑定处再写一份数字）；节名/键名必须是**字面量**（ConfigLocalizationRules 源码锁按字面量匹配）。
            CfgOverflowSpiritRate = BindRule("魂环", "溢出年份魂力换算", SoulProgression.DefaultOverflowSpiritRate, "每 1.0 溢出比例折算的魂力上限（0=关闭本机制；×1.25 年上限 → +22.5、×1.55 → +49.5、×2.0 → +90 满额）");
            CfgOverflowRatioCap = BindRule("魂环", "溢出比例封顶", SoulProgression.DefaultOverflowRatioCap, "单环溢出比例上限（1.0 = 环年份达槽上限 2 倍时满额；建议 0.01~10）");
            CfgOverflowSpiritTotalCap = BindRule("魂环", "溢出魂力合计封顶", SoulProgression.DefaultOverflowSpiritTotalCap, "全部魂环溢出加成合计上限（默认 270 = 3 个满额环）");
            CfgOrbitHoldSeconds = BindLocal("魂环", "悬浮秒数", SoulRingOrbitTimeline.DefaultHoldDuration, "身周魂环升空展开后顶点最佳位置悬浮秒数（0~10 秒，越界自动收敛；0 = 到位立即收拢）");
            // 低环数（1~3 环）开魂悬浮锥顶的腰位中心高度：n 环时各环以本值为中心按 0.22m 层距对称分层
            //（n=1 → [C]；n=2 → [C-0.11, C+0.11]；n=3 → [C-0.22, C, C+0.22]，i=0 最低）；4 环及以上不受本键影响。
            // 旧公式 1~2 环只升到 0.28/0.50m 脚踝高度、开魂时看着贴脚边 → 尘拍板抬到腰位（C 缺省 0.90m）。
            // 1.0 前新键不 bump ModVersion（分发门槛）；节名/键名必须是**字面量**——ConfigLocalizationRules 两把源码锁按字面量匹配，
            // 用 const 传节名会绕过锁并被判「映射表里有宿主没绑定的键」（本仓曾因此被闸门抓过）。
            CfgOrbitFloatCenter = BindLocal("魂环", "开魂悬浮中心高度", SoulRingOrbitTimeline.LowRingFloatCenterDefaultMeters,
                "1~3 环开魂时魂环升空悬浮的中心高度（米，0.3~3.0 越界自动收敛）：各环以本值为中心按 0.22m 层距对称分层 —— 1 环 = [C]、2 环 = [C-0.11, C+0.11]、3 环 = [C-0.22, C, C+0.22]（第一个环最低）。4 环及以上不受本键影响（保持原公式）。");
            // 魂环显示风格（尘拍板：一个键切整组**组合**，悬浮 + 落地一起切）——每人自选自看，不广播不落 ZDO。
            // 第 3 轮升为三档（候选值 = SoulRingVisualStyleRules.Tokens，缺省新版）：
            //   新版 = 完整版魔法阵悬浮（FaceFull 族）+ 星芒刻纹落地（Ground 族，默认）；
            //   经典 = 旧面纹魔法阵悬浮（Face 族）+ 旧窄槽雕花落地（git 7ec8d74 原样复活的 Legacy 族）；
            //   素阵 = 素雅单带魔法阵悬浮（FacePlain 族）+ 素阵落地（GroundPlain 族，双锐线+32 四芒星+四正位叶刃，无雾无齿）。
            // 2026-12-01 第 2 轮尘拍板：地上**掉落物盘面也跟随本键**（新版完整版盘 / 经典旧面纹盘 / 素阵素雅盘），
            // 已存在的掉落盘由装饰器 0.5s 巡检热切；掉落物本体 torus / 年份文字 / 万年光晕仍按年份档，不受影响。
            // 键身份不变（节/键/类型/BindLocal 均不改），只是候选表多一项、描述改三档口径 → 不 bump ModVersion。
            CfgRingVisualStyle = BindLocal("魂环", "显示风格", SoulRingVisualStyleRules.DefaultToken,
                "魂环显示风格（悬浮 + 落地一整组一起切换，只影响你自己看到的画面）：新版 = 完整版魔法阵悬浮 + 星芒刻纹落地（默认）；经典 = 旧面纹魔法阵悬浮 + 旧窄槽雕花落地；素阵 = 素雅单带魔法阵悬浮 + 素雅落地阵（双锐线夹 32 颗四芒星与四正位叶刃，无雾无齿）。地上的魂环掉落物盘面也跟随本键（掉落物本体与年份文字不变）。",
                new AcceptableValueList<string>(SoulRingVisualStyleRules.Tokens));
            // 启动警告（P3 收尾，尘拍板）：玩家手改 cfg 把显示风格写错值 → 打一条提示，识别值静默。
            // 只对未识别值打（IsRecognized = 真时不刷日志）；渲染不受影响（RingVisualStyle 访问器仍回落新版）。
            // 读值经访问器（全仓唯一读 cfg 的口径）：空/未绑值由访问器回落「新版」→ 认得 → 不刷日志。
            if (!SoulRingVisualStyleRules.IsRecognized(DouluoPlugin.RingVisualStyle))
            {
                Log.LogWarning("[魂环] 显示风格值无法识别（当前值 \"" + DouluoPlugin.RingVisualStyle + "\"）：已按默认「新版」显示。可用的值：新版 / 经典 / 素阵（去 F1 配置管理器重选，或手改 cfg 的 [魂环] 显示风格 为这三个词之一）。");
            }
            CfgSelfTest = BindLocal("调试", "启动自检", true, "启动时运行轻量 CSV 数据表健康校验并写入日志");
            // G8 自身增益常驻光环开关（BindLocal：每人自选、只影响自己的画面；不广播不落 ZDO）。
            // 节名/键名必须是**字面量**（ConfigLocalizationRules 两把源码锁按字面量核对映射表双向闭合）；
            // 出厂默认（现为**关**，2026-12-04 追加片 C 翻默认）取自 Core 单源 BuffHaloRules.CfgDefaultShowHalo（禁在绑定行再写一遍）。
            // 关闭 = 零视觉（不建 GO 也不换材质）；账本不受影响，增益时长与结算零变化。
            CfgBuffHalo = BindLocal("范围可视化", "自身增益光环显示", BuffHaloRules.CfgDefaultShowHalo,
                "自身增益（魂技 buff）持续期在角色脚下显示一圈元素色常驻光环（纯视觉，不影响任何结算）；关掉 = 不画。武魂真身期间不画（归真身视觉），死亡时不画。");
            // 伤害范围可视化波次 G3（D6：默认开 + cfg 可关）：开 = 长按瞄准·松手施法（松手才走 Cast 完整入口），
            // 关 = 逐字节旧路径（按键直发）。节名/键名必须是字面量——ConfigLocalizationRules 两把源码锁按字面量匹配。
            CfgAimCastMode = BindLocal("范围可视化", "施法瞄准模式", true,
                "长按瞄准·松手施法：按住魂技键显示范围指示器（可转朝向），松开才施放；轻点仍是秒发。关掉 = 按键直接施放（手柄玩家建议关）。引导技、武魂真身、Boss 机制技、被动技不受本键影响。");

            // G2 范围可视化 3 键（与 G8 同一节、同一口径：BindLocal 每人自选，只影响自己的画面；
            // 不广播、不落 ZDO、不改结算/选敌/联机）。三个理由把它放在这里而不是 SkillGovernanceConfig.Bind：
            //   ① 语义家族：纯本地视觉/个人偏好一律 BindLocal（HUD 族、魂环显示风格、G8 光环同族）；
            //   ② 先绑后清：本处 BindLocal 在 BindConfigEntries 内、PruneOrphanedConfigEntries **之前**完成绑定；
            //      治理侧三份绑定（SkillGovernanceConfig.Bind / BindIntegralDenominators / BindPassiveRates）
            //      2026-12-22 v12 批起也已挪进 BindConfigEntries（就在本方法尾部、Prune 之前）——
            //      参数契约 §1024 的「先清后绑」灭值债已随本批修掉（不再有后绑键被当孤儿清）；
            //   ③ 计数/映射诚实：进 ConfigLocalizationRules 映射表 + 配置说明计数行，本节两个来源的键口径一致。
            // 节名/键名必须是**字面量**（ConfigLocalizationRules 双向闭合锁按字面量核对）；字面量与
            // Core 常量 RangeVfxBudgetRules.CfgSection 的一致性由 tests/RangeVfxTests 的锚点锁盯住（漂移即红）。
            // 出厂默认值一律取 Core 单源（禁在绑定行再写一遍 1.8f / 8 / true）。
            SkillGovernanceConfig.CfgRangeLingerSeconds = BindLocal("范围可视化", "范围余留秒数", RangeVfxBudgetRules.LingerSeconds,
                "瞬时技能打完后「真实范围轮廓」余留几秒（前 70% 恒亮、后 30% 线性淡出；0 = 关闭；越界收敛到 0.2~10）。纯本地视觉，不影响伤害与联机。");
            SkillGovernanceConfig.CfgRangeLingerMaxConcurrent = BindLocal("范围可视化", "范围余留并发上限", RangeVfxBudgetRules.LingerMaxConcurrent,
                "同屏最多同时存在几个范围余留轮廓（超出淘汰最旧的；默认 8，天花板 32）。");
            SkillGovernanceConfig.CfgZoneBoundaryVisible = BindLocal("范围可视化", "领域边界显示", RangeVfxBudgetRules.DefaultBoundaryEnabled,
                "领域/陷阱存续期是否画一圈真实作用半径边界（陷阱画的是引爆半径；走远 64m 挂起时自动隐藏、回来自动显）。");
            // 旋转法阵飘落粒子开关（Slice 4a）：BindLocal 每人自选、只影响自己画面；默认取自 Core 单源。
            SkillGovernanceConfig.CfgZoneCircleParticles = BindLocal("范围可视化", "领域法阵粒子", RangeVfxBudgetRules.DefaultParticlesEnabled,
                "领域技能存续期在旋转法阵内飘落元素色光点粒子（像下雪一样从上往下落；走远 64m 挂起时自动隐藏）。纯本地视觉，每人可关，默认开。");
            CfgEliteChance = BindRule("魂环", "精英怪概率", MonsterScalingRules.DefaultEliteChance, "精英怪概率（独立掷点，精英进入更高年份区间；出厂 1% = 稀缺单位，2026-12-17 拍板）");
            // S20/A14（2026-12-17 尘拍板）：头顶年份标签+血条四键+强制显示血条＝本机显示/调试类 ⇒ BindLocal（各人本地、不同步；键名/默认值/描述不变）。
            CfgRingLabels = BindLocal("魂环", "头顶年份标签", true, "在怪物头顶显示年份");
            CfgHudScale = BindLocal("魂环", "血条缩放", 1.15f, "怪物血条整体放大倍数（1=原版大小）");
            CfgHudBarWidth = BindLocal("魂环", "血条加宽", 1.6f, "怪物血条横向加宽倍数（让血条长度贴近词条文字）");
            CfgHudNameLift = BindLocal("魂环", "名字上移像素", 14f, "两行名字时名字上移的像素（避免压到血条）");
            CfgHudIconLift = BindLocal("魂环", "图标上移像素", 40f, "两行名字时警戒/注意图标上移的像素（避免压到第一行）");
            CfgHudForceShow = BindLocal("调试", "强制显示血条", false, "调试：强制显示怪物血条（不看相机视野）");
            // ---------- 操控热键（BindLocal：各人本地键位，联机互不强拉）----------
            // 默认键位经过原版热键核对：Z/B/N/J/K/L/I/O/P 九槽（slot7 即 I 键武魂真身）+ U 开武魂 + H 吸收 + LeftShift+E 放弃归属
            // ＋ 食物/箭矢快捷默认 Alt+1~Alt+6（2026-12-16 尘拍板：从 F1~F6 改过来，避开 BepInEx ConfigurationManager 的 F1）
            // M8-17：魂技键数量 = 启动时的最大魂环数（MaxSlots 越界已收敛；联机同步改 MaxRings 后键数不变，重启游戏后按新值重建）。
            string[] slotDefaults = new string[] { "Z", "B", "N", "J", "K", "L", "I", "O", "P" };
            CfgSkillSlotKeys = new ConfigEntry<KeyboardShortcut>[SkillSlotRules.MaxSlots];
            for (int si = 0; si < CfgSkillSlotKeys.Length; si++)
            {
                CfgSkillSlotKeys[si] = BindLocal("按键", "魂技键" + (si + 1), new KeyboardShortcut(ParseKeyCode(slotDefaults[si], KeyCode.None)),
                    "第" + (si + 1) + "魂技键（默认 " + slotDefaults[si] + "，可绑定单键或「修饰键+主键」组合键）");
            }
            CfgSoulActivateKey = BindLocal("按键", "开启武魂键", new KeyboardShortcut(KeyCode.U), "开启武魂（器武魂召唤 / 兽武魂附体）按键");
            CfgAbsorbKey = BindLocal("按键", "吸收魂环键", new KeyboardShortcut(KeyCode.H), "吸收魂环/魂骨按键（默认 H，避开原版轮盘 G）");
            CfgAbandonLootKey = BindLocal("按键", "放弃归属键", new KeyboardShortcut(KeyCode.E, KeyCode.LeftShift), "一键放弃魂环归属按键（默认 LeftShift+E）");
            // M8 真身飞行波片 2：飞行键（节名/键名必须是字面量 —— 改写会绕过映射表两把源码锁）。
            // 默认 Y 的依据：原版占 F/G/V/C/X（交互/轮盘/自动拾取/切换行走/坐下），我方占
            // Z/B/N/J/K/L/I/O/P（魂技九槽）+ U（开启武魂）+ H（吸收），Alt+1~Alt+6 被食物/箭矢快捷占用；
            // 字母键里只剩 Y 未被原版与本 Mod 占用。玩家在真身内按它切换起飞/降落。
            CfgFlightKey = BindLocal("按键", "飞行键", new KeyboardShortcut(KeyCode.Y), "武魂真身内切换起飞/降落（默认 Y；避开原版 F/G/V/C/X 与我方 Z）");
            CfgAnimBrowserKey = BindLocal("面板界面", "动作预览热键", KeyboardShortcut.Empty, "动作预览面板热键（默认不绑键，可通过 dd_animui 或手动改配置呼出）");
            CfgTunePanelKey = BindLocal("魂技", "精调面板键", new KeyboardShortcut(KeyCode.T), "精调（魂力投入）面板热键（默认 T；也可用 dd_tuneui 打开）");
            CfgAnimBrowserScale = BindLocal("面板界面", "动作预览缩放", 1.0f, "动作预览面板缩放（0.5~1.2，窗口游戏时可调小减少遮挡）");
            CfgSoundBrowserKey = BindLocal("面板界面", "声音预览热键", KeyboardShortcut.Empty, "声音预览面板热键（默认不绑键，可通过 dd_soundui 或手动改配置呼出）");
            CfgSoundBrowserScale = BindLocal("面板界面", "声音预览缩放", 1.0f, "声音预览面板缩放（0.4~1.3）");
            // 食物快捷栏 3 键（M6-04：默认 Alt+1/Alt+2/Alt+3 快速吃，对应食物槽 1/2/3）
            // 默认值真源 = 迁移规则表的 CurrentMainKey / CurrentModifier（单源：与 v8 迁移目标同一份，禁在绑定处另写 KeyCode）
            ShortcutDefaultRule[] foodQuickRules = { ConfigDefaultMigrationRules.FoodQuick1, ConfigDefaultMigrationRules.FoodQuick2, ConfigDefaultMigrationRules.FoodQuick3 };
            CfgFoodQuickKeys = new ConfigEntry<KeyboardShortcut>[FoodQuickbarRules.FoodSlotCount];
            for (int fi = 0; fi < CfgFoodQuickKeys.Length; fi++)
            {
                ShortcutDefaultRule foodRule = foodQuickRules[fi];
                KeyCode foodMain = ParseKeyCode(foodRule.CurrentMainKey, KeyCode.None);
                KeyCode foodMod = ParseKeyCode(foodRule.CurrentModifier, KeyCode.None);
                KeyboardShortcut foodShortcut = foodMod == KeyCode.None ? new KeyboardShortcut(foodMain) : new KeyboardShortcut(foodMain, foodMod);
                CfgFoodQuickKeys[fi] = BindLocal("按键", "食物快捷" + (fi + 1),
                    foodShortcut,
                    "第" + (fi + 1) + "食物快捷栏槽位吃键（默认 Alt+" + (fi + 1) + "）");
            }
            // 箭矢快捷栏 3 键（M6-05：默认 Alt+4/Alt+5/Alt+6 切箭，对应箭矢槽 1/2/3）
            ShortcutDefaultRule[] arrowQuickRules = { ConfigDefaultMigrationRules.ArrowQuick1, ConfigDefaultMigrationRules.ArrowQuick2, ConfigDefaultMigrationRules.ArrowQuick3 };
            CfgArrowQuickKeys = new ConfigEntry<KeyboardShortcut>[FoodQuickbarRules.ArrowSlotCount];
            for (int ai = 0; ai < CfgArrowQuickKeys.Length; ai++)
            {
                ShortcutDefaultRule arrowRule = arrowQuickRules[ai];
                KeyCode arrowMain = ParseKeyCode(arrowRule.CurrentMainKey, KeyCode.None);
                KeyCode arrowMod = ParseKeyCode(arrowRule.CurrentModifier, KeyCode.None);
                KeyboardShortcut arrowShortcut = arrowMod == KeyCode.None ? new KeyboardShortcut(arrowMain) : new KeyboardShortcut(arrowMain, arrowMod);
                CfgArrowQuickKeys[ai] = BindLocal("按键", "箭矢快捷" + (ai + 1),
                    arrowShortcut,
                    "第" + (ai + 1) + "箭矢快捷栏槽位切换键（默认 Alt+" + (ai + 4) + "）");
            }
            CfgAffixMax = BindRule("词缀", "最大词缀数", Affix.MaxAffixCap, "单只怪物最大词缀数（含精英加成；出厂 = " + Affix.MaxAffixCap + " = 百万年档上限，低于此值会截断高年份档）");
            CfgResCap = BindRule("词缀", "单系抗性上限", 60f, "单系抗性上限（%，防御系武魂后续可突破）");
            CfgCrossbowLow = BindRule("武魂武器", "弩低级射击间隔", 2.0f, "弩 1 级时的射击间隔（秒）");
            CfgCrossbowHigh = BindRule("武魂武器", "弩满级射击间隔", 0.6f, "弩 99 级时的射击间隔（秒）");
            CfgCrossbowSingleClick = BindRule("武魂武器", "弩需单击射击", true, "弩是否必须单击才射击（true=不能按住连发，弓保持连射优势）");
            CfgBowDrawFactor = BindRule("武魂武器", "拉弓时间系数", 0.5f, "弓武魂拉弓时间 = 原版 × 该系数（0.5 = 快一倍）");
            CfgBowHastePerRing = BindRule("武魂武器", "每环射速加成", 0.08f, "弓/弩每吸收一个魂环提升的射速（0.08=每个魂环 +8%）");
            CfgBowHastePerLevel = BindRule("武魂武器", "每级射速加成", 0.004f, "弓/弩每级提升的射速（0.004=每级 +0.4%，62 级 +24.8%）");
            // S18（2026-12-17 尘拍板 B07）：旧键「每次射击魂耗」留给弓（键名字面量不改，只改描述语义，免迁移）；
            // 弩改读新键「弩每次射击魂耗」；法杖 W10 按觉醒定死的 7 个档位各一个独立键。
            // 8 个全是全新键（老 cfg 里不存在）⇒ 不进 cfg 默认值迁移表（v9 由 S17 升好），BepInEx 首绑写出厂值。
            CfgBowSpiritCost = BindRule("武魂武器", "每次射击魂耗", WeaponSpiritCostRules.DefaultBowCost, "弓武魂每次射击消耗魂力（不消耗箭矢）；弩的魂耗改由「弩每次射击魂耗」控制");
            CfgCrossbowSpiritCost = BindRule("武魂武器", "弩每次射击魂耗", WeaponSpiritCostRules.DefaultCrossbowCost, "弩武魂每次射击消耗魂力（不消耗弩箭）");
            CfgStaffFireballSpiritCost = BindRule("武魂武器", "火球杖施法魂耗", WeaponSpiritCostRules.DefaultFireballCost, "W10 火球杖（档 0）每次施放消耗魂力（一次出弹事件 1 份）");
            CfgStaffIceShardsSpiritCost = BindRule("武魂武器", "冰锥杖施法魂耗", WeaponSpiritCostRules.DefaultIceShardsCost, "W10 冰锥杖（档 1）每枚冰锥消耗魂力（按住连射每 0.2 秒一枚，各扣 1 份）");
            CfgStaffLightningSpiritCost = BindRule("武魂武器", "雷电杖施法魂耗", WeaponSpiritCostRules.DefaultLightningCost, "W10 雷电杖（档 2）每次齐射消耗魂力（12 弹齐射只扣 1 份）");
            CfgStaffClusterbombSpiritCost = BindRule("武魂武器", "集束杖施法魂耗", WeaponSpiritCostRules.DefaultClusterbombCost, "W10 集束杖（档 3）每次施放消耗魂力（命中分裂的 12 碎片不另扣）");
            CfgStaffFrostOrbsSpiritCost = BindRule("武魂武器", "霜球杖施法魂耗", WeaponSpiritCostRules.DefaultFrostOrbsCost, "W10 霜球杖（档 4）每次施放消耗魂力");
            CfgStaffThunderBloodSpiritCost = BindRule("武魂武器", "雷血杖施法魂耗", WeaponSpiritCostRules.DefaultThunderBloodCost, "W10 雷血杖（档 5）每次施放消耗魂力");
            CfgStaffSpiritCallerSpiritCost = BindRule("武魂武器", "唤灵杖施法魂耗", WeaponSpiritCostRules.DefaultSpiritCallerCost, "W10 唤灵杖（档 6）每次施放消耗魂力");
            CfgBoneLock = BindRule("魂骨", "剥离重装锁秒数", 5f, "剥离魂骨后同部位不能重装的秒数");
            CfgBoneOverweight = BindRule("魂骨", "剥离后超重秒数", 5f, "剥离魂骨后的超重持续秒数");

            // ---------- 生成与联机规则数值（房主锁定） ----------
            CfgYearSkew = BindRule("怪物年份", "年份随机偏向", MonsterScalingRules.DefaultYearSkew, "年份随机偏向：1=均匀，越大越偏向低年份（出厂 3.0，2026-12-17 拍板）");
            // 九大生态默认区间统一取自 Core 常量，避免与 MonsterScalingRules 双写维护
            CfgYearRangeMeadows = BindRule("怪物年份", "青青草原", MonsterScalingRules.DefaultMeadowsRange, "普通min-max,精英min-max");
            CfgYearRangeBlackForest = BindRule("怪物年份", "黑森林", MonsterScalingRules.DefaultBlackForestRange, "普通min-max,精英min-max");
            CfgYearRangeSwamp = BindRule("怪物年份", "沼泽", MonsterScalingRules.DefaultSwampRange, "普通min-max,精英min-max");
            CfgYearRangeMountain = BindRule("怪物年份", "高山", MonsterScalingRules.DefaultMountainRange, "普通min-max,精英min-max");
            CfgYearRangePlains = BindRule("怪物年份", "平原", MonsterScalingRules.DefaultPlainsRange, "普通min-max,精英min-max");
            CfgYearRangeMistlands = BindRule("怪物年份", "迷雾之地", MonsterScalingRules.DefaultMistlandsRange, "普通min-max,精英min-max");
            CfgYearRangeAshlands = BindRule("怪物年份", "灰烬之地", MonsterScalingRules.DefaultAshlandsRange, "普通min-max,精英min-max");
            CfgYearRangeDeepNorth = BindRule("怪物年份", "极北之地", MonsterScalingRules.DefaultDeepNorthRange, "普通min-max,精英min-max（终局生态：30万-45万年，精英 50万-150万年；精英可出百万年档）");
            CfgYearRangeOcean = BindRule("怪物年份", "海洋", MonsterScalingRules.DefaultOceanRange, "普通min-max,精英min-max");
            CfgHpCurve = BindRule("怪物年份", "生命对数系数", 0.35f, "怪物生命倍率 = 1 + 系数 × log10(年份/10)");
            CfgDmgCurve = BindRule("怪物年份", "伤害对数系数", 0.15f, "怪物伤害倍率 = 1 + 系数 × log10(年份/10)");
            // S17 ③（2026-12-17 尘拍板）：年份→体型线性涨到上限 1.25（全新键 ⇒ 不进 cfg 默认值迁移表；
            // 数值类 BindRule 跟房主同步，符合 A14 口径）。地区下限年 -> 1.0、上限年 -> 本值；
            // 精英体型 ×1.15 与年份体型取大不叠乘；设 1 = 关闭年份体型成长。
            CfgYearScaleMax = BindRule("怪物年份", "年份体型上限", MonsterScalingRules.DefaultYearScaleMax, "年份→体型线性上限：地区下限年 1.0、上限年取该值（默认 1.25；精英体型 ×1.15 与年份体型取大不叠乘；1=关闭年份体型成长）");
            // S19 ②（2026-12-17 尘拍板）：精英生命/伤害独立倍率（全新键 ⇒ 不进迁移表；数值类 BindRule 房主同步）。
            // 与年份 HpMult/DmgMult × 词缀加成 乘算叠加；不碰原版星级 m_level（避免经验×5.5 爆炸）；键=1 与旧行为逐点相同。
            CfgEliteHpMult = BindRule("怪物年份", "精英生命倍率", MonsterScalingRules.DefaultEliteHealthMult, "精英怪最大生命倍率（在「年份倍率 × 词缀加成」之后再乘；默认 1.5；1 = 不额外加血）");
            CfgEliteDmgMult = BindRule("怪物年份", "精英伤害倍率", MonsterScalingRules.DefaultEliteDamageMult, "精英怪伤害倍率（在「年份倍率 × 词缀加成」之后再乘；默认 1.3；1 = 不额外加伤）");

            CfgAffixTiers = BindRule("词缀", "各档词缀数量", Affix.DefaultTierSpec, string.Join("/", MonsterScalingRules.RingTierNames) + " 的词缀数量区间（逗号分隔 " + MonsterScalingRules.RingTierNames.Length + " 段，逐位对应年份档；段数不符或格式非法时整串回退出厂默认并告警）");
            CfgAffixElite = BindRule("词缀", "精英额外词缀", Affix.DefaultEliteSpec, "精英怪额外词缀区间");
            // 词缀分档帽（year2/affix-tiercap，2026-12-03 尘拍板）：十万年精英回封 6、百万年独享 7。
            // 全新键（老 cfg 里不存在）⇒ BepInEx 首绑写出厂值，无需迁移规则；先按档帽钳再按最大词缀数钳（两帽取小）。
            CfgAffixTierCaps = BindRule("词缀", "各档词缀帽", Affix.DefaultTierCapSpec, string.Join("/", MonsterScalingRules.RingTierNames) + " 的各档词缀数上限（逗号分隔 " + MonsterScalingRules.RingTierNames.Length + " 段，每段一个数字；先按档帽钳再按最大词缀数钳，两帽取小；非法串回退出厂默认并告警）");

            CfgSwDmgBase = BindRule("武魂武器", "基础伤害", 8f, "武魂武器基础伤害");
            CfgSwDmgPerLevel = BindRule("武魂武器", "每级伤害", 1.1f, "每级伤害");
            CfgSwDmgPerRing = BindRule("武魂武器", "每环伤害", 5f, "每个魂环伤害");
            CfgSwDmgPerMastery = BindRule("武魂武器", "每点契合度伤害", 0.35f, "每点契合度伤害");
            CfgArmorBase = BindRule("武魂武器", "护甲基础值", 4f, "武魂护甲基础值");
            CfgArmorPerLevel = BindRule("武魂武器", "每级护甲", 0.5f, "每级护甲");
            CfgArmorPerRing = BindRule("武魂武器", "每环护甲", 1.5f, "每个魂环护甲");

            CfgBoneHpBase = BindRule("魂骨", "每部位基础生命", 4f, "魂骨每部位基础生命%（头骨另有加成）");
            CfgBoneDmgBase = BindRule("魂骨", "每部位基础伤害", 3f, "魂骨每部位基础伤害%");
            CfgBoneHpPerYear = BindRule("魂骨", "每年生命加成", 0.00025f, "魂骨每 1 年增加生命%（8 万年上限 20%）");
            CfgBoneDmgPerYear = BindRule("魂骨", "每年伤害加成", 0.00017f, "魂骨每 1 年增加伤害%");
            CfgBoneDropRate10k = BindRule("魂骨", "万年掉落率", RingContainerRules.BoneDropRate10kDefault, "10,000-99,999 年怪物掉落魂骨概率（与十万年/魂兽王档取最大，非叠加）");
            CfgBoneDropRate100k = BindRule("魂骨", "十万年掉落率", RingContainerRules.BoneDropRate100kDefault, "100,000 年以上怪物掉落魂骨概率（默认必掉）");
            CfgBoneDropRateBeastKing = BindRule("魂骨", "魂兽王掉落率", RingContainerRules.BoneDropRateBeastKingDefault, "精英且 3-4 词缀的魂兽王掉落魂骨概率（无年份门槛，与其它档取最大）");

            CfgSkillYearStepPct = BindRule("魂技", "年限倍率步长", ConfigDefaultMigrationRules.YearMulStepPct.CurrentValue, "魂环年限对魂技的倍率：+15%/10倍(十年×1.00…十万年×1.60)");
            CfgSkillYearMaxPct = BindRule("魂技", "年限倍率上限", ConfigDefaultMigrationRules.YearMulMaxPct.CurrentValue, "魂环年限倍率加成上限（%，默认 60 = 十万年 ×1.60 封顶）");
            // M1-b（年份 = 质量）：总开关。关 = 效果块数值/半径/时长/召唤质量全部退回年限前口径（逐位旧行为）；
            // cfg 无热重载 ⇒ 改后重进世界生效（BepInEx 不重载；帮助文案按此口径写）。
            CfgSkillQualityYear = BindRule("魂技", "年份质量", true, "年份作为效果质量：护盾/增益/减益幅度、治疗量、半径、增益时长、召唤物生命与出伤按年限倍率曲线放大（改后重进世界生效）");
            // C 波 · S4 · C3（伤害重定向）：总开关（A2：防拆家的旋钮 = 本开关 + count 默认 2）。
            // 关 = 两变体都不生效（退回旧行为：伤害全自己吃）；cfg 无热重载 ⇒ 改后重进世界生效。
            CfgDamageRedirectEnabled = BindRule("魂技", "伤害重定向", true, "伤害重定向总开关：开 = 荆棘领域（受伤时分给周围的怪）/ 工坊领域（转给附近的己方建筑）生效；关 = 完全退回旧行为，伤害全部自己承受（改后重进世界生效）");
            CfgPassiveDiminish = BindRule("魂技", "词缀被动衰减", 0.7f, "魂环词缀越多、被动的属性加成越低：系数 = PassiveDiminish^(词缀数-1)");
            CfgPassiveValueScale = BindRule("魂技", "被动数值总倍率", 1.5f, "被动词缀原生加成的全局倍率（1 = 完全按数据表数值，不额外放大）");
            // 文本口径 = 实现口径（PassiveEngine.Accumulate 的 rank[slot] 计数）：同一加成维度第 k 次出现 × 系数^(k-1)。
            // 计数只在常驻类（permanent/true_body_link）条目间共享；conditional/event/aura 各自独立计数，带 scope_tag 的流派修饰另走 EvaluateScopeModifier。
            CfgPassiveTypeDiminish = BindRule("魂技", "多类型被动衰减", 0.7f, "同一加成维度（同一属性）第 k 次出现乘 PassiveTypeDiminish^(k-1)（首次×1.00、第2次×0.70、第3次×0.49……）；计数只在常驻类（permanent/true_body_link）被动之间共享，条件/事件/光环被动与带 scope_tag 的流派修饰各自独立计数");
            CfgElementBonusPct = BindRule("魂技", "元素附加伤害", 20f, "元素词缀魂技在保留 100% 主体伤害外额外附带的元素伤害百分比（%）");
            CfgPersistCooldowns = BindRule("魂技", "冷却跨世界保留", false, "重进世界后是否保留魂技剩余冷却（true 时按槽位存入角色存档）");
            // 尘拍板 2026-11-29 暂时隐藏试放；玩家包默认关；dev 验证设 true 后重启（cfg 无热重载）
            CfgForgeTrialCastVisible = BindLocal("魂技工坊", "显示试放按钮", false, "魂技工坊「试放」按钮是否显示（尘拍板 2026-11-29 暂时隐藏：玩家包默认关；dev 验证设 true 后重启生效，cfg 无热重载）");
            // M8-03 ui3：演出精调面板管理员门禁（默认房主/管理员可开，关掉后所有玩家可开）
            CfgPresTuningAdminOnly = BindRule("演出", "精调面板限管理员", true, "演出精调面板是否仅限房主/管理员使用（true=默认；false=所有玩家可开）");
            CfgBuffsEnabled = BindRule("增益效果", "自定义增益开关", true, "是否启用自定义增益/减益系统（M8 批次 3）");
            CfgBuffCritCapPct = BindRule("增益效果", "暴击率上限", 100f, "暴击率上限（%，对所有来源的暴击率封顶）");
            CfgBuffAtkSpeedCapPct = BindRule("增益效果", "攻速上限", 100f, "攻速上限（%，对所有来源的攻速加成封顶）");
            CfgShieldMaxPct = BindRule("增益效果", "护盾上限占比", 80f, "ShieldHP 累计吸收护盾上限占最大生命百分比（%）");

            CfgMasteryHit = BindRule("契合度", "每次命中", 0.02f, "命中加契合度");
            CfgMasteryKill = BindRule("契合度", "每次击杀", 0.5f, "击杀加契合度");
            CfgSpiritVfx = BindRule("武魂", "真身魂兽虚影", true, "武魂真身是否生成魂兽虚影（关闭可避免一条 CharacterAnimEvent 的日志报错）");
            // S20/A14（2026-12-17 尘拍板）：脚下平台小环＝纯视觉开关 ⇒ BindLocal（本地、不同步；板本体功能不受影响）。
            CfgFootPlatformVfx = BindLocal("魂技", "脚下平台小环", true, "脚下平台（空中漫步/水上行走）每 0.5 秒一圈的小环视觉（关 = 板本体照常工作，只是不再冒圈）");
            // 已弃用：洗练 v2 起恒允许已吸环玩家洗练（2026-12-17 尘拍板）——绑定保留不删（不动 Bind/展开键计数），
            // AwakenRerollRules.CanReroll 已不再读它拦人；语义改由「洗练 = 清技+清环+换魂+等级钳10」承接。
            // 洗练放宽（房主规则锁，历史语义：默认只允许「未吸收首个魂环前」洗练）
            CfgAllowRerollAfterRing = BindRule("武魂洗练", "吸环后允许洗练", false, "房主规则锁：开启后已吸收魂环也可洗练武魂（默认仅未吸收魂环前可洗）");
            // W16 天工锤建造实耗口径（房主规则锁）
            CfgW16BuildWoodStoneScale = BindRule("武魂武器", "天工锤省材系数", 0.5f, "W16 天工锤省材折算系数兑底（仅 A01/A07 无 apply_buff 数值源时使用；A03/A06/A09 由 payload build_cost_scale_pct 驱动）");
            CfgW16BuildBuffSeconds = BindRule("武魂武器", "天工锤省材秒数", 20f, "W16 天工锤主动技省材状态兑底持续秒数（A01/A07 无 apply_buff 时使用）");
            // D 波 · S1（共享骨架）：制作工坊四键（A8 拍板全要）。全部 admin-only 房主规则锁；
            // 四项能力 = 免台制作 / 瞬间完成 / 升级上限 / 匠神附体（D1/D4/D5/D6，能力账本 CraftWorkshopLedger）。
            CfgCraftMasterSwitch = BindRule("武魂武器", "天工锤制作总开关", true, "D 波制作工坊总开关：关 = W16_A01a/A05a/A06a/A07a 四条制作能力一律不生效（免台制作 / 瞬间完成 / 升级上限 / 匠神附体），技能照常放但只出提示");
            CfgCraftUpgradeBonus = BindRule("武魂武器", "天工锤升级上限", CraftAutomationRules.DefaultUpgradeBonus, "D 波超限锻造（W16_A06a）：装备升级上限加成，钳 0~3（默认 1；0 = 等同关闭）");
            CfgCraftDurabilityMultiplier = BindRule("武魂武器", "天工锤耐久倍率", CraftAutomationRules.DefaultDurabilityMultiplier, "D 波天工造物（W16_A03a）：开关期内造出的装备耐久上限倍率，钳 1~3（默认 2；1 = 等同关闭）");
            CfgCraftCostScale = BindRule("武魂武器", "天工锤制作省材系数", CraftAutomationRules.DefaultCostScale, "D 波省材建造（W16_A04a）：开关期内**制作**的实扣材料系数，钳 0.1~1（默认 0.5；1 = 等同关闭；建造侧仍由 w16_build 管）");
            CfgBeastFormSeconds = BindRule("武魂", "附体持续秒数", 0f, "兽武魂附体持续秒数；0=永久（开关式）");
            CfgBeastFormCooldown = BindRule("武魂", "附体收放冷却", 1f, "兽武魂收放冷却秒数（0 = 无冷却）");
            // 工单 truebody-cfg：武魂真身时长/冷却（默认值取自 TrueBodyRules canon 常量，运行时经 BalanceClampRules 钳位）
            CfgTrueBodySeconds = BindRule("武魂", "真身持续秒数", TrueBodyRules.DurationSeconds, "武魂真身持续秒数（最小 1，默认 300；改后需重启游戏）");
            CfgTrueBodyCooldownSeconds = BindRule("武魂", "真身冷却秒数", TrueBodyRules.CooldownSeconds, "武魂真身冷却秒数（最小 0，默认 600；改后需重启游戏）");
            BindSoulGrowthConfig();
            CfgSpiritPhantomMode = BindLocal("虚影视觉", "拟态模式", "phantom", "武魂拟态（虚影替身）三态：phantom=仅虚影（默认：附体=虚影亮相+染色+放大，无局部部件）/ parts=仅局部部件（诊断）/ both=部件+虚影（诊断 A/B）");
            CfgPhantomHoldSeconds = BindLocal("虚影视觉", "虚影驻留秒数", PhantomRules.DefaultHoldSeconds, "开魂亮相虚影满尺寸驻留秒数（从扩大 0.25s 完成起算，区间口径 0.5~0.8s；渐入 0.5s + 驻留 + 渐出 0.8s；越界自动收敛到 0.1~30）");
            CfgPhantomVolume = BindLocal("虚影视觉", "虚影音量", 0.8f, "虚影（武魂拟态）吼叫音量（0~1；兽武魂开魂即怪物本体叫声）");
            CfgPhantomSoundThrottleSeconds = BindLocal("虚影视觉", "叫声间隔秒数", 0.8f, "虚影叫声最小间隔秒数（窗口内新叫声跳过但虚影照常显现；0=不节流）");
            CfgPhantomAlpha = BindLocal("虚影视觉", "虚影透明度", 0.50f, "虚影（武魂拟态）目标 alpha（原版颜色真透明；单一全局变量驱动，随生命周期渐变乘算；越界自动收敛到 0.05~1.0）");
            CfgPhantomMaterialOverride = BindLocal("虚影视觉", "材质覆盖开关", true, "虚影（武魂拟态）材质覆盖开关：true=幽灵单色半透材质（默认）；false=保留原版材质仅挂生命周期/锚点（渲染根因 A/B 定位工装）");
            CfgPhantomForceFallbackShader = BindLocal("虚影视觉", "强制备胎着色器", false, "虚影（武魂拟态）透明主体 shader 强制备胎开关：false=auto（Standard 真透明优先，取不到回落 Sprites/Default）；true=强制 Sprites/Default（混合写死天然 alpha，供 A/B 诊断）");
            CfgPhantomSmallBeastPlayerFactor = BindLocal("虚影视觉", "小型兽放大系数", PhantomRules.SmallBeastPlayerFactor, "小型兽虚影放大系数（worldH = 玩家参考身高 1.8m × 此值；仅对本体小于玩家身高的小型兽生效，Boss/大型兽恒原大；越界自动收敛到 0.1~20）");
            CfgPhantomRingFloatHeight = BindLocal("虚影视觉", "魂环浮起高度", SpiritRingFloatRules.DefaultFloatHeightMeters, "主动魂技释放时对应魂环浮起的目标高度（米，越界自动收敛到 0.3~3.0）");
            CfgPhantomRingFloatRadius = BindLocal("虚影视觉", "魂环浮起半径", SpiritRingFloatRules.DefaultFloatRadiusMeters, "主动魂技释放时对应魂环浮起的目标半径（米，越界自动收敛到 0.3~1.5）");
            CfgPhantomRingFloatHoldSeconds = BindLocal("虚影视觉", "魂环浮起驻留", SpiritRingFloatRules.DefaultHoldSeconds, "魂环浮起驻留秒数（越界自动收敛到 0~5）");
            CfgPhantomRingGlowPulse = BindLocal("虚影视觉", "魂环浮起脉冲", true, "魂环浮起时年份色 glow 亮起脉冲开关（关=恒满亮仅随回落渐隐）");

            CfgSharedXpRadius = BindRule("联机", "经验共享半径", 60f, "联机协同击杀经验共享半径（米）");
            CfgLootProtectSeconds = BindRule("魂环", "掉落保护秒数", 30f, "击杀掉落魂环与魂骨的归属保护期（秒）");
            CfgRingDespawnSeconds = BindRule("魂环", "魂环消散秒数", 120f, "地上未封存魂环自动消散时长（秒，吸收占用期间暂停）");

            // T-lang：界面语言（尘拍板：auto / zh / en，BindLocal 每人自选）。
            // auto = 跟随 Valheim 游戏语言设置（英文系→英文，其余→中文，与旧硬编码 false 在中文端完全等价）；
            // zh / en = 强制。越界值一律收敛 auto（手改 cfg 写错不允许把界面搞成非预期）。
            // cfg 无热重载——但本键例外：F1 配置管理器写入会触发 SettingChanged（见下），当场重算，不必重启。
            CfgUiLanguage = BindLocal("界面", "语言", UiLanguageRules.ModeAuto,
                "界面语言：auto = 跟随 Valheim 游戏语言设置（英文系显示英文、其余显示中文，默认）；zh = 强制中文；en = 强制英文。改后当场生效；auto 在游戏内切游戏语言后约 1 秒内跟上。",
                new AcceptableValueList<string>(UiLanguageRules.Tokens));
            // T-lang：UseEnglish 脱离硬编码。两个求值时机：
            //   ① 启动（下面这一行）：Awake 阶段 Valheim 的 Localization 可能还没初始化，故意传 allowGameQuery=false
            //      → auto 先按中文保守落地（不会因为读到游戏侧默认值 "English" 就把中文玩家刷成英文）；
            //   ② 帧循环首次可查（Update 里的按秒复查）+ F1 改值（SettingChanged）。
            CfgUiLanguage.SettingChanged += (sender, args) => RefreshUiLanguage(true);
            RefreshUiLanguage(false);
            SoulBoneRules.HpBaseReader = () => CfgBoneHpBase != null ? CfgBoneHpBase.Value : 4f;
            SoulBoneRules.HpPerYearReader = () => CfgBoneHpPerYear != null ? CfgBoneHpPerYear.Value : 0.00025f;
            SoulBoneRules.DmgBaseReader = () => CfgBoneDmgBase != null ? CfgBoneDmgBase.Value : 3f;
            SoulBoneRules.DmgPerYearReader = () => CfgBoneDmgPerYear != null ? CfgBoneDmgPerYear.Value : 0.00017f;
            // 词缀档位串/精英额外串解析失败的一次性告警口（Core 零 BepInEx 依赖，只能由宿主回写日志）：
            // 非法串整串回退出厂默认并告警，详见 Affix.ParseTierSpec 的 UsedFallback/Reason 口径。
            Affix.WarningSink = delegate (string message)
            {
                if (Log != null) Log.LogWarning(message);
            };
            // F5（2026-12-17）账本非有限数值拒收告警口（同 Affix.WarningSink 范式，Core 零 BepInEx 依赖）。
            StatusLedger.WarningSink = delegate (string message)
            {
                if (Log != null) Log.LogWarning(message);
            };
            // 魂骨被动 UI 文案（Core BonePassiveText）的告警口（同 Affix.WarningSink 范式，Core 零 BepInEx 依赖）：
            // 来源 token 本地化回调抛异常时由宿主回写日志（Gate b：不得静默吞）。
            BonePassiveText.WarningSink = delegate (string message)
            {
                if (Log != null) Log.LogWarning(message);
            };
            WuhunData.EnsureLoaded();
            JotunnItems.HookEarly();
            RingCaps = ParseCaps(CfgRingCaps.Value);
            ApplyRankTitleConfig();
            // 治理配置绑定（2026-12-22 v12 批从 Awake 挪到这里）：必须排在
            //   ① 本方法尾部 PruneOrphanedConfigEntries 之前——否则这 115 个键在清理时刻尚无绑定，
            //      会被 BepInEx 当孤儿计入并 Clear，玩家自定义值静默回出厂（参数契约 §1024 灭值债）；
            //   ② MigrateLegacyConfigDefaults 之前——积分额度/分母 6 键的 v12 迁移规则要按真条目迁。
            // RingCaps 快照在本行上方已解析（BindIntegralDenominators 只挂延迟求值的 CapForSlot 委托）。
            SkillGovernanceConfig.Bind(this);
            SkillGovernanceConfig.BindIntegralDenominators(this);
            SkillGovernanceConfig.BindPassiveRates(this);
            // 顺序锁（xUnit 源码锁盯住先后）：① 旧键值搬迁 → ② 默认值版本迁移 → ③ 孤儿清理 → ④ 统一落盘。
            // 先搬后迁：搬过来的值可能是玩家自定义（迁移不该动）或仍是旧出厂默认（迁移该升级）；
            // 若先跑默认值迁移，此刻新键还只是代码默认值，迁移判定会看错对象（拿代码默认值当玩家值）。
            // 读失败时四步全跳过、整份不落盘（r2 P1）：此时内存里的新键只是代码默认值，一旦落盘，
            // 下次启动就会判成「新旧都有 → 新值优先清旧」，玩家旧值全灭；旧 cfg 原样留着，下次启动重试。
            if (legacyReadFailed)
            {
                Log.LogWarning("[Config] 本次启动读不到旧 cfg：跳过键名搬迁/默认值迁移/孤儿清理，且整份不落盘（旧 cfg 原样保留，下次启动重试）。");
                return;
            }

            MigrateLegacyConfigKeys(legacyRawValues);
            MigrateHostReviewFlag(legacyRawValues);
            MigrateLegacyConfigDefaults();
            // 默认值迁移可能改写 [魂环] 各槽吸收上限，而 RingCaps 快照已在绑定阶段按旧值解析完毕：
            // 这里按迁移后的值重算一次，否则升级当次会话仍用旧上限（第 9 槽 10 万），百万年环当次吸不了、要再启一次才生效。
            RingCaps = ParseCaps(CfgRingCaps.Value);
            PruneOrphanedConfigEntries();
            // 兜底统一落盘：上面三步都可能因「无需改动」提前返回，这里保证新键与已搬值一次性写进文件。
            // 此时自动落盘还是关的（BindConfig 的 try/finally 负责恢复），所以这是本次唯一一次写盘。
            // cfg 只读/被占用会抛 UnauthorizedAccessException：包 try/catch，失败置旗标让 TryPersistConfig 门禁接管本会话，Mod 其余初始化照常。
            try
            {
                Config.Save();
            }
            catch (Exception e)
            {
                ConfigMigrationFailed = true;
                Log.LogWarning("[Config] 统一落盘失败（" + e.Message + "）：本次会话配置改动不持久化，下次启动重试迁移。");
            }
        }

        // 工单 cfg-zh：读原始 cfg 文本，给旧键搬迁做快照。
        // 返回 null = 读失败（调用方必须保守停机）；返回空数组 = 文件不存在/首次启动（无旧值可搬，属正常）。
        private string[] ReadConfigFileLines()
        {
            try
            {
                if (Config == null) return Array.Empty<string>();
                string path = Config.ConfigFilePath;
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Array.Empty<string>();
                return File.ReadAllLines(path);
            }
            catch (Exception e)
            {
                Log.LogWarning("[Config] 读旧 cfg 快照失败（跳过键名搬迁）：" + e.Message);
                return null;
            }
        }

        // 工单 cfg-zh：按 ConfigLocalizationRules 映射表把旧英文键的值搬到新中文键，并清掉旧键。
        // 判定四分支全在 Core（旧有新无→搬值；新旧都有→新值优先清旧；只新/都无→不动），宿主只执行动作。
        private void MigrateLegacyConfigKeys(IDictionary<string, string> legacyRawValues)
        {
            if (legacyRawValues == null || legacyRawValues.Count == 0)
            {
                DropLocalizedLegacyOrphans();
                return;
            }

            int moved = 0, dropped = 0, targetMissing = 0, badValue = 0;
            var mappings = ConfigLocalizationRules.Mappings;
            // 自动落盘已由 BindConfig 在第一条 Bind 之前关掉（r2 P2），本方法不用再管开关；
            // 所有搬值完成后由调用方统一 Config.Save() 一次。
            for (int i = 0; i < mappings.Count; i++)
            {
                ConfigLocalizationMapping mapping = mappings[i];
                string rawValue;
                bool oldPresent = legacyRawValues.TryGetValue(ConfigLocalizationRules.SnapshotKey(mapping.OldSection, mapping.OldKey), out rawValue);
                bool newPresent = legacyRawValues.ContainsKey(ConfigLocalizationRules.SnapshotKey(mapping.NewSection, mapping.NewKey));
                ConfigKeyMigrateAction action = ConfigLocalizationRules.Decide(oldPresent, newPresent);
                if (action == ConfigKeyMigrateAction.None) continue;

                if (action == ConfigKeyMigrateAction.MoveValue)
                {
                    ConfigEntryBase target = FindLiveConfigEntry(mapping.NewSection, mapping.NewKey);
                    // 目标没绑上 → 跳过搬值（不在错误的地方硬写）。该分支理论上不可达：目标键都是本方法前面刚绑过的；
                    // 若真发生，旧键仍会被随后的 DropLocalizedLegacyOrphans / 孤儿清理统一收走，不在本行承诺「旧键保留」。
                    if (target == null) { targetMissing++; continue; }
                    // SetSerializedValue 内部吞解析异常（搬不动也不 throw，直接调会虚报 moved、badValue 恒 0）。
                    // 搬值前先借 TomlTypeConverter 试解析：坏值显式判出，计 badValue 并跳过，新键保持默认值。
                    try
                    {
                        TomlTypeConverter.ConvertToValue(rawValue, target.SettingType);
                    }
                    catch (Exception e)
                    {
                        badValue++;
                        Log.LogWarning("[Config] 旧键 " + mapping.OldFullKey + " 的值无法解析（" + e.Message + "），保持新键默认值。");
                        continue;
                    }
                    target.SetSerializedValue(rawValue);
                    moved++;
                }
                else
                {
                    dropped++;
                }
            }

            // 旧英文键已无代码绑定，在 BepInEx 里属于「孤儿条目」；精确剔映射表内的旧键，其余孤儿由 Prune 统一处理。
            // 真正的落盘统一由调用方（BindConfigEntries 尾部）做一次，保证「要么全部生效、要么一个字节未动」。
            int orphansDropped = DropLocalizedLegacyOrphans();
            Log.LogInfo("[Config] 旧键→新键：搬值 " + moved + " 项；新键已在 cfg 中而丢弃旧值 " + dropped + " 项；清掉旧键 "
                + orphansDropped + " 项" + (targetMissing > 0 ? "；" + targetMissing + " 项新键未绑定（已跳过搬值）" : "")
                + (badValue > 0 ? "；" + badValue + " 项旧值无法解析（已跳过）" : "") + "。");
        }

        // 在已绑定的配置项里按中文节名/键名找目标条目（不新建；找不到返回 null 让调用方保守处理）
        // 遍历用 ConfigFile 自身实现的 IEnumerable<KeyValuePair<ConfigDefinition, ConfigEntryBase>>（GetConfigEntries 已标记过时）
        private ConfigEntryBase FindLiveConfigEntry(string section, string key)
        {
            if (Config == null) return null;
            foreach (KeyValuePair<ConfigDefinition, ConfigEntryBase> pair in Config)
            {
                ConfigDefinition definition = pair.Key;
                if (definition == null) continue;
                if (definition.Section == section && definition.Key == key) return pair.Value;
            }
            return null;
        }

        // 工单 cfg-zh：把映射表里的旧英文键从 BepInEx 的「孤儿条目」里精确剔除。
        // 旧键在改名后已无代码绑定，BepInEx 会把它们当孤儿继续留在 cfg 里（玩家会看到一模一样的两条）；
        // 只删映射表内的旧键，其余孤儿仍交给 PruneOrphanedConfigEntries 统一处理。
        private int DropLocalizedLegacyOrphans()
        {
            try
            {
                System.Collections.IDictionary orphans = GetOrphanedEntries();
                if (orphans == null || orphans.Count == 0) return 0;

                var stale = new List<ConfigDefinition>();
                var mappings = ConfigLocalizationRules.Mappings;
                foreach (System.Collections.DictionaryEntry item in orphans)
                {
                    ConfigDefinition definition = item.Key as ConfigDefinition;
                    if (definition == null) continue;
                    for (int i = 0; i < mappings.Count; i++)
                    {
                        if (mappings[i].OldSection == definition.Section && mappings[i].OldKey == definition.Key)
                        {
                            stale.Add(definition);
                            break;
                        }
                    }
                }
                for (int i = 0; i < stale.Count; i++) orphans.Remove(stale[i]);
                return stale.Count;
            }
            catch (Exception e)
            {
                Log.LogWarning("[Config] 清除旧英文键失败（不影响新键取值）：" + e.Message);
                return 0;
            }
        }

        // forge-audit §4.9：cfg 键改名 + 值翻转的 presence-based 一次性迁移。
        // 「允许玩家创造」→「服主审查」，老值取反搬新键（老 true→新 false、老 false→新 true）。
        // 不复用 ConfigLocalizationRules（无取反能力）与 ConfigDefaultMigrationRules（同键改默认值的版本闸）；
        // 走第三种迁移：改名 + 取反，presence-based（老键在才迁），老键随后由 PruneOrphanedConfigEntries 剔除。
        // 顺序锁：接线在键搬迁之后、孤儿清理之前（老键被剔前把取反值搬进新键，否则玩家旧设置静默丢）。
        private void MigrateHostReviewFlag(IDictionary<string, string> legacyRawValues)
        {
            if (legacyRawValues == null || legacyRawValues.Count == 0) return;

            string legacyRaw;
            legacyRawValues.TryGetValue(
                ConfigLocalizationRules.SnapshotKey(ConfigHostReviewMigrationRules.Section, ConfigHostReviewMigrationRules.LegacyKey),
                out legacyRaw);
            bool newPresent = legacyRawValues.ContainsKey(
                ConfigLocalizationRules.SnapshotKey(ConfigHostReviewMigrationRules.Section, ConfigHostReviewMigrationRules.NewKey));

            bool? migrated = ConfigHostReviewMigrationRules.ResolveMigratedValue(legacyRaw, newPresent);
            if (migrated == null) return;

            if (SkillGovernanceConfig.CfgHostReview == null)
            {
                Log.LogWarning("[Config] 服主审查新键未绑定，跳过「允许玩家创造」→「服主审查」取反迁移。");
                return;
            }

            SkillGovernanceConfig.CfgHostReview.Value = migrated.Value;
            Log.LogInfo("[Config] 「允许玩家创造」→「服主审查」取反迁移：老值 " + legacyRaw + " → 新值 " + (migrated.Value ? "true" : "false") + "。");
        }

        // 一次性默认值迁移：老 cfg 里有几个键在 M2（v2/v3）与怪物年份二期波 A（v4）调整过默认值，而 BepInEx 永远保留文件里的旧值，
        // 于是「仍是旧默认值」的条目被升级、玩家自定义过的条目原样保留。判定逻辑全在 Core 的 ConfigDefaultMigrationRules 里。
        private void MigrateLegacyConfigDefaults()
        {
            if (CfgBalanceDefaultsVersion == null) return;
            int storedVersion = CfgBalanceDefaultsVersion.Value;
            if (!ConfigDefaultMigrationRules.ShouldMigrate(storedVersion)) return;

            int migrated = 0;
            migrated += MigrateDefault(ConfigDefaultMigrationRules.DeepNorth, CfgYearRangeDeepNorth, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.BlackForest, CfgYearRangeBlackForest, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.Swamp, CfgYearRangeSwamp, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.Mountain, CfgYearRangeMountain, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.Plains, CfgYearRangePlains, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.Mistlands, CfgYearRangeMistlands, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.Ashlands, CfgYearRangeAshlands, storedVersion);
            // 极北同键第二条（v2 旧串先评、v4 中间态后评；两个旧串互不相同，不会互相误命中）
            migrated += MigrateDefault(ConfigDefaultMigrationRules.DeepNorthV4, CfgYearRangeDeepNorth, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.Ocean, CfgYearRangeOcean, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.RingCaps, CfgRingCaps, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.XpKillBase, CfgXpBase, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.XpCurveBase, CfgXpCurveBase, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.XpCurvePow, CfgXpCurvePow, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.SpiritBase, CfgSpiritBase, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.SpiritPerLevel, CfgSpiritPerLevel, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.SpiritRegen, CfgSpiritRegen, storedVersion);
            // 第 6 版（降回复方案 B）：每级回复 0.04 -> 0.015、每环回复 0.10 -> 0.04
            migrated += MigrateDefault(ConfigDefaultMigrationRules.SpiritRegenPerLevel, CfgSpiritRegenPerLevel, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.SpiritRegenPerRing, CfgSpiritRegenPerRing, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.YearMulStepPct, CfgSkillYearStepPct, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.YearMulMaxPct, CfgSkillYearMaxPct, storedVersion);
            // 第 5 版（词缀扩 6 档）：旧 5 段出厂串 -> 新 6 段；总数帽 6 -> 7
            migrated += MigrateDefault(ConfigDefaultMigrationRules.AffixTiers, CfgAffixTiers, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.AffixMax, CfgAffixMax, storedVersion);
            // 第 7 版（需求 truebody-v1 §B1/E6）：真身默认时长 25 -> 300。
            // 为什么这行不能漏（T4-a R1 致命项）：下面会**无条件**写 CfgBalanceDefaultsVersion = CurrentDefaultsVersion（现 13），
            // 此后 ShouldMigrate(9) 恒 false ⇒ 漏接的规则对整个生命周期**永久失效**，补接线也只能再升一版。
            // 接线面由此受 xUnit 源码锁（ConfigDefaultMigrationRulesTests.HostWiring_EveryRuleInTheTableIsActuallyMigrated）盯死：
            // 规则表里每一条都必须在 MigrateLegacyConfigDefaults 里有且只有一行 MigrateDefault 接线。
            migrated += MigrateDefault(ConfigDefaultMigrationRules.TrueBodyDuration, CfgTrueBodySeconds, storedVersion);
            // 第 8 版（2026-12-16 尘直接要求）：食物/箭矢快捷默认键 F1~F6 -> Alt+1~6。
            // 同 v7 口径：只有仍恰好等于旧出厂单键 F1~F6（且无任何修饰键）的条目才迁；玩家自定义的一律不动。
            migrated += MigrateDefault(ConfigDefaultMigrationRules.FoodQuick1, CfgFoodQuickKeys[0], storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.FoodQuick2, CfgFoodQuickKeys[1], storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.FoodQuick3, CfgFoodQuickKeys[2], storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.ArrowQuick1, CfgArrowQuickKeys[0], storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.ArrowQuick2, CfgArrowQuickKeys[1], storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.ArrowQuick3, CfgArrowQuickKeys[2], storedVersion);
            // 第 9 版（2026-12-17 尘拍板 · S17 生态批）：精英怪概率 0.08 -> 0.01、年份随机偏向 2.2 -> 3.0。
            // 同既有口径：只有仍恰好等于旧出厂值的条目才迁（玩家自定义的 0.05 / 2.5 等一律不动）。
            migrated += MigrateDefault(ConfigDefaultMigrationRules.EliteChance, CfgEliteChance, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.YearSkew, CfgYearSkew, storedVersion);
            // 第 10 版（2026-12-17 尘拍板 · S19 生态二批）：地区年份下限重构（普通下限 = 上一地区普通上限；青青草原不变、精英区间不动）。
            // 同既有口径：只有仍恰好等于旧出厂串的条目才迁（玩家自定义区间一律不动）。
            migrated += MigrateDefault(ConfigDefaultMigrationRules.BlackForestV10, CfgYearRangeBlackForest, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.SwampV10, CfgYearRangeSwamp, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.MountainV10, CfgYearRangeMountain, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.PlainsV10, CfgYearRangePlains, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.MistlandsV10, CfgYearRangeMistlands, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.AshlandsV10, CfgYearRangeAshlands, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.DeepNorthV10, CfgYearRangeDeepNorth, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.OceanV10, CfgYearRangeOcean, storedVersion);
            // 第 11 版（2026-12-17 尘批准 · 12 项堆叠链 F9 · D21 魂力回速①）：每级回复加成 0.015 -> 0.005。
            // 同既有口径：只有仍恰好等于旧出厂值的条目才迁（玩家自定义的 0.01/0.02 等一律不动）。
            migrated += MigrateDefault(ConfigDefaultMigrationRules.SpiritRegenPerLevelV11, CfgSpiritRegenPerLevel, storedVersion);
            // 第 12 版（2026-12-22 尘拍板 · 魂技工坊积分再平衡批）：6 个积分键旧出厂默认 -> 新默认
            // （额度 integral_basic_score 20->8 / integral_normal_year_base 3.4->6.5；
            //   分母 res_all_pct 40->16 / phys_res_pct 40->16 / crit_chance_pct 10->20 / attack_speed_pct 40->20）。
            // 同既有口径：只有仍恰好等于旧出厂值的条目才迁（玩家自定义过的值一律不动）。
            // 条目取用口 = SkillGovernanceConfig.QuotaEntry / IntegralDenominatorEntry（按 Core 键名常量/词表 wire 取，
            // 注意同名的 res_all_pct 在 [治理-被动费率] 段也有一个键——条目对象是唯一真源，不会误改被动费率键）。
            migrated += MigrateDefault(ConfigDefaultMigrationRules.IntegralBasicScore, SkillGovernanceConfig.QuotaEntry(SkillIntegralQuotaValues.KeyBasicScore), storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.IntegralNormalYearBase, SkillGovernanceConfig.QuotaEntry(SkillIntegralQuotaValues.KeyNormalYearQuotaBase), storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.IntegralDenomResAllPct, SkillGovernanceConfig.IntegralDenominatorEntry("res_all_pct"), storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.IntegralDenomPhysResPct, SkillGovernanceConfig.IntegralDenominatorEntry("phys_res_pct"), storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.IntegralDenomCritChancePct, SkillGovernanceConfig.IntegralDenominatorEntry("crit_chance_pct"), storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.IntegralDenomAttackSpeedPct, SkillGovernanceConfig.IntegralDenominatorEntry("attack_speed_pct"), storedVersion);
            // 第 13 版（mp-client-restrict-relax，2026-12-31 尘拍板）：客机限制放宽批 3 个 Int 默认值
            // （召唤合计上限 6→8、每玩家实体合计 16→24、传送请求速率每10秒 3→8）。
            // 同既有口径：只有仍恰好等于旧出厂值的条目才迁（玩家自定义过的一律不动）。
            migrated += MigrateDefault(ConfigDefaultMigrationRules.SummonsPerPlayerV13, SkillGovernanceConfig.CfgMaxSummonsPerPlayer, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.MaxEntityTotalV13, SkillGovernanceConfig.CfgMaxEntityTotal, storedVersion);
            migrated += MigrateDefault(ConfigDefaultMigrationRules.TeleportRequestsPerWindowV13, SkillGovernanceConfig.CfgTeleportRequestsPerWindow, storedVersion);

            // 一项都没迁移也要写版本号：否则玩家之后手动把某个键调回旧默认值，会在下次启动时被当成遗留出厂值改写
            CfgBalanceDefaultsVersion.Value = ConfigDefaultMigrationRules.CurrentDefaultsVersion;
            // N3：这里不再中间落盘，版本号与迁移结果统一由 BindConfigEntries 尾部 Config.Save() 一次性写盘。
            // 分母用 DistinctKeyCount（不同 cfg 键数 = 39）而不是 RuleCount（规则条数 = 49）：
            // 极北同键两条规则（DeepNorth / DeepNorthV4）的旧串互斥，单次启动最多只命中一条，
            // 用规则条数当分母会永远差一个 1、看起来像漏了项（T4-a R1 台账修正）。
            Log.LogInfo("[Config] 默认值迁移版本 " + storedVersion + " -> " + ConfigDefaultMigrationRules.CurrentDefaultsVersion
                + ", migrated " + migrated + "/" + ConfigDefaultMigrationRules.DistinctKeyCount + " legacy default value(s).");
        }

        // 浮点项：命中旧默认值（1e-4 容差）才写回 M2 新默认值
        private int MigrateDefault(FloatDefaultRule rule, ConfigEntry<float> entry, int storedVersion)
        {
            if (rule == null || entry == null) return 0;
            float migratedValue;
            if (!ConfigDefaultMigrationRules.TryMigrate(storedVersion, rule, entry.Value, out migratedValue)) return 0;
            entry.Value = migratedValue;
            Log.LogInfo("[Config] Migrated legacy default " + rule.Key + ": " + rule.LegacyText + " -> " + rule.CurrentText);
            return 1;
        }

        // 字符串项：Trim 后精确匹配旧默认值才写回新默认值
        private int MigrateDefault(StringDefaultRule rule, ConfigEntry<string> entry, int storedVersion)
        {
            if (rule == null || entry == null) return 0;
            string migratedValue;
            if (!ConfigDefaultMigrationRules.TryMigrate(storedVersion, rule, entry.Value, out migratedValue)) return 0;
            entry.Value = migratedValue;
            Log.LogInfo("[Config] Migrated legacy default " + rule.Key + ": " + rule.LegacyText + " -> " + rule.CurrentText);
            return 1;
        }

        // 整数项：等于旧出厂默认值才写回新默认值
        private int MigrateDefault(IntDefaultRule rule, ConfigEntry<int> entry, int storedVersion)
        {
            if (rule == null || entry == null) return 0;
            int migratedValue;
            if (!ConfigDefaultMigrationRules.TryMigrate(storedVersion, rule, entry.Value, out migratedValue)) return 0;
            entry.Value = migratedValue;
            Log.LogInfo("[Config] Migrated legacy default " + rule.Key + ": " + rule.LegacyText + " -> " + rule.CurrentText);
            return 1;
        }

        // 快捷键项：主键恰好等于旧出厂单键（且未声任何修饰键）才写回新默认组合键。
        // 玩家把键改成别的单键 / 带修饰键的组合键 / 空键（None）均不命中，原样保留。
        private int MigrateDefault(ShortcutDefaultRule rule, ConfigEntry<KeyboardShortcut> entry, int storedVersion)
        {
            if (rule == null || entry == null) return 0;
            KeyboardShortcut current = entry.Value;
            int declaredModifiers = 0;
            foreach (KeyCode mod in current.Modifiers)
            {
                if (mod != KeyCode.None) declaredModifiers++;
            }
            string migratedMainKey;
            string migratedModifier;
            if (!ConfigDefaultMigrationRules.TryMigrate(storedVersion, rule, current.MainKey.ToString(), declaredModifiers, out migratedMainKey, out migratedModifier)) return 0;
            KeyCode mainKey = ParseKeyCode(migratedMainKey, KeyCode.None);
            if (mainKey == KeyCode.None) return 0;
            KeyCode modifierKey = ParseKeyCode(migratedModifier, KeyCode.None);
            entry.Value = modifierKey == KeyCode.None ? new KeyboardShortcut(mainKey) : new KeyboardShortcut(mainKey, modifierKey);
            Log.LogInfo("[Config] Migrated legacy default " + rule.Key + ": " + rule.LegacyText + " -> " + rule.CurrentText);
            return 1;
        }

        // BepInEx 5 的 ConfigFile.OrphanedEntries 不是公开 API（节/键在文件里但无代码绑定），只能反射取（与既有 Prune 同一入口）
        private System.Collections.IDictionary GetOrphanedEntries()
        {
            var prop = typeof(ConfigFile).GetProperty("OrphanedEntries", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            return prop != null ? prop.GetValue(Config, null) as System.Collections.IDictionary : null;
        }

        private void PruneOrphanedConfigEntries()
        {
            try
            {
                var dict = GetOrphanedEntries();
                if (dict != null && dict.Count > 0)
                {
                    int removed = dict.Count;
                    dict.Clear();
                    // N3：孤儿清理不再中间落盘，由 BindConfigEntries 尾部 Config.Save() 统一写盘。
                    Log.LogInfo("[Config] Pruned " + removed + " orphaned legacy entries from cfg.");
                }
            }
            catch (Exception e)
            {
                Log.LogWarning("[Config] PruneOrphanedConfigEntries failed: " + e.Message);
            }
        }

        public static bool IsTyping()
        {
            try { return Console.IsVisible() || (Chat.instance != null && Chat.instance.HasFocus()); }
            catch { return false; }
        }

        // 原版命名输入框（告示牌/传送门）+ 地图标记命名框：与 PreCastAimRuntime.VanillaUiOpen 同一批探针
        // （已反编译核实 TextInput.IsVisible / Minimap.InTextInput 均为 public static bool，后者自带实例空判断；
        // 见 TrueBodyFlight.cs「InputBlockedByUi」注释）。仅将「正在打字」的两类命名框算入，
        // 刻意不含 InventoryGui / StoreGui / Menu（背包/商店开着不是打字，不能顺手禁掉热键）。
        private static bool VanillaTextInputVisible()
        {
            return TextInput.IsVisible() || Minimap.InTextInput();
        }

        public static void ShowMsg(string text)
        {
            try
            {
                if (MessageHud.instance != null) MessageHud.instance.ShowMessage(MessageHud.MessageType.Center, text, 0, null, false, false);
            }
            catch { }
        }

        // M6-04 食物快捷栏启动期主键重复告警（可选，纯 Core 可测）：
        // 把 FoodQuick1-3 的 KeyboardShortcut.MainKey 名喂给 FoodQuickbarRules.FindDuplicateKeys，
        // 出现重复（含大小写不敏感）时打 Warning；空键（None）与未绑键跳过。
        private static void WarnFoodQuickKeyDuplicates()
        {
            try
            {
                if (CfgFoodQuickKeys == null || CfgFoodQuickKeys.Length < 2) return;
                var names = new string[CfgFoodQuickKeys.Length];
                for (int i = 0; i < CfgFoodQuickKeys.Length; i++)
                {
                    var entry = CfgFoodQuickKeys[i];
                    names[i] = (entry != null) ? entry.Value.MainKey.ToString() : "";
                }
                var dups = FoodQuickbarRules.FindDuplicateKeys(names);
                if (dups.Count > 0)
                {
                    Log.LogWarning("[FoodQuickbar] 食物快捷键主键重复: " + string.Join(", ", dups.ToArray()));
                }
            }
            catch (Exception e)
            {
                Log.LogWarning("[FoodQuickbar] 主键重复检查失败: " + e.Message);
            }
        }

        // M6-05 箭矢快捷栏启动期主键重复告警（与食物同口径，纯 Core 可测）。
        // 把 ArrowQuick1-3 的 KeyboardShortcut.MainKey 名喂给 FoodQuickbarRules.FindDuplicateKeys，
        // 出现重复（含大小写不敏感）时打 Warning；空键（None）与未绑键跳过。
        private static void WarnArrowQuickKeyDuplicates()
        {
            try
            {
                if (CfgArrowQuickKeys == null || CfgArrowQuickKeys.Length < 2) return;
                var names = new string[CfgArrowQuickKeys.Length];
                for (int i = 0; i < CfgArrowQuickKeys.Length; i++)
                {
                    var entry = CfgArrowQuickKeys[i];
                    names[i] = (entry != null) ? entry.Value.MainKey.ToString() : "";
                }
                var dups = FoodQuickbarRules.FindDuplicateKeys(names);
                if (dups.Count > 0)
                {
                    Log.LogWarning("[ArrowQuickbar] 箭矢快捷键主键重复: " + string.Join(", ", dups.ToArray()));
                }
            }
            catch (Exception e)
            {
                Log.LogWarning("[ArrowQuickbar] 主键重复检查失败: " + e.Message);
            }
        }

        // 工单 03：吸收读条数据快照（供 DouluoHud 中下读条渲染；确认窗口不显示读条，只靠红字警告）
        public static bool TryGetAbsorbBar(out float elapsed, out float maxDuration, out int round, out int totalRounds, out bool isShock)
        {
            elapsed = 0f;
            maxDuration = 0f;
            round = 0;
            totalRounds = SoulAbsorbStateMachine.ShockRoundCount;
            isShock = false;
            if (s_absorbMachine == null) return false;
            SoulAbsorbPhase phase = s_absorbMachine.Phase;
            if (phase != SoulAbsorbPhase.NormalAbsorb && phase != SoulAbsorbPhase.ShockAbsorb) return false;
            maxDuration = s_absorbMachine.MaxDuration;
            elapsed = s_absorbMachine.Elapsed(Time.time);
            if (phase == SoulAbsorbPhase.ShockAbsorb)
            {
                isShock = true;
                round = s_absorbMachine.CurrentRound(Time.time);
            }
            return true;
        }

        public static int[] ParseCaps(string text)
        {
            return SoulProgression.ParseCaps(text);
        }

        // 默认键位字符串 → KeyCode（用于 BindLocal 的默认值；不认识的名称回退到 fallback）
        public static KeyCode ParseKeyCode(string name, KeyCode fallback)
        {
            if (string.IsNullOrEmpty(name)) return fallback;
            try
            {
                if (Enum.TryParse<KeyCode>(name.Trim(), true, out KeyCode parsed)) return parsed;
            }
            catch (ArgumentException e)
            {
                Log.LogWarning("[Shortcut] KeyCode parse failed for '" + name + "': " + e.Message);
            }
            return fallback;
        }

        // 9 槽魂技热键（HUD / 属性面板 / 引导释放判定唯一真相源）
        public static KeyboardShortcut SlotShortcut(int slot)
        {
            if (CfgSkillSlotKeys == null || slot < 1 || slot > CfgSkillSlotKeys.Length) return KeyboardShortcut.Empty;
            var entry = CfgSkillSlotKeys[slot - 1];
            return entry != null ? entry.Value : KeyboardShortcut.Empty;
        }

        public static int CapForSlot(int slot)
        {
            return SoulProgression.CapForSlot(slot, RingCaps);
        }

        void Update()
        {
            try
            {
                // 选项3 兜底：读档暂存重放在哈希就绪后每秒排空一次（队列空时零开销，且不受 CfgEnabled 影响）
                ItemLoadReplay.Tick();
                // melee-empower-qi S3（S5a 恢复）：动作事实采样（只读；`direction=auto` 解析/取证靠它——原版每次挥击
                // Clone 一份 Attack 并在 Stop 后置空 m_currentAttack，命中栈之外再无第二处可读到「这一刀」的段号）。
                // 无玩家/无攻击时零分配极早退，放在 CfgEnabled 早退之前：总开关关掉也不影响采样。
                MeleeActionTracker.Tick();
                // T-lang：按秒复查一次界面语言（需求来源：auto 要跟随游戏语言，而游戏语言在插件 Awake 时可能还没写入，
                // 玩家也可能在游戏内改掉）。放在 CfgEnabled 早退之前——总开关关掉时界面语言仍要与游戏一致，
                // 下次开总开关不必重启。RefreshUiLanguage 内部有输入签名缓存，值未变时只付一次字符串比较。
                if (Time.time >= s_nextUiLangRefreshAt)
                {
                    s_nextUiLangRefreshAt = Time.time + 1f;
                    RefreshUiLanguage(true);
                }

                // m18-V5（依赖倒置修正）：真身相机抬高的静态态（平滑偏移 / 陨石压制计数 / dd_camtune 覆盖）
                // 不随场景卸载，退世界必须清。它曾经挂在 MeteorDescentRuntime.ResetOnExitWorld，而那条链是
                // 本方法 inWorld=false 分支 → SkillSystem.ResetOnExitWorld → MeteorDescentRuntime.ResetOnExitWorld，
                // **整条都在下面那句 `if (!CfgEnabled.Value) return;` 之后** ⇒ 总开关关掉就整链丢失（跨档残留）。
                // 因此用独立的「上一帧/本帧是否在世界」跳变检测兜底：真→假 即退世界（回主菜单/读条/换档），
                // 不受总开关门控；幂等，与下面受门控的清理链重复执行也无副作用。
                // 为什么不用别处现成的退世界回调：本仓没有「未门控」的统一回调，客户端事件也不覆盖
                // 「主菜单 ⇄ 世界」全部转向；世界态跳变是唯一在本方法内可自证、零新依赖的落点。
                bool inWorld = ZNetScene.instance != null && Hud.instance != null;
                if (s_cameraLiftInWorld && !inWorld)
                {
                    CameraLiftRules.ResetOnExitWorld();
                    PatchCameraLiftEyePos.ResetOnExitWorld();
                }
                s_cameraLiftInWorld = inWorld;

                // 伤害范围可视化 G3（m18 V5 同款教训）：瞄准会话账本 + 那张指示器不随场景卸载，
                // 挂在下面那条 SkillSystem.ResetOnExitWorld 链里会被 `if (!CfgEnabled.Value) return;` 门控
                // ⇒ 总开关一关就整链丢失（跨档残留一张瞄准指示器）。所以在早退门**之前**兜一道：
                //   ① 退世界（世界态真→假，回主菜单/读条/换档） ② 总开关中途被关（F1 配置管理器）。
                // 幂等：无会话时 Clear 只做一次弱表查询。**不改下面那行门控本身**——UiLanguage / CameraLift /
                // ItemPersist 三把既有接线锁都按 `if (!CfgEnabled.Value) return;` 字面量锚定早退位置。
                if (!inWorld || !CfgEnabled.Value) PreCastAimRuntime.Clear(SoulState.Local);

                // B 波 B3：生命链接连线生命期巡检（纯本地表现，零 RPC/ZDO）。落点与上面 PreCastAimRuntime 同族：
                // 挂在下一行门控**之后**会出现「总开关中途关掉 ⇒ 屏幕上留着一条绿线到下次叠世界」，
                // 所以放在早退门之前，由 Tick 自己处理「总开关关 ⇒ 清掉」。无登记时 Tick 首行早退，零开销。
                LinkLineVfx.Tick();

                // B 波 B4：作物系统的本地状态巡检（对齐窗口过期关窗 + 退世界/总开关关时整清）。
                // 与上一行同族理由：挂在下一条 门控之后会出现「总开关中途关掉 ⇒ 旧世界的对齐网格还在，
                // 回主菜单再进档的第一次手动种植直接被吸到上一局的老坐标」；无窗口时 Tick 首行早退。
                CropPatchRuntime.Tick();

                // B 波 T：投掷回手账本结算（纯本地，零 RPC/ZDO）。落点与 LinkLineVfx 同族：
                // 必须挂在下一行 `if (!CfgEnabled.Value) return;` **之前**——否则总开关中途关掉时，
                // 已经飞在空中的那把矛会永远回不来（原件已从背包摘除且 m_spawnItem 已摘空）。
                // 无登记时 Tick 首行早退，零开销。
                ThrowReturnRuntime.Tick();

                if (!CfgEnabled.Value) return;

                // 不在世界里（主菜单/读条）就隐藏 HUD，清掉本地缓存并重置联机 RPC 注册标记
                if (!inWorld)
                {
                    if (DouluoHud.Instance != null) DouluoHud.Instance.SetVisible(false);
                    if (AwakenPanel.Instance != null) AwakenPanel.Instance.Hide();
                    // 单 C3：精调面板同契约——退世界必须先关窗（否则 UiModalStack.Clear 后画布残留盖读条/主菜单）
                    if (TunePanel.Instance != null) TunePanel.Instance.Hide();
                    PhantomChoicePanel.HideIfOpen();
                    // M8-03：退世界时同步关闭演出三模态（同 PhantomChoice 契约，UiModalStack.Clear 前逐个 HideIfOpen）
                    PresentationResourcePicker.HideIfOpen();
                    PresentationTuningPanel.HideIfOpen();
                    PresentationExportPanel.HideIfOpen();
                    // M8-14e（A-2）：退世界时同步关闭技能库治理面板（同契约，防残留盖画面）
                    SkillLibraryAdminPanel.HideIfOpen();
                    // 成长路线 B4：退世界时同步关闭成长路线面板（同契约，UiModalStack.Clear 前逐个 HideIfOpen）
                    GrowthRoutePanel.HideIfOpen();
                    bool keepAlert = UpgradeAlertModal.Instance != null && UpgradeAlertModal.Instance.KeepAcrossDisconnect && UpgradeAlertModal.Instance.IsShown;
                    if (!keepAlert)
                    {
                        if (UpgradeAlertModal.Instance != null) UpgradeAlertModal.Instance.Hide();
                        UiModalStack.Clear();
                    }
                    var exitPlayer = Player.m_localPlayer;
                    if (SoulState.Local != null)
                    {
                        SoulState.Local.TrueBodyUntil = 0f;
                        SoulState.Local.TrueBodyReady = 0f;
                        SoulState.Local.Ledger.Clear();
                    }
                    TrueBodyInput.Reset();
                    // 真身期长按提前解除：退世界清计时（防跨档残留半触发进度）
                    TrueBodyHoldCancel.Reset();
                    PassiveRuntime.ResetOnExitWorld();
                    FoodQuickbarRuntime.ResetOnExitWorld();
                    SkillPrimitiveRunner.ResetOnExitWorld();
                    // melee-empower-qi S3（S5a 恢复）：动作捕获账本 + 攻击事实采样快照随退世界整清
                    // （上一局的 trigger 名/段号不得污染下一局的 auto 方向解析）
                    MeleeActionTracker.ResetOnExitWorld();
                    SkillTeleportRuntime.ResetOnExitWorld();
                    AdminRemoteRuntime.ResetOnExitWorld();
                    SkillSpecialHooks.ResetOnExitWorld();
                    BeastForm.ResetOnExitWorld(exitPlayer);
                    SkillSystem.ResetOnExitWorld(exitPlayer);
                    // P2 波 · 片 2 · P2-1：隐形/烟幕本地账本随退世界清（ZDO 四键不写——租约 1.5s 自失效，T7）。
                    SkillConcealRuntime.Reset();
                    BeastMorph.ResetAll();
                    SkillProjectiles.CancelChannel();
                    SoulBone.ClearCooldowns();
                    SkillHitScope.ResetSuppressWindow();
                    // G8：退世界必须销毁光环单例与实例材质（Ledger.Clear 之后；不同步清，重进世界会留着
                    // 一个上一局位置的全透明网格，且材质实例泄漏）
                    BuffHaloRuntime.ResetOnExitWorld();
                    // P2 波 · 片 1b · P2-8：高亮标记随退世界全清（标记挂在网络怪身上，跨局指针必死；
                    // 与 BuffHalo 同点同口径：先清账本/场景，再清视觉单例）
                    EnemyHighlightRuntime.ResetOnExitWorld();
                    PatchSoulAttackGate.s_crossbowNext = 0f;
                    PatchSoulAttackGate.s_crossbowNeedRelease = false;
                    s_readOnlyAlertShown = false;
                    s_altarRetryAt = -99f;
                    s_absorbRing = null;
                    s_absorbGroundDrop = null;
                    s_absorbGroundPeerId = 0L;
                    SoulRing.ResetShock();
                    DdAwakenAltar.ResetOnExitWorld();
                    CoopSyncManager.ResetOnExitWorld();
                    SoulState.Local = null;
                    return;
                }

                var player = Player.m_localPlayer;
                if (player == null)
                {
                    if (DouluoHud.Instance != null) DouluoHud.Instance.SetVisible(false);
                    if (BeastForm.Active || BeastForm.TrueBodyScale > 1.0001f || SkillSystem.ClawsActive || BeastMorph.TrueActive || BeastMorph.HasAnyActive)
                    {
                        BeastForm.ResetOnExitWorld(null);
                        SkillSystem.ResetOnExitWorld(null);
                        BeastMorph.ResetAll();
                        SkillProjectiles.CancelChannel();
                    }
                    return;
                }

                CoopSyncManager.EnsureWorldRpcs();
                JotunnItems.Ensure();
                UpgradeAlertModal.EnsureHost();

                // 天然觉醒祭坛：StartTemple 生成完成后补建（幂等，失败自动下一轮重试）
                if (Time.time - s_altarRetryAt >= 2f)
                {
                    s_altarRetryAt = Time.time;
                    DdAwakenAltar.EnsureNaturalStartTempleAltar();
                }

                var soul = SoulState.Ensure(player);
                CoopSyncManager.TickVisualMirror(player, soul);
                // A06-b：远程管理挂起表 5 秒超时回收（无挂起时首行早退，不新增实际每帧开销）
                AdminRemoteRuntime.Tick();
                // A06-c：面板 UI 拍子（等待态回收/快照到达重画；面板未建即早退，纯读取）
                AdminPanel.Tick();
                // B4：世界档案只读（云端/损坏）走 ShowMsg 人话提示（Ensure 内 ReadOnlyHintZh 单源）；
                // 高版本存档只读（SavedSchemaVersion > 当前）才弹「存档版本过高」模态，防误弹误导标题。
                if (soul.IsReadOnly && soul.SavedSchemaVersion > SoulSaveCodec.CurrentSchemaVersion && !s_readOnlyAlertShown)
                {
                    s_readOnlyAlertShown = true;
                    UpgradeAlertModal.ShowAlert(soul.SavedSchemaVersion, SoulSaveCodec.CurrentSchemaVersion, soul.SchemaWarning);
                }

                // 打字判据（2026-12-16 尘报「工坊搜索框打字会开武魂吸魂环」）：控制台/聊天（IsTyping）
                // + 原版命名框（告示牌/地图标记）+ 本 mod 自己的文本框聚焦。
                // 为什么必须含 mod 文本框：TMP_InputField / legacy InputField 聚焦时 Console/Chat 都是 false，
                // 旧 IsTyping() 恒假 ⇒ 打字穿透成热键（H 吸收 / U 开武魂 / T 精调面板等）。
                // 判据单源在 Core HotkeyGatingRules.IsTextInputActive（宿主只喂三个事实）；IsTyping() 本体语义不动。
                bool typing = HotkeyGatingRules.IsTextInputActive(IsTyping(), VanillaTextInputVisible(), ModTextInputFocusProbe.AnyFocused());
                // M8-05a 输入焦点门禁：任意模态弹窗打开或正在任意文本框打字时抑制游戏热键，
                // 防止在输入框里打字误触魂技/食物键（M6-08 式根因，Player.TakeInput 补丁只拦原版输入）。
                bool suppressGameHotkeys = HotkeyGatingRules.SuppressGameHotkeys(typing, UiModalStack.IsAnyOpen);

                PassiveRuntime.Tick(player, soul, Time.deltaTime);
                // F5（2026-12-17）NaN 体力/上限/生命自愈兜底（1s 一拍；仅 IsNaN 才复位，正常值绝不碰）。
                PlayerStatNanResetRuntime.Tick(player, Time.time);

                // P2 波 · 片 2 · P2-1：隐形态发布器（0.5s 一拍；未遮蔽时不写 ZDO，零同步抖动）。
                SkillConcealRuntime.Tick(player, soul);

                if (!player.IsDead())
                {
                    // 方向 A「脱战快回 / 战斗慢回」（尘拍板 2026-12-26）：自动回魂战斗中基础段 ×0.5、脱战 ×1.0；
                    // 尘 2026-12-27 修正「只折基础」：定值加成（StatusStat.SpiritRegen 的 flat）战斗中也照旧 100% 给。
                    // 战况口径复用 PassiveRuntime 的脱战判定单源（与被动脱战 tick 同一 IsOutOfCombat，禁另写第二份判定）；
                    // 回魂点每帧都问战况 ⇒ 走限频读口 IsOutOfCombatCached（缓存键含 LastCombatAt、TTL 0.2s，
                    // 复用被动 tick 0.15s 算好的结果），不再每帧全量扫 BaseAI；命中与否判定语义不变。
                    // 只在这一处乘乘率——SpiritRegenPerSecond getter 保持原值（面板/探针/属性显示不变）。
                    bool inCombat = !PassiveRuntime.IsOutOfCombatCached(player, soul);
                    // 持续扣魂停回（尘拍板 2026-12-27）：开关/领域每秒扣魂或引导按住扣魂进行中 ⇒ 自动回魂 = 0（完全停）。
                    // 活跃判定/记录单源 = SpiritDrainRuntime（扣魂点落账 + 结束显式 Clear）；一次性施放消耗 cost_spirit 不算。
                    bool sustainedDrainActive = SpiritDrainRuntime.IsDraining(player.GetInstanceID(), Time.time);
                    soul.Spirit = Mathf.Min(soul.SpiritMax, soul.Spirit + SpiritRules.AutoRegenPerSecondWithDrainGate(soul.SpiritRegenBasePerSecond, soul.SpiritRegenFlatPerSecond, inCombat, sustainedDrainActive) * Time.deltaTime);
                }

                if (DouluoHud.Instance == null)
                {
                    var go = new GameObject("DouluoDalu_HudHost");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    go.AddComponent<DouluoHud>();
                }

                // 小地图/大地图「当前地区年份」宿主（施工单 3）：独立 MonoBehaviour，0.2s 一拍，纯本机 UI。
                if (BiomeYearHud.Instance == null)
                {
                    var goBy = new GameObject("DouluoDalu_BiomeYearHudHost");
                    UnityEngine.Object.DontDestroyOnLoad(goBy);
                    goBy.AddComponent<BiomeYearHud>();
                }

                if (AwakenPanel.Instance == null)
                {
                    var go2 = new GameObject("DouluoDalu_AwakenHost");
                    UnityEngine.Object.DontDestroyOnLoad(go2);
                    go2.AddComponent<AwakenPanel>();
                }

                // 精调面板（单 C3，默认热键 T）：给每个已学主动魂技投入魂力（伤害/CD/单发魂力三向联动）
                if (TunePanel.Instance == null)
                {
                    var goTn = new GameObject("DouluoDalu_TuneHost");
                    UnityEngine.Object.DontDestroyOnLoad(goTn);
                    goTn.AddComponent<TunePanel>();
                }

                // 成长路线面板（B4）：为当前武魂 9 个魂技位预先安排吸环必给技能（角色页技能子页签入口）
                if (GrowthRoutePanel.Instance == null)
                {
                    var goGr = new GameObject("DouluoDalu_GrowthRouteHost");
                    UnityEngine.Object.DontDestroyOnLoad(goGr);
                    goGr.AddComponent<GrowthRoutePanel>();
                }

                // 动作预览面板（F6）：列出所有 Animator 动作，点一下让角色摆姿势（挑技能动作用）
                if (AnimBrowser.Instance == null)
                {
                    var goAb = new GameObject("DouluoDalu_AnimBrowserHost");
                    UnityEngine.Object.DontDestroyOnLoad(goAb);
                    goAb.AddComponent<AnimBrowser>();
                }

                // 声音预览面板（F7）：列出原版 sfx prefab，点一下在角色身上播放（挑技能音效用）
                if (SoundBrowser.Instance == null)
                {
                    var goSb = new GameObject("DouluoDalu_SoundBrowserHost");
                    UnityEngine.Object.DontDestroyOnLoad(goSb);
                    goSb.AddComponent<SoundBrowser>();
                }

                // 背包/制作界面里的魂师属性面板已并入 InventoryGui.m_crafting 五页签（工单 04，CraftingTabHost）

                // 物品模式魂环掉落物：给地上的魂环物品套一圈光环（客户端视觉）
                if (s_ringDecorator == null)
                {
                    var rg = new GameObject("DouluoDalu_RingDecorator");
                    UnityEngine.Object.DontDestroyOnLoad(rg);
                    s_ringDecorator = rg.AddComponent<DdRingItemDecorator>();
                }

                // 魂骨面板入口已迁到 Tab 背包内的【魂骨管理】按钮（释放 K 键给 5 号魂技槽）

                // 吸收魂环：由纯核心 SoulAbsorbStateMachine 统一决策（工单 03）
                //   - 起吸 <= 2.5m；读条全程 > 2.6m 超距中断（0.1m 防抖区间）
                //   - 常规吸收（年份 <= 上限）：按 H 立即入锁 + 3.0s 平滑读条，到点结算
                //   - 越级强吸（年份 > 上限）：首次 H 只弹红字警告（不扣血不占锁），3.0s 内再按 H 才入锁
                //     并进 4.0s / 4 轮灵魂震荡读条；窗口过期必须重新经历首次预警
                //   - 全阶段：超距 / 翻滚 / 硬直 / 阵亡 / 掉落失效 / 右键·Esc 立即中断并瞬间释放占用锁
                // 吸收魂环键（默认 H）：2026-12-16 补门——与相邻热键同款走 suppressGameHotkeys。
                // 为何不需要「打字时也能触发」的豁免：吸收是玩家主动发的起手动作（不承担任何取消源语义；
                // 对比 PreCastAimRuntime.Tick 那个故意放在门外的取消源）；文本框/模态打开时按 H 只应算打字，
                // 不该起吸／弹越级警告。门内还含 IsDown 自带的 typing 门禁（双保险）。
                if (!suppressGameHotkeys && ShortcutInput.IsDown(CfgAbsorbKey, typing) && !SoulRing.IsShocking)
                {
                    HandleAbsorbKeyPress(player, soul);
                }
                TickAbsorbMachine(player, soul);

                // 4 轮灵魂震荡推进：每 1.0 秒结算 1 轮（先扣 ShieldHP，再扣真实生命，无护甲/无保底 1 血）
                SoulRing.TickShock(player, soul);

                // 一键放弃归属：默认 LeftShift+E（KeyboardShortcut 可改键；修饰键先松也只会「未触发」而不会卡状态）。
                // 2026-12-16 补齐 suppressGameHotkeys 门：与其它主动热键同款（文本框/模态打开时不吃键）。
                if (!suppressGameHotkeys && ShortcutInput.IsDown(CfgAbandonLootKey, typing))
                {
                    SoulRing.TryAbandonNearestLoot(player, 4.5f);
                }

                // 魂技 1–9：全部走 [Controls] SkillSlot1..9（默认 Z/B/N/J/K/L/I/O/P）
                // 引导类技能：点按开启 → 再按同一槽位提前结算；释放不再依赖 GetKeyUp（见 DdChannelBase）
                if (!suppressGameHotkeys && CfgSkillSlotKeys != null)
                {
                    if (CfgAimCastMode != null && CfgAimCastMode.Value)
                    {
                        // 伤害范围可视化 G3（D2/D6）：长按瞄准 · 松手施法。按下只 Arm 瞄准会话（**不进 CastSkill**，
                        // 零扣费零 CD），松手才由下面那条 Tick 调 SkillSystem.Cast 走完整原管线。
                        // OnKeyDown 返回 false = 本键不归瞄准管（引导技互斥路由 / 地图选点 / 被动 / 真身期 / 取不到计划）
                        // ⇒ 当场回落旧直发，逐字节等价。
                        for (int si = 0; si < CfgSkillSlotKeys.Length; si++)
                        {
                            if (!ShortcutInput.IsDown(CfgSkillSlotKeys[si], typing)) continue;
                            if (PreCastAimRuntime.OnKeyDown(soul, player, si + 1, CfgSkillSlotKeys[si], typing)) continue;
                            SkillSystem.Cast(soul, player, si + 1);
                        }
                    }
                    else
                    {
                        // cfg 关：逐字节旧路径（按键直发，零瞄准态）——顺序锁/回归锁钉的就是这一行
                        for (int si = 0; si < CfgSkillSlotKeys.Length; si++)
                        {
                            if (ShortcutInput.IsDown(CfgSkillSlotKeys[si], typing)) SkillSystem.Cast(soul, player, si + 1);
                        }
                    }
                }
                // 伤害范围可视化 G3：瞄准会话每帧轮询（松手施法 / 取消源 / 指示器几何刷新）。
                // **必须在 suppressGameHotkeys 门禁之外**：打字/开背包本身就是取消源，被那道门控吞掉会让
                // 指示器残留到模态窗关闭之后；无会话时首行返回（零开销）。
                PreCastAimRuntime.Tick(soul, player, typing, suppressGameHotkeys);
                // G27 施法队列/预输入：补放 ticker —— 位置在两段「按键处理」之后（热键循环 + 瞄准松手），
                // 同帧先让新按键决定结果，再补放旧缓冲；单帧每技最多一次施放。
                // 打字/模态窗打开时不补放：输入焦点不在游戏上不该后台替玩家放技能。
                // 食物快捷栏 Alt+1/Alt+2/Alt+3（M6-04）：复用 ConsumeItem 管道快速吃（过期/冷却/蜜酒互斥全保留）
                if (!suppressGameHotkeys) FoodQuickbarRuntime.Tick(player, typing);
                // 箭矢快捷栏 Alt+4/Alt+5/Alt+6（M6-05）：切箭（选中槽箭栈为当前取弹来源）
                if (!suppressGameHotkeys) FoodQuickbarRuntime.TickArrow(player, typing);
                if (ShortcutInput.IsDown(CfgAnimBrowserKey, typing) && AnimBrowser.Instance != null)
                {
                    AnimBrowser.Instance.Toggle();
                    return;
                }
                // 单 C3：精调面板热键（默认 T）。与 AnimBrowser 同口径——不在 suppressGameHotkeys 里：
                // 面板自身是模态窗，开关它不需要先关掉别的窗；IsDown 已含打字门禁（聊天/控制台聚焦时不吃键）。
                if (ShortcutInput.IsDown(CfgTunePanelKey, typing) && TunePanel.Instance != null)
                {
                    TunePanel.Instance.Toggle();
                    return;
                }
                if (ShortcutInput.IsDown(CfgSoundBrowserKey, typing) && SoundBrowser.Instance != null)
                {
                    SoundBrowser.Instance.Toggle();
                    return;
                }
                if (!suppressGameHotkeys && ShortcutInput.IsDown(CfgSoulActivateKey, typing))
                {
                    // 兽武魂（beast）与 Boss 武魂（boss）统一走附体开关，其余走器武魂召唤
                    if (BeastFormRules.IsBeastLike(soul.SoulCategory)) BeastForm.Toggle(player, soul);
                    else SkillSystem.ActivateSoulWeapon(soul, player);
                }
                // 真身飞行键（M8 真身飞行波片 2，默认 Y，可在 [按键] 飞行键 改）：真身内切换起飞/降落。
                // 必须用 IsDownCoexist 而**不是** IsDown：飞行中必然按住 Shift 冲刺，IsDown 的裸修饰键排除
                // 会把这次按键吞掉（起飞能按、降落按不动）；coexist 读法保留其余全部门禁、只跳过那条排除。
                // 门禁与 U 键同款（suppressGameHotkeys：打字中/模态弹窗打开时不吃键）。
                // 不在这里加真身态前置判断：TrueBodyFlight.Toggle 内部守卫已覆盖（挂载态 / 可飞武魂 /
                // 真身两份口径 / 入水 / 翻滚 / 死亡 / 孤儿降落），重复判断反而会与内部口径漂移。
                if (!suppressGameHotkeys && ShortcutInput.IsDownCoexist(CfgFlightKey, typing))
                {
                    TrueBodyFlight.Toggle(player);
                }
                BeastForm.Tick(player, soul);
                // G45（C1）开关技 ticker：max_duration 到期 / 持续消耗（1s 拍子）/ 资源尽 / 死亡 / 换魂 ⇒ 强制关闭；
                // 退 CD 只服务手动关闭，ticker 永不退。账本空 ⇒ 首行早退（缺省零开销、零行为变化）。
                SkillSystem.TickToggles(player, soul);
                // 片 4c-3（A9 / B-new-5）：9 条独占钩子行的 drain / max_duration / 换魂安全网 / owner 死亡，
                // 唯一承载点。必须**晚于** TickToggles（口径同源）且**早于**下面两个自毁门
                //（先退条目 ⇒ IsActive 假 ⇒ 板/次数自己清）。无钩子条目 ⇒ 首行早退。
                SkillSystem.TickHookZoneActivity(player, soul);

                // C 波 · S6（C6/C7）：平台悬空引用兜底 / 多段跳落地重置，必须**晚于** TickToggles
                //（m24 顺序锁：先让 toggle ticker 把到期/魂尽的开关关掉，重置判定才能读到诚实的开关态）。
                FootPlatformRuntime.Tick(player, soul);
                AirJumpRuntime.Tick(player, soul);

                // 弓/弩魂力消耗统一由 SkillSystem.PatchBowSpirit（弹道触发时）处理，这里不再扣
                SkillSystem.TickTrueBody(soul, player);
                TrueBodyInput.Tick(player, soul);
                // 真身期长按真身键（slot7，默认 I）提前解除：每帧一处统一检测（两个施放分支都不动）。
                // 必须排在 TickTrueBody 之后：本帧到期/死亡的收尾已把 TrueBodyUntil 归 0，这里读到的是诚实态，
                // 不会对着刚关掉的真身再喊一次。suppressGameHotkeys = 打字 / 模态弹窗打开时不吃键。
                TrueBodyHoldCancel.Tick(player, soul, suppressGameHotkeys);
                // G44（12 单 c 片）：死亡复原 + 过期剔除；无真身分支 ⇒ 格 9 口径（真身期 15s 照走、不暂停、不重置）
                SkillSlotRebindRuntime.Tick(soul, player);
                SkillSystem.TickBeastForm(soul, player);

                // 每秒修复一次武魂装备的运行时数值（重载后 m_shared 会回退）
                if (Time.frameCount % 60 == 0)
                {
                    SkillSystem.EnsureSoulGear(player, soul);
                    // 挂点③（M8 点数池波）：60 帧 reconciler——等级 / 已吸环数 / [武魂成长] cfg 快照
                    // 任一变化才重算（都未变则零动作）。房主 F1 改完配置后约 1 秒内生效（cfg 无热重载是既有事实）。
                    SkillSystem.ReconcileArchetypeVitals(soul, player);
                }

                // 武魂装备只在玩家主动开启（U）时给予/切换，这里只修复已存在装备的数值
                // （档位模型固定后不再需要自动升级）

                // 觉醒入口：不再监听任何独立快捷键（已彻底移除 P 与 AutoShow 强弹窗）——
                // 唯一入口是出生石圈旁的天然「觉醒祭坛」或锤子自建简易祭坛，靠近按 E 打开。
                // 旧版 TopLeft 一次性弹字已废除（工单 02）：未觉醒指引改由 DouluoHud 在技能栏边缘柔和常驻显示，觉醒后自动隐藏。

                hudTimer += Time.deltaTime;
                if (hudTimer >= 0.15f && DouluoHud.Instance != null)
                {
                    hudTimer = 0f;
                    // 背包/制作界面打开时：只隐藏左下属性块和技能栏（避免和背包内面板重复），
                    // 魂力条保持在原来的位置不动。
                    bool inInventory = false;
                    try
                    {
                        inInventory = CfgHideHudInInventory != null && CfgHideHudInInventory.Value && InventoryGui.IsVisible();
                    }
                    catch { }
                    try { StatusRuntimeAdapter.Tick(player, soul); } catch (Exception tickEx) { Log.LogWarning("[Update] status tick failed: " + tickEx.Message); }
                    // G8 自身增益常驻光环：与账本同一拍（同块同源）对账一次——账本先 Tick 自洽，
                    // 本行只读账本计数与最晚到期时刻，不另建计时器（禁自建 TTL 是硬约束）。
                    // 内部自带 try/catch + 一次性告警闩，纯视觉坏了不许带塌 HUD 这一整块。
                    BuffHaloRuntime.Tick(player, soul);
                    // P2 波 · 片 1b · P2-8（鹰眼高亮）：与 BuffHalo 同拍同块对账——权威 = 赋能窗口，
                    // 不自建计时器（窗口灭/被清场 ⇒ 下一拍自然全灭）。窗口全灭时首行早退（不扫全表、零开销）。
                    // 内部自带 try/catch + 一次性告警闩，纯视觉坏了不许带塌 HUD 这一整块。
                    EnemyHighlightRuntime.Tick(player);
                    SoulFoodRuntime.Tick(player, soul);
                    DouluoHud.Instance.SetVisible(CfgHud.Value);
                    DouluoHud.Instance.SetInventoryMode(inInventory);
                    DouluoHud.Instance.Refresh(soul);
                    // 工单 03：原版血条金黄 ShieldHP 覆盖层（幂等建层，失败仅告警不阻断 HUD）
                    try { ShieldBarOverlay.Tick(player, soul); }
                    catch (Exception shieldEx) { Log.LogWarning("[Update] shield overlay tick failed: " + shieldEx.Message); }
                    if (AwakenPanel.Instance != null) AwakenPanel.Instance.Refresh(soul);
                }
            }
            catch (Exception e)
            {
                WorldProfileRuntime.HandleHostCatch(e);
                Log.LogWarning("Update error: " + e.Message);
            }
        }

        // ---------- 工单 03：吸收主循环宿主执行（纯核心状态机 + 占用锁/震荡会话接线） ----------

        private void HandleAbsorbKeyPress(Player player, SoulState soul)
        {
            // 目标解析：优先背包封存魂环 → 地面 <= 2.5m 内唯一魂环 → 魂骨（仅机器空闲时兜底）
            var invRing = SoulRing.FindRing(player);
            int year = 0;
            bool isGround = false;
            ItemDrop groundDrop = null;
            if (invRing != null)
            {
                year = SoulRing.RingYear(invRing);
            }
            else
            {
                groundDrop = SoulRing.FindNearestGroundRing(player.transform.position, SoulAbsorbStateMachine.StartMaxDistanceMeters);
                if (groundDrop != null)
                {
                    year = SoulRing.RingYear(groundDrop.m_itemData);
                    isGround = true;
                }
            }

            if (year <= 0)
            {
                // 没有任何魂环目标：仅在机器空闲时允许魂骨兜底吸收（确认窗口/读条期间不误吸魂骨）
                if (s_absorbMachine.Phase != SoulAbsorbPhase.Idle) return;
                var bone = SkillSystem.FindBone(player);
                if (bone != null) { SkillSystem.AbsorbBone(soul, bone); }
                else ShowMsg("附近没有可吸收的魂环或魂骨");
                return;
            }

            // 吸收阻挡锁（前置闸）：等级不足时按 H 立刻拒绝，不起读条、不抢地面占用锁、不进越级确认。
            // 判据与 SoulRing 四道结算闸同源：SoulProgression.CanAbsorbRingAtLevel + SoulState.ConfiguredMaxLevel。
            // 提示复用 MsgRingLevelLocked 单源（TopLeft 拒绝车道），不另造文案。
            if (!SoulProgression.CanAbsorbRingAtLevel(soul.Level, soul.RingsAbsorbed, SoulState.ConfiguredMaxLevel))
            {
                SoulRing.MsgRingLevelLocked(soul);
                return;
            }

            float cap = soul.AbsorbCapWithBonus;
            // 确认窗口内再按 H：若当前最近目标已不是超限环（被队友收走/换了目标），按全新评估处理
            if (s_absorbMachine.Phase == SoulAbsorbPhase.OverlevelConfirm && !SoulShockRules.RequiresShock(year, cap))
            {
                s_absorbMachine.Reset();
            }

            float dist = isGround && groundDrop != null
                ? Vector3.Distance(player.transform.position, groundDrop.transform.position)
                : 0f;
            SoulAbsorbPress press = s_absorbMachine.EvaluatePress(Time.time, dist, year, cap, isGround);
            switch (press.Action)
            {
                case SoulAbsorbAction.BeginNormal:
                    // 常规吸收：立即入锁（地面）并进入 3.0s 平滑读条
                    if (isGround)
                    {
                        if (TryOccupyGround(player, groundDrop))
                        {
                            s_absorbGroundDrop = groundDrop;
                            s_absorbGroundPeerId = CoopSyncManager.PeerIdOf(player);
                            ShowMsg("开始吸收地面魂环（" + year + " 年）…");
                        }
                        else
                        {
                            s_absorbMachine.Reset();
                        }
                    }
                    else
                    {
                        s_absorbRing = invRing;
                        ShowMsg("开始吸收魂环…");
                    }
                    break;

                case SoulAbsorbAction.WarnOverlevel:
                    // 越级首次预警：只弹红字警告，不扣血、不挂占用锁
                    {
                        int targetSlot = Mathf.Clamp(soul.RingsAbsorbed + 1, 1, SkillSlotRules.MaxSlots);
                        // 每轮真伤 = H(槽位) × f(R)，R = 年份 ÷ 正常槽位上限（不含体质）——按新公式现算，供玩家估量
                        float warnBaseCap = DouluoPlugin.CapForSlot(targetSlot);
                        float warnPerRound = SoulShockRules.PerRoundDamage(year, warnBaseCap, targetSlot);
                        ShowMsg("<color=#FF3B30>⚠ 越级强吸警告：该魂环超过第 " + targetSlot + " 环上限 "
                            + cap.ToString("0") + " 年，强行吸收将触发 4 轮灵魂震荡（每轮真实伤害、无视护甲，每轮约 "
                            + warnPerRound.ToString("0.#") + " 点真伤）！"
                            + "3 秒内再按一次吸收键确认，过期需重新警告</color>");
                    }
                    break;

                case SoulAbsorbAction.BeginShock:
                    // 窗口内二次确认：正式入锁（地面）并启动 4 轮灵魂震荡（Absorb/AbsorbGroundDrop 内部统一走占用锁契约）
                    if (isGround)
                    {
                        if (SoulRing.AbsorbGroundDrop(player, soul, groundDrop))
                        {
                            s_absorbGroundDrop = groundDrop;
                            s_absorbGroundPeerId = CoopSyncManager.PeerIdOf(player);
                        }
                        else
                        {
                            s_absorbMachine.Reset();
                        }
                    }
                    else
                    {
                        if (SoulRing.Absorb(player, soul, invRing)) s_absorbRing = invRing;
                        else s_absorbMachine.Reset();
                    }
                    break;
            }
        }

        private void TickAbsorbMachine(Player player, SoulState soul)
        {
            TickAbsorbMachine(player, soul, false);
        }

        private void TickAbsorbMachine(Player player, SoulState soul, bool forceInterrupt)
        {
            SoulAbsorbPhase phase = s_absorbMachine.Phase;
            if (phase == SoulAbsorbPhase.Idle)
            {
                // 空闲时目标引用必须为空：清理遗留（世界切换后宿主引用被重置而状态机自复位的情况）
                if (s_absorbRing != null) s_absorbRing = null;
                if (s_absorbGroundDrop != null) ReleaseGroundOccupy(s_absorbGroundDrop);
                return;
            }

            bool rightClick, escape, dodge;
            ShortcutInput.ReadChannelCancelInputs(out rightClick, out escape, out dodge);
            bool cancel = ChannelInputRules.ShouldCancel(rightClick, escape, UiModalStack.IsAnyOpen, dodge);
            // 翻滚 / 受击硬直 / 阵亡：真实方法已反射核实（Player.InDodge / Player.InMinorAction / Character.IsStaggering）
            bool interrupted = forceInterrupt || player.IsDead() || cancel || player.InDodge() || player.IsStaggering() || player.InMinorAction();

            float dist = 0f;
            if (s_absorbGroundDrop != null)
            {
                if (SoulRing.IsGroundDropConsumed(s_absorbGroundDrop)) interrupted = true;
                else dist = Vector3.Distance(player.transform.position, s_absorbGroundDrop.transform.position);
            }
            else if (phase == SoulAbsorbPhase.NormalAbsorb || phase == SoulAbsorbPhase.ShockAbsorb)
            {
                // 读条期目标引用丢失（世界切换/异常）才中断，且两种吸收源看各自的引用：
                // 地面吸收看 s_absorbGroundDrop（走到本分支即为 null ⇒ 丢目标），背包吸收看 s_absorbRing。
                // 旧写法在本分支无条件置中断标志（不看吸收源），背包吸收（本就没有地面引用）因此第一帧即被误断（B1）。
                if (SoulAbsorbTargetRules.TargetLost(s_absorbMachine.IsGroundLoot, s_absorbGroundDrop != null, s_absorbRing != null))
                {
                    interrupted = true; // 目标引用丢失（世界切换/异常）
                }
            }

            SoulAbsorbTick tick = s_absorbMachine.Tick(Time.time, dist, interrupted);
            switch (tick.Action)
            {
                case SoulAbsorbAction.Interrupted:
                    // 任何中断路径瞬间释放占用锁（震荡会话由 CancelShockSession 内部释放并写回 ZDO）
                    if (tick.TransitionPhase == SoulAbsorbPhase.ShockAbsorb)
                    {
                        SoulRing.CancelShockSession("吸收被中断（超距/翻滚/硬直/阵亡/取消）", player);
                    }
                    if (tick.ShouldReleaseOccupy && s_absorbGroundDrop != null)
                    {
                        ReleaseGroundOccupy(s_absorbGroundDrop);
                    }
                    s_absorbRing = null;
                    break;

                case SoulAbsorbAction.Completed:
                    if (tick.TransitionPhase == SoulAbsorbPhase.ShockAbsorb)
                    {
                        // 震荡完成由 SoulRing.TickShock 结算吸收并释放占用锁，这里只清本地引用
                        s_absorbRing = null;
                        s_absorbGroundDrop = null;
                        s_absorbGroundPeerId = 0L;
                    }
                    else
                    {
                        var invRing = s_absorbRing;
                        var groundDrop = s_absorbGroundDrop;
                        s_absorbRing = null;
                        s_absorbGroundDrop = null;
                        s_absorbGroundPeerId = 0L;
                        if (invRing != null)
                        {
                            SoulRing.Absorb(player, soul, invRing);
                        }
                        else if (groundDrop != null)
                        {
                            bool absorbed = SoulRing.AbsorbGroundDrop(player, soul, groundDrop);
                            if (!absorbed) ReleaseGroundOccupy(groundDrop); // 内部失败已释放，此处幂等兜底
                        }
                    }
                    break;
            }
        }

        // ---------- 工单 09：两段式吸收端内黑盒探针（只读回显状态机；按键/取消走真实宿主路径，零后门） ----------

        public static string ProbeAbsorbStateText(Player player, SoulState soul)
        {
            return FormatAbsorbProbeState(player);
        }

        public static string ProbeAbsorbPressText(Player player, SoulState soul)
        {
            DouluoPlugin inst = Instance;
            if (inst == null) return "phase=NoInstance";
            inst.HandleAbsorbKeyPress(player, soul);
            return FormatAbsorbProbeState(player);
        }

        public static string ProbeAbsorbCancelText(Player player, SoulState soul)
        {
            DouluoPlugin inst = Instance;
            if (inst == null) return "phase=NoInstance";
            inst.TickAbsorbMachine(player, soul, true);
            return FormatAbsorbProbeState(player);
        }

        private static string FormatAbsorbProbeState(Player player)
        {
            float hp = player != null ? player.GetHealth() : -1f;
            return string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "phase={0} elapsed={1:0.00} holdsOccupy={2} ringYear={3} slotCap={4:0} isGround={5} round={6} hp={7:0.0}",
                s_absorbMachine.Phase, s_absorbMachine.Elapsed(Time.time), s_absorbMachine.HoldsOccupy,
                s_absorbMachine.RingYear, s_absorbMachine.SlotCap, s_absorbMachine.IsGroundLoot,
                s_absorbMachine.CurrentRound(Time.time), hp);
        }

        private bool TryOccupyGround(Player player, ItemDrop ground)
        {
            if (ground == null || SoulRing.IsGroundDropConsumed(ground)) return false;
            try
            {
                long myPeer = CoopSyncManager.PeerIdOf(player);
                var sm = SoulRing.ReadLootState(ground);
                string failReason;
                if (!sm.TryBeginOccupy(myPeer, player.GetPlayerName(), SoulRing.NetNow(), out failReason))
                {
                    ShowMsg(failReason);
                    return false;
                }
                SoulRing.WriteLootState(ground, sm);
                int yr = SoulRing.RingYear(ground.m_itemData);
                DouluoPlugin.Log.LogInfo("[Coop] Begin occupy ground ring year=" + yr + " peer=" + myPeer);
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] begin occupy failed: " + e.Message);
                return false;
            }
        }

        private void ReleaseGroundOccupy(ItemDrop drop)
        {
            if (drop == null) return;
            if (SoulRing.IsGroundDropConsumed(drop))
            {
                s_absorbGroundDrop = null;
                s_absorbGroundPeerId = 0L;
                return;
            }
            try
            {
                var sm = SoulRing.ReadLootState(drop);
                sm.ReleaseOccupy(s_absorbGroundPeerId, SoulRing.NetNow());
                SoulRing.WriteLootState(drop, sm);
                DouluoPlugin.Log.LogInfo("[Coop] Absorb interrupted -> released occupy lock peer=" + s_absorbGroundPeerId);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] release occupy failed: " + e.Message);
            }
            s_absorbGroundDrop = null;
            s_absorbGroundPeerId = 0L;
        }
    }

    // 纯逻辑层：委托至 Core/SoulProgression（兼容原有调用与参数）
    public static class SoulMath
    {
        public static float Need(int level)
        {
            float baseVal = DouluoPlugin.CfgXpCurveBase != null ? DouluoPlugin.CfgXpCurveBase.Value : 320f;
            float powVal = DouluoPlugin.CfgXpCurvePow != null ? DouluoPlugin.CfgXpCurvePow.Value : 0.90f;
            int earlyThreshold = DouluoPlugin.CfgXpEarlyLevelThreshold != null ? DouluoPlugin.CfgXpEarlyLevelThreshold.Value : SoulProgression.DefaultEarlyLevelThreshold;
            float earlyMult = DouluoPlugin.CfgXpEarlyMult != null ? DouluoPlugin.CfgXpEarlyMult.Value : SoulProgression.DefaultEarlyMult;
            return SoulProgression.Need(level, baseVal, powVal, earlyThreshold, earlyMult);
        }

        public static int LevelCap(int rings, int maxLevel)
        {
            return SoulProgression.LevelCap(rings, maxLevel);
        }

        // 击杀经验：年份对数曲线（精英 ×2.5、星级 1.0/1.5/2.2），全部参数读 cfg
        // isBoss：被击杀者是不是「世界 Boss」（宿主传 SoulProgression.IsWorldBossForXp(victim.IsBoss(), victim.BossOrder())
        // ＝原版 m_boss 旗标 且 bossOrder > 0，见 Core 同名判据注释）；
        // 是则再乘 cfg [成长] Boss经验倍率（与精英倍率相乘、不设上限）。
        public static float KillXp(float year, bool isElite, int starLevel, bool isBoss = false)
        {
            float baseVal = DouluoPlugin.CfgXpBase != null ? DouluoPlugin.CfgXpBase.Value : 30f;
            float perLogYear = DouluoPlugin.CfgXpPerLogYear != null ? DouluoPlugin.CfgXpPerLogYear.Value : 120f;
            float eliteMult = DouluoPlugin.CfgXpEliteMult != null ? DouluoPlugin.CfgXpEliteMult.Value : 2.5f;
            float bossMult = DouluoPlugin.CfgBossXpMult != null ? DouluoPlugin.CfgBossXpMult.Value : 3f;
            return SoulProgression.KillXp(year, isElite, starLevel, baseVal, perLogYear, eliteMult, isBoss, bossMult);
        }

        // 吸环溢出：锚定下一段 10 级总经验的 30% × (年份 / 当前槽位上限)，钳 10%~45%
        public static float OverflowXp(float year, float slotCap, int currentLevel)
        {
            int maxLevel = SoulState.ConfiguredMaxLevel;
            float baseVal = DouluoPlugin.CfgXpCurveBase != null ? DouluoPlugin.CfgXpCurveBase.Value : 320f;
            float powVal = DouluoPlugin.CfgXpCurvePow != null ? DouluoPlugin.CfgXpCurvePow.Value : 0.90f;
            int earlyThreshold = DouluoPlugin.CfgXpEarlyLevelThreshold != null ? DouluoPlugin.CfgXpEarlyLevelThreshold.Value : SoulProgression.DefaultEarlyLevelThreshold;
            float earlyMult = DouluoPlugin.CfgXpEarlyMult != null ? DouluoPlugin.CfgXpEarlyMult.Value : SoulProgression.DefaultEarlyMult;
            return SoulProgression.OverflowXp(year, slotCap, currentLevel, maxLevel, baseVal, powVal, earlyThreshold, earlyMult);
        }

        public static void ApplyXp(int maxLevel, int rings, ref int level, ref float exp, Action<int> onLevelUp)
        {
            float baseVal = DouluoPlugin.CfgXpCurveBase != null ? DouluoPlugin.CfgXpCurveBase.Value : 320f;
            float powVal = DouluoPlugin.CfgXpCurvePow != null ? DouluoPlugin.CfgXpCurvePow.Value : 0.90f;
            int earlyThreshold = DouluoPlugin.CfgXpEarlyLevelThreshold != null ? DouluoPlugin.CfgXpEarlyLevelThreshold.Value : SoulProgression.DefaultEarlyLevelThreshold;
            float earlyMult = DouluoPlugin.CfgXpEarlyMult != null ? DouluoPlugin.CfgXpEarlyMult.Value : SoulProgression.DefaultEarlyMult;
            SoulProgression.ApplyXp(maxLevel, rings, ref level, ref exp, onLevelUp, baseVal, powVal, earlyThreshold, earlyMult);
        }
    }

    public static class SelfTest
    {
        // M2 四表真源的期望加载行数（56 武魂 × 9 槽 = 504 被动，主动表 W22 扩池 +1 = 505，表现表 1,009 = 505 + 504）
        private const int ExpectedWuhunRows = 56;
        private const int ExpectedActiveRows = 505;
        private const int ExpectedPassiveRows = 504;
        private const int ExpectedPresentationRows = 1028;

        public static void Run()
        {
            try
            {
                // 07 refine#4 P2：参数键四口径（数值/开关/枚举/符号）互斥检查 —— 加载期就把重叠喷出来，
                // 不等玩家按技能才发发现（自检单源 SkillParamRules.SelfCheck，xUnit 同步锁定）。
                IReadOnlyList<string> ruleProblems = SkillParamRules.SelfCheck();
                bool rulesOk = ruleProblems.Count == 0;
                if (!rulesOk)
                {
                    for (int i = 0; i < ruleProblems.Count; i++)
                    {
                        DouluoPlugin.Log.LogError("[SelfTest] " + ruleProblems[i]);
                    }
                }
                else
                {
                    DouluoPlugin.Log.LogInfo("[SelfTest] PASS 参数键四口径互斥检查");
                }
                // 收口片：位移反射依赖加载期自检（AddStaggerDamage / m_body / SetAlerted）
                IReadOnlyList<string> reflectProblems = TraversalRuntime.ReflectionSelfCheck();
                bool reflectOk = reflectProblems.Count == 0;
                if (!reflectOk)
                {
                    for (int i = 0; i < reflectProblems.Count; i++)
                    {
                        DouluoPlugin.Log.LogError("[SelfTest] " + reflectProblems[i]);
                    }
                }
                // 1) 四张新表是否都在 Data/ 下（旧五表已在发包白名单里退役，不再做存在性前提）
                string unusedPath;
                bool csvFilesPresent = true;
                for (int i = 0; i < DataPaths.CoreTableFiles.Length; i++)
                {
                    if (!DataPaths.TryResolveDataFile(DataPaths.CoreTableFiles[i], "SelfTest", out unusedPath)) csvFilesPresent = false;
                }

                // 2) 装载与计数：wuhun 走 WuhunData，主动/被动表各解析一遍，表现表走 SkillPresentationRuntime
                WuhunData.EnsureLoaded();
                int wuhunRows = WuhunData.All != null ? WuhunData.All.Count : 0;
                int activeRows = CountSkillRows("active_skill_defs.csv", false);
                int passiveRows = CountSkillRows("passive_skill_defs.csv", true);

                SkillSounds.EnsureLoaded();
                SkillCustomActions.EnsureLoaded();
                SkillSystem.EnsureLoaded();
                int presentationRows = SkillPresentationRuntime.Count;
                string presentationError = SkillPresentationRuntime.LastError;

                bool countsOk = wuhunRows == ExpectedWuhunRows
                    && activeRows == ExpectedActiveRows
                    && passiveRows == ExpectedPassiveRows
                    && presentationRows == ExpectedPresentationRows;

                if (!csvFilesPresent || !countsOk)
                {
                    DouluoPlugin.Log.LogError("[SelfTest] FAIL CSV health check (filesPresent=" + csvFilesPresent
                        + ", wuhun=" + wuhunRows + "/" + ExpectedWuhunRows
                        + ", active=" + activeRows + "/" + ExpectedActiveRows
                        + ", passive=" + passiveRows + "/" + ExpectedPassiveRows
                        + ", presentation=" + presentationRows + "/" + ExpectedPresentationRows
                        + (string.IsNullOrEmpty(presentationError) ? "" : ", presentationError=" + presentationError) + ")");
                    // 工单 12 升级：缺表/计数异常时给玩家可见提示，而不是等按技能才发现「按不出来」（旧猜词兜底已删）
                    DouluoPlugin.ShowMsg("【数据表异常】技能数据缺失，请检查 Data/*.csv 是否完整（详见日志）");
                    return;
                }
                // 收口片：SelfCheck 重叠进总判定（重叠 = FAIL，不静默放过）
                if (!rulesOk)
                {
                    DouluoPlugin.Log.LogError("[SelfTest] FAIL 总判定：参数键四口径互斥（重叠 " + ruleProblems.Count + " 处，详见上方）");
                    return;
                }
                // refine#4：位移反射自检失败也进总判定（照 rulesOk 范式，不静默放过）
                if (!reflectOk)
                {
                    DouluoPlugin.Log.LogError("[SelfTest] FAIL 总判定：位移反射依赖断链（" + reflectProblems.Count + " 处，详见上方）");
                    return;
                }
                DouluoPlugin.Log.LogInfo("[SelfTest] PASS CSV health check (wuhun=" + wuhunRows
                    + ", active=" + activeRows + ", passive=" + passiveRows + ", presentation=" + presentationRows + ")");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogError("[SelfTest] EXCEPTION " + e);
            }
        }

        // 用与运行时同一套 Core 解析器把一张技能表完整解一遍，返回数据行数；解不开时把原因写进日志而不是静默当 0。
        private static int CountSkillRows(string fileName, bool passive)
        {
            string path;
            if (!DataPaths.TryResolveDataFile(fileName, "SelfTest", out path)) return 0;

            string text;
            string decodeError;
            if (!SkillCsvV2Parser.TryDecodeUtf8(File.ReadAllBytes(path), fileName, out text, out decodeError))
            {
                DouluoPlugin.Log.LogWarning("[SelfTest] " + decodeError);
                return 0;
            }

            var errors = new List<string>();
            int rows = passive
                ? SkillCsvV2Parser.ParsePassiveCsv(text, fileName, errors).Count
                : SkillCsvV2Parser.ParseActiveCsv(text, fileName, errors).Count;

            if (errors.Count > 0) DouluoPlugin.Log.LogWarning("[SelfTest] " + fileName + " parse error: " + errors[0]);
            return rows;
        }
    }

    // 工单 01：换魂原子序列的宿主侧审计（DouluoPlugin.Log 落日志；dd_setsoul 与 Reroll 共用单一审计源）。
    // 02 单服主面板依赖同一日志前缀 [SoulReset] 观测「换魂全清 / 洗练保留环」两条路径（含洗练后钩子的真身授槽触发）。
    public sealed class SoulResetAuditLog : SoulResetRules.ISoulResetAudit
    {
        public void OnStepBegin(string step)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[SoulReset] step begin: " + step);
        }

        public void OnStepDone(string step)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[SoulReset] step ok: " + step);
        }

        public void OnStepFailed(string step)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulReset] step failed: " + step + "（停机补偿，不落盘）");
        }

        public void OnHookFired()
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[SoulReset] 保留环洗练后钩子已触发（真身授槽自愈；不再补发魂技）");
        }

        public void OnCompensateFailed(string step, string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulReset] compensate failed at " + step + ": " + message);
        }
    }

    public class SoulState
    {
        public static SoulState Local;

        public int Level = 1;
        public float Exp;
        public float Spirit = 50f;
        public int ModelTier;   // 器武魂基础模型档位（0=最差）
        public string SoulId = "";
        public string SoulCategory = "";
        public float Mastery;
        public int RerollCount;
        public List<AbsorbedRingRecord> Rings = new List<AbsorbedRingRecord>();
        public string LearnedSkills = "";
        public string Bones = "";
        // 单 C2：精调（魂力投入）档位表 —— 单键逗号分隔 `skillId:value,skillId:value`
        // （解析/序列化单源 Core TuneInvestmentRules；读写口 TuneInvestmentRuntime）。
        // 随角色存档持久化（SoulSaveCodec.KeyTune），随 dd_skills 同层复制/入档。
        public string TuneTable = "";
        // M8-03：演出覆盖层（PresentationOverlay.Encode/Decode 口径，随角色存档持久化，不发包）
        public string PresOverlayText = "";

        public bool IsReadOnly;
        public int SavedSchemaVersion = SoulSaveCodec.CurrentSchemaVersion;
        public bool WasLegacyReset;
        public string SchemaWarning = "";

        // mp-fix-world-mutation-sync（issue 03 方案甲）：最近一次 AddExp 的实发经验额（未消费前累积）。
        // 消费方＝WorldMutationRuntime.OnClientCommit（传给 DeriveIntents 作为 OpAddExp.xpAmount）；
        // AddExp 尾部与 ApplyLoadResult 双重兜底清零（未同步/只读/回滚不残留）。
        private float _pendingExpGrant;

        public float PendingExpGrant { get { return _pendingExpGrant; } }

        public float ConsumePendingExpGrant()
        {
            float v = _pendingExpGrant;
            _pendingExpGrant = 0f;
            return v;
        }

        public string SoulName
        {
            get { return SoulModels.ResolveSoulName(SoulId, SoulCategory, ModelTier, "未觉醒"); }
        }

        public int RingsAbsorbed
        {
            get { return Rings != null ? Rings.Count : 0; }
        }

        public string RingYears
        {
            get { return SoulSaveCodec.FormatRingYearsCsv(Rings); }
        }

        // 实时从 Rings + Affix 目录派生的词缀汇总（不落盘，Single Source of Truth）
        public float AffixHpPct;
        public float AffixDmgPct;
        public float PhysiqueBonus;
        public float ResBlunt, ResSlash, ResPierce, ResChop, ResFire, ResFrost, ResLightning, ResPoison;
        public float BoneHpPct, BoneDmgPct;
        // 魂骨特殊增益聚合（预留：后续按怪物/部位扩展；元素伤害四条为「固定点数追加」定值，直接加到命中对应元素）
        public float BoneLifesteal, BoneResAll, BoneSpiritFlat, BoneMovePct;
        public float BoneFireFlat, BoneFrostFlat, BoneLightningFlat, BonePoisonFlat;
        // 超限强吸（越级吸收）的溢出年份折算出的魂力上限加成：不落盘，派生自已吸环记录的年轮溢出
        // （与 AffixHpPct/BoneSpiritFlat 同族，由 RefreshAffixBonus 末尾重算；存档里只有环的年份与槽位）
        public float RingOverflowSpiritFlat;

        public void RefreshAffixBonus()
        {
            float baseCap = DouluoPlugin.CfgResCap != null ? DouluoPlugin.CfgResCap.Value : 60f;
            float resCap = ArchetypeRules.ResistCapPct(SoulId, baseCap);
            var bonus = RingAffixCalculator.Compute(Rings, resCap);
            AffixHpPct = bonus.HpPct;
            AffixDmgPct = bonus.DmgPct;
            PhysiqueBonus = bonus.PhysiqueBonus;
            ResBlunt = bonus.ResBlunt;
            ResSlash = bonus.ResSlash;
            ResPierce = bonus.ResPierce;
            ResChop = bonus.ResChop;
            ResFire = bonus.ResFire;
            ResFrost = bonus.ResFrost;
            ResLightning = bonus.ResLightning;
            ResPoison = bonus.ResPoison;
            // 超限强吸的溢出年份 → 魂力上限：本方法已是「由已吸环派生属性」的唯一重算点（读档 / 吸环 /
            // dd_absorb / 换魂 / 管理面 / 控制台改环全覆盖），因此挂在此处而不是新开独立方法逐点调用
            // （否则会漏 dd_trimrings 与洗练回滚）。基准上限取含体质加成的同源口径（与越级震荡判据一致）。
            RingOverflowSpiritFlat = SoulProgression.OverflowSpiritFlat(
                Rings,
                AbsorbCapWithBonusForSlot,
                DouluoPlugin.CfgOverflowSpiritRate != null ? DouluoPlugin.CfgOverflowSpiritRate.Value : SoulProgression.DefaultOverflowSpiritRate,
                DouluoPlugin.CfgOverflowRatioCap != null ? DouluoPlugin.CfgOverflowRatioCap.Value : SoulProgression.DefaultOverflowRatioCap,
                DouluoPlugin.CfgOverflowSpiritTotalCap != null ? DouluoPlugin.CfgOverflowSpiritTotalCap.Value : SoulProgression.DefaultOverflowSpiritTotalCap);
        }

        public void RefreshBoneBonus()
        {
            var list = SoulBone.Parse(Bones);
            BoneHpPct = SoulBone.TotalHp(list);
            BoneDmgPct = SoulBone.TotalDmg(list);
            BoneLifesteal = 0f; BoneResAll = 0f; BoneSpiritFlat = 0f; BoneMovePct = 0f;
            BoneFireFlat = 0f; BoneFrostFlat = 0f; BoneLightningFlat = 0f; BonePoisonFlat = 0f;
            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i];
                if (b == null || string.IsNullOrEmpty(b.Affix)) continue;
                var ids = b.Affix.Split(',');
                for (int k = 0; k < ids.Length; k++)
                {
                    var def = BoneSpecial.Get(ids[k]);
                    if (def == null) continue;
                    float v = BoneSpecial.Value(def, b.Year);
                    switch (def.Stat)
                    {
                        case "lifesteal": BoneLifesteal += v / 100f; break;
                        case "resall": BoneResAll += v; break;
                        case "spirit": BoneSpiritFlat += v; break;
                        case "movespeed": BoneMovePct += v; break;
                        case "firedmg": BoneFireFlat += v; break;
                        case "frostdmg": BoneFrostFlat += v; break;
                        case "lightningdmg": BoneLightningFlat += v; break;
                        case "poisondmg": BonePoisonFlat += v; break;
                    }
                }
            }
            // 魂骨派生被动（2026-12-30 拍板）：5% 自带被动 + 同源套装 ⇒ 按装备态重算并重写账本
            // （前缀 bone:passive:，先清后写 ⇒ 卸下即失效）。纯规则在 Core BonePassiveRules，宿主接线在 BonePassiveRuntime。
            BonePassiveRuntime.Sync(this);
            // 2026-12-30 第二批：非常驻通道（conditional / event / aura / 带 scope_tag）走 PassiveRuntime.GetEntries
            // 的 entries 链路 ⇒ 融合/剥离后必须失效 entries 缓存并重算一次（Refresh 内部会再调一次 Sync，幂等）。
            PassiveRuntime.Refresh(this);
        }

        // 运行时状态（不存档）
        public Dictionary<int, float> Cooldowns = new Dictionary<int, float>();
        public readonly StatusLedger Ledger = new StatusLedger();
        public float TrueBodyUntil, TrueBodyReady;

        public float GetCooldown(int slot)
        {
            float t;
            if (Cooldowns.TryGetValue(slot, out t)) return Mathf.Max(0f, t - Time.time);
            return 0f;
        }

        public void SetCooldown(int slot, float cd)
        {
            float cdr = DdBuffs.Get(this, StatusStat.CooldownPct);
            // 单 C2 精调（魂力投入）：CD 乘区只在本函数乘一次（**全仓唯一写 CD 点**），按 slot（= skill.Order）
            // 找回本技的投入后乘 Core 单源减幅（下限 50%）。调用方照旧写「基础 CD」，因此：
            //   ① 任何写 CD 点（主路径 / 引导结算 / 冷却组 / 载荷自设 CD）都不会漏乘；
            //   ② 也不会因为各写各乘而双算；
            //   ③ 乘序固定为「基础 CD → 精调减幅 → CDR」。
            // 例外（如实登记）：SetCooldownAfterCdr 是「成品秒数」入口（combo 打折 / 造食 20s 防刷底线），不经本乘区。
            float tunedCd = cd * TuneInvestmentRuntime.CooldownMultiplierOfOrder(this, slot);
            float actualCd = CombatPipeline.ComputeCooldownWithCdr(tunedCd, cdr);
            Cooldowns[slot] = Time.time + actualCd;
        }

        /// <summary>写入已经完成 CDR 与防刷钳制的成品冷却（造食技专用：见 SoulFoodRules.ComputeConjureCooldownAfterCdr）。</summary>
        public void SetCooldownAfterCdr(int slot, float actualCooldownSeconds)
        {
            Cooldowns[slot] = Time.time + Mathf.Max(0f, actualCooldownSeconds);
        }

        // 冷却存档：存剩余秒数，重进世界后按剩余时间恢复
        public string CooldownText()
        {
            return SoulProgression.FormatCooldowns(Cooldowns, Time.time);
        }

        public void LoadCooldowns(string spec)
        {
            Cooldowns = SoulProgression.ParseCooldowns(spec, Time.time);
        }

        // ---------------- M8-03 演出覆盖层读写（覆盖层优先、缺省回落基线） ----------------

        /// <summary>按 skill_id 取覆盖条目（无则 null）。</summary>
        public PresentationOverlayEntry GetPresOverlayEntry(string skillId)
        {
            PresentationOverlayEntry e;
            return PresentationOverlay.TryGetEntry(PresOverlayText, skillId, out e) ? e : null;
        }

        /// <summary>写入/合并一条覆盖（同 skill_id 旧条目替换；空条目 = 删除该覆盖），随后落盘。</summary>
        public void SetPresOverlayEntry(PresentationOverlayEntry entry)
        {
            if (IsReadOnly) return;
            var list = PresentationOverlay.Decode(PresOverlayText);
            string key = entry == null ? "" : SkillIdFormat.Normalize(entry.SkillId);
            if (key.Length == 0 && entry != null) key = entry.SkillId == null ? "" : entry.SkillId.Trim();
            for (int i = list.Count - 1; i >= 0; i--)
            {
                string k = SkillIdFormat.Normalize(list[i].SkillId);
                if (k.Length == 0) k = list[i].SkillId == null ? "" : list[i].SkillId.Trim();
                if (string.Equals(k, key, System.StringComparison.OrdinalIgnoreCase)) list.RemoveAt(i);
            }
            if (entry != null && !entry.IsEmpty && !string.IsNullOrEmpty(entry.SkillId)) list.Add(entry);
            PresOverlayText = PresentationOverlay.Encode(list);
            Save();
        }

        public float DamageBonusPct
        {
            get
            {
                // 被动单源化（记债①）：被动伤害只走账本 DdBuffs.Get(StatusStat.DamagePct)，
                // 本属性只汇总词缀 + 魂骨；旧 PassiveDmgPct 镜像门控恒为 0，已随镜像字段删除。
                return AffixDmgPct + BoneDmgPct;
            }
        }

        // 被动魂技调度状态与 V2 缓存汇总（不落盘）
        internal readonly PassiveRuntimeState RuntimeState = new PassiveRuntimeState();
        public bool PassiveV2Active;
        public PassiveAggregateResult PassiveAggregate = PassiveAggregateResult.Empty;

        // 被动单源化（记债①）：原 37 个 Passive* float 镜像字段已删除。
        // 被动数值唯一权威源 = 账本 passive:perm:* 条目（PassiveLedgerBridge.SyncAggregate 挂账），
        // 只读展示走 DdBuffs.GetPassive(soul, StatusStat.X)，全来源合成走 DdBuffs.Get。
        // PassiveAggregate 保留：它是引擎聚合快照（护盾充能/光环广播的规格源），不是逐维镜像。

        public void RefreshPassiveBonus()
        {
            PassiveRuntime.Refresh(this);
        }



        public int ActiveSkillCount
        {
            get
            {
                var list = SkillSystem.ParseLearned(LearnedSkills);
                int n = 0;
                for (int i = 0; i < list.Count; i++) if (list[i].Type == "active") n++;
                return n;
            }
        }

        public int PassiveSkillCount
        {
            get
            {
                var list = SkillSystem.ParseLearned(LearnedSkills);
                int n = 0;
                for (int i = 0; i < list.Count; i++) if (list[i].Type == "passive") n++;
                return n;
            }
        }

        private Player player;
        internal Player BoundPlayer { get { return player; } }

        public float SpiritMax
        {
            get
            {
                float baseVal = DouluoPlugin.CfgSpiritBase != null ? DouluoPlugin.CfgSpiritBase.Value : 80f;
                float perLevel = DouluoPlugin.CfgSpiritPerLevel != null ? DouluoPlugin.CfgSpiritPerLevel.Value : 2.5f;
                // 等级基线应用 W07/W08 专享上限加成（+30%），再叠加被动 / 魂骨 / Buff 固定魂力 / 超限溢出年份折算
                float soulBaseMax = SpiritRules.ApplySoulMaxBonus(SpiritRules.BaseMax(Level, baseVal, perLevel), SoulId);
                return soulBaseMax
                    + BoneSpiritFlat + DdBuffs.Get(this, StatusStat.SpiritMaxFlat)
                    + RingOverflowSpiritFlat;
            }
        }

        // 魂力回复速度：同样由魂师等级与魂环决定，并套用 W07/W08 专享回复加成（+35%）与被动 spirit_regen
        // 拆两段（2026-12-27「只折基础」）：基础段（等级/环/武魂倍率/百分比通道）与定值段（StatusStat.SpiritRegen 的 flat）
        // 各自有独立属性，SpiritRegenPerSecond = Max(0, 基础段 + 定值段)（对外值与原 getter 逐位等价）。
        public float SpiritRegenBasePerSecond
        {
            get
            {
                float baseRegen = DouluoPlugin.CfgSpiritRegen != null ? DouluoPlugin.CfgSpiritRegen.Value : 3.0f;
                float perLevel = DouluoPlugin.CfgSpiritRegenPerLevel != null ? DouluoPlugin.CfgSpiritRegenPerLevel.Value : SpiritRules.DefaultRegenPerLevel;
                float perRing = DouluoPlugin.CfgSpiritRegenPerRing != null ? DouluoPlugin.CfgSpiritRegenPerRing.Value : SpiritRules.DefaultRegenPerRing;
                float soulRegen = SpiritRules.ApplySoulRegenBonus(
                    SpiritRules.BaseRegenPerSecond(Level, RingsAbsorbed, baseRegen, perLevel, perRing),
                    SoulId);
                // 工单 07：魂力回复按 soulRegen * mult + flat 生效（保留 SpiritRegen 加法项兼容既有 t13 断言）
                float spiritMult = CombatPipeline.ComputeSpiritRegenMultiplier(1f, DdBuffs.Get(this, StatusStat.SpiritRegenPct));
                return soulRegen * spiritMult;
            }
        }

        // 魂力回复的定值加成段（被动/光环给的 X/s，战斗中不折半）
        public float SpiritRegenFlatPerSecond
        {
            get { return DdBuffs.Get(this, StatusStat.SpiritRegen); }
        }

        public float SpiritRegenPerSecond
        {
            get { return Mathf.Max(0f, SpiritRegenBasePerSecond + SpiritRegenFlatPerSecond); }
        }

        // P2-27：等级上限配置的单点读取——LevelCap（本类）、ApplyXp（CheckLevelUp）、读档钳制（Ensure）
        // 与四道魂环吸收闸全部走这一处，避免「同语义两处各写」导致参数链分叉。
        // 缺省 99 = cfg [成长]魂力等级上限 的出厂值（与 SoulMath.OverflowXp 的回退口径一致）。
        public static int ConfiguredMaxLevel
        {
            get { return DouluoPlugin.CfgMaxLevel != null ? DouluoPlugin.CfgMaxLevel.Value : 99; }
        }

        // 每 10 级必须吸收 1 个魂环才能突破；吸收后上限 +10 级
        public int LevelCap
        {
            get { return SoulMath.LevelCap(RingsAbsorbed, ConfiguredMaxLevel); }
        }

        public int AbsorbSlot
        {
            get
            {
                int slot = RingsAbsorbed + 1;
                if (slot > SkillSlotRules.MaxSlots) slot = SkillSlotRules.MaxSlots;
                return slot;
            }
        }

        public int AbsorbCap
        {
            get { return DouluoPlugin.CapForSlot(AbsorbSlot); }
        }

        public float AbsorbCapWithBonus
        {
            get { return AbsorbCapWithBonusForSlot(AbsorbSlot); }
        }

        // 按槽取「含体质加成」的吸收上限（单源）：本槽用 AbsorbCapWithBonus，其他槽（溢出年份折算）用本方法。
        // 公式与原 AbsorbCapWithBonus 逐位相同：CapForSlot(slot) × (1 + cfg 体质加成 + 已吸环体质词缀)。
        // CfgPhysiqueBonus 必须空判：探针/单测态下配制表未绑定，直接 .Value 会 NRE。
        public float AbsorbCapWithBonusForSlot(int slot)
        {
            float cap = DouluoPlugin.CapForSlot(slot);
            float bonus = DouluoPlugin.CfgPhysiqueBonus != null ? DouluoPlugin.CfgPhysiqueBonus.Value : 0f;
            return cap * (1f + bonus + PhysiqueBonus);
        }

        public string BonusText()
        {
            return string.Format("HP+{0:0}% DMG+{1:0}% 体质+{2:0}% 抗 钝{3:0}/斩{4:0}/刺{5:0}/砍{6:0}/火{7:0}/冰{8:0}/雷{9:0}/毒{10:0} | 被动 HP+{11:0}% DMG+{12:0}% 全抗+{13:0}%",
                AffixHpPct, AffixDmgPct, PhysiqueBonus * 100f,
                ResBlunt, ResSlash, ResPierce, ResChop, ResFire, ResFrost, ResLightning, ResPoison,
                DdBuffs.GetPassive(this, StatusStat.MaxHpPct), DdBuffs.GetPassive(this, StatusStat.DamagePct), DdBuffs.GetPassive(this, StatusStat.ResAllPct));
        }

        public bool IsAwakened
        {
            get { return SoulId != null && SoulId.Length > 0; }
        }

        public float MasteryPct
        {
            get { return Mathf.Clamp01(Mastery / 100f); }
        }

        public int RerollCost
        {
            // 洗练成本已改为固定木材×10 + 石头×10（不再随次数递增，也不再消耗铜锭）
            get { return AwakenRerollRules.RerollWoodCost; }
        }

        public static float Need(int level)
        {
            return SoulMath.Need(level);
        }

        // ---------- 持久化：Player.m_customData（随 .fch 角色存档保存，S1 版本化分键） ----------
        public static SoulState Ensure(Player p)
        {
            if (Local != null && Local.player == p && !WorldProfileRuntime.NeedsWorldBindingRetry()) return Local;

            var s = new SoulState();
            s.player = p;
            // B4：新 SoulState 一律重算本地档案绑定键（同玩家重试/换角色不沿用旧键）
            WorldProfileRuntime.ClearLocalBinding();
            try
            {
                if (p == null)
                {
                    s.RefreshAffixBonus();
                    s.RefreshBoneBonus();
                    s.RefreshPassiveBonus();
                    return s;
                }
                if (p.m_customData == null) p.m_customData = new Dictionary<string, string>();

                bool persistCd = DouluoPlugin.CfgPersistCooldowns != null && DouluoPlugin.CfgPersistCooldowns.Value;
                // 新角色初始魂力与 Lv.1 上限同式（SpiritRules 单一出处）
                float initSpirit = SpiritRules.BaseMax(
                    1,
                    DouluoPlugin.CfgSpiritBase != null ? DouluoPlugin.CfgSpiritBase.Value : 80f,
                    DouluoPlugin.CfgSpiritPerLevel != null ? DouluoPlugin.CfgSpiritPerLevel.Value : 2.5f);

                // B4（spec §6.3 / §2.4）：世界档案生命周期。正常由 CoopSyncManager.EnsureWorldRpcs 对齐
                // EnsureWorldRegistry 时机调用；首帧竞态（RPC 尚未就绪）在此兜底初始化，异常由本方法既有 catch 收口。
                if (!WorldProfileStore.IsInitialized && ZNet.instance != null)
                {
                    WorldProfileRuntime.MarkEnsureWorldAttempt();
                    WorldProfileStore.EnsureWorld();
                    WorldProfileRuntime.ClearEnsureWorldAttempt();
                }

                SchemaLoadResult loadResult = null;
                bool hydratedFromSnapshot = false;
                if (WorldProfileStore.IsInitialized && WorldProfileStore.IsServerProcess)
                {
                    // 服务器进程（单人 / 联机房主 / 专用服）：档案从世界档案条目读；角色侧只做一次性老档清理。
                    if (WorldProfileRuntime.IsReadOnly)
                    {
                        // P1-a/P12-a fail-closed：只读/云端/损坏/EnsureWorld 失败态绝不读角色侧、不清理、不建档。
                        s.IsReadOnly = true;
                        s.SavedSchemaVersion = SoulSaveCodec.CurrentSchemaVersion;
                        s.SchemaWarning = WorldProfileRuntime.ReadOnlyHintZh;
                        s.Spirit = initSpirit;
                        WorldProfileRuntime.NotifyReadOnlyOnce(s.SchemaWarning);
                        Local = s;
                        s.RefreshPassiveBonus();
                        return s;
                    }
                    bool failClosed = false;
                    string failWarning = "";
                    WorldIdentityRules.WorldIdentityToken id = WorldIdentityHost.ResolveLocal();
                    if (!id.Resolved)
                    {
                        // 完全拿不到 playerID ⇒ 不建档不写盘不入绑定表不清理（NeedsWorldBindingRetry 下一帧重试）。
                        s.Spirit = initSpirit;
                        Local = s;
                        s.RefreshPassiveBonus();
                        return s;
                    }
                    string displayName = WorldIdentityHost.LocalDisplayName();
                    long nowUnix = WorldProfileStore.NowUnixSeconds();
                    string profileKey = WorldIdentityHost.ProfileKey(id);
                    bool existedBefore = WorldProfileStore.FindProfile(profileKey) != null;
                    WorldIdentityRules.WorldBindDecision bindDecision =
                        WorldIdentityHost.BindOrVerify(id, displayName, nowUnix);
                    if (bindDecision == WorldIdentityRules.WorldBindDecision.Conflict)
                    {
                        failClosed = true;
                        failWarning = WorldMutationErrorZh.Of(WorldMutationErrorCode.IdentityConflict);
                    }
                    else if (bindDecision == WorldIdentityRules.WorldBindDecision.Invalid)
                    {
                        failClosed = true;
                        failWarning = WorldProfileRuntime.ReadOnlyHintZh;
                    }
                    else
                    {
                        bool created = false;
                        WorldProfileEntry profileEntry = WorldProfileStore.GetOrCreateProfile(
                            profileKey, id.Token, id.Trusted, id.PlayerId, displayName, nowUnix, out created);
                        if (profileEntry == null)
                        {
                            failClosed = true;
                            failWarning = WorldProfileRuntime.ReadOnlyHintZh;
                        }
                        else
                        {
                            WorldProfileRuntime.SetLocalBinding(profileKey);
                            // createdNow = BindOrVerify 首绑建的空档（其内部 GetOrCreateProfile 的 out 未外传，按前后存在性判定）
                            //             或此处 GetOrCreateProfile 兜底建档（SameToken∧档案缺失）。
                            // 非新建 = 档案由 EnsureWorld 从磁盘加载成功（即「已落盘」），无需再写一次。
                            bool createdNow = created || (!existedBefore && WorldProfileStore.FindProfile(profileKey) != null);
                            bool profilePersisted = !createdNow;
                            if (createdNow)
                            {
                                // ★顺序锁（spec §6.3）：首次建档必须立即 FlushNow（不吃 5s 节流）；
                                // 只有落盘成功才许清理老档——顺序反了 = 新档没落盘 + 旧档已删 = 永久双失。
                                WorldProfileRuntime.MarkFlushAttempt();
                                bool flushed = WorldProfileStore.FlushNow(nowUnix);
                                WorldProfileRuntime.ClearFlushAttempt();
                                if (!flushed)
                                {
                                    WorldProfileRuntime.MarkFailClosedReadOnly();
                                    failClosed = true;
                                    failWarning = WorldProfileRuntime.ReadOnlyHintZh;
                                }
                                else
                                {
                                    profilePersisted = true;
                                }
                            }
                            if (failClosed)
                                {
                                    // 落盘失败/不可写：绝不清理老档（旧档仍留在角色侧），本会话 fail-closed。
                                    WorldProfileRuntime.ClearLocalBinding();
                                }
                                else if (!profilePersisted)
                                {
                                    failClosed = true;
                                    failWarning = WorldProfileRuntime.ReadOnlyHintZh;
                                }
                                else
                                {
                                    // 幂等：已带 dd_legacy_purged 跳过；否则 Purge + 写标记（D17 保留 dd_food_quickbar）。
                                    // 顺序锁：此行严格位于世界档案 FlushNow 之后，且只读/失败态不可达。
                                    if (!LegacyCharacterPurgeRules.IsPurged(p.m_customData))
                                    {
                                        PurgeResult purgeResult = LegacyCharacterPurgeRules.Purge(p.m_customData);
                                        LegacyCharacterPurgeRules.MarkPurged(p.m_customData);
                                        if (DouluoPlugin.Log != null)
                                        {
                                            DouluoPlugin.Log.LogInfo("[WorldProfile] legacy character data purged keys=" + purgeResult.RemovedCount);
                                        }
                                    }
                                    // B9（B6 O2）：老档清理之后再把世界档案 food 子对象投影到角色侧（生效态+冷却）。
                                    WorldFoodProfileRules.ApplyToCustomData(p.m_customData, profileEntry.Food, false);
                                    loadResult = SchemaMigrator.LoadAndMigrate(
                                        profileEntry.Data,
                                        SoulSaveCodec.CurrentSchemaVersion,
                                        SchemaMigrator.DefaultMigrations,
                                        null,
                                        initSpirit,
                                        persistCd,
                                        msg => DouluoPlugin.Log.LogWarning("[Schema] " + msg));
                                    if (loadResult.Status == SchemaLoadStatus.Migrated)
                                    {
                                        WorldProfileStore.MarkProfileDirty(profileKey);
                                    }
                                    // F-3（issue 28 / D35，spec §3.4 第 3 步）：退化档（trusted=false：pf:/local:/peer:）玩家进世界
                                    // 给一次人话提示（文本单源 WorldIdentityRules.DegradedHintZh）。落点＝绑定＋档案落盘成功后
                                    // （fail-closed 只读 / 未解析不进来）；非模态 ShowMsg，单次闩禁刷每帧（参 NotifyReadOnlyOnce 先例）。
                                    if (!id.Trusted) WorldProfileRuntime.NotifyDegradedOnce(WorldIdentityRules.DegradedHintZh);
                                }
                            }
                        }
                    if (failClosed)
                    {
                        WorldProfileRuntime.MarkFailClosedReadOnly();
                        if (string.IsNullOrEmpty(failWarning))
                            failWarning = WorldMutationErrorZh.Of(WorldMutationErrorCode.ProfileReadOnly);
                        s.IsReadOnly = true;
                        s.SavedSchemaVersion = SoulSaveCodec.CurrentSchemaVersion;
                        s.SchemaWarning = failWarning;
                        s.Spirit = initSpirit;
                        WorldProfileRuntime.NotifyReadOnlyOnce(s.SchemaWarning);
                        Local = s;
                        s.RefreshPassiveBonus();
                        return s;
                    }
                }
                else if (WorldProfileRuntime.IsReadOnly)
                {
                    // 运行期只读（客机通道异常/EnsureWorld 失败且无服务器支）：不读角色侧，直接只读态。
                    s.IsReadOnly = true;
                    s.SavedSchemaVersion = SoulSaveCodec.CurrentSchemaVersion;
                    s.SchemaWarning = WorldProfileRuntime.ReadOnlyHintZh;
                    s.Spirit = initSpirit;
                    WorldProfileRuntime.NotifyReadOnlyOnce(s.SchemaWarning);
                    Local = s;
                    s.RefreshPassiveBonus();
                    return s;
                }
                else
                {
                    // 客机（B4 过渡：B5 接入 DdWorldProfileSync 后以服务器权威值覆盖；收到 ok 回执前不清理角色侧）。
                    // 客机本会话的写点走 WorldProfileRuntime.Commit 客机乐观副本（不写角色侧文件）。
                    // bug 01：客机在会话已同步后 Player 对象会被原版重建（死亡复活），而角色侧魂键已被
                    // PurgeClientCharacterSide 清掉 ⇒ 读源改用会话权威快照（房主确认过的状态）回灌；未同步前仍读角色侧。
                    IDictionary<string, string> clientSoulSource = p.m_customData;
                    if (WorldMutationRuntime.IsSynced && WorldMutationRuntime.HasAuthoritative)
                    {
                        clientSoulSource = WorldMutationRuntime.AuthoritativeSoulSnapshot();
                        hydratedFromSnapshot = true;
                        if (DouluoPlugin.Log != null)
                        {
                            DouluoPlugin.Log.LogInfo("[Soul] client soul rebuilt from session authoritative snapshot keys=" + clientSoulSource.Count);
                        }
                    }
                    loadResult = SchemaMigrator.LoadAndMigrate(
                        clientSoulSource,
                        SoulSaveCodec.CurrentSchemaVersion,
                        SchemaMigrator.DefaultMigrations,
                        null,
                        initSpirit,
                        persistCd,
                        msg => DouluoPlugin.Log.LogWarning("[Schema] " + msg));
                }

                ApplyLoadResult(s, loadResult, persistCd);
                // bug 01（M-A1）：回灌后立即对齐观测基线（必须在任何可能触发 Save() 的语句之前：W14 重 roll /
                // NormalizeLearned / PruneOrphansAndSave），防「已 Save 未 ack」窗口派反向删除意图。
                if (hydratedFromSnapshot) WorldMutationRuntime.MarkObservedFromClientSoul(s);

                // 世界档案 fail-closed 只读优先级最高（ApplyLoadResult 可能按档案内容复位 IsReadOnly）
                if (WorldProfileRuntime.IsReadOnly)
                {
                    s.IsReadOnly = true;
                    if (string.IsNullOrEmpty(s.SchemaWarning)) s.SchemaWarning = WorldProfileRuntime.ReadOnlyHintZh;
                    WorldProfileRuntime.NotifyReadOnlyOnce(s.SchemaWarning);
                }

                if (loadResult.Status == SchemaLoadStatus.Migrated && DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[Schema] migrated v" + loadResult.MigratedFromVersion
                        + " -> v" + loadResult.CurrentVersion
                        + " (skills=" + (loadResult.Data != null && loadResult.Data.Skills != null ? loadResult.Data.Skills.Count : 0) + ")");
                }

                if (!string.IsNullOrEmpty(loadResult.MigrationNotice))
                {
                    // 魂技位无空位时 slot7 普通技能被退还为未学：不静默丢，日志 + 玩家可见提示都走
                    DouluoPlugin.Log.LogWarning("[Schema] 迁移：第 7 魂技位普通技能「" + loadResult.MigrationNotice + "」无空位可挪，已退还为未学");
                    DouluoPlugin.ShowMsg("存档迁移：魂技位已满 " + SkillSlotRules.MaxSlots + "/" + SkillSlotRules.MaxSlots + "，第 7 位技能「" + loadResult.MigrationNotice + "」已退还为未学");
                }

                if (s.WasLegacyReset)
                {
                    DouluoPlugin.ShowMsg("检测到旧版测试角色存档，已重置为 v1.0 未觉醒初始状态");
                }

                if (!s.IsReadOnly && s.SoulId == "W14")
                {
                    // 旧版鞋子武魂已移除：自动重roll
                    var migrated = WuhunData.Roll("random");
                    if (migrated != null)
                    {
                        s.SoulId = migrated.Id;
                        s.SoulCategory = migrated.Category;
                        s.ModelTier = migrated.Category == "weapon" ? SoulModels.RollModelTier(migrated.Id) : 0;
                        s.Save();
                    }
                }

                if (!s.IsReadOnly)
                {
                    // 魂技规则：一共只有 9 个魂技位（主动+被动合计），读档时整理去重/截断/重排槽位
                    try { SkillSystem.NormalizeLearned(s); }
                    catch (Exception ne) { DouluoPlugin.Log.LogWarning("NormalizeLearned failed: " + ne.Message); }
                    // 单 C2：读档孤儿清理——精调表里指向「已不存在/被动/真身」的条目直接丢（有改动才多一次落盘）。
                    // 必须在 NormalizeLearned 之后：槽位重排会改写 SkillId，先清会把活条目误杀。
                    try { TuneInvestmentRuntime.PruneOrphansAndSave(s); }
                    catch (Exception te) { DouluoPlugin.Log.LogWarning("TuneInvestment prune failed: " + te.Message); }
                }

                if (s.Level > s.LevelCap) s.Level = s.LevelCap;

                // P2-27 存量留痕（只告警、绝不改数据）：环数超出等级允许态 = 已吸 N 环但等级低于第 N 环
                // 所需等级（= LevelCap(N-1)，即「反向少一级」的同一判据）。历史存档（如 Tester Lv.89 + 9 环）
                // 可能有此类存量，本单明确不回滚不删，只留一行日志便于端内辨识。
                // 注意：吸完第 N 环后「等级 = 10N < LevelCap(N)」是正常中间态，不属于非法态。
                if (!s.IsReadOnly && s.RingsAbsorbed > 0
                    && !SoulProgression.CanAbsorbRingAtLevel(s.Level, s.RingsAbsorbed - 1, ConfiguredMaxLevel))
                {
                    DouluoPlugin.Log.LogWarning("[Soul] 存量非法状态（不回滚）：已吸收 " + s.RingsAbsorbed
                        + " 环但当前 Lv." + s.Level + "，第 " + s.RingsAbsorbed + " 环需 Lv."
                        + SoulProgression.RequiredLevelForNextRing(s.RingsAbsorbed - 1, ConfiguredMaxLevel) + "。");
                }

                if (s.IsReadOnly && s.SavedSchemaVersion > SoulSaveCodec.CurrentSchemaVersion)
                {
                    UpgradeAlertModal.ShowAlert(s.SavedSchemaVersion, SoulSaveCodec.CurrentSchemaVersion, s.SchemaWarning);
                }

                // 先绑定 Local 再刷新被动，确保 ShieldMaxCap 与动态属性适配器拿到真实玩家最大生命与实例
                Local = s;
                s.RefreshPassiveBonus();
                return s;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("Load soul state failed: " + e.Message);
                if (WorldProfileRuntime.HandleHostCatch(e))
                {
                    WorldProfileRuntime.MarkFailClosedReadOnly();
                    s.IsReadOnly = true;
                    s.SchemaWarning = WorldProfileRuntime.ReadOnlyHintZh;
                    WorldProfileRuntime.NotifyReadOnlyOnce(s.SchemaWarning);
                }
            }
            Local = s;
            return s;
        }

        internal static void ApplyLoadResult(SoulState s, SchemaLoadResult loadResult, bool persistCd)
        {
            if (s == null || loadResult == null) return;
            s.IsReadOnly = loadResult.IsReadOnly;
            s.SavedSchemaVersion = loadResult.SavedVersion > 0 ? loadResult.SavedVersion : loadResult.CurrentVersion;
            s.WasLegacyReset = loadResult.WasLegacyReset;
            s.SchemaWarning = loadResult.WarningMessage ?? "";

            var data = loadResult.Data ?? new SoulSaveData();
            int maxLv = SoulState.ConfiguredMaxLevel;
            s.Level = Mathf.Clamp(data.Level, 1, maxLv);
            s.Exp = Mathf.Max(0f, data.Exp);
            s.SoulId = data.SoulId ?? "";
            s.SoulCategory = data.SoulCategory ?? "";
            s.ModelTier = Mathf.Max(0, data.ModelTier);
            s.Mastery = Mathf.Clamp(data.Mastery, 0f, 100f);
            s.RerollCount = Mathf.Max(0, data.RerollCount);
            s.Rings = data.Rings != null ? data.Rings : new List<AbsorbedRingRecord>();
            s.LearnedSkills = SoulSaveCodec.EncodeSkills(data.Skills);
            s.Bones = SoulBoneRules.Save(data.Bones);
            s.TuneTable = data.TuneText ?? "";
            s.PresOverlayText = data.PresentationOverlayText ?? "";
            if (persistCd) s.LoadCooldowns(data.CooldownsText);
            else s.Cooldowns.Clear();

            s.RefreshAffixBonus();
            s.RefreshBoneBonus();
            s.Spirit = Mathf.Max(0f, data.Spirit);
            s._pendingExpGrant = 0f;
        }

        internal static SoulState CreateProbeFromLoadResult(SchemaLoadResult loadResult)
        {
            var s = new SoulState();
            ApplyLoadResult(s, loadResult, false);
            s.RefreshPassiveBonus();
            return s;
        }

        public SoulSaveData ToSaveData(bool persistCooldowns)
        {
            return new SoulSaveData
            {
                SchemaVersion = SoulSaveCodec.CurrentSchemaVersion,
                Level = Level,
                Exp = Exp,
                Spirit = Spirit,
                SoulId = SoulId ?? "",
                SoulCategory = SoulCategory ?? "",
                ModelTier = ModelTier,
                Mastery = Mastery,
                RerollCount = RerollCount,
                Rings = Rings != null ? new List<AbsorbedRingRecord>(Rings) : new List<AbsorbedRingRecord>(),
                Skills = SkillSystem.ParseSkillRefs(LearnedSkills),
                Bones = SoulBoneRules.Parse(Bones),
                TuneText = TuneTable ?? "",
                CooldownsText = persistCooldowns ? CooldownText() : "",
                PresentationOverlayText = PresOverlayText ?? ""
            };
        }

        internal bool SaveTo(IDictionary<string, string> target)
        {
            if (IsReadOnly || target == null) return false;
            bool persistCd = DouluoPlugin.CfgPersistCooldowns != null && DouluoPlugin.CfgPersistCooldowns.Value;
            SoulSaveCodec.Encode(ToSaveData(persistCd), target, persistCd);
            return true;
        }

        public void Save()
        {
            if (IsReadOnly) return;
            if (player == null) return;
            // B4（spec §4.4）：唯一写点改造——50 处 Save() 调用点零改动，交给载体路由器三分支
            // （服务器档案工作字典 / 客机乐观副本 / 只读拒写）。不再直接写角色侧 m_customData。
            WorldProfileRuntime.Commit(this);
        }

        // ---------- 武魂觉醒 / 洗练 / 契合度 ----------
        public WuhunDef Awaken(string category)
        {
            if (IsReadOnly)
            {
                DouluoPlugin.ShowMsg("只读保护模式：当前存档版本过高，无法觉醒武魂，请先升级 Mod");
                return null;
            }
            var def = WuhunData.Roll(category);
            if (def == null) return null;
            // 2026-12-08 尘拍板（洗练终态 = 普通武魂技能 0 条）：觉醒 = 从无武魂到有武魂，旧魂技一律作废——
            // 未觉醒时「洗练」走的就是本方法（Reroll 的 !IsAwakened 分支），不在此清就会把上一个武魂的
            // 魂技带进新武魂（既有缺陷）。与其余身份字段（Mastery/ModelTier）同批落地（Awaken 本无回滚语义，
            // 不新增事务序列）。技能集合变了 ⇒ 落盘前同步清精调孤儿条目（同 Reroll/dd_setsoul 的 save 步口径）。
            LearnedSkills = "";
            TuneInvestmentRuntime.PruneOrphans(this);
            SoulId = def.Id;
            SoulCategory = def.Category;
            Mastery = 0f;
            ModelTier = def.Category == "weapon" ? SoulModels.RollModelTier(def.Id) : 0;
            // 成长路线批 B2（spec §2.5 生命周期）：觉醒（无武魂→有武魂）清空当前路线，预设保留；与本次 Save 同收尾。
            GrowthRouteRuntime.OnSoulIdentityChanged(this);
            Save();
            if (MessageHud.instance != null)
            {
                MessageHud.instance.ShowMessage(MessageHud.MessageType.TopLeft,
                    L.F("awaken_success", SoulName, L.SoulCategoryName(SoulCategory)), 0, null, false, false);
            }
            return def;
        }

        // ---------- 物品辅助（按 prefab 名匹配，避免本地化键差异） ----------
        public static int CountPrefab(Inventory inv, string prefabName)
        {
            int total = 0;
            try
            {
                var items = inv.GetAllItems();
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it == null || it.m_dropPrefab == null) continue;
                    if (string.Equals(it.m_dropPrefab.name, prefabName, StringComparison.OrdinalIgnoreCase))
                        total += it.m_stack;
                }
            }
            catch { }
            return total;
        }

        public static bool ConsumePrefab(Inventory inv, string prefabName, int amount)
        {
            if (CountPrefab(inv, prefabName) < amount) return false;
            var matches = new List<ItemDrop.ItemData>();
            try
            {
                var items = inv.GetAllItems();
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it == null || it.m_dropPrefab == null) continue;
                    if (string.Equals(it.m_dropPrefab.name, prefabName, StringComparison.OrdinalIgnoreCase))
                        matches.Add(it);
                }
            }
            catch { return false; }

            int left = amount;
            for (int i = 0; i < matches.Count && left > 0; i++)
            {
                var it = matches[i];
                int take = Mathf.Min(left, it.m_stack);
                try { inv.RemoveItem(it, take); } catch { }
                left -= take;
            }
            return left <= 0;
        }

        // 退回材料（洗练回滚用）：按 prefab 名取原版 prefab 再塞回背包
        public static bool GivePrefab(Inventory inv, string prefabName, int amount)
        {
            if (inv == null || amount <= 0) return false;
            try
            {
                var go = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab(prefabName) : null;
                if (go == null)
                {
                    DouluoPlugin.Log.LogWarning("[GivePrefab] prefab not found: " + prefabName);
                    return false;
                }
                inv.AddItem(go, amount);
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[GivePrefab] failed for " + prefabName + ": " + e.Message);
                return false;
            }
        }

        // 洗练：规则全部收敛到纯核心 AwakenRerollRules（固定木材×10 + 石头×10；洗练 v2 起已吸环恒可洗）；
        // 工单 01：换魂原子序列统一走共享核心 SoulResetRules；2026-12-17 尘拍板洗练 v2 ⇒ 变体 FullClearReroll
        // （保留：材料消耗 / 随机换武魂 / 契合减半 / 洗练次数+1 / 清技能（含 slot7 真身槽）/ 清冷却；
        //   新增：清魂环 / 等级钳到 10（>10 变 10、<10 不变）/ 先退真身再洗（不再真身期拒绝））。
        // 返回值语义：true = 已换武魂；false = 未通过校验或序列失败（已通过 MessageHud 告知具体原因）
        public bool Reroll(string category)
        {
            if (IsReadOnly)
            {
                DouluoPlugin.ShowMsg(AwakenRerollRules.ReasonReadOnlyZh);
                return false;
            }
            if (!IsAwakened)
            {
                // 未觉醒时「洗练」等同于首次觉醒，不扣材料
                Awaken(category);
                // 成功路径必打（与序列尾同口径）：未觉醒分支的终态也是「普通武魂技能 0 条」
                LogFinalSoulState();
                return true;
            }

            // 洗练 v2（2026-12-17 尘拍板）：「已吸环不可洗练」门禁已解除——cfg 键 `吸环后允许洗练` 保留绑定但已弃用；
            // CanReroll 已忽略环数/放宽开关两参（仍传入只为保持与 ConsoleCommands.dd_rerollcheck 的既有调用形状兼容）。
            bool allowAfterRing = DouluoPlugin.CfgAllowRerollAfterRing != null && DouluoPlugin.CfgAllowRerollAfterRing.Value;
            Inventory inv = null;
            try { inv = player != null ? player.GetInventory() : null; }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Reroll] get inventory failed: " + e.Message);
                DouluoPlugin.ShowMsg("洗练失败：读取背包失败，未扣除任何材料");
                return false;
            }

            int wood = inv != null ? CountPrefab(inv, AwakenRerollRules.RerollWoodPrefab) : 0;
            int stone = inv != null ? CountPrefab(inv, AwakenRerollRules.RerollStonePrefab) : 0;

            string reason;
            if (!AwakenRerollRules.CanReroll(IsAwakened, IsReadOnly, RingsAbsorbed, allowAfterRing, wood, stone, out reason))
            {
                DouluoPlugin.ShowMsg(reason);
                return false;
            }

            // 先抽新武魂再扣材料：抽不到就一分材料都不动（避免「扣了材料却没换到武魂」的退款路径）
            var def = WuhunData.Roll(category);
            if (def == null)
            {
                DouluoPlugin.Log.LogWarning("[Reroll] WuhunData.Roll returned null for category=" + category);
                DouluoPlugin.ShowMsg("洗练失败：无法抽取新武魂，未扣除任何材料");
                return false;
            }

            // 精确扣除 10 木材 + 10 石头；CanReroll 已保证两者都够，若仍失败则回滚已扣部分
            if (!ConsumePrefab(inv, AwakenRerollRules.RerollWoodPrefab, AwakenRerollRules.RerollWoodCost))
            {
                DouluoPlugin.ShowMsg(AwakenRerollRules.ReasonNoMaterialsZh);
                return false;
            }
            if (!ConsumePrefab(inv, AwakenRerollRules.RerollStonePrefab, AwakenRerollRules.RerollStoneCost))
            {
                DouluoPlugin.Log.LogWarning("[Reroll] stone consumption failed after wood, refunding wood");
                GivePrefab(inv, AwakenRerollRules.RerollWoodPrefab, AwakenRerollRules.RerollWoodCost);
                DouluoPlugin.ShowMsg(AwakenRerollRules.ReasonNoMaterialsZh);
                return false;
            }

            // 工单 01 + 洗练 v2：换魂原子序列（全清+洗练数值）——退附体→收魂绑装备→结束真身→清槽重绑→改 SoulId+清项+钳10→Save 一次收尾。
            // 真身期不再拒绝：序列第 3 步 end_true_body 先结束真身，再清项。
            // 序列任一步失败由核心停机补偿（CompensateHandler 还原字段 + 退材料），不落盘新半态。
            string prevId = SoulId;
            string prevCategory = SoulCategory;
            int prevTier = ModelTier;
            float prevMastery = Mastery;
            int prevRerolls = RerollCount;
            int prevLevel = Level;
            float prevExp = Exp;
            string prevSkills = LearnedSkills;
            // 单 C2：精调表也要进回滚快照——清洗孤儿条目会改写 TuneTable，序列失败时必须一并还原
            // （否则「洗练没成功但精调档位被清掉」= 静默丢档）。
            string prevTune = TuneTable;
            List<AbsorbedRingRecord> prevRings = Rings;
            Dictionary<int, float> prevCooldowns = Cooldowns;
            // 成长路线批 B2（spec §2.5）：清路线与洗练同一次收尾；失败补偿时原样写回路线串。
            string prevGrowthRoute = GrowthRouteRuntime.SnapshotRouteWire(this);
            // 洗练旧行为前置：旧魂技先作废——EndTrueBody 对已学主动技写全 CD 惩罚，旧魂技已作废则无惩罚对象
            // （apply 步的 LearnedSkills 清项互幂等，补偿会还原此值）。
            // 注意：此处预清只为 EndTrueBody 惩罚 CD 语义，不属 plan.Scope 清项（清项单源仍在 apply 步的 scope 分支），勿误判单源破坏。
            LearnedSkills = "";

            var plan = SoulResetRules.BuildPlan(SoulResetRules.Variant.FullClearReroll);
            var actions = new SoulResetRules.DelegateActions
            {
                // 退附体：洗练=换武魂，旧附体随武魂走（含 30s 限时爪硬还原）。
                // MIN-2 披露（共用步骤机统一）：旧 Reroll 完全不碰 BeastForm（换魂后由 BeastForm tick 察觉
                // SoulId 变化自退「切换武魂」）；本单统一序列显式退附体——即时确定化，副作用含写 ReadyAt 冷却与
                // 撤 form:beast: 账本，终态与 tick 自退一致。端内验收需加「附体中洗练」复测项。
                DetachBeastHandler = () =>
                {
                    try
                    {
                        if (BeastForm.Active) BeastForm.Exit(player, "");
                        SkillSystem.RestoreClaws(player);
                        return true;
                    }
                    catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Reroll] 退附体失败：" + e.Message); return false; }
                },
                // 收魂绑装备：旧武魂装备收回
                CollectSoulboundGearHandler = () =>
                {
                    try { SkillSystem.RemoveSoulboundGear(player); return true; }
                    catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Reroll] 收魂绑装备失败：" + e.Message); return false; }
                },
                // 结束真身：撤销真身残留（账本/武器因子/视觉），冷却 TrueBodyReady 保留（工单 06 切片 F）
                EndTrueBodyHandler = () =>
                {
                    try { SkillSystem.EndTrueBody(this, player); return true; }
                    catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Reroll] 结束真身失败：" + e.Message); return false; }
                },
                // G44（12 单 c 片）：槽重绑指向旧武魂定义，必须清（防残留替身指向不该存在的 id）
                // G24 C4-3：连招窗口账本同一失效点，同步清（本地计时态不跨身份泄漏；与退世界同款口径）
                ClearSlotRebindsHandler = () =>
                {
                    try
                    {
                        SkillSlotRebindRuntime.Clear(this);
                        // 片 4c-3（A-new-3 / B-4）：域活性清场（洗练 = 换魂同口径：先拆域再清剩余条目）
                        SkillSystem.ClearSkillOwnedStateForSoulChange(player, this);
                        return true;
                    }
                    catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Reroll] 清槽重绑失败：" + e.Message); return false; }
                },
                // 改 SoulId + 落地洗练 v2（2026-12-17 尘拍板）：随机换新武魂、契合减半、洗练次数 +1；
                // 清项按核心 plan.Scope 分支落地（单源，禁宿主另写清项清单——MIN-1 单源闭环）：
                //   Skills    → 魂技整串清空（含 slot7 真身标记条目）；
                //   Rings     → 魂环清空；
                //   Cooldowns → 冷却清空。
                // 环清零 ⇒ 等级上限回落 ⇒ 复用单源 SyncLevelAfterFullClear 钳到 10（>10 变 10 且 Exp 清零；<10 不变）。
                ApplySoulIdentityHandler = () =>
                {
                    Mastery = SoulResetRules.ApplyMastery(Mastery, plan.Variant);
                    SoulId = def.Id;
                    SoulCategory = def.Category;
                    ModelTier = def.Category == "weapon" ? SoulModels.RollModelTier(def.Id) : 0;
                    RerollCount = Math.Max(0, RerollCount + plan.RerollDelta);
                    // 成长路线批 B2（spec §2.5）：洗练（即使随机到同 id）清空当前路线，预设保留。
                    GrowthRouteRuntime.OnSoulIdentityChanged(this);
                    if ((plan.Scope & SoulResetRules.ClearScope.Skills) != 0) LearnedSkills = "";
                    if ((plan.Scope & SoulResetRules.ClearScope.Rings) != 0) Rings = new List<AbsorbedRingRecord>();
                    if ((plan.Scope & SoulResetRules.ClearScope.Cooldowns) != 0) Cooldowns = new Dictionary<int, float>();
                    if ((plan.Scope & SoulResetRules.ClearScope.Rings) != 0)
                    {
                        int levelBefore = Level;
                        if (SoulResetRules.SyncLevelAfterFullClear(Level, Exp, SoulState.ConfiguredMaxLevel, out int newLevel, out float newExp))
                        {
                            Level = newLevel;
                            Exp = newExp;
                            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[Reroll] 洗练清环：环清零等级上限回落，同步降级 Lv" + levelBefore + " -> Lv" + Level + "（Exp 清零，与 dd_clearsoul 同口径）");
                        }
                    }
                    RefreshAffixBonus();
                    RefreshPassiveBonus();
                    return true;
                },
                // 洗练 v2 环/技能全清 ⇒ 无真身授槽钩子（核心序列不含 preserved_rings_hook 步；防御性 false）
                OnPreservedRingsHandler = () => false,
                // 序列尾收口一次（洗练 v2 无钩子链，不再有中间自发落盘；落盘仅此一处）
                SaveHandler = () =>
                {
                    try
                    {
                        // 单 C2：洗练 = 换魂，清空后的技能集合与旧精调表必然对不上 ⇒ 落盘前清孤儿条目。
                        TuneInvestmentRuntime.PruneOrphans(this);
                        Save();
                        return true;
                    }
                    catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Reroll] 保存失败：" + e.Message); return false; }
                },
                // 停机补偿：还原换魂前字段 + 退还本次已扣材料（apply 前失败时字段本就未动，还原幂等无害）
                CompensateHandler = (failedStep) =>
                {
                    SoulId = prevId;
                    SoulCategory = prevCategory;
                    ModelTier = prevTier;
                    Mastery = prevMastery;
                    RerollCount = prevRerolls;
                    Level = prevLevel;
                    Exp = prevExp;
                    LearnedSkills = prevSkills;
                    TuneTable = prevTune;
                    Rings = prevRings;
                    Cooldowns = prevCooldowns;
                    // 成长路线批 B2：补偿时一并还原被清的当前路线
                    GrowthRouteRuntime.RestoreRouteWire(this, prevGrowthRoute);
                    RefreshAffixBonus();
                    RefreshPassiveBonus();
                    if (inv != null)
                    {
                        GivePrefab(inv, AwakenRerollRules.RerollWoodPrefab, AwakenRerollRules.RerollWoodCost);
                        GivePrefab(inv, AwakenRerollRules.RerollStonePrefab, AwakenRerollRules.RerollStoneCost);
                    }
                }
            };
            var result = SoulResetRules.Execute(plan, actions, new SoulResetAuditLog());
            if (!result.Success)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Reroll] 原子序列失败（步骤 " + result.FailedStep + "），已停机补偿：材料已退还、未落盘");
                DouluoPlugin.ShowMsg("洗练失败：处理中断，材料已退还");
                return false;
            }
            // 终态可观测（2026-12-08 尘拍板）：序列尾 save 步后必打一行机器可读终态——端内回归与玩家报障的一手证据。
            // 格式由 Core SoulResetRules.DescribeFinalState 单源生成（skills/ids 只计普通武魂技能，真身单列 truebody=）。
            LogFinalSoulState();
            DouluoPlugin.ShowMsg(L.F("reroll_done", SoulName, L.SoulCategoryName(SoulCategory)));
            return true;
        }

        // 洗练终态可观测（2026-12-08 尘拍板）：成功路径必打一行机器可读日志，格式单源在 Core
        // SoulResetRules.DescribeFinalState（skills/ids 只计普通武魂技能，真身单列 truebody=）。
        // 日志失败不得影响洗练结果（已落盘），故带壳吞异常并只留告警。
        private void LogFinalSoulState()
        {
            try
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo(SoulResetRules.DescribeFinalState(SoulId, RingsAbsorbed, LearnedSkills));
                }
            }
            catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Reroll] 终态日志生成失败：" + e.Message); }
        }

        public void AddMastery(float amount)
        {
            if (IsReadOnly || !IsAwakened || amount <= 0f) return;
            float before = Mastery;
            float affinityPct = DdBuffs.Get(this, StatusStat.AffinityGainPct);
            float gained = CombatPipeline.ComputeAffinityGain(amount, affinityPct);
            Mastery = Mathf.Clamp(Mastery + gained, 0f, 100f);
            if (Mastery > before) Save();
        }

        public void CheckLevelUpPublic()
        {
            CheckLevelUp();
        }

        public void AddExp(float amount)
        {
            if (IsReadOnly || amount <= 0f) return;
            _pendingExpGrant += amount;
            Exp += amount;
            CheckLevelUp();
            Save();
            _pendingExpGrant = 0f;
            // 经验浮字（尘 2026-12-19 拍板）：本地玩家头顶金色「经验+总金额」，仅本机可见（不广播）。
            DdXpFloatFx.ShowXp(player, amount);
        }

        private void CheckLevelUp()
        {
            SoulMath.ApplyXp(ConfiguredMaxLevel, RingsAbsorbed, ref Level, ref Exp, OnLevelUp);
        }

        private void OnLevelUp(int newLevel)
        {
            Spirit = SpiritMax;
            // 挂点①（M8 点数池波）：升级后按新等级重算武魂成长加值（器=重写 form:weapon:，兽=按剩余时长重写 form:beast:，爪=重算爪伤）。
            // 不在此处包 try/catch：RefreshArchetypeVitals 内部已将异常收口为告警，外层再包一层是永不可达的死分支。
            SkillSystem.RefreshArchetypeVitals(this, player);
            // 升级反馈（尘 2026-12-19 拍板移除 MessageHud「魂力等级提升」弹字；v3 拍板整套程序化视觉特效也取消）：
            // 仅本地玩家；连升多级同帧多次回调由 BeginUpgradeChain 去重 ⇒ 音效与头顶「升级！」飘字各只出一次。
            if (player != null && player == Player.m_localPlayer && DdLevelUpFx.BeginUpgradeChain())
            {
                SkillSounds.PlayFile(player, "levelup_fanfare.wav", 0.4f, 1f);
                DdXpFloatFx.ShowLevelUp(player);
            }
        }

        // 调试专用建号指令（dd_absorb）：直接按年份塞入魂环记录，故意**不走 4 轮灵魂震荡**，
        // 也**不校验等级门槛**（P2-27：正式吸收要求练到当前等级上限），便于开发期快速堆环验证；
        // 保留三道闸：只读保护 / 槽位上限（满环拒绝，免写出超 MaxSlots 的非法存档）/ **震荡中拒绝**
        // （等级闸波 advisory①：震荡会话未结时再塞环会让 TickShock 的结算槽位与实际记录错位）。
        // 震荡拒绝文案与正式 H 键路径（SoulRing.Absorb）同一句，禁另写一句。
        // 正式游戏请走 H 键吸收流程（SoulRing.Absorb*，四道闸均带等级校验）。
        // 返回值：true = 真的加了一环；false = 被上述任一闸拒绝（调用方不得再宣称成功）。
        // 拒绝提示走**与正式 H 键路径同一条 HUD 车道**（SoulRing.Msg = MessageHud.TopLeft）：句子同、车道也同；
        // Center（DouluoPlugin.ShowMsg）留给非阻断的提示，不用于“被拒绝”这种需要与 H 键可对比的反馈。
        public bool DebugAbsorbRing(int year)
        {
            if (IsReadOnly)
            {
                SoulRing.Msg("只读保护模式：当前存档版本过高，无法吸收魂环，请先升级 Mod");
                return false;
            }
            if (RingsAbsorbed >= SkillSlotRules.MaxSlots)
            {
                MessageHud.instance.ShowMessage(MessageHud.MessageType.TopLeft, "魂环槽已满（" + SkillSlotRules.MaxSlots + "/" + SkillSlotRules.MaxSlots + "）", 0, null, false, false);
                return false;
            }
            if (SoulRing.IsShocking)
            {
                SoulRing.Msg("灵魂震荡尚未平息，无法再次吸收魂环");
                return false;
            }
            if (Rings == null) Rings = new List<AbsorbedRingRecord>();
            // 溢出经验必须按「被吸收那枚环所在的槽位上限」计算：Rings.Add 之后 AbsorbCapWithBonus 已经跳到下一槽
            float slotCap = AbsorbCapWithBonus;
            Rings.Add(new AbsorbedRingRecord
            {
                Slot = Rings.Count + 1,
                Year = year,
                AffixIds = new List<string>()
            });
            RefreshAffixBonus();
            LearnedSkill learned = null;
            try { learned = SkillSystem.GrantFromRing(this, "", null, year); } catch { }
            float overflow = SoulMath.OverflowXp(year, slotCap, Level);
            Exp += overflow;
            CheckLevelUp();
            Save();
            var r = learned != null ? SkillSystem.Resolve(learned) : null;
            MessageHud.instance.ShowMessage(MessageHud.MessageType.TopLeft,
                string.Format("调试：吸收 {0} 年魂环{1}，溢出魂力 +{2:0}，当前 Lv.{3}（上限 Lv.{4}）",
                    year, r != null ? ("，习得「" + r.DisplayName + "」") : "（魂技已满/池耗尽）", overflow, Level, LevelCap),
                0, null, false, false);
            return true;
        }

        public static string Title(int level)
        {
            return SoulProgression.Title(level);
        }
    }

    // Character.Damage / ApplyDamage 补丁已统一收口至 CombatPatches.cs
    public static class PatchCharacterDamage
    {
        // 击杀结算（运行于怪物 ZDO Owner 端，首次血跨 0 瞬间仅触发一次）：
        // 1) 世界唯一掉落：1 枚归属最后击杀者的 DdSoulRing（及概率 1 枚 DdSoulBone）
        // 2) 60m 协同经验共享（已觉醒且未阵亡队友均拿 100% 全额经验；仅最后一击拿击杀契合度）
        public static void RewardKill(Character victim, HitData hit, Player killer)
        {
            try
            {
                if (victim == null || killer == null) return;

                long killerPeerId = CoopSyncManager.PeerIdOf(killer);
                string killerName = killer.GetPlayerName() ?? "";

                var info = victim.GetComponent<DdMonsterInfo>();
                if (info == null || info.Year <= 0) info = MonsterYear.EnsureInfo(victim);
                if (info != null && info.Year > 0)
                {
                    SoulRing.DropRing(info.Year, victim.transform.position, info.AffixCsv, killerPeerId, killerName);
                    SoulBone.DropBone(info.Year, victim.transform.position, victim.m_name, killerPeerId, killerName,
                        info.Elite, Affix.FromCsv(info.AffixCsv).Count, RingContainerRules.IsLateBiomeKey(info.BiomeKey));
                    DouluoPlugin.Log.LogInfo("[Coop] Kill settled by owner: victim=" + victim.m_name + " year=" + info.Year + " killerPeer=" + killerPeerId + "(" + killerName + ")");
                }
                else
                {
                    DouluoPlugin.Log.LogWarning("[Kill] " + victim.m_name + " 没有年份，未掉环");
                }

                int monsterLevel = victim.GetLevel();
                // M2 Scheme A：击杀经验按怪物年份对数成长（旧 XpPerMonsterLevel 线性逻辑已退役）
                int victimYear = info != null ? info.Year : 0;
                bool victimElite = info != null && info.Elite;
                // C05/S8：世界 Boss 判据 = 原版 m_boss 旗标 且 bossOrder > 0（监工 2026-12-17 裁定收紧，可推翻）：
                // 只判 IsBoss() 会把冰霜之王三阶段各算一次、并把 Hive/TheHive 算进来；收紧后恰是 bossOrder 1..8 的 8 只。
                // 推翻方式：把下面的 SoulProgression.IsWorldBossForXp(...) 改回 victim.IsBoss()。不列 prefab 名单。
                float xp = SoulMath.KillXp(victimYear, victimElite, monsterLevel, SoulProgression.IsWorldBossForXp(victim.IsBoss(), victim.BossOrder()));
                float radius = DouluoPlugin.CfgSharedXpRadius != null ? DouluoPlugin.CfgSharedXpRadius.Value : 60f;
                float masteryKill = DouluoPlugin.CfgMasteryKill != null ? DouluoPlugin.CfgMasteryKill.Value : 0.5f;

                var nearby = new List<Player>();
                Player.GetPlayersInRange(victim.transform.position, radius, nearby);
                var candidates = new List<CoopXpCandidate>(nearby.Count);
                for (int i = 0; i < nearby.Count; i++)
                {
                    var pl = nearby[i];
                    if (pl == null) continue;
                    bool awakened;
                    if (pl == Player.m_localPlayer)
                    {
                        awakened = SoulState.Ensure(pl).IsAwakened;
                    }
                    else
                    {
                        var vis = CoopSyncManager.ReadVisualZdo(pl);
                        awakened = !string.IsNullOrEmpty(vis.SoulId);
                    }
                    candidates.Add(new CoopXpCandidate
                    {
                        PeerId = CoopSyncManager.PeerIdOf(pl),
                        PlayerName = pl.GetPlayerName() ?? "",
                        DistanceMeters = Vector3.Distance(pl.transform.position, victim.transform.position),
                        IsAwakened = awakened,
                        IsDead = pl.IsDead(),
                        IsLastHit = pl == killer
                    });
                }

                var grants = CoopRules.EvaluateSharedKillXp(candidates, xp, masteryKill, radius);
                for (int i = 0; i < grants.Count; i++)
                {
                    var g = grants[i];
                    if (Player.m_localPlayer != null && g.PeerId == CoopSyncManager.PeerIdOf(Player.m_localPlayer))
                    {
                        var soul = SoulState.Ensure(Player.m_localPlayer);
                        if (g.MasteryAmount > 0f) soul.AddMastery(g.MasteryAmount);
                        if (g.XpAmount > 0f) soul.AddExp(g.XpAmount);
                    }
                    else if (ZRoutedRpc.instance != null && g.PeerId != 0L)
                    {
                        ZRoutedRpc.instance.InvokeRoutedRPC(g.PeerId, "DdShareKillXp", g.XpAmount, g.MasteryAmount, victim.m_name ?? "");
                    }
                    DouluoPlugin.Log.LogInfo("[Coop] Shared XP grant peer=" + g.PeerId + "(" + g.PlayerName + ") xp=" + g.XpAmount.ToString("0") + " mastery=" + g.MasteryAmount.ToString("0.##") + " lastHit=" + g.IsLastHit);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("Kill XP failed: " + e.Message);
            }
        }

        public static bool WeaponMatches(Player p, string soulId)
        {
            Skills.SkillType want;
            if (!TryMapSkill(soulId, out want)) return false;
            try
            {
                var weapon = p.GetCurrentWeapon();
                if (weapon == null || weapon.m_shared == null) return false;
                return weapon.m_shared.m_skillType == want;
            }
            catch { return false; }
        }

        public static bool TryMapSkill(string id, out Skills.SkillType skill)
        {
            switch (id)
            {
                case "W01": case "W19": skill = Skills.SkillType.Swords; return true;
                case "W02": case "W20": skill = Skills.SkillType.Axes; return true;
                case "W03": case "W21": skill = Skills.SkillType.Clubs; return true;
                case "W04": skill = Skills.SkillType.Spears; return true;
                case "W05": skill = Skills.SkillType.Polearms; return true;
                case "W06": skill = Skills.SkillType.Knives; return true;
                case "W07": skill = Skills.SkillType.Bows; return true;
                case "W08": skill = Skills.SkillType.Crossbows; return true;
                case "W10": skill = Skills.SkillType.ElementalMagic; return true;
                default: skill = Skills.SkillType.None; return false;
            }
        }
    }
}
