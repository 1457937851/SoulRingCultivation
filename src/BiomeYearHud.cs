using System;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // 小地图/大地图「当前地区年份」宿主（施工单 3）：纯本机 HUD 叠加，零网络、零数据表、不改原版显隐逻辑。
    // 规则全部在 Core（BiomeYearHudRules）+ 分位单源（MonsterScalingRules.YearQuantile）；本类只做「读事实 → 调纯规则 → SetActive」。
    //
    // 两态用两个独立 UI 元素（审察裁定，禁共用一个改父节点）：
    //   · 常驻元素挂原版 Minimap.m_smallRoot 下（三级探测：m_smallRoot → m_mapImageSmall.parent → m_mapImageSmall），
    //     字号 SmallFontSize(13)，锚在右下角、右对齐向左伸展（贴小地图右缘，长行不超屏）。
    //   · 大地图元素挂原版 Minimap.m_largeRoot 下（同三级探测），字号 LargeFontSize(10)（比常驻小，尘硬要求），
    //     锚在大地图底边居中。
    //   Tab/M 切态由原版 Minimap.SetMapMode 的 SetActive 同帧驱动；本类只按 BiomeYearHudRules.ResolveMode 做总闸
    //   （开关/死亡/过场/HUD 隐藏/菜单/无地图/无根/生态不支持），不自己写切态逻辑。
    //
    // ★大地图态跟鼠标光标走（审察 B1=b 尘拍板）：与原版大地图地区名同源同刻——光标屏幕点经原版
    //   Minimap.ScreenToWorldPoint(Vector3)（private，沿用仓内 MapPointPickRuntime 的反射范式）换算世界坐标，
    //   用仓内既有 TraversalRuntime.TryIsAreaExplored（私有 Minimap.IsExplored 单源）判已探索，未探索 ⇒ 不显示；
    //   生态取 WorldGenerator.instance.GetBiomeSector(worldPos).Biome，统一经 MonsterYear.BiomeKey 转 Core 键。
    //   常驻态取玩家脚下 Player.GetCurrentBiome()（原版小地图生态名同源，1 秒刷新）。
    //
    // ★消抖完全走单 1 的 BiomeYearHudRules.StepBiomeHold / ShouldForceReset（禁另写一套）：
    //   · 常驻态（玩家采样有 1 秒缓存与边界抖动）用 DefaultHoldSeconds(1.5s) 驻留确认，首次提交也不例外；
    //     forceReset 三触发（玩家实例变含死亡重生／传送落地／单拍位移 > 25m）真的接上。
    //   · 大地图态跟鼠标光标：光标移动是玩家主动意图、且须与原版地区名同源同刻，故喂单源 StepBiomeHold 的
    //     holdSeconds = 0（单 1 已定义并测试的即时分支），不拿 1.5s 驻留拖住光标移动。
    //   · 两态各持一份独立消抖状态，互相不污染；候选不受支持（null/空/None 等）⇒ 单源规则立即隐藏＋清态。
    //
    // ★判据事实逐项判空（审察 B5）：Hud/Minimap/Player/两个 root/Player.m_localPlayer 等逐个判 null 再取属性，
    //   任何一项取不到就走隐藏分支；绝不用 try/catch 吞空引用（空引用只能靠显式判空，吞掉会静默失效）。
    //   仅两处反射调用（ScreenToWorldPoint 取方法/Invoke）包带日志的 catch（照 MapPointPickRuntime 降级范式）。
    //
    // ★联机同步补强（审察第 3 项 (a)）：订阅 Jotunn SynchronizationManager.OnConfigurationSynchronized（照
    //   CoopSyncManager:147 先例），收到后打日志并立刻重算一拍——客机连上到收到房主配置包之间，年份区间键在内存里
    //   是代码默认值，不补这一下会先显示错的区间。
    //
    // ★三条结构化 LogInfo（审察点名必做，只在变化时打、不每拍刷屏）：
    //   1) 生态提交：`[BiomeYearHud] commit biome=... source=PlayerFoot|MapCursor hold=...s`
    //   2) 模式变化：`[BiomeYearHud] mode=Hidden|Small|Large smallActive=... largeActive=... ...`
    //   3) 首次挂载自证：`[BiomeYearHud] attached smallParent=... largeParent=... ... smallFont=13 largeFont=10`
    public class BiomeYearHud : MonoBehaviour
    {
        public static BiomeYearHud Instance;

        private static bool s_configHooked;
        private static bool s_recomputeNow;
        private static MethodInfo s_screenToWorldPoint;
        private static bool s_warnedScreenConvert;

        private Text s_smallText;
        private Text s_largeText;
        private BiomeYearHoldState s_footHold;
        private BiomeYearHoldState s_cursorHold;
        private Heightmap.Biome s_footDisplayedBiome = Heightmap.Biome.None;
        private Heightmap.Biome s_cursorDisplayedBiome = Heightmap.Biome.None;

        private float s_tickTimer;
        private BiomeYearHudMode s_lastMode = BiomeYearHudMode.Hidden;
        private bool s_modeLogged;
        private bool s_attachLogged;
        private bool s_warnedAttach;

        private Player s_lastPlayer;
        private bool s_wasTeleporting;
        private bool s_hasLastPos;
        private Vector3 s_lastPos;

        private void Awake()
        {
            Instance = this;
            s_tickTimer = 0f;
            if (!s_configHooked)
            {
                s_configHooked = true;
                SynchronizationManager.OnConfigurationSynchronized += OnConfigurationSynchronized;
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (s_configHooked)
            {
                s_configHooked = false;
                SynchronizationManager.OnConfigurationSynchronized -= OnConfigurationSynchronized;
            }
        }

        // 配置同步完成回调（房主的 10 个年份区间/偏向键同步到本机后立即重算；照 CoopSyncManager 范式）。
        private static void OnConfigurationSynchronized(object sender, Jotunn.Utils.ConfigurationSynchronizationEventArgs e)
        {
            s_recomputeNow = true;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[BiomeYearHud] config synced, recompute");
            }
        }

        private void Update()
        {
            s_tickTimer += Time.unscaledDeltaTime;
            bool force = s_recomputeNow;
            if (force) s_recomputeNow = false;
            if (!force && s_tickTimer < BiomeYearHudRules.TickSeconds) return;
            s_tickTimer = 0f;
            Tick(Time.unscaledTime);
        }

        private void Tick(float now)
        {
            bool configEnabled = DouluoPlugin.CfgBiomeYearHud != null
                ? DouluoPlugin.CfgBiomeYearHud.Value
                : BiomeYearHudRules.DefaultEnabled;

            Player player = Player.m_localPlayer;
            Minimap map = Minimap.instance;
            Hud hud = Hud.instance;

            // Facts 逐项判空：任何一项取不到就走隐藏分支（不 try/catch 吞空引用）。
            bool hasPlayer = player != null;
            bool playerDead = hasPlayer && player.IsDead();
            bool inCutscene = hasPlayer && player.InCutscene();
            bool hudUserHidden = Hud.IsUserHidden();
            bool hudVisible = hud != null && hud.m_rootObject != null && hud.IsVisible();
            bool menuActive = Menu.IsActive();
            bool noMap = Game.m_noMap;
            bool minimapExists = map != null;
            bool smallRootActive = minimapExists && map.m_smallRoot != null && map.m_smallRoot.activeInHierarchy;
            bool largeRootActive = minimapExists && map.m_largeRoot != null && map.m_largeRoot.activeInHierarchy;

            // 常驻态生态：玩家脚下（原版 1 秒缓存，小地图生态名同源）。
            Heightmap.Biome footBiome;
            string footKey;
            TrySampleFootBiome(player, out footBiome, out footKey);
            string footCandidate = BiomeYearHudRules.ResolveSampleBiome(
                BiomeYearHudSampleSource.PlayerFoot, footKey, null, false);
            if (footCandidate == null) footBiome = Heightmap.Biome.None;

            // 大地图态生态：鼠标光标处（原版大地图地区名同源同刻；未探索 ⇒ null）。
            Heightmap.Biome cursorBiome;
            string cursorKey;
            bool cursorExplored;
            bool cursorSampled = TrySampleCursorBiome(map, out cursorBiome, out cursorKey, out cursorExplored);
            string cursorCandidate = BiomeYearHudRules.ResolveSampleBiome(
                BiomeYearHudSampleSource.MapCursor, null, cursorKey, cursorSampled && cursorExplored);
            if (cursorCandidate == null) cursorBiome = Heightmap.Biome.None;

            // 先按「生态可支持」为真求一次模式，以决定当前两态取哪个生态来源；再按该来源的生态支持性定最终模式。
            BiomeYearHudFacts facts = new BiomeYearHudFacts
            {
                ConfigEnabled = configEnabled,
                HasPlayer = hasPlayer,
                PlayerDead = playerDead,
                InCutscene = inCutscene,
                HudUserHidden = hudUserHidden,
                HudVisible = hudVisible,
                MenuActive = menuActive,
                NoMap = noMap,
                MinimapExists = minimapExists,
                SmallRootActive = smallRootActive,
                LargeRootActive = largeRootActive,
                BiomeSupported = true,
            };
            BiomeYearHudMode preliminary = BiomeYearHudRules.ResolveMode(facts);
            BiomeYearHudSampleSource source = BiomeYearHudRules.SampleSourceFor(preliminary);
            string sourceCandidate = source == BiomeYearHudSampleSource.MapCursor ? cursorCandidate : footCandidate;
            facts.BiomeSupported = BiomeYearHudRules.IsSupportedBiomeKey(sourceCandidate);
            BiomeYearHudMode mode = BiomeYearHudRules.ResolveMode(facts);

            // forceReset 三触发（审察 B3）：玩家实例变（含死亡重生）／传送落地／单拍位移 > 25m。
            bool playerChanged = !ReferenceEquals(player, s_lastPlayer);
            bool teleporting = hasPlayer && player.IsTeleporting();
            bool teleportLanded = s_wasTeleporting && !teleporting;
            float displacement = 0f;
            if (hasPlayer && s_hasLastPos)
            {
                displacement = Vector3.Distance(player.transform.position, s_lastPos);
            }
            bool forceReset = BiomeYearHudRules.ShouldForceReset(playerChanged, teleportLanded, displacement);
            s_lastPlayer = player;
            s_wasTeleporting = teleporting;
            if (hasPlayer)
            {
                s_lastPos = player.transform.position;
                s_hasLastPos = true;
            }
            else
            {
                s_hasLastPos = false;
            }

            // 消抖（单源 StepBiomeHold）：常驻态 1.5s 驻留；大地图光标态 hold=0 即时跟手（同源同刻）。
            float footDwell;
            BiomeYearHoldStep footStep = StepState(ref s_footHold, ref s_footDisplayedBiome,
                footCandidate, footBiome, now, forceReset, BiomeYearHudRules.DefaultHoldSeconds, out footDwell);
            if (footStep.Decision == BiomeYearHoldDecision.Commit)
            {
                LogCommit(footStep.Next.DisplayedKey, BiomeYearHudSampleSource.PlayerFoot, footDwell);
            }

            float cursorDwell;
            BiomeYearHoldStep cursorStep = StepState(ref s_cursorHold, ref s_cursorDisplayedBiome,
                cursorCandidate, cursorBiome, now, false, 0f, out cursorDwell);
            if (cursorStep.Decision == BiomeYearHoldDecision.Commit)
            {
                LogCommit(cursorStep.Next.DisplayedKey, BiomeYearHudSampleSource.MapCursor, cursorDwell);
            }

            LogModeIfChanged(mode, smallRootActive, largeRootActive, hudVisible, hudUserHidden, menuActive, noMap, facts.BiomeSupported);

            if (!TryEnsureTexts(map)) return;

            string smallLine = null;
            if (s_footHold.DisplayedKey != null && s_footDisplayedBiome != Heightmap.Biome.None)
            {
                TryBuildLine(s_footHold.DisplayedKey, s_footDisplayedBiome, out smallLine);
            }
            string largeLine = null;
            if (s_cursorHold.DisplayedKey != null && s_cursorDisplayedBiome != Heightmap.Biome.None)
            {
                TryBuildLine(s_cursorHold.DisplayedKey, s_cursorDisplayedBiome, out largeLine);
            }

            // 总闸：ResolveMode 非 Hidden ⇒ 两块文字子对象都保持激活（由原版根节点的 SetActive 决定谁可见 → 同帧切态）；
            // Hidden ⇒ 两块一起隐藏。文本内容按各自态各自的最新缓存，不出现一态旧值污染另一态。
            bool anyVisible = mode != BiomeYearHudMode.Hidden;
            ApplyText(s_smallText, smallLine, anyVisible);
            ApplyText(s_largeText, largeLine, anyVisible);
        }

        private static BiomeYearHoldStep StepState(
            ref BiomeYearHoldState state,
            ref Heightmap.Biome displayedBiome,
            string candidateKey,
            Heightmap.Biome candidateBiome,
            float now,
            bool forceReset,
            float holdSeconds,
            out float dwellSeconds)
        {
            dwellSeconds = 0f;
            if (BiomeYearHudRules.IsSupportedBiomeKey(candidateKey) && state.CandidateKey == candidateKey)
            {
                dwellSeconds = now - state.CandidateSince;
            }
            BiomeYearHoldStep step = BiomeYearHudRules.StepBiomeHold(state, candidateKey, now, forceReset, holdSeconds);
            state = step.Next;
            if (step.Decision == BiomeYearHoldDecision.Commit || step.Decision == BiomeYearHoldDecision.Keep)
            {
                if (BiomeYearHudRules.IsSupportedBiomeKey(candidateKey))
                {
                    displayedBiome = candidateBiome;
                }
            }
            if (step.Next.DisplayedKey == null)
            {
                displayedBiome = Heightmap.Biome.None;
            }
            if (step.Decision == BiomeYearHoldDecision.Hide)
            {
                dwellSeconds = 0f;
            }
            return step;
        }

        private void LogModeIfChanged(
            BiomeYearHudMode mode,
            bool smallRootActive,
            bool largeRootActive,
            bool hudVisible,
            bool hudUserHidden,
            bool menuActive,
            bool noMap,
            bool biomeSupported)
        {
            if (s_modeLogged && mode == s_lastMode) return;
            s_modeLogged = true;
            s_lastMode = mode;
            DouluoPlugin.Log.LogInfo("[BiomeYearHud] mode=" + mode
                + " smallActive=" + smallRootActive
                + " largeActive=" + largeRootActive
                + " hudVisible=" + hudVisible
                + " userHidden=" + hudUserHidden
                + " menuActive=" + menuActive
                + " noMap=" + noMap
                + " biomeSupported=" + biomeSupported);
        }

        private static void LogCommit(string key, BiomeYearHudSampleSource source, float dwellSeconds)
        {
            if (string.IsNullOrEmpty(key)) return;
            string sourceName = source == BiomeYearHudSampleSource.MapCursor ? "MapCursor" : "PlayerFoot";
            DouluoPlugin.Log.LogInfo("[BiomeYearHud] commit biome=" + key
                + " source=" + sourceName
                + " hold=" + dwellSeconds.ToString("0.00", CultureInfo.InvariantCulture) + "s");
        }

        private static bool TrySampleFootBiome(Player player, out Heightmap.Biome sampledBiome, out string key)
        {
            sampledBiome = Heightmap.Biome.None;
            key = null;
            if (player == null) return false;
            sampledBiome = player.GetCurrentBiome();
            key = MonsterYear.BiomeKey(sampledBiome);
            return BiomeYearHudRules.IsSupportedBiomeKey(key);
        }

        private static bool TrySampleCursorBiome(
            Minimap map,
            out Heightmap.Biome sampledBiome,
            out string key,
            out bool explored)
        {
            sampledBiome = Heightmap.Biome.None;
            key = null;
            explored = false;
            if (map == null || map.m_largeRoot == null || !map.m_largeRoot.activeInHierarchy) return false;
            // 原版大地图 UpdateBiome 的同款门：触摸非按下时不取光标生态。
            if (ZInput.IsTouchActive() && !ZInput.IsTouchPressedDown()) return false;

            Vector3 screen = (ZInput.IsMouseActive() || ZInput.IsTouchPressedDown())
                ? ZInput.pointerPosition
                : new Vector3(Screen.width / 2f, Screen.height / 2f);
            Vector3 worldPos;
            if (!TryMinimapScreenToWorldPoint(screen, out worldPos)) return false;

            bool exploredNow;
            if (!TraversalRuntime.TryIsAreaExplored(worldPos, out exploredNow)) return false;
            explored = exploredNow;
            if (!explored) return false;

            WorldGenerator generator = WorldGenerator.instance;
            if (generator == null) return false;
            BiomeSector sector = generator.GetBiomeSector(worldPos);
            if (sector == null) return false;
            sampledBiome = sector.Biome;
            key = MonsterYear.BiomeKey(sampledBiome);
            return true;
        }

        // 原版 Minimap.ScreenToWorldPoint(Vector3) 为 private（反编译 Minimap.cs:2370）；沿用仓内 MapPointPickRuntime 的
        // AccessTools 反射范式，缺方法/调用失败只打一次 Warning 降级（大地图光标生态不可用 ⇒ 不显示，不抛、不崩）。
        private static MethodInfo TryResolveScreenToWorldPoint()
        {
            if (s_screenToWorldPoint != null) return s_screenToWorldPoint;
            try
            {
                s_screenToWorldPoint = AccessTools.Method(typeof(Minimap), "ScreenToWorldPoint", new Type[] { typeof(Vector3) });
            }
            catch (Exception e)
            {
                if (!s_warnedScreenConvert)
                {
                    s_warnedScreenConvert = true;
                    DouluoPlugin.Log.LogWarning("[BiomeYearHud] ScreenToWorldPoint resolve failed: " + e.Message);
                }
                return null;
            }
            if (s_screenToWorldPoint == null && !s_warnedScreenConvert)
            {
                s_warnedScreenConvert = true;
                DouluoPlugin.Log.LogWarning("[BiomeYearHud] Minimap.ScreenToWorldPoint unavailable — 大地图光标生态降级为不显示");
            }
            return s_screenToWorldPoint;
        }

        private static bool TryMinimapScreenToWorldPoint(Vector3 screen, out Vector3 world)
        {
            world = Vector3.zero;
            Minimap map = Minimap.instance;
            if (map == null || map.m_mapImageLarge == null) return false;

            MethodInfo mi = TryResolveScreenToWorldPoint();
            if (mi == null) return false;

            object raw;
            try
            {
                raw = mi.Invoke(map, new object[] { screen });
            }
            catch (Exception e)
            {
                if (!s_warnedScreenConvert)
                {
                    s_warnedScreenConvert = true;
                    DouluoPlugin.Log.LogWarning("[BiomeYearHud] ScreenToWorldPoint invoke failed: " + e.Message);
                }
                return false;
            }
            if (!(raw is Vector3)) return false;
            world = (Vector3)raw;
            if (float.IsNaN(world.x) || float.IsNaN(world.z) || float.IsInfinity(world.x) || float.IsInfinity(world.z)) return false;
            return true;
        }

        private static Transform ResolveMapParent(Minimap map, bool large, out string stage)
        {
            stage = "none";
            if (map == null) return null;

            GameObject root = large ? map.m_largeRoot : map.m_smallRoot;
            RectTransform rootRect = root != null ? root.transform as RectTransform : null;
            if (rootRect != null)
            {
                stage = large ? "m_largeRoot" : "m_smallRoot";
                return rootRect;
            }

            RawImage image = large ? map.m_mapImageLarge : map.m_mapImageSmall;
            if (image != null)
            {
                RectTransform imageRect = image.rectTransform;
                if (imageRect != null && imageRect.parent != null)
                {
                    RectTransform parentRect = imageRect.parent as RectTransform;
                    if (parentRect != null)
                    {
                        stage = large ? "m_mapImageLarge.parent" : "m_mapImageSmall.parent";
                        return parentRect;
                    }
                }
                if (imageRect != null)
                {
                    stage = large ? "m_mapImageLarge" : "m_mapImageSmall";
                    return imageRect;
                }
            }
            return null;
        }

        private bool TryEnsureTexts(Minimap map)
        {
            if (s_smallText != null && s_largeText != null) return true;
            if (map == null) return false;

            string smallStage;
            string largeStage;
            Transform smallParent = ResolveMapParent(map, false, out smallStage);
            Transform largeParent = ResolveMapParent(map, true, out largeStage);
            if (smallParent == null || largeParent == null)
            {
                if (!s_warnedAttach)
                {
                    s_warnedAttach = true;
                    DouluoPlugin.Log.LogWarning("[BiomeYearHud] attach skipped: map parent missing small=" + (smallParent != null) + " large=" + (largeParent != null));
                }
                return false;
            }

            if (s_smallText == null)
            {
                s_smallText = DdUiKit.NewText(
                    smallParent, "DouluoDalu_BiomeYearSmall",
                    new Vector2(1f, 0f), new Vector2(1f, 1f),
                    new Vector2(0f, -2f),
                    new Vector2(520f, 20f),
                    BiomeYearHudRules.SmallFontSize,
                    Color.white,
                    TextAnchor.MiddleRight,
                    HorizontalWrapMode.Overflow,
                    VerticalWrapMode.Overflow,
                    raycastTarget: false);
                if (s_smallText != null) DdUiKit.AddOutline(s_smallText, 0.75f);
            }
            if (s_largeText == null)
            {
                s_largeText = DdUiKit.NewText(
                    largeParent, "DouluoDalu_BiomeYearLarge",
                    new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                    new Vector2(0f, 16f),
                    new Vector2(600f, 18f),
                    BiomeYearHudRules.LargeFontSize,
                    Color.white,
                    TextAnchor.MiddleCenter,
                    HorizontalWrapMode.Overflow,
                    VerticalWrapMode.Overflow,
                    raycastTarget: false);
                if (s_largeText != null) DdUiKit.AddOutline(s_largeText, 0.75f);
            }
            if (s_smallText == null || s_largeText == null) return false;

            s_smallText.text = "";
            s_largeText.text = "";
            s_smallText.gameObject.SetActive(false);
            s_largeText.gameObject.SetActive(false);

            if (!s_attachLogged)
            {
                s_attachLogged = true;
                bool smallIsRect = smallParent is RectTransform;
                bool largeIsRect = largeParent is RectTransform;
                bool smallCanvas = smallParent.GetComponentInParent<Canvas>() != null;
                bool largeCanvas = largeParent.GetComponentInParent<Canvas>() != null;
                bool smallLayout = smallParent.GetComponent<LayoutGroup>() != null;
                bool largeLayout = largeParent.GetComponent<LayoutGroup>() != null;
                DouluoPlugin.Log.LogInfo("[BiomeYearHud] attached smallParent=" + smallStage
                    + " largeParent=" + largeStage
                    + " smallIsRect=" + smallIsRect
                    + " largeIsRect=" + largeIsRect
                    + " smallCanvas=" + smallCanvas
                    + " largeCanvas=" + largeCanvas
                    + " smallLayoutGroup=" + smallLayout
                    + " largeLayoutGroup=" + largeLayout
                    + " smallFont=" + s_smallText.fontSize
                    + " largeFont=" + s_largeText.fontSize);
            }
            return true;
        }

        // 年份数字唯一真源：MonsterYear.Range（宿主不得自解析 cfg 串），分位上限走 Core CommonUpper，文案走本地化键。
        private static bool TryBuildLine(string key, Heightmap.Biome sampledBiome, out string line)
        {
            line = null;
            if (!BiomeYearHudRules.IsSupportedBiomeKey(key)) return false;
            if (sampledBiome == Heightmap.Biome.None) return false;
            int[] range = MonsterYear.Range(sampledBiome, out _, out _);
            if (range == null || range.Length < 2) return false;
            int min = range[0];
            int max = range[1];
            float skew = DouluoPlugin.CfgYearSkew != null ? DouluoPlugin.CfgYearSkew.Value : MonsterScalingRules.DefaultYearSkew;
            int common = BiomeYearHudRules.CommonUpper(min, max, skew);
            line = L.F("biome_year_hud_line", min, max, common);
            return true;
        }

        private static void ApplyText(Text text, string line, bool anyVisible)
        {
            if (text == null) return;
            string value = line ?? "";
            if (text.text != value) text.text = value;
            bool active = anyVisible && !string.IsNullOrEmpty(value);
            if (text.gameObject.activeSelf != active) text.gameObject.SetActive(active);
        }
    }
}
