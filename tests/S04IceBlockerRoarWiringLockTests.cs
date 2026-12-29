using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// m14 S04 片 3：冰霜龙母「IceBlocker 冰障 + 咆哮」的生产接线源码锁（宿主程序集引用 Unity，
    /// 测试项目只引用 Core，故宿主侧行为只能读源码锁 —— 仓库既有范式）。
    ///
    /// <para>
    /// 每条锁都是「<b>谓词 + 变异真红</b>」：判据抽成纯函数，同一判据既跑正本（<c>Assert.True</c>）也跑变异本
    /// （<c>Assert.False</c>），并先自证变异真的发生（判据写空/写反会立刻露馅）。源码锁一律先
    /// <see cref="SourceLockKit.StripComments"/> 再匹配（注释里同名串会让锁假绿 —— m13 F2 教训）。
    /// </para>
    ///
    /// 锁面：
    /// <list type="number">
    /// <item><b>孵化顺序锁（本波最高危）</b>：非激活暂存 → 激活前翻 <c>m_persistent=false</c> → 脱暂存激活 →
    ///   ZDO 二次镇压。顺序一旦颠倒，ZDO 会以 persistent=true 出生（原版 IceBlocker prefab 自带持久键），
    ///   直接踩 guide §4「零新持久 ZDO」红线。</item>
    /// <item><b>寿命单源锁</b>：TTL 只来自 <c>DragonIceBlockerRules.TtlSeconds</c> + 驱动侧
    ///   <c>BossMechanicRules.ClampObstacleTtl</c>，运行时禁写第二份秒数字面量。</item>
    /// <item><b>存档残留防线锁</b>：驱动每帧压回 <c>zdo.Persistent = false</c> + Owner 端 <c>_nview.Destroy()</c>。</item>
    /// <item><b>命中接线锁</b>：命中敌人 / 撞地形墙体两处都调 <c>TrySpawnIceBlocker</c>，且 helper 递的是
    ///   <c>_ctx.ProjectilePrefabOverride</c>（机制层造型）而不是 plan/CSV 口径。</item>
    /// <item><b>咆哮接线锁</b>：dispatch 内核里在 kind 分派**之前**调 <c>BossRoarRuntime.TryPlay</c>
    ///   （演出层与机制类型解耦）；音效/动画名一律来自 Core 常量（运行时禁字面量复写）。</item>
    /// <item><b>真身克隆入口锁</b>：<c>DdTrueFormAnimDriver.TriggerAllActive</c> 真遍历 <c>s_active</c> 调
    ///   <c>TryTestTrigger</c>（不是摆设壳）。</item>
    /// <item><b>清场锁</b>：<c>ResetOnExitWorld</c> 真的清冰障登记表。</item>
    /// <item><b>探针锁</b>：dd 只读探针 live 行带 <c>iceblocker=</c>（端内验收要能数出存活冰障）。</item>
    /// </list>
    /// </summary>
    public sealed class S04IceBlockerRoarWiringLockTests
    {
        private const string TrySpawnSignature = "private void TrySpawnIceBlocker(Vector3 hitPoint)";
        private const string OnHitCharacterSignature = "private void OnHitCharacter(Character target, Vector3 hitPos)";
        private const string RoarTryPlaySignature = "public static bool TryPlay(Player caster, string mechanicKey)";
        private const string CloneTriggerSignature = "public static bool TriggerAllActive(string name)";
        private const string ResetOnExitSignature = "public static void ResetOnExitWorld()";
        private const string ConfigureSignature = "public void Configure(float ttlSeconds)";
        private const string BlockerUpdateSignature = "void Update()";

        // ============================================================================================
        // 源码读取（单源助手）
        // ============================================================================================

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string BlockerRaw()
        {
            return ReadSource("src", "DragonIceBlockerRuntime.cs");
        }

        private static string BlockerCode()
        {
            return SourceLockKit.StripComments(BlockerRaw());
        }

        private static string RoarRaw()
        {
            return ReadSource("src", "BossRoarRuntime.cs");
        }

        private static string RoarCode()
        {
            return SourceLockKit.StripComments(RoarRaw());
        }

        private static string BossMechanicCode()
        {
            return SourceLockKit.StripComments(ReadSource("src", "BossMechanicRuntime.cs"));
        }

        private static string ProjectileCode()
        {
            return SourceLockKit.StripComments(ReadSource("src", "SkillPrimitiveComponents.cs"));
        }

        private static string BeastAnimCode()
        {
            return SourceLockKit.StripComments(ReadSource("src", "BeastTrueFormAnim.cs"));
        }

        private static string ConsoleCode()
        {
            return SourceLockKit.StripComments(ReadSource("src", "ConsoleCommands.cs"));
        }

        private static string MethodCode(string rawSource, string signature)
        {
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(rawSource, signature));
        }

        private static int CountOf(string haystack, string needle)
        {
            int count = 0;
            int i = 0;
            while (true)
            {
                int at = haystack.IndexOf(needle, i, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                i = at + needle.Length;
            }
        }

        // ============================================================================================
        // 判据（谓词）：正本与变异本共用
        // ============================================================================================

        /// <summary>① 孵化顺序：暂存关闭 → Instantiate 进暂存 → 翻 persistent → 脱暂存激活 → ZDO 二次镇压。</summary>
        private static bool SpawnOrderInvariant(string code)
        {
            int stagingOff = code.IndexOf("staging.SetActive(false)", StringComparison.Ordinal);
            int instantiate = code.IndexOf("Instantiate(prefab, staging.transform)", StringComparison.Ordinal);
            int persistent = code.IndexOf("nv.m_persistent = false", StringComparison.Ordinal);
            int activate = code.IndexOf("go.transform.SetParent(null, true)", StringComparison.Ordinal);
            int zdoGuard = code.IndexOf("zdo.Persistent = false", StringComparison.Ordinal);
            bool ordered = stagingOff >= 0 && instantiate > stagingOff && persistent > instantiate
                && activate > persistent && zdoGuard > activate;
            // 反向锚：prefab 的持久键绝不能靠「实例化后补救」——全文件只有一处 Instantiate
            return ordered && CountOf(code, "Object.Instantiate(") == 1;
        }

        /// <summary>② 寿命单源：值来自 Core 常量 + 驱动侧走障碍族钳制，且运行时无第二份秒数字面量。</summary>
        private static bool TtlSingleSourceInvariant(string code, string configureBody, string coreRulesCode)
        {
            bool fromCore = code.Contains("DragonIceBlockerRules.TtlSeconds");
            // 钳制层**只在 Core 一处**（DragonIceBlockerRules.TtlSeconds 内部走 ClampObstacleTtl）；
            // 驱动 Configure 不得再钳一次（三审 V7：冗余自钳恒等）。
            bool clampInCore = coreRulesCode.Contains("BossMechanicRules.ClampObstacleTtl");
            bool noSecondClamp = !configureBody.Contains("ClampObstacleTtl");
            // 运行时禁写「ttl = 8f」这类平行常量（Core 侧已有唯一真源）
            bool noLiteral = !code.Contains("ttl = 8f") && !code.Contains("ttl = 7f") && !code.Contains("ttl = 6f");
            return fromCore && clampInCore && noSecondClamp && noLiteral;
        }

        /// <summary>③ 存档残留防线：每帧压回非持久 + Owner 端原版销毁路由 + 非 Owner 安全销毁兜底。</summary>
        private static bool NoPersistentEscapeInvariant(string updateBody)
        {
            return updateBody.Contains("if (zdo != null && zdo.Persistent)")
                && updateBody.Contains("zdo.Persistent = false;")
                && updateBody.Contains("_nview.Destroy();")
                && updateBody.Contains("!_nview.IsOwner()");
        }

        /// <summary>④ 命中接线：两处调用 + helper 递的是机制层造型覆写。</summary>
        private static bool HitHookInvariant(string projectileCode, string trySpawnBody, string onHitBody)
        {
            int calls = CountOf(projectileCode, "TrySpawnIceBlocker(");
            bool passedMechanicOverride = trySpawnBody.Contains("_ctx.ProjectilePrefabOverride")
                && trySpawnBody.Contains("DragonIceBlockerRuntime.TrySpawnOnHit(")
                && !trySpawnBody.Contains("Plan.SkillId");
            return calls >= 3            // 1 处定义 + 2 处调用点
                && passedMechanicOverride
                && onHitBody.Contains("TrySpawnIceBlocker(hitPos)");
        }

        /// <summary>⑤ 咆哮接线：dispatch 内核在 kind 分派之前播演出。</summary>
        private static bool RoarDispatchInvariant(string dispatchCoreBody)
        {
            int roar = dispatchCoreBody.IndexOf("BossRoarRuntime.TryPlay(caster, spec.Key)", StringComparison.Ordinal);
            int kindSwitch = dispatchCoreBody.IndexOf("switch (spec.Kind)", StringComparison.Ordinal);
            return roar >= 0 && kindSwitch > roar;
        }

        /// <summary>⑥ 音效/动画名单源：运行时只用 Core 档字段，禁字面量复写原版名；播放走 staged 克隆。</summary>
        private static bool RoarSingleSourceInvariant(string roarCode, string tryPlayBody)
        {
            bool literals = roarCode.Contains("\"sfx_dragon_scream\"")
                || roarCode.Contains("\"emote_roar\"")
                || roarCode.Contains("\"attack_taunt\"")
                || roarCode.Contains("\"S04_roar\"");
            bool consumesProfile = tryPlayBody.Contains("BossRoarRules.RoarFor(mechanicKey)")
                && TryPlayStagedCloneInvariant(tryPlayBody)
                && tryPlayBody.Contains("profile.AnimTriggers");
            return !literals && consumesProfile;
        }

        /// <summary>⑥′ 播放路径锁（A3 方案 B）：机制键轴音效走 staged 克隆（剥 ZNetView，确定仅本机），
        /// 不得再回到裸 Object.Instantiate 的 SkillSounds.PlayPrefab（不剥联网，队友可能可闻/双声）。</summary>
        private static bool TryPlayStagedCloneInvariant(string tryPlayBody)
        {
            return tryPlayBody.Contains("DdVanillaFxClone.SpawnAt(profile.SoundPrefab")
                && !tryPlayBody.Contains("SkillSounds.PlayPrefab");
        }

        /// <summary>⑦ 真身克隆入口：真遍历注册表并调 TryTestTrigger（不是空壳）。</summary>
        private static bool CloneTriggerInvariant(string beastAnimCode, string triggerBody)
        {
            return beastAnimCode.Contains("public static bool TriggerAllActive(string name)")
                && triggerBody.Contains("s_active.Count")
                && triggerBody.Contains("TryTestTrigger(name)");
        }

        /// <summary>⑧ 清场锁：ResetOnExitWorld 真的清冰障登记表。</summary>
        private static bool BlockerResetInvariant(string resetBody)
        {
            return resetBody.Contains("DragonIceBlockerRuntime.ResetOnExitWorld();")
                && resetBody.Contains("BossSummonUnitRuntime.ResetOnExitWorld();"); // 原有清场不得被顶掉
        }

        /// <summary>⑨ 探针锁：dd 只读 live 行带 iceblocker 计数。</summary>
        private static bool ProbeInvariant(string consoleCode)
        {
            return consoleCode.Contains("DragonIceBlockerRuntime.ActiveBlockerCount")
                && consoleCode.Contains("\" iceblocker=\"");
        }

        /// <summary>
        /// ⑪ 咆哮克隆优先锁（顶 G1/V1）：TryPlay 里必须在**同一行**先试真身克隆体、再试玩家人形，
        /// 且候选序只读档（profile.AnimTriggers），不硬写顺序。
        /// 为何同一行：真身期玩家本体模型被隐藏，先打玩家骨架会把 trigger 打给看不见的骨架（命中但屏幕无变化）。
        /// </summary>
        private static bool CloneFirstInvariant(string tryPlayBody)
        {
            int clone = tryPlayBody.IndexOf("TriggerOnTrueFormClone(trigger)", StringComparison.Ordinal);
            int player = tryPlayBody.IndexOf("TriggerOnPlayer(caster, trigger)", StringComparison.Ordinal);
            bool sameExpression = clone >= 0 && player > clone
                && tryPlayBody.Substring(clone, player - clone).Contains("||");
            bool orderFromProfile = tryPlayBody.Contains("i < profile.AnimTriggers.Count")
                && tryPlayBody.Contains("profile.AnimTriggers[i]");
            return sameExpression && orderFromProfile;
        }

        /// <summary>⑩ 反断环：运行时禁复写「原版资产名 / 机制键」字面量（同语义两处各写）。</summary>
        private static bool NoHardcodedAssetNamesInvariant(string code)
        {
            if (code == null) return false;
            string[] banned =
            {
                "\"IceBlocker\"", "\"dragon_ice_projectile\"", "\"sfx_dragon_scream\"",
                "\"S04_roar\"", "\"emote_roar\"", "\"attack_taunt\""
            };
            for (int i = 0; i < banned.Length; i++)
            {
                if (code.Contains(banned[i])) return false;
            }
            return true;
        }

        // ============================================================================================
        // ① 孵化顺序（本波最高危：persistent 窗口）
        // ============================================================================================

        [Fact]
        public void IceBlocker_FlippedNonPersistentBeforeActivation()
        {
            Assert.True(SpawnOrderInvariant(BlockerCode()),
                "冰障必须走「非激活暂存 → 激活前翻 m_persistent=false → 脱暂存激活 → ZDO 二次镇压」"
                + "（原版 IceBlocker prefab 自带 persistent=1，顺序颠倒就是持久 ZDO 落盘）；且全文件只允许一处 Instantiate");
        }

        [Fact]
        public void IceBlocker_FlippedNonPersistentBeforeActivation_Mutation_IsCaughtByLock()
        {
            // 变异：把「翻 persistent」整段挪到激活之后（= 路径 A 的失败姿势：ZDO 先以持久态出生，再补救）
            string code = BlockerCode();
            const string flip = "nv.m_persistent = false;";
            const string activate = "go.transform.SetParent(null, true);";
            int flipAt = code.IndexOf(flip, StringComparison.Ordinal);
            int activateAt = code.IndexOf(activate, StringComparison.Ordinal);
            Assert.True(flipAt >= 0 && activateAt > flipAt, "正本里翻标志必须在激活之前（否则变异前提不成立）");

            string without = code.Substring(0, flipAt) + code.Substring(flipAt + flip.Length);
            string mutated = without.Insert(without.IndexOf("go.GetComponent<DdIceBlockerBehaviour>()", StringComparison.Ordinal), flip);

            Assert.Contains(flip, mutated);                                  // 自证变异真的发生（语句还在，只是位置变了）
            Assert.True(mutated.IndexOf(flip, StringComparison.Ordinal) > mutated.IndexOf(activate, StringComparison.Ordinal));
            Assert.False(SpawnOrderInvariant(mutated), "翻标志挪到激活之后，顺序锁必须判红");
        }

        [Fact]
        public void IceBlocker_DirectInstantiatePath_Mutation_IsCaughtByLock()
        {
            // 变异：仿原版 spawnOnHit 直放（Instantiate 第二处，激活后才可改标志）⇒ 单点 Instantiate 锁判红
            string code = BlockerCode();
            string mutated = code.Replace("staging.SetActive(false);",
                "staging.SetActive(false);\n                var direct = Object.Instantiate(prefab);");

            Assert.Contains("Object.Instantiate(prefab)", mutated);          // 自证变异真的发生
            Assert.False(SpawnOrderInvariant(mutated), "出现第二处 Instantiate（直放路径）后顺序锁必须判红");
        }

        // ============================================================================================
        // ② 寿命单源 / ③ 存档残留防线
        // ============================================================================================

        [Fact]
        public void IceBlocker_Ttl_ComesFromCoreAndClampedInOnePlaceOnly()
        {
            string code = BlockerCode();
            string configure = MethodCode(BlockerRaw(), ConfigureSignature);
            string coreRules = ReadSource("src", "Core", "DragonIceBlockerRules.cs");
            Assert.True(TtlSingleSourceInvariant(code, configure, coreRules),
                "冰障寿命必须取 DragonIceBlockerRules.TtlSeconds（钳制只在 Core 一处），驱动 Configure 不得再钳、运行时不得写秒数字面量");
        }

        [Fact]
        public void IceBlocker_TtlLiteral_Mutation_IsCaughtByLock()
        {
            string code = BlockerCode();
            string configure = MethodCode(BlockerRaw(), ConfigureSignature);
            string coreRules = ReadSource("src", "Core", "DragonIceBlockerRules.cs");
            string mutated = code.Replace("DragonIceBlockerRules.TtlSeconds", "8f");

            Assert.DoesNotContain("DragonIceBlockerRules.TtlSeconds", mutated);   // 自证变异真的发生
            Assert.False(TtlSingleSourceInvariant(mutated, configure, coreRules), "运行时写死 8f 后单源锁必须判红");
        }

        [Fact]
        public void IceBlocker_TtlSecondClampInDriver_Mutation_IsCaughtByLock()
        {
            // 变异：把钳制层再加回驱动 Configure（= 三审 V7 指出的冗余自钳），单源锁必须判红
            string code = BlockerCode();
            string configure = MethodCode(BlockerRaw(), ConfigureSignature);
            string coreRules = ReadSource("src", "Core", "DragonIceBlockerRules.cs");
            string mutatedConfigure = configure.Replace("_expireAtLocal = Time.time + ttlSeconds;",
                "float ttl = BossMechanicRules.ClampObstacleTtl(ttlSeconds);\n            _expireAtLocal = Time.time + ttl;");

            Assert.Contains("ClampObstacleTtl", mutatedConfigure);         // 自证变异真的发生
            Assert.False(TtlSingleSourceInvariant(code, mutatedConfigure, coreRules), "驱动里再钳一次后单源锁必须判红");
        }

        [Fact]
        public void IceBlocker_DriverKeepsPressingPersistentFalse()
        {
            // 驱动类只有一个 Update（本文件不含其它 MonoBehaviour 驱动）
            string body = MethodCode(BlockerRaw(), BlockerUpdateSignature);

            Assert.True(NoPersistentEscapeInvariant(body),
                "驱动 Update 必须每帧压回 zdo.Persistent=false，Owner 端走 _nview.Destroy() 双端自毁");
        }

        [Fact]
        public void IceBlocker_DriverPersistentGuard_Mutation_IsCaughtByLock()
        {
            string body = MethodCode(BlockerRaw(), BlockerUpdateSignature);
            string mutated = body.Replace("zdo.Persistent = false;", "/* removed */");

            Assert.DoesNotContain("zdo.Persistent = false;", mutated);       // 自证变异真的发生
            Assert.False(NoPersistentEscapeInvariant(mutated), "删掉每帧镇压后防线锁必须判红");
        }

        // ============================================================================================
        // ④ 命中接线（DdPrimitiveProjectile）
        // ============================================================================================

        [Fact]
        public void ProjectileHit_ReallySpawnsIceBlocker()
        {
            string projectile = ProjectileCode();
            string trySpawn = MethodCode(ReadSource("src", "SkillPrimitiveComponents.cs"), TrySpawnSignature);
            string onHit = MethodCode(ReadSource("src", "SkillPrimitiveComponents.cs"), OnHitCharacterSignature);

            Assert.True(HitHookInvariant(projectile, trySpawn, onHit),
                "命中敌人 / 撞地形两处都要调 TrySpawnIceBlocker，且 helper 递 _ctx.ProjectilePrefabOverride（机制层造型）");
        }

        [Fact]
        public void ProjectileHit_MissingCharacterHook_Mutation_IsCaughtByLock()
        {
            string projectile = ProjectileCode();
            string trySpawn = MethodCode(ReadSource("src", "SkillPrimitiveComponents.cs"), TrySpawnSignature);
            string onHit = MethodCode(ReadSource("src", "SkillPrimitiveComponents.cs"), OnHitCharacterSignature);
            string mutatedOnHit = onHit.Replace("TrySpawnIceBlocker(hitPos);", "");
            string mutatedProjectile = projectile.Replace("TrySpawnIceBlocker(hitPos);", "");

            Assert.DoesNotContain("TrySpawnIceBlocker(hitPos)", mutatedProjectile);   // 自证变异真的发生
            Assert.False(HitHookInvariant(mutatedProjectile, trySpawn, mutatedOnHit), "删掉命中敌人处的孵化，接线锁必须判红");
        }

        [Fact]
        public void ProjectileHit_PlanBasedGate_Mutation_IsCaughtByLock()
        {
            // 变异：把门控事实改成「按 plan 的 CSV 口径」，而不是机制层造型覆写（这正是 S08 误伤路径）
            string projectile = ProjectileCode();
            string trySpawn = MethodCode(ReadSource("src", "SkillPrimitiveComponents.cs"), TrySpawnSignature);
            string onHit = MethodCode(ReadSource("src", "SkillPrimitiveComponents.cs"), OnHitCharacterSignature);
            string mutatedTrySpawn = trySpawn.Replace("_ctx.ProjectilePrefabOverride", "_ctx.Plan.SkillId");

            Assert.Contains("_ctx.Plan.SkillId", mutatedTrySpawn);           // 自证变异真的发生
            Assert.False(HitHookInvariant(projectile, mutatedTrySpawn, onHit), "改用 plan 口径后接线锁必须判红");
        }

        // ============================================================================================
        // ⑤ 咆哮接线 / ⑥ 名单源 / ⑦ 克隆入口 / ⑧ 清场 / ⑨ 探针
        // ============================================================================================

        [Fact]
        public void Roar_PlayedBeforeKindSwitch_InDispatchCore()
        {
            string core = MethodCode(ReadSource("src", "BossMechanicRuntime.cs"),
                "private static BossMechanicDispatchResult DispatchDetailedCore(Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan volleyPlan)");
            Assert.True(RoarDispatchInvariant(core),
                "咆哮是演出层：必须在 kind 分派之前统一播（否则只能挂某个 kind 下，语义就缠在一起了）");
        }

        [Fact]
        public void Roar_PlayedBeforeKindSwitch_Mutation_IsCaughtByLock()
        {
            string signature =
                "private static BossMechanicDispatchResult DispatchDetailedCore(Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan volleyPlan)";
            string core = MethodCode(ReadSource("src", "BossMechanicRuntime.cs"), signature);
            string roarLine = "BossRoarRuntime.TryPlay(caster, spec.Key);";
            int roarAt = core.IndexOf(roarLine, StringComparison.Ordinal);
            int sw = core.IndexOf("switch (spec.Kind)", StringComparison.Ordinal);
            Assert.True(roarAt >= 0 && sw > roarAt);

            // 变异：把咆哮调用挪到 kind 分派之后（= 挂进某个 kind 分支的姿势）
            string without = core.Remove(roarAt, roarLine.Length);
            int tail = without.LastIndexOf('}');
            Assert.True(tail > without.IndexOf("switch (spec.Kind)", StringComparison.Ordinal));
            string mutated = without.Insert(tail, roarLine);

            Assert.Contains(roarLine, mutated);                              // 自证变异真的发生
            Assert.True(mutated.IndexOf(roarLine, StringComparison.Ordinal) > mutated.IndexOf("switch (spec.Kind)", StringComparison.Ordinal));
            Assert.False(RoarDispatchInvariant(mutated), "咆哮挪到 kind 分派之后，接线锁必须判红");
        }

        [Fact]
        public void Roar_UsesCoreTableOnly_NoLiteralVanillaNames()
        {
            string code = RoarCode();
            string tryPlay = MethodCode(RoarRaw(), RoarTryPlaySignature);
            Assert.True(RoarSingleSourceInvariant(code, tryPlay),
                "咆哮音效/动画名必须全部来自 Core 的 BossRoarRules 档，且走 DdVanillaFxClone.SpawnAt staged 克隆；"
                + "运行时禁复写 sfx_dragon_scream / emote_roar / attack_taunt / S04_roar");
        }

        [Fact]
        public void Roar_LiteralVanillaName_Mutation_IsCaughtByLock()
        {
            string code = RoarCode();
            string tryPlay = MethodCode(RoarRaw(), RoarTryPlaySignature);
            string mutated = code.Replace("DdVanillaFxClone.SpawnAt(profile.SoundPrefab",
                "DdVanillaFxClone.SpawnAt(\"sfx_dragon_scream\"");

            Assert.Contains("\"sfx_dragon_scream\"", mutated);               // 自证变异真的发生
            Assert.False(RoarSingleSourceInvariant(mutated, tryPlay), "运行时复写原版音效名后单源锁必须判红");
        }

        [Fact]
        public void Roar_TryPlay_PlaysViaStagedClone_NotPlayPrefab()
        {
            string tryPlay = MethodCode(RoarRaw(), RoarTryPlaySignature);
            Assert.True(TryPlayStagedCloneInvariant(tryPlay),
                "机制键轴咆哮必须走 DdVanillaFxClone.SpawnAt staged 克隆（剥 ZNetView ⇒ 仅本机），"
                + "不得再调 SkillSounds.PlayPrefab（裸 Instantiate 不剥联网，队友可能可闻/双声）");
        }

        [Fact]
        public void Roar_TryPlay_PlayPrefabReintroduced_Mutation_IsCaughtByLock()
        {
            // 变异：把播放器改回旧的 SkillSounds.PlayPrefab（= A3 方案 B 前的形状）
            string tryPlay = MethodCode(RoarRaw(), RoarTryPlaySignature);
            string mutated = tryPlay.Replace("DdVanillaFxClone.SpawnAt(profile.SoundPrefab",
                "SkillSounds.PlayPrefab(caster, profile.SoundPrefab");

            Assert.Contains("SkillSounds.PlayPrefab", mutated);              // 自证变异真的发生
            Assert.DoesNotContain("DdVanillaFxClone.SpawnAt(profile.SoundPrefab", mutated);
            Assert.False(TryPlayStagedCloneInvariant(mutated), "改回 PlayPrefab 后播放路径锁必须判红");
        }

        [Fact]
        public void Roar_TryPlay_MissingPrefabStillSkipsHonestly()
        {
            // 失败诚实：取件判空只在 SpawnAt 之前守卫，未取到 prefab 不得把 played 置 true（技能本体行为零变化）。
            string tryPlay = MethodCode(RoarRaw(), RoarTryPlaySignature);
            int resolve = tryPlay.IndexOf("VanillaAssetLookup.Resolve(profile.SoundPrefab) != null", StringComparison.Ordinal);
            int spawn = tryPlay.IndexOf("DdVanillaFxClone.SpawnAt(profile.SoundPrefab", StringComparison.Ordinal);
            int playedTrue = tryPlay.IndexOf("played = true;", StringComparison.Ordinal);
            Assert.True(resolve >= 0 && spawn > resolve && playedTrue > spawn,
                "必须「取件判空 → SpawnAt → played = true」，取不到 prefab 时 played 保持 false");
        }

        [Fact]
        public void Roar_TrueFormCloneEntry_ReallyIteratesActiveDrivers()
        {
            string beast = BeastAnimCode();
            string trigger = MethodCode(ReadSource("src", "BeastTrueFormAnim.cs"), CloneTriggerSignature);
            Assert.True(CloneTriggerInvariant(beast, trigger),
                "TriggerAllActive 必须真遍历 s_active 并调 TryTestTrigger（真身期观感由克隆体承担，空壳=设置了演出但没人看）");
        }

        [Fact]
        public void Roar_TrueFormCloneEntry_Mutation_IsCaughtByLock()
        {
            string beast = BeastAnimCode();
            string trigger = MethodCode(ReadSource("src", "BeastTrueFormAnim.cs"), CloneTriggerSignature);
            string mutated = trigger.Replace("d.TryTestTrigger(name)", "false");

            Assert.DoesNotContain("TryTestTrigger(name)", mutated);          // 自证变异真的发生
            Assert.False(CloneTriggerInvariant(beast, mutated), "掏空触发后入口锁必须判红");
        }

        [Fact]
        public void IceBlocker_ClearedOnExitWorld()
        {
            string reset = MethodCode(ReadSource("src", "BossMechanicRuntime.cs"), ResetOnExitSignature);
            Assert.True(BlockerResetInvariant(reset), "ResetOnExitWorld 必须清冰障登记表，且不得顶掉原有召唤清场");
        }

        [Fact]
        public void IceBlocker_ClearedOnExitWorld_Mutation_IsCaughtByLock()
        {
            string reset = MethodCode(ReadSource("src", "BossMechanicRuntime.cs"), ResetOnExitSignature);
            string mutated = reset.Replace("DragonIceBlockerRuntime.ResetOnExitWorld();", "");

            Assert.DoesNotContain("DragonIceBlockerRuntime.ResetOnExitWorld();", mutated);   // 自证变异真的发生
            Assert.False(BlockerResetInvariant(mutated), "删掉冰障清场后锁必须判红");
        }

        [Fact]
        public void IceBlocker_ExposedInReadOnlyProbe()
        {
            string console = ConsoleCode();
            Assert.True(ProbeInvariant(console), "dd_bossmechanic live 行必须带 iceblocker=<存活数>（端内验收要能数出来）");
        }

        [Fact]
        public void IceBlocker_ExposedInReadOnlyProbe_Mutation_IsCaughtByLock()
        {
            string console = ConsoleCode();
            string mutated = console.Replace("\" iceblocker=\" + DragonIceBlockerRuntime.ActiveBlockerCount", "");
            Assert.DoesNotContain("ActiveBlockerCount", mutated);            // 自证变异真的发生
            Assert.False(ProbeInvariant(mutated), "去掉探针字段后探针锁必须判红");
        }

        [Fact]
        public void Roar_CloneTriggerTriedBeforePlayerTrigger()
        {
            string tryPlay = MethodCode(RoarRaw(), RoarTryPlaySignature);
            Assert.True(CloneFirstInvariant(tryPlay),
                "咆哮动画必须克隆体优先（TriggerOnTrueFormClone || TriggerOnPlayer 同一行序 + 候选序只读 profile.AnimTriggers）；"
                + "真身期玩家本体模型被隐藏，顺序反了等于打在看不见的骨架上");
        }

        [Fact]
        public void Roar_CloneTriggerOrder_Mutation_IsCaughtByLock()
        {
            // 变异：把两路对调（= 微补前的错序）
            string tryPlay = MethodCode(RoarRaw(), RoarTryPlaySignature);
            string mutated = tryPlay.Replace(
                "TriggerOnTrueFormClone(trigger) || TriggerOnPlayer(caster, trigger)",
                "TriggerOnPlayer(caster, trigger) || TriggerOnTrueFormClone(trigger)");

            Assert.Contains("TriggerOnPlayer(caster, trigger) || TriggerOnTrueFormClone(trigger)", mutated);  // 自证变异真的发生
            Assert.False(CloneFirstInvariant(mutated), "两路对调后克隆优先锁必须判红");
        }

        [Fact]
        public void Roar_CloneTriggerOrder_HardcodedOrder_Mutation_IsCaughtByLock()
        {
            // 变异：绕过 Core 档硬写候选序（不再读 profile.AnimTriggers）
            string tryPlay = MethodCode(RoarRaw(), RoarTryPlaySignature);
            string mutated = tryPlay.Replace("i < profile.AnimTriggers.Count", "i < 2");

            Assert.Contains("i < 2", mutated);                              // 自证变异真的发生
            Assert.False(CloneFirstInvariant(mutated), "硬写候选序后单源锁必须判红");
        }

        // ============================================================================================
        // ⑩ 反断环：孵化/咆哮两端都不得绕过 Core 判据
        // ============================================================================================

        [Fact]
        public void RuntimeFiles_DoNotHardcodeVanillaAssetNames()
        {
            // 运行时文件里出现这六个字面量 = 有人把 Core 常量抄回来了（同语义两处各写）
            Assert.True(NoHardcodedAssetNamesInvariant(BlockerCode()), "DragonIceBlockerRuntime 里出现了硬编码原版名");
            Assert.True(NoHardcodedAssetNamesInvariant(RoarCode()), "BossRoarRuntime 里出现了硬编码原版名/机制键");
            Assert.True(NoHardcodedAssetNamesInvariant(BossMechanicCode()), "BossMechanicRuntime 里出现了硬编码原版名/机制键");
        }

        [Fact]
        public void RuntimeFiles_HardcodedAssetName_Mutation_IsCaughtByLock()
        {
            string code = BlockerCode();
            string mutated = code.Replace("DragonIceBlockerRules.PrefabName", "\"IceBlocker\"");

            Assert.Contains("\"IceBlocker\"", mutated);                      // 自证变异真的发生
            Assert.DoesNotContain("DragonIceBlockerRules.PrefabName", mutated);
            Assert.False(NoHardcodedAssetNamesInvariant(mutated), "运行时写死 prefab 名后反断环锁必须判红");
        }
    }
}
