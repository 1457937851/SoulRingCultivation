using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // 施工单 3 · BiomeYearHud 宿主离线锁（审察：观感只能端内验，离线只锁接线面与负锁）。
    // 锁：宿主创建恰 1 处、每拍读 CfgBiomeYearHud、Tick/字号取 Core 常量、两独立元素挂 m_smallRoot/m_largeRoot、
    //     订阅 OnConfigurationSynchronized、三条结构化 LogInfo 存在且有变化守卫、Facts 逐项判空、
    //     负锁（禁触字面量／无幂调用／无空/静默 catch）、BiomeKey 已 public。
    public sealed class BiomeYearHudHostLockTests
    {
        private static readonly string[] LogMethodNames =
        {
            "Log(", "LogInfo(", "LogWarning(", "LogError(", "LogDebug(", "LogFatal(", "LogMessage(", "WriteLine("
        };

        [Fact]
        public void SourceLock_HostCreatedInDouluoDalu_ExactlyOnce()
        {
            string code = HostCode(ReadSource("src", "DouluoDalu.cs"));
            Assert.Equal(1, CountOf(code, "if (BiomeYearHud.Instance == null)"));
            Assert.Equal(1, CountOf(code, "new GameObject(\"DouluoDalu_BiomeYearHudHost\")"));
            Assert.Equal(1, CountOf(code, "AddComponent<BiomeYearHud>()"));
            Assert.Contains("DontDestroyOnLoad(goBy);", code);
            // 宿主创建紧跟既有 DouluoHud 宿主创建块之后（照审察建议位置）。
            int hudIdx = code.IndexOf("AddComponent<DouluoHud>()", StringComparison.Ordinal);
            int biomeIdx = code.IndexOf("AddComponent<BiomeYearHud>()", StringComparison.Ordinal);
            Assert.True(hudIdx >= 0 && biomeIdx > hudIdx, "BiomeYearHud 宿主创建应在 DouluoHud 宿主创建之后");
        }

        [Fact]
        public void SourceLock_HostReadsConfigSwitchEveryTick_FromCoreDefault()
        {
            string code = HostCode(ReadSource("src", "BiomeYearHud.cs"));
            Assert.Contains("DouluoPlugin.CfgBiomeYearHud != null", code);
            Assert.Contains("DouluoPlugin.CfgBiomeYearHud.Value", code);
            Assert.Contains("BiomeYearHudRules.DefaultEnabled", code);
            string tick = SourceLockKit.ExtractMethodBody(code, "private void Tick(float now)");
            Assert.Contains("DouluoPlugin.CfgBiomeYearHud.Value", tick);
            Assert.Contains("BiomeYearHudRules.DefaultEnabled", tick);
            // 每拍现读 ConfigEntry.Value（不缓存字段）⇒ F1 关闭后 0.2s 内两态一起隐藏。
            Assert.DoesNotContain("s_configEnabled", code);
        }

        [Fact]
        public void SourceLock_HostUsesCoreConstants_NotLiteralsForTickAndFonts()
        {
            string code = HostCode(ReadSource("src", "BiomeYearHud.cs"));
            string update = SourceLockKit.ExtractMethodBody(code, "private void Update()");
            Assert.Contains("BiomeYearHudRules.TickSeconds", update);
            Assert.Equal(1, CountOf(code, "BiomeYearHudRules.TickSeconds"));
            Assert.DoesNotContain("0.2f", code);

            Assert.Equal(1, CountOf(code, "BiomeYearHudRules.SmallFontSize"));
            Assert.Equal(1, CountOf(code, "BiomeYearHudRules.LargeFontSize"));
            Assert.Equal(1, CountOf(code, "BiomeYearHudRules.DefaultHoldSeconds"));
            Assert.Equal(2, CountOf(code, "DdUiKit.NewText("));
        }

        [Fact]
        public void SourceLock_TwoIndependentUiElements_UnderSmallAndLargeRoots()
        {
            string code = HostCode(ReadSource("src", "BiomeYearHud.cs"));
            Assert.Contains("private Text s_smallText;", code);
            Assert.Contains("private Text s_largeText;", code);
            Assert.Contains("map.m_smallRoot", code);
            Assert.Contains("map.m_largeRoot", code);
            Assert.Contains("\"m_smallRoot\"", code);
            Assert.Contains("\"m_largeRoot\"", code);
            Assert.Contains("ResolveMapParent(map, false, out smallStage)", code);
            Assert.Contains("ResolveMapParent(map, true, out largeStage)", code);
            Assert.Contains("smallParent, \"DouluoDalu_BiomeYearSmall\"", code);
            Assert.Contains("largeParent, \"DouluoDalu_BiomeYearLarge\"", code);
            Assert.Equal(2, CountOf(code, "DdUiKit.AddOutline("));
            Assert.Equal(2, CountOf(code, "raycastTarget: false"));
            Assert.Contains("TextAnchor.MiddleRight", code);
            Assert.Contains("TextAnchor.MiddleCenter", code);
            // 不自己重父节点（DdUiKit.NewText 内部一次性 SetParent）；两态不共用一个元素。
            Assert.DoesNotContain("SetParent(", code);
        }

        [Fact]
        public void SourceLock_HostUsesSingleSourceRules_NoReimplementation()
        {
            string code = HostCode(ReadSource("src", "BiomeYearHud.cs"));
            Assert.Equal(2, CountOf(code, "BiomeYearHudRules.ResolveMode(facts)"));
            Assert.Equal(1, CountOf(code, "BiomeYearHudRules.StepBiomeHold("));
            Assert.Equal(1, CountOf(code, "BiomeYearHudRules.ShouldForceReset("));
            Assert.Equal(2, CountOf(code, "BiomeYearHudRules.ResolveSampleBiome("));
            Assert.Equal(1, CountOf(code, "BiomeYearHudRules.SampleSourceFor("));
            Assert.Equal(1, CountOf(code, "BiomeYearHudRules.CommonUpper("));
            Assert.Equal(1, CountOf(code, "MonsterYear.Range("));
            Assert.Equal(2, CountOf(code, "MonsterYear.BiomeKey(sampledBiome)"));
            Assert.Contains("TraversalRuntime.TryIsAreaExplored(", code);
            Assert.Contains("AccessTools.Method(typeof(Minimap), \"ScreenToWorldPoint\"", code);
            Assert.Contains("GetBiomeSector(worldPos)", code);
            Assert.Contains("L.F(\"biome_year_hud_line\"", code);

            // 不另写解析/第二份映射：月份区间读 MonsterYear.Range，生态键读 MonsterYear.BiomeKey。
            Assert.DoesNotContain("Split('-')", code);
            Assert.DoesNotContain("ParseRange", code);
            Assert.DoesNotContain("new KeyValuePair<Heightmap.Biome, string>(", code);
            string[] biomeKeyLiterals =
            {
                "\"Meadows\"", "\"BlackForest\"", "\"Swamp\"", "\"Mountain\"", "\"Plains\"",
                "\"Mistlands\"", "\"Ashlands\"", "\"DeepNorth\"", "\"Ocean\""
            };
            foreach (string literal in biomeKeyLiterals)
                Assert.DoesNotContain(literal, code);

            // 总闸：ResolveMode 非 Hidden ⇒ 两元素都激活（由原版根 SetActive 同帧切态）；Hidden ⇒ 两态一起隐藏。
            Assert.Contains("bool anyVisible = mode != BiomeYearHudMode.Hidden;", code);
            Assert.Contains("ApplyText(s_smallText, smallLine, anyVisible);", code);
            Assert.Contains("ApplyText(s_largeText, largeLine, anyVisible);", code);
        }

        [Fact]
        public void SourceLock_SubscribesConfigSynchronized_FollowsCoopPattern()
        {
            string code = HostCode(ReadSource("src", "BiomeYearHud.cs"));
            Assert.Contains("SynchronizationManager.OnConfigurationSynchronized += OnConfigurationSynchronized;", code);
            Assert.Contains("SynchronizationManager.OnConfigurationSynchronized -= OnConfigurationSynchronized;", code);
            Assert.Contains("private static void OnConfigurationSynchronized(", code);
            Assert.Contains("s_recomputeNow = true;", code);
            Assert.Contains("[BiomeYearHud] config synced, recompute", code);
            string awake = SourceLockKit.ExtractMethodBody(code, "private void Awake()");
            Assert.Contains("SynchronizationManager.OnConfigurationSynchronized += OnConfigurationSynchronized;", awake);
            string destroy = SourceLockKit.ExtractMethodBody(code, "private void OnDestroy()");
            Assert.Contains("SynchronizationManager.OnConfigurationSynchronized -= OnConfigurationSynchronized;", destroy);
        }

        [Fact]
        public void SourceLock_ThreeStructuredLogs_BoundedByChangeGuards()
        {
            string code = HostCode(ReadSource("src", "BiomeYearHud.cs"));
            Assert.Contains("DouluoPlugin.Log.LogInfo(\"[BiomeYearHud] commit biome=\"", code);
            Assert.Contains("DouluoPlugin.Log.LogInfo(\"[BiomeYearHud] mode=\"", code);
            Assert.Contains("DouluoPlugin.Log.LogInfo(\"[BiomeYearHud] attached smallParent=\"", code);
            Assert.Contains("? \"MapCursor\" : \"PlayerFoot\"", code);
            Assert.Contains("hold=", code);

            // 日志都有守卫：模式只在变化时打；挂载只打一次；提交只在 Commit 决策时打。
            Assert.Contains("if (s_modeLogged && mode == s_lastMode) return;", code);
            Assert.Contains("if (!s_attachLogged)", code);
            Assert.Contains("if (footStep.Decision == BiomeYearHoldDecision.Commit)", code);
            Assert.Contains("if (cursorStep.Decision == BiomeYearHoldDecision.Commit)", code);
        }

        [Fact]
        public void SourceLock_HostFactNullGuards_NoTryCatchAroundTick()
        {
            string code = HostCode(ReadSource("src", "BiomeYearHud.cs"));
            Assert.Contains("bool hasPlayer = player != null;", code);
            Assert.Contains("hud != null && hud.m_rootObject != null && hud.IsVisible()", code);
            Assert.Contains("map.m_smallRoot != null && map.m_smallRoot.activeInHierarchy", code);
            Assert.Contains("map.m_largeRoot != null && map.m_largeRoot.activeInHierarchy", code);
            Assert.Contains("if (map == null || map.m_mapImageLarge == null) return false;", code);
            Assert.Contains("if (map == null || map.m_largeRoot == null || !map.m_largeRoot.activeInHierarchy) return false;", code);
            Assert.Contains("if (player == null) return false;", code);
            Assert.Contains("if (generator == null) return false;", code);
            Assert.Contains("if (sector == null) return false;", code);

            // 判据取属性不得用 try/catch 吞空引用（审察停手条件）⇒ Tick 方法体内零 catch。
            string tick = SourceLockKit.ExtractMethodBody(code, "private void Tick(float now)");
            Assert.DoesNotContain("catch", tick);
            // 显式判空后取 Hud.IsVisible / Player.IsDead / InCutscene / IsTeleporting（都在 null 守卫内）。
            Assert.Contains("bool playerDead = hasPlayer && player.IsDead();", code);
            Assert.Contains("bool inCutscene = hasPlayer && player.InCutscene();", code);
            Assert.Contains("bool teleporting = hasPlayer && player.IsTeleporting();", code);
        }

        [Fact]
        public void SourceLock_HostCatchBlocks_AllLogged_NoEmptyOrSilent_NoForbiddenLiterals()
        {
            string raw = ReadSource("src", "BiomeYearHud.cs");
            string code = HostCode(raw);

            // 审察 B5：新文件 catch 上限 0/0 ⇒ 允许的只有反射降级用的 2 处，且必须非空＋带日志＋真用 e。
            Assert.Equal(2, CountOf(code, "catch"));
            List<string> catches = ExtractCatchBlocks(code);
            Assert.Equal(2, catches.Count);
            foreach (string block in catches)
            {
                Assert.Contains("catch (Exception e)", block);
                int brace = block.IndexOf('{');
                string body = block.Substring(brace + 1, block.Length - brace - 2);
                Assert.False(string.IsNullOrWhiteSpace(body), "catch 块为空（Gate b empty 新红）");
                Assert.Contains("e.Message", body);
                bool hasLog = false;
                foreach (string name in LogMethodNames)
                {
                    if (body.Contains(name)) hasLog = true;
                }
                Assert.True(hasLog, "catch 块无日志（Gate b silent 新红）");
            }

            // MathF.Pow 作用域锁：新宿主不得出现任何幂调用。
            Assert.DoesNotContain("MathF.Pow", raw);
            Assert.DoesNotContain("Math.Pow", raw);

            // 审察 B5 全仓白名单锁的禁触字面量（本文件零出现）＋联机面标识符。
            string[] forbidden =
            {
                "MathF.Pow", "Math.Pow", "MathF.Log10(",
                "dd_quality", ".QualityMult = ",
                "GetStatExcludingSourcePrefix", "bypassThrottle: true",
                "SkillChannelCurveRules",
                "SkillHealZoneRules", "HealZoneParams", "SpawnHealZone", "TryResolveZone", "BuildZonePlan",
                "SetLevel", "m_level", "m_isEvent",
                "InBlockedGroup(", "LintLibrary(",
                "PurgeYearForDebugDummy(", "dd_summon_kind",
                "BiomeKey(biome)", "new KeyValuePair<Heightmap.Biome, string>(",
                "ZRoutedRpc", "ZDO", "GetZDO", "RPC_",
            };
            foreach (string token in forbidden)
                Assert.DoesNotContain(token, code);
        }

        [Fact]
        public void SourceLock_MonsterYearBiomeKey_IsPublic_AndMappingLocksUntouched()
        {
            string raw = ReadSource("src", "MonsterYear.cs");
            Assert.Contains("public static string BiomeKey(Heightmap.Biome biome)", raw);
            Assert.DoesNotContain("private static string BiomeKey(Heightmap.Biome biome)", raw);
            Assert.Equal(1, CountOf(raw, "static string BiomeKey(Heightmap.Biome biome)"));
            // 既有映射/写回锁的靶面原样（9 对 KeyValuePair；ResolveYearRange 内 BiomeKey(biome) 恰 1）。
            Assert.Equal(9, CountOf(raw, "new KeyValuePair<Heightmap.Biome, string>("));
            Assert.Contains("string biomeKey = BiomeKey(biome);", raw);
        }

        private static List<string> ExtractCatchBlocks(string code)
        {
            var blocks = new List<string>();
            int idx = 0;
            while ((idx = code.IndexOf("catch", idx, StringComparison.Ordinal)) >= 0)
            {
                int open = code.IndexOf('{', idx);
                Assert.True(open >= 0, "catch 后缺少块");
                int depth = 0;
                int j = open;
                for (; j < code.Length; j++)
                {
                    if (code[j] == '{') depth++;
                    else if (code[j] == '}')
                    {
                        depth--;
                        if (depth == 0) break;
                    }
                }
                Assert.True(depth == 0, "catch 块花括号不闭合");
                blocks.Add(code.Substring(idx, j - idx + 1));
                idx = j + 1;
            }
            return blocks;
        }

        private static string HostCode(string source)
        {
            return SourceLockKit.StripComments(source);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path);
        }

        private static int CountOf(string text, string token)
        {
            int count = 0;
            int idx = 0;
            while ((idx = text.IndexOf(token, idx, StringComparison.Ordinal)) >= 0)
            {
                count++;
                idx += token.Length;
            }
            return count;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
