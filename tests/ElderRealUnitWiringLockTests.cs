using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// m14 片 4：S02 古树长老「召根真单位化 + 咆哮/践踏原版演出」的**接线锁**（源码级，不是行为级）。
    ///
    /// 为什么行为单测不够：真单位生成与 Unity 实例化都跑不到离线 xUnit 里，一个「写了没人调」「解析≠消费」
    /// 「顺序反了」的缺陷能全绿地过完全量测试（本仓三大断环）。故这一层只钉三样东西：
    /// <list type="number">
    /// <item><b>宿主真的调了 Core 的判据</b>（而不是自己拼条件或写死数量/名字）。</item>
    /// <item><b>关键调用的先后顺序</b>（剥离在激活前、门控在程序化特效前、召唤音在布点后）。</item>
    /// <item><b>红线不破</b>（无第二份 ZDO 键字面量、无第二份组件剥离名单、无 cfg 绑定、无手写 prefab 名）。</item>
    /// </list>
    /// 源码锁一律先 <see cref="SourceLockKit.StripComments"/> 再匹配（注释里同名串会满足 Contains 型锁 = 假绿）。
    /// </summary>
    public sealed class ElderRealUnitWiringLockTests
    {
        // ============================================================================================
        // ① 零掉落双链：组件缺失容忍（TentaRoot/Tendril 无 CharacterDrop）
        // ============================================================================================

        [Fact]
        public void ZeroDropChain_ToleratesMissingCharacterDrop_WithoutErrorOrWarn()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "SummonUnitRuntime.cs")),
                "public static DdBossSummonUnit Spawn(");

            int get = body.IndexOf("var drop = go.GetComponent<CharacterDrop>();", StringComparison.Ordinal);
            int guard = body.IndexOf("if (drop != null)", StringComparison.Ordinal);
            int disable = body.IndexOf("drop.SetDropsEnabled(false);", StringComparison.Ordinal);
            int clear = body.IndexOf("drop.m_drops.Clear();", StringComparison.Ordinal);

            Assert.True(get >= 0, "缺少 CharacterDrop 取件（零掉落双链第一链）");
            Assert.True(guard > get, "取件之后必须紧跟 null 判（组件缺失容忍的唯一落地方式）");
            Assert.True(disable > guard, "SetDropsEnabled(false) 必须在 null 判内（裸调会在无组件时 NullReference）");
            Assert.True(clear > disable, "m_drops.Clear() 必须紧随开关（尸体链同堵）");

            // 缺组件时既不许补组件、也不许在零掉落块内立刻打警告（原版 TentaRoot 无 CharacterDrop 属正常构成）
            Assert.DoesNotContain("AddComponent<CharacterDrop>", body);

            // 三审 F9：块尾用单源配平助手（禁手写 IndexOf("}")）——零掉落块里将来若嵌套 if/else，
            // 手写「找下一个 }」会截在嵌套块的收尾花括号上，断言静默假绿。FindMatchingBrace 认字符串/注释/嵌套。
            int guardOpen = body.IndexOf("if (drop != null)", StringComparison.Ordinal);
            Assert.True(guardOpen > get, "缺少 null 判");
            int brace = body.IndexOf('{', guardOpen);
            Assert.True(brace > guardOpen, "null 判后缺少块");
            int guardEnd = SourceLockKit.FindMatchingBrace(body, brace);
            Assert.True(guardEnd > clear, "零掉落块结构异常（Clear 必须在 null 判块内）");

            int firstWarnAfterGet = body.IndexOf("LogWarn", get, StringComparison.Ordinal);
            if (firstWarnAfterGet >= 0)
            {
                Assert.True(firstWarnAfterGet > guardEnd,
                    "零掉落块内不许出现告警（缺失组件是原版正常构成，不是异常）");
            }
        }

        [Fact]
        public void SpawnFor_UsesGroupGateCapAndDiscOffsets_NotObstacleRing()
        {
            // 三审补充（B1 放宽到 15 只/15m 后）：宿主必须吃成组闸上限与盘面落点，
            // 不许回落到障碍环（ComputeObstacleOffsets 会把 15/15 静默压成 8/6）
            string body = ExtractMethodBody(StripComments(ReadSource("src", "BossSummonUnitRuntime.cs")),
                "public static bool SpawnFor(");
            Assert.Contains("BossMechanicRules.SummonUnitCapFor(spec.Key, spec.SummonCap)", body);
            Assert.Contains("BossMechanicRules.ComputeSummonGroupOffsets(perCast, spread)", body);
            Assert.DoesNotContain("ComputeObstacleOffsets", body);
            Assert.DoesNotContain("ClampSummonCap", body);
            // 不得写死 15（单源在 Core）
            Assert.DoesNotContain("= 15", body);
        }

        [Fact]
        public void ElderRootSummon_CapFifteenSurvivesEviction_RuleAndSourceLock()
        {
            // ≈ m14 端内回归 FAIL1 的不变量：召根成组闸上限（15）经**真单位腾位链**走一遍后仍站得住 15 只。
            // 规则层：SummonUnitCapFor 定档 → SelectEvictionsForCap 逐只腾位 → 15 只全部落位、零淘汰。
            int cap = BossMechanicRules.SummonUnitCapFor(BossMechanicRules.SummonMechanicKeyElderRoots,
                BossMechanicRules.ElderRootSpawnPerCastCount);
            Assert.Equal(BossMechanicRules.ElderRootSpawnPerCastCount, cap);

            var keys = new System.Collections.Generic.List<string>();
            for (int i = 0; i < cap; i++)
            {
                Assert.Empty(SkillSummonRoster.SelectEvictionsForCap(
                    keys, BossMechanicRules.SummonMechanicKeyElderRoots, cap, 1));
                keys.Add(BossMechanicRules.SummonMechanicKeyElderRoots);
            }
            Assert.Equal(cap, keys.Count);

            // 接线层：真单位宿主的腾位必须用「已定档 cap 直用」入口（不得再走会钳回 5 的幻影入口），
            // 且不得在腾位方法体内出现任何二次钳制符号。
            string evict = ExtractMethodBody(StripComments(ReadSource("src", "SummonUnitRuntime.cs")),
                "private static int EvictSameSource");
            Assert.Contains("SkillSummonRoster.SelectEvictionsForCap(", evict);
            Assert.DoesNotContain("SkillSummonRoster.SelectEvictions(", evict);
            Assert.DoesNotContain("ClampSummonCap", evict);

            // 宿主不自己算一份上限（cap 全部由调用方定档后传入）
            string spawn = ExtractMethodBody(StripComments(ReadSource("src", "SummonUnitRuntime.cs")),
                "public static DdBossSummonUnit Spawn(");
            Assert.DoesNotContain("SummonUnitCapFor", spawn);
            Assert.DoesNotContain("ClampSummonCap", spawn);
        }

        // ============================================================================================
        // ② 寿命单一所有权：生成即摘除原版 CharacterTimedDestruction
        // ============================================================================================

        [Fact]
        public void LifetimeOwnership_StripsCharacterTimedDestructionOnSpawn()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "SummonUnitRuntime.cs")),
                "public static DdBossSummonUnit Spawn(");

            int get = body.IndexOf("go.GetComponent<CharacterTimedDestruction>()", StringComparison.Ordinal);
            int guard = body.IndexOf("if (timedDestruction != null)", StringComparison.Ordinal);
            int cancel = body.IndexOf("timedDestruction.CancelInvoke();", StringComparison.Ordinal);
            int destroy = body.IndexOf("UnityEngine.Object.Destroy(timedDestruction);", StringComparison.Ordinal);

            Assert.True(get >= 0, "缺少 CharacterTimedDestruction 取件（原版 TentaRoot 18~20s 自毁须接管）");
            Assert.True(guard > get, "取件后必须 null 判（其它召唤物可能没有该组件）");
            Assert.True(cancel > guard, "必须 CancelInvoke 兜住已排队的重复调用（Awake 已 Trigger 过）");
            Assert.True(destroy > cancel, "CancelInvoke 之后才摘组件");

            // 生命周期驱动必须在摘除之后挂（先夺权再接管，否则驱动挂上前的窗口仍归原版定时器）
            int configure = body.IndexOf("unit.Configure(", StringComparison.Ordinal);
            Assert.True(configure > destroy, "DdBossSummonUnit.Configure 必须在摘除原版定时器之后调用");
        }

        // ============================================================================================
        // ③ 每次施放数量/散布：宿主只消费 Core，禁写死
        // ============================================================================================

        [Fact]
        public void SpawnFor_ConsumesCorePerCastAndSpread_NoHardcodedCount()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "BossSummonUnitRuntime.cs")),
                "public static bool SpawnFor(");

            Assert.Contains("BossMechanicRules.SummonUnitPerCastFor(spec.Key)", body);
            Assert.Contains("BossMechanicRules.SummonUnitSpreadRadiusFor(spec.Key)", body);
            Assert.Contains("BossMechanicRules.ComputeSummonGroupOffsets(perCast, spread)", body);
            Assert.Contains("BossMechanicRules.SummonUnitCapFor(spec.Key, spec.SummonCap)", body);

            // 宿主不许写死数量（B1 后是 15，此前是 5，两次都不许硬编码）/ 不许抄机制键字面量（单源在 Core）
            Assert.DoesNotContain("perCast = 5", body);
            Assert.DoesNotContain("perCast = 15", body);
            Assert.DoesNotContain("\"S02_summon\"", body);
            Assert.DoesNotContain("ElderRootSpawnPerCastCount,", body);
        }

        [Fact]
        public void SpawnFor_FailsLoudly_WhenNothingSpawned()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "BossSummonUnitRuntime.cs")),
                "public static bool SpawnFor(");

            int guard = body.IndexOf("if (spawned == 0)", StringComparison.Ordinal);
            Assert.True(guard >= 0, "一只都没生成时必须显式失败（禁静默返回 true）");
            int warn = body.IndexOf("LogWarn(", guard, StringComparison.Ordinal);
            int ret = body.IndexOf("return false;", guard, StringComparison.Ordinal);
            Assert.True(warn > guard && ret > warn, "失败路径必须带日志再返回 false");
            Assert.Contains("return true;", body);
        }

        [Fact]
        public void SpawnFor_PlaysVanillaRootSpawnSfx_GatedByCore_AfterSpawnLoop()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "BossSummonUnitRuntime.cs")),
                "public static bool SpawnFor(");

            int loopEnd = body.IndexOf("if (spawned > 0 && ElderSkillFxRules.ShouldPlaySpawnRoots(", StringComparison.Ordinal);
            int play = body.IndexOf("DdElderSkillFx.PlaySpawnRoots(center);", StringComparison.Ordinal);
            Assert.True(loopEnd >= 0, "召根演出必须门控 Expression（门控单源在 Core）");
            Assert.True(play > loopEnd, "PlaySpawnRoots 必须在门控分支内");
            // 门控用的是施法者 soulId + 机制键（不是写死的常量/其它 Boss）
            Assert.Contains("ShouldPlaySpawnRoots(soul.SoulId, spec.Key)", body);
        }

        // ============================================================================================
        // ④ 咆哮/践踏挂接：三键门控 + 顺序 + 不误伤
        // ============================================================================================

        [Fact]
        public void PresentationHooks_UseCasterSoulId_SkillId_AndTrueBodyGate()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "SoulSkillFx.cs")),
                "public static void SpawnPresentationVfx(");

            // 真身期口径必须走层 2（SkillTrueBodyState → TrueBodyUntil），禁止用第 0 层专用的
            // TrueBodyInput.IsActive（双口径铁律：SkillTrueBodyVariantWiringTests 已锁 SoulSkillFx 不得读 TrueBodyInput）
            Assert.Contains("bool trueBodyActive = SkillTrueBodyState.IsActive(ctx.Soul);", body);
            Assert.DoesNotContain("TrueBodyInput", body);
            Assert.Contains("ElderSkillFxRules.ShouldPlayStomp(casterSoulId, sid, trueBodyActive)", body);
            Assert.Contains("DdElderSkillFx.PlayStomp(ctx.Caster);", body);
            // 咆哮（合并协调后）：S02 行在通用 BossRoarRules，宿主只走与 S05 同一个通用入口，
            // 原本类 TryGetRoarProfile/PlayRoar 挂接块已删，禁复活（同语义两处各写防线）。
            Assert.Contains("BossRoarRuntime.PlaySkillRow(ctx.Caster, casterSoulId, ctx.Plan.SkillId, SkillTrueBodyState.IsActive(ctx.Soul));", body);
            Assert.DoesNotContain("TryGetRoarProfile", body);
            Assert.DoesNotContain("DdElderSkillFx.PlayRoar", body);
            Assert.DoesNotContain("ElderRoarFxProfile", body);
            // 咆哮必须走行数据（不许把音效名/锚点写回宿主层）
            Assert.DoesNotContain("sfx_gdking_scream", body);

            // 门控不得走 plan.WuhunId（借行场景会误伤：S08 冰霜巨人借 S04 行那类）
            Assert.DoesNotContain("ShouldPlayStomp(ctx.Plan.WuhunId", body);

            // 顺序：S02 践踏与通用咆哮入口都在程序化预设之前（与 m10 吐息同段），且 m10 吐息门控仍在原位
            int dragon = body.IndexOf("DragonBreathFxRules.ShouldPlayBreath(casterSoulId, preset)", StringComparison.Ordinal);
            int stomp = body.IndexOf("if (ElderSkillFxRules.ShouldPlayStomp(", StringComparison.Ordinal);
            int roarRow = body.IndexOf("BossRoarRuntime.PlaySkillRow(", StringComparison.Ordinal);
            int procedural = body.IndexOf("SpawnPresetVfx(ctx.Caster, preset", StringComparison.Ordinal);

            Assert.True(dragon >= 0, "m10 吐息门控不见了（不是本波该动的东西）");
            Assert.True(stomp > dragon, "S02 演出块应在 m10 吐息块之后（同段追加，不改旧块）");
            Assert.True(roarRow > stomp, "通用咆哮入口在践踏块之后（顺序稳定，便于锁）");
            Assert.True(procedural > roarRow, "原版演出必须在程序化预设之前（观感叠加顺序）");
        }

        [Fact]
        public void PresentationHooks_DoNotTouchOtherBosses()
        {
            // 三条 S02 入口互斥且只认 S02：真值表在 ElderSkillFxRulesTests，这里锁「宿主没绕开它们」
            string body = ExtractMethodBody(StripComments(ReadSource("src", "SoulSkillFx.cs")),
                "public static void SpawnPresentationVfx(");
            Assert.DoesNotContain("S02_A06", body);
            Assert.DoesNotContain("S02_A07", body);
            Assert.DoesNotContain("gdking", body);
        }

        // ============================================================================================
        // ⑤ 演出生成链：四步顺序 + 统一安全销毁 + 单一剥离名单
        // ============================================================================================

        [Fact]
        public void ElderSkillFx_StagingStripActivateScheduleOrder()
        {
            string src = StripComments(ReadSource("src", "ElderSkillFx.cs"));
            string body = ExtractMethodBody(src, "private static void SpawnAt(");

            int staging = body.IndexOf("staging.SetActive(false);", StringComparison.Ordinal);
            int instantiate = body.IndexOf("UnityEngine.Object.Instantiate(prefab, staging.transform)", StringComparison.Ordinal);
            int strip = body.IndexOf("StripCloneComponents(go);", StringComparison.Ordinal);
            int position = body.IndexOf("go.transform.position = pos;", StringComparison.Ordinal);
            int detach = body.IndexOf("go.transform.SetParent(null, true);", StringComparison.Ordinal);
            int schedule = body.IndexOf("ZNetDestroyUtil.ScheduleDestroy(go, lifetimeSeconds);", StringComparison.Ordinal);

            Assert.True(staging >= 0, "staging 必须先置非激活");
            Assert.True(instantiate > staging, "在 staging 下实例化");
            Assert.True(strip > instantiate, "剥离必须在实例化之后、激活之前");
            Assert.True(position > strip, "定位在剥离之后（剥离时组件仍处 staging）");
            Assert.True(detach > position, "脱离 staging 即激活");
            Assert.True(schedule > detach, "立即挂定时收尾（防泄漏）");

            // 红线：禁裸 Destroy 演出实例（ZNetView 残留会留僵尸 ZDO）
            Assert.DoesNotContain("UnityEngine.Object.Destroy(go);", body);
            Assert.Contains("if (staging != null) UnityEngine.Object.Destroy(staging);", body);
        }

        [Fact]
        public void ElderSkillFx_StompPresentation_IsThrottledByCorePredicate()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "ElderSkillFx.cs")),
                "public static void PlayStomp(");

            int guard = body.IndexOf("if (!ElderSkillFxRules.IsStompCooldownElapsed(Time.time - s_lastStompAt)) return;", StringComparison.Ordinal);
            int stamp = body.IndexOf("s_lastStompAt = Time.time;", StringComparison.Ordinal);
            int spawn = body.IndexOf("SpawnAt(ElderSkillFxRules.StompVfxPrefab", StringComparison.Ordinal);

            Assert.True(guard >= 0, "践踏演出必须过节流门（原版 5s 一招 vs 左键 0.9s CD）");
            Assert.True(stamp > guard, "放行后必须立即记账（防同帧重复）");
            Assert.True(spawn > stamp, "记账在取件/生成之前");
            // 间隔常量不得写死在运行时（单源在 Core）
            Assert.DoesNotContain("5f", body);
        }

        [Fact]
        public void ElderSkillFx_SpawnAt_HasLoadedAssetFallback_LikeSkillSounds()
        {
            // 三审 G2：取件必须两条路（注册表直取 + m_prefabs 线性回落），与 SkillSounds.PlayPrefab 对称。
            // 只留一条会让「未注册但已加载」的原版 fx 整段演出静默消失（取证档 §〇.1 就有 10 个这类载体）。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "ElderSkillFx.cs")), "private static void SpawnAt(");
            int direct = body.IndexOf("prefab = scene.GetPrefab(prefabName);", StringComparison.Ordinal);
            int fallbackLoop = body.IndexOf("scene.m_prefabs", StringComparison.Ordinal);
            int loopBody = body.IndexOf("g.name == prefabName", StringComparison.Ordinal);
            int warn = body.IndexOf("s_missingPrefab.Add(prefabName)", StringComparison.Ordinal);

            Assert.True(direct >= 0, "缺少 ZNetScene.GetPrefab 直取");
            Assert.True(fallbackLoop > direct, "缺少 m_prefabs 线性回落（G2）");
            Assert.True(loopBody > fallbackLoop, "回落必须在 m_prefabs 内按名精确匹配");
            Assert.True(warn > loopBody, "两条路都失败后才告警一次");
        }

        [Fact]
        public void ElderSkillFx_UsesSingleStripList_AndNoCfgNoZdoKey()
        {
            string src = StripComments(ReadSource("src", "ElderSkillFx.cs"));
            Assert.Contains("ElderSkillFxRules.ShouldStripComponent(c.GetType().Name)", src);
            // 名单只在 Core（转发 m10），宿主层不许出现组件名字面量
            Assert.DoesNotContain("\"ZNetView\"", src);
            Assert.DoesNotContain("\"CamShaker\"", src);
            Assert.DoesNotContain("\"TimedDestruction\"", src);
            // 红线：零 cfg 键、零新 ZDO 键
            Assert.DoesNotContain("Config.Bind", src);
            Assert.DoesNotContain("dd_summon_unit_expire_net", src);
        }

        [Fact]
        public void BossSummonUnitRuntime_KeepsExpireKeySingleSourced()
        {
            // 到期键字面量唯一真源仍是 SummonUnitRuntime（Boss 适配层只转发常量）
            string src = StripComments(ReadSource("src", "BossSummonUnitRuntime.cs"));
            Assert.DoesNotContain("\"dd_summon_unit_expire_net\"", src);
            Assert.Contains("public const string ZdoExpireNetKey = SummonUnitRuntime.ZdoExpireNetKey;", src);
        }

        // ============================================================================================
        // ⑥ 白名单生成器：catalog ∪ Boss 独占（不手抄第二份）
        // ============================================================================================

        [Fact]
        public void WhitelistBuilder_ConsumesCatalogAndBossOnlyList()
        {
            string src = StripComments(ReadSource("src", "Core", "BossMechanicRules.cs"));
            string body = ExtractMethodBody(src, "private static HashSet<string> BuildSummonUnitPrefabWhitelist()");

            Assert.Contains("SkillSummonUnitCatalog.Entries", body);
            Assert.Contains("BossOnlySummonUnitPrefabs", body);
            // 生成器里不许出现任何 prefab 名字面量（名字只在常量行与 catalog）
            Assert.DoesNotContain("\"Blob\"", body);
            Assert.DoesNotContain("\"TentaRoot\"", body);
            Assert.DoesNotContain("\"Seeker\"", body);
        }

        // ============================================================================================
        // 辅助（仓内既有范式：单源助手 SourceLockKit + 本地包装签名）
        // ============================================================================================

        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
