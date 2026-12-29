using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8 S07 波片 5（m8-s07-meteor-s5）「原版龙王陨石降临演出接线」纯规则 + 接线源码锁。
    ///
    /// 为什么这一片一定要有锁：演出本体（火球从 1000m 外飞过来 2 秒落地、落地爆炸、冲击音时机、屏震）
    /// 全部只能在端内盯屏幕验证；离线唯一可测的是**资源名单 / 落地时长 / 接线有没有真的挂上**
    /// —— 这三件事一旦漂移，端内只会表现成「怎么没特效了」，没有任何报错。
    ///
    /// 三层保护：
    /// <list type="number">
    /// <item><b>名单锁</b>：S07 恰好三条资源（字面量 + Core 常量双锁）、非 S07 一律空、
    ///   永不包含 <c>Fader_MeteorSmash_AOE</c>（那是原版伤害 prefab，播它 = 白送一发原版伤害）。</item>
    /// <item><b>时长锁</b>：真身开启 2.0s（常量精确）、陨石天降 = <c>MeteorDescentRules.MeteorDescentDurationSeconds</c>
    ///   （同一个数，改一个另一个自动跟随）、两者必须不同值（同值 = 两个接点的语义塌陷）。
    ///   宿主禁写 <c>2.8f</c> / <c>7f</c> / <c>25.014</c> 这类第二份数字。</item>
    /// <item><b>接线锁</b>：<c>SkillSystem.TrueBody</c> 真的按名单分流了（且在通用特效之后、ApplyTrueForm 之前）；
    ///   <c>DdMeteorDescentController.BeginDescent</c> 在下坠起点帧放火球（与落地同帧）；
    ///   **网络面（片 6）**：保留 ZNetView + 销毁只走递归 ZDO 清理（禁裸 ZNetScene.Destroy / 禁摘 ZNetView）。
    ///   源码锁一律先剔注释再匹配（注释里写着同样字样会造成假绿）。</item>
    /// </list>
    /// </summary>
    public sealed class FaderEntranceFxRulesTests
    {
        // ============================================================================================
        // ① 接点 A 已取消（片 6.2，尘 2026-12-03 拍板）：反锁「不许回来」
        // ============================================================================================

        [Fact]
        public void EntryPointA_StaysDeleted()
        {
            // 片 6.2：真身开启不再播「预兆 + 2 秒火球 + 落地冲击音」。这里用反射锁「成员不存在」，
            // 谁把它加回来（或把 PlayMeteorSmash 调回 SkillSystem.TrueBody）都立刻红。
            const System.Reflection.BindingFlags pub =
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static;
            Type rules = typeof(FaderEntranceFxRules);

            Assert.Null(rules.GetMethod("EntryFxPrefabsFor", pub));
            Assert.Null(rules.GetMethod("ResolveMeteorLandSeconds", pub));
            Assert.Null(rules.GetField("EntrySoulId", pub));
            Assert.Null(rules.GetField("PrespawnVfxPrefab", pub));
            Assert.Null(rules.GetField("PrespawnVibrationSfxPrefab", pub));
            Assert.Null(rules.GetField("PrespawnLifetimeSeconds", pub));
            Assert.Null(rules.GetField("TrueBodyEntryMeteorLandSeconds", pub));

            // 宿主侧：SkillSystem.TrueBody 里不许再出现接点 A 的三拍
            string trueBody = ExtractMethodBody(StripComments(ReadSource("src", "SkillSystem.cs")),
                "public static bool TrueBody(SoulState soul, Player player)");
            Assert.DoesNotContain("PlayMeteorSmash", trueBody);
            Assert.DoesNotContain("PlayPrespawn", trueBody);
            Assert.DoesNotContain("PlayImpactSfxDelayed", trueBody);
            Assert.DoesNotContain("EntryFxPrefabsFor", trueBody);

            // FaderEntranceFx 侧：预兆入口与短命内核都不该在（避免「留着等人调」的回潮温床）
            string fx = StripComments(ReadSource("src", "FaderEntranceFx.cs"));
            Assert.DoesNotContain("PlayPrespawn", fx);
            Assert.DoesNotContain("SpawnThenDestroy", fx);
            Assert.DoesNotContain("vfx_prespawn_fader", fx);
            Assert.DoesNotContain("sfx_prespawn_fader", fx);
        }

        [Fact]
        public void EntryFx_NeverCarriesTheAoeDamagePrefab()
        {
            // Fader_MeteorSmash_AOE 是原版献祭的**伤害**逻辑 prefab，不是特效；播它 = 白送一发原版伤害。
            // 我们的落地伤害走各自的结算链（陨石天降 = SkillDashSweep.ApplyDashPayloads）。
            string[] hosts = { "FaderEntranceFx.cs", "SkillSystem.cs", "MeteorDescentRuntime.cs" };
            foreach (string host in hosts)
            {
                Assert.DoesNotContain("Fader_MeteorSmash_AOE",
                    StripComments(ReadSource("src", host)), StringComparison.Ordinal);
            }
        }

        // ============================================================================================
        // ② 落地时长锁（接点 B 单源 = 俯冲时长本身）
        // ============================================================================================

        [Fact]
        public void LandSeconds_FollowsTheDescentDuration_NoSecondNumber()
        {
            // 单一真源：7s 下坠 ⇒ 火球 7s（同帧抵达 = 人即陨石）
            Assert.Equal(MeteorDescentRules.MeteorDescentDurationSeconds, FaderEntranceFxRules.MeteorDescentLandSeconds);
            Assert.Equal(7f, FaderEntranceFxRules.MeteorDescentLandSeconds, 3);

            // 宿主禁写第二份时长：只许经 Core 属性取（裸扫 "7f" 会误伤视觉噪声 7.3f，改钉「解析调用 + 旧字面量」）
            string fx = StripComments(ReadSource("src", "FaderEntranceFx.cs"));
            Assert.Contains("FaderEntranceFxRules.MeteorDescentLandSeconds", fx);
            Assert.DoesNotContain("2.0f", fx);
            Assert.DoesNotContain("25.014f", fx);
            Assert.DoesNotContain("ResolveMeteorLandSeconds", fx);
            string runtime = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            Assert.Contains("FaderEntranceFxRules.MeteorDescentLandSeconds", runtime);
            Assert.DoesNotContain("ResolveMeteorLandSeconds", runtime);
            Assert.DoesNotContain("2.8f", runtime);
        }

        [Fact]
        public void LifetimeConstants_KeepTheKillSwitchLongerThanEveryVanillaTimeout()
        {
            // A-4（片 5.1）：火球自带 CamShaker 强度必须钳到 1.0 —— 原版 2.0 在「取最大 + 立方律」下是旧峰值的约 3.3 倍。
            // 改这个数 = 重新拍板屏震手感，必伴随端内目检。
            Assert.Equal(1f, FaderEntranceFxRules.MeteorShakeStrengthCap);

            // 兜底销毁必须长于所有相关原版 prefab 自带 timeout（火球 30 / 冲击音 9 / Roar 7 / meteor_hit 10），
            // 否则兜底会抢在 TimedDestruction 自清之前把特效砍断（= 我们自己造一个 3s 销毁的翻版）
            Assert.True(FaderEntranceFxRules.BackupDestroySeconds > 30f,
                "兜底销毁必须 > 火球自带的 30s TimedDestruction");

            // 片 6.1（红队 S-1）：那套「远端克隆的嵌套子 ZDO 靠它自己的原版定时器清、我们晚 0.5s 再发销毁」的推理是
            // **错的**（非持久 ZDO 不转移所有权 + prefab m_forceTakeOwnershipAndDestroy=0 ⇒ 远端那份 TimedDestruction 永不开火），
            // 余量常量连同错误因果一起删掉。新方案是「嵌套实体根本不建 ZDO（本地摘 / 远端 Awake 拦住）」⇒ 不需要任何时间余量。
            Assert.Null(typeof(FaderEntranceFxRules).GetField("ZdoCleanupGraceSeconds",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static));
            // 剩余飞行时长的夹口：下限 >0（不喂 NaN），上限远大于本技 7s（不把火球飞成几分钟）
            Assert.True(FaderEntranceFxRules.MeteorLandMinRemainingSeconds > 0f);
            Assert.True(FaderEntranceFxRules.MeteorLandMinRemainingSeconds < 0.5f);
            Assert.True(FaderEntranceFxRules.MeteorLandMaxFlightSeconds
                        > MeteorDescentRules.MeteorDescentDurationSeconds);
        }

        // ============================================================================================
        // ③ 宿主接线锁：spawn 内核必须「保留网络面 → 改字段 → 激活 → 递归销毁」
        // ============================================================================================

        [Fact]
        public void Host_SpawnKernel_KeepsZNetView_InsideInactiveStaging_ThenActivates()
        {
            // 片 6（尘 2026-12-03 拍板全队可见）：fx_fader_meteorsmash 是全仓第一个**嵌套** ZNetView prefab
            //（根 + 子物体 sfx_fader_spawn_meteor_arrival）。片 5.1 的止血是「激活前摘掉全部 ZNetView」
            // ⇒ 代价是演出纯本地；片 6 改为**保留** ZNetView（本地 Instantiate 建 ZDO → 原版同步链远端可见），
            // 子 ZDO 的僵尸问题交给销毁时的递归清理（ZNetDestroyUtil.SafeDestroyZNetTree）。
            string src = StripComments(ReadSource("src", "FaderEntranceFx.cs"));
            string kernel = ExtractMethodBody(src,
                "private static GameObject SpawnStaged(string prefabName, Vector3 pos, Action<GameObject> beforeActivate,");

            // 反回潮锁：不许再在激活前摘 ZNetView（递归收集收口在 util，宿主不得自己抄一份）
            Assert.DoesNotContain("DestroyImmediate(nviews", src);
            Assert.DoesNotContain("GetComponentsInChildren<ZNetView>", src);
            Assert.DoesNotContain("DestroyZDO", src);

            Assert.Contains("Prefab(prefabName)", kernel);
            Assert.Contains("Instantiate(prefab, staging.transform)", kernel);
            // 自毁定时器必须在激活前被读走并摘掉（否则它抢跑拆根 → 子 ZDO 僵尸）
            Assert.Contains("StripSelfTimers(go)", kernel);

            // 顺序锁：非激活暂存 → Instantiate → 摘自毁定时器 → 调用方改字段 → 才激活 → 挂递归销毁
            int staging = kernel.IndexOf("staging.SetActive(false)", StringComparison.Ordinal);
            int instantiate = kernel.IndexOf("Instantiate(prefab, staging.transform)", StringComparison.Ordinal);
            int strip = kernel.IndexOf("StripSelfTimers(go)", StringComparison.Ordinal);
            int before = kernel.IndexOf("beforeActivate(go)", StringComparison.Ordinal);
            int activate = kernel.IndexOf("go.transform.SetParent(null, true)", StringComparison.Ordinal);
            int schedule = kernel.IndexOf("ZNetDestroyUtil.ScheduleDestroyTree(go, lifetime)", StringComparison.Ordinal);
            Assert.True(staging > 0, "缺少非激活暂存（直接 Instantiate 到场景里 → Awake 已跑。字段/定时器都改不了）");
            Assert.True(instantiate > staging, "实例化必须发生在非激活暂存内");
            Assert.True(strip > instantiate, "必须先 Instantiate、再摘自毁定时器");
            Assert.True(before > strip, "改字段必须在摘定时器之后（同一份非激活窗口内）");
            Assert.True(activate > before, "必须先改字段、再激活（激活即建 ZDO）");
            Assert.True(schedule > activate, "激活之后才挂定时销毁（否则定时器会跟随旧寿命）");

            // 暂存父节点必须有 finally 兜底销毁（绝不泄漏一个空 GameObject；且走同一条树接口）
            Assert.Contains("ZNetDestroyUtil.SafeDestroyZNetTree(staging)", kernel);
        }

        [Fact]
        public void Host_AllDestructionGoesThroughTheRecursiveZdoHelper()
        {
            // 网络面纪律（片 6）：自带嵌套 ZNetView 的 prefab 必须逐个 ZDO 走原版销毁链。
            // 禁裸 ZNetScene.Destroy（只清根）/ 禁非递归 ScheduleDestroy（只清根）/ 禁裸 Object.Destroy。
            string src = StripComments(ReadSource("src", "FaderEntranceFx.cs"));
            Assert.Contains("ZNetDestroyUtil.ScheduleDestroyTree", src);
            Assert.DoesNotContain("ZNetDestroyUtil.ScheduleDestroy(", src);
            Assert.DoesNotContain("ZNetScene.instance.Destroy(", src);
            Assert.DoesNotContain("UnityEngine.Object.Destroy(", src);
            Assert.DoesNotContain("Object.Destroy(", src);
            // 唯一允许的 Imitate 只用于摘 TimedDestruction（不是 ZNetView）
            Assert.Equal(1, CountOccurrences(src, "DestroyImmediate("));

            // helper 本体：递归收集 + 逐个走原版销毁 + 最后兑现根
            string util = StripComments(ReadSource("src", "ZNetDestroyUtil.cs"));
            string tree = ExtractMethodBody(util, "public static void SafeDestroyZNetTree(GameObject go)");
            Assert.Contains("go.GetComponentsInChildren<ZNetView>(true)", tree);
            int collect = tree.IndexOf("GetComponentsInChildren<ZNetView>(true)", StringComparison.Ordinal);
            int each = tree.IndexOf("DestroyZdoOf(view)", StringComparison.Ordinal);
            int finalDestroy = tree.IndexOf("UnityEngine.Object.Destroy(go)", StringComparison.Ordinal);
            Assert.True(collect > 0 && each > collect, "必须递归收集后逐个清 ZDO");
            Assert.True(finalDestroy > each, "根对象的兜底销毁必须在 ZDO 清理之后");

            string one = ExtractMethodBody(util, "private static bool DestroyZdoOf(ZNetView nv)");
            Assert.Contains("ZNetScene.instance.Destroy(nv.gameObject)", one);
            Assert.Contains("nv.ClaimOwnership()", one);

            // 定时组件必须按 Recursive 分流（Recursive=true 走树接口）
            string timer = ExtractMethodBody(util, "void Update()");
            Assert.Contains("ZNetDestroyUtil.SafeDestroyZNetTree(gameObject)", timer);
            Assert.Contains("ZNetDestroyUtil.SafeDestroyZNet(gameObject)", timer);
            Assert.True(timer.IndexOf("SafeDestroyZNetTree", StringComparison.Ordinal)
                        < timer.IndexOf("SafeDestroyZNet(gameObject)", StringComparison.Ordinal),
                "Recursive 分支必须在前");
        }

        [Fact]
        public void Host_EverySpawnGoesThroughTheKernel_NoRawInstantiateBypass()
        {
            // 反绕锁：只要有人在宿主里裸 Instantiate 一个 prefab，就会绕过统一内核（字段/定时器/网络面全部调不了）。
            string src = StripComments(ReadSource("src", "FaderEntranceFx.cs"));

            foreach (string entry in new[]
                     {
                         "private static GameObject SpawnLongLived("
                     })
            {
                string body = ExtractMethodBody(src, entry);
                // 4 参形态：寿命参数 0f = 用 prefab 自带 timeout（长寿命）/ 显式秒数（短命）
                Assert.Contains("SpawnStaged(prefabName, pos, null, ", body);
                Assert.DoesNotContain("Instantiate(", body);
                // 销毁副作用统一在内核里挂，这两个包装不得自己再挂第二道
                Assert.DoesNotContain("ScheduleDestroy", body);
            }

            // 整个文件只允许内核自己调 Instantiate（一次）
            Assert.Equal(1, CountOccurrences(src, "Instantiate("));
        }

        [Fact]
        public void Host_MeteorSmash_SetsTimersAndClampsShake_InsideBeforeActivateCallback()
        {
            string src = StripComments(ReadSource("src", "FaderEntranceFx.cs"));
            string body = ExtractMethodBody(src, "public static void PlayMeteorSmash(Vector3 pos, float landSeconds)");

            // 取 prefab 走 Core 常量（禁在宿主写资源名），且必须走统一内核
            Assert.Contains("SpawnStaged(FaderEntranceFxRules.MeteorSmashPrefab, pos, staged =>", body);

            // 两个时长都必须改：MeteorSmash.m_timeToLand（飞多久）+ CamShaker.m_delay（落地屏震什么时候触发）
            Assert.Contains("smash.m_timeToLand = land", body);
            Assert.Contains("shaker.m_delay = land", body);

            // A-4（片 5.1）：屏震强度必须钳到 Core 上限（原版 2.0 在取最大+立方律下是旧峰值的约 3.3 倍）
            Assert.Contains("shaker.m_strength = Mathf.Min(shaker.m_strength, FaderEntranceFxRules.MeteorShakeStrengthCap)", body);

            // 禁 3s 短销毁（SpawnVfx 的坑）；寿命由内核按 prefab 自带 timeout 接管（本方法不自己挂销毁）
            Assert.DoesNotContain("SpawnVfx", body);
            Assert.DoesNotContain("BackupDestroySeconds", body);
            Assert.DoesNotContain("ScheduleDestroy", body);
            Assert.Contains("}, 0f);", body);   // 寿命 0f = 用 prefab 自带 timeout（30s）
        }

        [Fact]
        public void Host_LandingFx_SpawnLongLived_NotThreeSecondDestroyed()
        {
            string src = StripComments(ReadSource("src", "FaderEntranceFx.cs"));

            // 片 6.2：预兆接点随接点 A 一起删除（PlayPrespawn / SpawnThenDestroy 均不存在，反锁在上面的 EntryPointA_StaysDeleted）

            // 落地视效：两条都走长寿命（7s / 10s 自清），禁 SpawnVfx（3s 会拦腰砍断）
            string landing = ExtractMethodBody(src, "public static void PlayLandingFx(Vector3 pos)");
            Assert.Contains("SpawnLongLived(FaderEntranceFxRules.LandingHitFxPrefab, pos)", landing);
            Assert.Contains("SpawnLongLived(FaderEntranceFxRules.LandingRoarFxPrefab, pos)", landing);
            Assert.DoesNotContain("SpawnVfx", landing);

            // 长寿命内核：寿命交给 spawn 内核（prefab 自带 timeout / 缺失时 32s 兜底），自己不再挂销毁
            string kernel = ExtractMethodBody(src, "private static GameObject SpawnLongLived(");
            Assert.Contains("SpawnStaged(prefabName, pos, null, ", kernel);
            Assert.DoesNotContain("ScheduleDestroy", kernel);

            string prefabGate = ExtractMethodBody(src, "private static GameObject Prefab(string prefabName)");
            Assert.Contains("ZNetScene.instance.GetPrefab(prefabName)", prefabGate);
        }

        [Fact]
        public void Host_DelayedImpactSfx_IsATimerHost_NotACoroutine()
        {
            string src = StripComments(ReadSource("src", "FaderEntranceFx.cs"));

            string body = ExtractMethodBody(src, "public static void PlayImpactSfxDelayed(Vector3 pos, float delaySeconds)");
            Assert.Contains("AddComponent<DdDelayedImpactSfx>()", body);
            Assert.Contains("timer.FireAt = Time.time + delaySeconds;", body);

            // 到点做两件事：播一次冲击音 + 自毁；判定必须先于播放
            string tick = ExtractMethodBody(src, "private void Update()");
            int gate = tick.IndexOf("Time.time < FireAt", StringComparison.Ordinal);
            int play = tick.IndexOf("FaderEntranceFx.PlayImpactSfx(Position)", StringComparison.Ordinal);
            int destroy = tick.IndexOf("ZNetDestroyUtil.SafeDestroyZNetTree(gameObject)", StringComparison.Ordinal);
            Assert.True(gate > 0, "缺少到期判定");
            Assert.True(play > gate, "到点判定必须先于播放");
            Assert.True(destroy > play, "播完必须自毁（不留空 GameObject）；且走递归 ZDO 清理同一条道");

            // 范式单源：全仓 src/ 无 StartCoroutine，本文件不得开先例
            Assert.DoesNotContain("StartCoroutine", src);

            // 当帧版冲击音走同一条长寿命 spawn（冲击音 prefab 自带 9s TimedDestruction）
            string immediate = ExtractMethodBody(src, "public static void PlayImpactSfx(Vector3 pos)");
            Assert.Contains("SpawnLongLived(FaderEntranceFxRules.ImpactSfxPrefab, pos)", immediate);
        }

        // ============================================================================================
        // ④ 两个接点的接线锁
        // ============================================================================================

        [Fact]
        public void SkillSystem_TrueBody_HasNoEntryFxButKeepsGenericFxBeforeMorph()
        {
            // 片 6.2：接点 A 整段删除后，真身开启仍要有「通用特效 → 变身」这个顺序（别连环保留的一起删了）
            string src = StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = ExtractMethodBody(src, "public static bool TrueBody(SoulState soul, Player player)");

            int generic = body.IndexOf("SpawnVfx(\"fx_Adrenaline1\"", StringComparison.Ordinal);
            int morph = body.IndexOf("BeastMorph.ApplyTrueForm(", StringComparison.Ordinal);
            Assert.True(generic > 0, "真身通用特效不该被删（本片只删陨石降临那一套）");
            Assert.True(morph > generic, "通用特效仍在 ApplyTrueForm 之前");
            // 接点 A 的行为面零残留
            Assert.DoesNotContain("PlayMeteorSmash", body);
        }

        [Fact]
        public void MeteorDescent_BeginDescentSpawnsFireball_OnlyAfterTeleportLanded()
        {
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));

            // 施放帧只发传送：火球挪到下坠起点帧（片 6：与落地同帧，不再预先飞 7 秒）
            string begin = ExtractMethodBody(src, "public static bool TryBegin(");
            Assert.DoesNotContain("PlayMeteorSmash", begin);
            int teleport = begin.IndexOf("player.TeleportTo(landingPos", StringComparison.Ordinal);
            int controller = begin.IndexOf("AddComponent<DdMeteorDescentController>()", StringComparison.Ordinal);
            Assert.True(teleport > 0, "TryBegin 缺少远程传送入口锚点");
            Assert.True(controller > teleport, "传送必须在演出控制器创建之前（传送先行）");

            // 起演帧：火球时长取 Core 单源（片 6.2 起为无参属性 MeteorDescentLandSeconds）
            string descent = ExtractMethodBody(src, "private void BeginDescent()");
            Assert.Contains("float land = FaderEntranceFxRules.MeteorDescentLandSeconds;", descent);
            Assert.Contains("FaderEntranceFx.PlayMeteorSmash(_resolvedLanding, land)", descent);
            Assert.DoesNotContain("2.8f", src);
            Assert.DoesNotContain("25.014f", src);
            Assert.DoesNotContain("ResolveMeteorLandSeconds", descent);
        }

        [Fact]
        public void LandingExplosion_UsesLongLivedFx_AndHandsScreenShakeToTheFireball()
        {
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            string body = ExtractMethodBody(src, "private void PlayLandingExplosion()");

            // 长寿命 spawn（7s / 10s 自清）：替掉被 3s 砍断的 SpawnVfx
            Assert.Contains("FaderEntranceFx.PlayLandingFx(pos)", body);
            Assert.DoesNotContain("SkillSystem.SpawnVfx(", body);

            // A-3（片 5.1 修正）：落地帧不再自己播冲击音 —— 冲击音必须与**火球落地**同帧（见
            // MeteorDescent_FireballAndImpactSfxShareTheSameLandingMoment）；落地帧还补一条就是「先看见炸、晚 0.8s 才听见响」。
            Assert.DoesNotContain("PlayImpactSfx", body);

            // 双屏震裁决（尘 2026-12-03）：屏震交给火球根上自带的 CamShaker(2.0)，我们不再自己震一次
            Assert.DoesNotContain("ShakeScreen(", body);
            Assert.DoesNotContain("ShakeHeavy", body);

            // [规格同步 · 联机表现 C · Wave 1 #37] 冲击环已迁到 MeteorFireballSync.Ignite 单一放点
            // （本地/远端两端同走同一落地信号）—— 本地此处不得再放（否则本地看双环）；落地 AoE 仍在特效之后结算。
            Assert.DoesNotContain("DdNovaRing.Spawn(", body);
            string sync = StripComments(ReadSource("src", "MeteorFireballSync.cs"));
            string ignite = ExtractMethodBody(sync, "internal static void Ignite(GameObject fireball)");
            Assert.Contains("DdNovaRing.Spawn(fireball.transform.position,", ignite);
            Assert.Contains("MeteorDescentRules.LandingRingRadiusMeters, MeteorDescentRules.LandingRingSeconds);", ignite);
            int fx = body.IndexOf("FaderEntranceFx.PlayLandingFx(pos)", StringComparison.Ordinal);
            int payload = body.IndexOf("SkillDashSweep.ApplyDashPayloads(", StringComparison.Ordinal);
            Assert.True(fx >= 0 && payload > fx, "落地 AoE 必须在爆炸特效之后结算");
        }

        [Fact]
        public void MeteorDescent_FireballAndImpactSfxShareTheSameLandingMoment()
        {
            // A-3（片 5.1）：火球 Explosion 子物体**不含音频**（CAB 实证），没有任何别的地方补这一声。
            // 片 6：火球与玩家在下坠起点帧同时起算、用同一个 land 表达式 ⇒ 落地必然同帧（不再有 0.8s 等待门可错位）。
            // 不变式：只解析一次时长，两个发起调用都用它；任何一个改成字面量/别的函数立刻红。
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            string descent = ExtractMethodBody(src, "private void BeginDescent()");

            int land = descent.IndexOf("float land = FaderEntranceFxRules.MeteorDescentLandSeconds;", StringComparison.Ordinal);
            int fire = descent.IndexOf("FaderEntranceFx.PlayMeteorSmash(_resolvedLanding, land)", StringComparison.Ordinal);
            int boom = descent.IndexOf("FaderEntranceFx.PlayImpactSfxDelayed(_resolvedLanding, land)", StringComparison.Ordinal);
            Assert.True(land > 0, "时长必须只解析一次（单源）");
            Assert.True(fire > land, "火球必须用解析出来的 land");
            Assert.True(boom > fire, "冲击音必须紧跟在火球之后、用同一个 land 与同一个落点");
            Assert.True(boom - fire < 400, "两者必须相邻（中间插别的逻辑容易被后人搬走，「同帧」语义就散了）");

            // 落地帧同一句：不接受在这里再补一声
            string landing = ExtractMethodBody(src, "private void PlayLandingExplosion()");
            Assert.DoesNotContain("PlayImpactSfx", landing);
        }

        // ============================================================================================
        // ⑤ 片 6.1 修正单：火球网络面重做（落地时刻 ZDO 键 + 零子 ZDO + 两端手动引爆）
        // ============================================================================================

        [Fact]
        public void MeteorLandZdoKey_IsTheAgreedLiteral_SingleWriteAndRead()
        {
            // 换包边界（尘 2026-12-03 拍板）：新增 ZDO 键。键名按 GetStableHashCode 匹配 ⇒ 字面量单源，改一个字符两端就对不上。
            Assert.Equal("dd_meteor_land", FaderEntranceFxRules.MeteorLandZdoKey);
            Assert.Equal("sfx_fader_spawn_meteor_arrival", FaderEntranceFxRules.MeteorArrivalChildName);

            // 读写封装单点：全仓只有 MeteorFireballSync 里 Set/GetLong 各一次（施放端写、两端读）
            string sync = StripComments(ReadSource("src", "MeteorFireballSync.cs"));
            Assert.Equal(1, CountOccurrences(sync, "Set(FaderEntranceFxRules.MeteorLandZdoKey"));
            Assert.Equal(1, CountOccurrences(sync, "GetLong(FaderEntranceFxRules.MeteorLandZdoKey"));

            // 别处不许直接碰这个键（防「两处各写一份」）
            foreach (string file in new[] { "FaderEntranceFx.cs", "MeteorDescentRuntime.cs", "TraversalRuntime.cs" })
            {
                Assert.DoesNotContain("MeteorLandZdoKey", StripComments(ReadSource("src", file)));
            }
        }

        [Fact]
        public void Host_StripsNestedNetworkFace_BeforeActivation_AndPublishesTheDeadline()
        {
            string src = StripComments(ReadSource("src", "FaderEntranceFx.cs"));
            string body = ExtractMethodBody(src, "public static void PlayMeteorSmash(Vector3 pos, float landSeconds)");

            // 方案核心（S-1 零子 ZDO / S-2 同刻引爆）：激活前摘嵌套网络面，激活后写落地时刻
            Assert.Contains("MeteorFireballSync.StripNestedNetworkFace(staged)", body);
            Assert.Contains("MeteorFireballSync.PublishLandDeadline(go, landTicks)", body);
            int strip = body.IndexOf("MeteorFireballSync.StripNestedNetworkFace(staged)", StringComparison.Ordinal);
            int callbackEnd = body.IndexOf("}, 0f);", StringComparison.Ordinal);
            int publish = body.IndexOf("MeteorFireballSync.PublishLandDeadline(go, landTicks)", StringComparison.Ordinal);
            Assert.True(strip > 0, "必须在 beforeActivate 回调里摘嵌套网络面");
            Assert.True(callbackEnd > strip, "剥离必须在激活之前（同一份非激活窗口内）");
            Assert.True(publish > callbackEnd, "写键必须在激活之后（根 ZDO 这时才存在）");

            // 剥离本体：只留根 ZNetView + 摘 TimedDestruction + 接近音重定时
            string sync = StripComments(ReadSource("src", "MeteorFireballSync.cs"));
            string stripBody = ExtractMethodBody(sync, "internal static void StripNestedNetworkFace(GameObject root)");
            Assert.Contains("GetComponentsInChildren<ZNetView>(true)", stripBody);
            Assert.Contains("view.gameObject == root", stripBody);       // 根保留 = 唯一网络实体
            Assert.Contains("DestroyImmediate(view)", stripBody);
            Assert.Contains("DestroyImmediate(timers[i])", stripBody);
            Assert.Contains("RetimeArrivalSfx(", stripBody);

            // 远端克隆：ZNetView.Awake 拦住 ZDO 创建（不是「建完再清」）
            string patch = ExtractMethodBody(sync, "private static void Prefix(ZNetView __instance, out bool __state)");
            Assert.Contains("ZNetView.m_forceDisableInit = true", patch);
            Assert.Contains("IsNestedArrivalChild", patch);
            Assert.Contains("IsOurFireball(root)", patch);
        }

        [Fact]
        public void Host_RemoteIgnition_UsesServerClock_AndClampsShake()
        {
            string sync = StripComments(ReadSource("src", "MeteorFireballSync.cs"));

            // 引爆判据来自 Core（服务器时钟 ticks），续航靠「已飞 + 剩余」而不是资产时长
            string flight = ExtractMethodBody(sync, "private void Update()");
            Assert.Contains("FaderEntranceFxRules.ResolveFlightSeconds(_landTicks, now, -1f)", flight);
            Assert.Contains("_smash.m_timeToLand = remaining + _age;", flight);
            Assert.Contains("FaderEntranceFxRules.ShouldIgniteMeteor(_landTicks, now)", flight);
            Assert.Contains("MeteorFireballSync.Ignite(gameObject)", flight);

            // 引爆动作：点亮 Explosion + 屏震钳位（远端 prefab 原值 2.0 也必须钳）+ 撤掉 25.014s 的延迟震
            string ignite = ExtractMethodBody(sync, "internal static void Ignite(GameObject fireball)");
            Assert.Contains("smash.m_landingEffect.SetActive(true)", ignite);
            Assert.Contains("FaderEntranceFxRules.MeteorShakeStrengthCap", ignite);
            Assert.Contains("shaker.CancelInvoke(", ignite);
            Assert.Contains("shaker.Invoke(", ignite);

            // 挂载单点：只在 MeteorSmash.Start（Awake 太早——本地是同一帧稍后才写键）
            string startPatch = ExtractMethodBody(sync, "private static void Postfix(MeteorSmash __instance)");
            Assert.Contains("MeteorFireballSync.PrepareForLanding(__instance)", startPatch);
            Assert.Contains("MeteorFireballSync.IsOurFireball(view)", startPatch);

            // 服务器时钟不可用时绝不冒充（返回 0 ⇒ 不写键、不引爆）
            string now = ExtractMethodBody(sync, "internal static long ServerNowTicks()");
            Assert.Contains("ZNet.instance", now);
            Assert.Contains(": 0L", now);
        }

        [Fact]
        public void LandDeadline_Math_IsATruthTable()
        {
            const long tps = TimeSpan.TicksPerSecond;
            long now = 1000L * tps;

            Assert.Equal(now + (long)(7f * tps), FaderEntranceFxRules.ResolveLandDeadlineTicks(now, 7f));
            Assert.Equal(0L, FaderEntranceFxRules.ResolveLandDeadlineTicks(0L, 7f));   // 时钟不可用 ⇒ 不写键
            Assert.Equal(0L, FaderEntranceFxRules.ResolveLandDeadlineTicks(now, 0f));
            Assert.Equal(0L, FaderEntranceFxRules.ResolveLandDeadlineTicks(now, float.NaN));

            long land = now + 7 * tps;
            Assert.Equal(7f, FaderEntranceFxRules.ResolveFlightSeconds(land, now, -1f), 3);
            Assert.Equal(3f, FaderEntranceFxRules.ResolveFlightSeconds(land, now + 4 * tps, -1f), 3);
            // 已过点 ⇒ 立刻落地（不喂 ≤0 的 m_timeToLand）
            Assert.Equal(FaderEntranceFxRules.MeteorLandMinRemainingSeconds,
                FaderEntranceFxRules.ResolveFlightSeconds(land, land, -1f), 3);
            Assert.Equal(FaderEntranceFxRules.MeteorLandMinRemainingSeconds,
                FaderEntranceFxRules.ResolveFlightSeconds(land, land + tps, -1f), 3);
            // 键缺失 / 脏键（> 60s）⇒ 原样回落 fallback
            Assert.Equal(-1f, FaderEntranceFxRules.ResolveFlightSeconds(0L, now, -1f), 3);
            Assert.Equal(-1f, FaderEntranceFxRules.ResolveFlightSeconds(now + 300 * tps, now, -1f), 3);

            // 引爆判据（两端共用）：到点才炸；键/时钟缺失永不炸
            Assert.False(FaderEntranceFxRules.ShouldIgniteMeteor(land, land - 1));
            Assert.True(FaderEntranceFxRules.ShouldIgniteMeteor(land, land));
            Assert.True(FaderEntranceFxRules.ShouldIgniteMeteor(land, land + tps));
            Assert.False(FaderEntranceFxRules.ShouldIgniteMeteor(0L, land));
            Assert.False(FaderEntranceFxRules.ShouldIgniteMeteor(land, 0L));
        }

        // ============================================================================================
        // ⑥ 片 7：空中岩块 = 落地那颗石头（模型统一）＋落地收石
        // ============================================================================================

        [Fact]
        public void AirRockScale_IsATruthTable_AndNeverFeedsNanOrZeroIntoLocalScale()
        {
            // 原版石体裸网格 4.21×4.49×7.18m（CAB 实证 m_LocalAABB）：最长边归一到 1.6m ⇒ 缩放 ≈ 0.2228
            float scale = FaderEntranceFxRules.ResolveAirRockUniformScale(4.21f, 4.49f, 7.18f,
                FaderEntranceFxRules.MeteorAirRockLongestEdgeMeters);
            Assert.Equal(FaderEntranceFxRules.MeteorAirRockLongestEdgeMeters / 7.18f, scale, 4);

            // 最长边不一定是 z（取三轴 max，不赌轴）
            Assert.Equal(1f, FaderEntranceFxRules.ResolveAirRockUniformScale(4f, 2f, 2f, 4f), 4);
            Assert.Equal(1f, FaderEntranceFxRules.ResolveAirRockUniformScale(2f, 4f, 2f, 4f), 4);
            Assert.Equal(1f, FaderEntranceFxRules.ResolveAirRockUniformScale(2f, 2f, 4f, 4f), 4);

            // 退化一律返回 1（不缩放）：宁可留一颗看得见的大岩，也不把 0/NaN/Inf 喂进 localScale
            Assert.Equal(1f, FaderEntranceFxRules.ResolveAirRockUniformScale(0f, 0f, 0f, 1.6f));
            Assert.Equal(1f, FaderEntranceFxRules.ResolveAirRockUniformScale(0.005f, 0.005f, 0.005f, 1.6f));
            Assert.Equal(1f, FaderEntranceFxRules.ResolveAirRockUniformScale(float.NaN, 1f, 1f, 1.6f));
            Assert.Equal(1f, FaderEntranceFxRules.ResolveAirRockUniformScale(1f, float.PositiveInfinity, 1f, 1.6f));
            Assert.Equal(1f, FaderEntranceFxRules.ResolveAirRockUniformScale(1f, 1f, float.NegativeInfinity, 1.6f));
            Assert.Equal(1f, FaderEntranceFxRules.ResolveAirRockUniformScale(2f, 2f, 2f, 0f));
            Assert.Equal(1f, FaderEntranceFxRules.ResolveAirRockUniformScale(2f, 2f, 2f, float.NaN));
            Assert.True(FaderEntranceFxRules.MeteorAirRockDegenerateExtentMeters > 0f);
            Assert.True(FaderEntranceFxRules.MeteorAirRockLongestEdgeMeters > 0f);
        }

        [Fact]
        public void MeteorRockModel_ComesFromTheVanillaLandingStone_SingleSourced()
        {
            // 名单字面量单源在 Core（宿主禁写第二份字面量）：改一个字符两端/两处对不上时先红
            Assert.Equal("Meteor", FaderEntranceFxRules.MeteorRockChildName);
            Assert.Equal("projectile_meteor_fader", FaderEntranceFxRules.MeteorProjectilePrefab);
            // 片 7 复用的就是“落地那颗石头”所在的火球 prefab 的子物体（不是另一套资源）
            Assert.Equal("fx_fader_meteorsmash", FaderEntranceFxRules.MeteorSmashPrefab);
            Assert.InRange(FaderEntranceFxRules.MeteorAirRockLongestEdgeMeters, 0.5f, 3f);

            string host = StripComments(ReadSource("src", "FaderEntranceFx.cs"));
            Assert.DoesNotContain("\"Meteor\"", host);
            Assert.DoesNotContain("\"projectile_meteor_fader\"", host);
            Assert.DoesNotContain("\"fx_fader_meteorsmash\"", host);

            // 取模型只**读 prefab 资产**：不得 Instantiate（不复制资源/不建实例）、不得碰网络面
            string body = ExtractMethodBody(host, "internal static bool TryGetMeteorRockModel(out Mesh mesh, out Material material)");
            Assert.Contains("FaderEntranceFxRules.MeteorRockChildName", body);
            Assert.Contains("ParticleSystemRenderer", body);          // 落地石体 = mesh 粒子
            Assert.Contains("particleRenderer.mesh", body);
            Assert.Contains("particleRenderer.sharedMaterial", body);
            Assert.Contains("FaderEntranceFxRules.MeteorProjectilePrefab", body);  // 兜底：同一颗石体的低面数版
            Assert.Contains("GetComponentInChildren<MeshRenderer>(true)", body);
            Assert.Contains("stoneFilter.sharedMesh", body);
            Assert.DoesNotContain("Instantiate(", body);
            Assert.DoesNotContain("ZNetView", body);
            Assert.DoesNotContain("GetZDO", body);
            Assert.Contains("s_warnedRockModel", body);                // 取不到 ⇒ 告警一次（不静默）
            Assert.Contains("return false;", body);
        }

        [Fact]
        public void LandingStone_IsRetiredAtIgnite_BeforeTheContinuousShakeEarlyReturn()
        {
            // “落地不在地上留石头”：引爆动作里把石体收掉，且必须排在“连续屏震直接 return”之前（否则会被一并跳掉）
            string sync = StripComments(ReadSource("src", "MeteorFireballSync.cs"));
            string ignite = ExtractMethodBody(sync, "internal static void Ignite(GameObject fireball)");
            int explosion = ignite.IndexOf("smash.m_landingEffect.SetActive(true)", StringComparison.Ordinal);
            int retire = ignite.IndexOf("RetireMeteorRock(smash)", StringComparison.Ordinal);
            int shakeEarlyReturn = ignite.IndexOf("if (shaker == null || shaker.m_continous) return;", StringComparison.Ordinal);
            Assert.True(explosion > 0, "引爆动作缺少点亮 Explosion");
            Assert.True(retire > explosion, "收石必须在爆炸粒子起来之后（同帧遮住这一下消失）");
            Assert.True(shakeEarlyReturn > retire, "收石必须排在连续屏震早退之前");

            string retireBody = ExtractMethodBody(sync, "internal static void RetireMeteorRock(MeteorSmash smash)");
            Assert.Contains("smash.m_meteorObject", retireBody);
            Assert.Contains("rock.SetActive(false)", retireBody);
            // 纯本地视觉：不许动网络面 / 不许写 ZDO / 不许发 RPC
            Assert.DoesNotContain("ZNetView", retireBody);
            Assert.DoesNotContain("GetZDO", retireBody);
            Assert.DoesNotContain("RPC_", retireBody);

            // 收石全文件唯一一处（定义 1 + 调用 1）：同语义不许另写一份
            Assert.Equal(2, CountOccurrences(sync, "RetireMeteorRock("));

            // 只收“带落地时刻键”的火球：挂点仍是唯一的 MeteorSmash.Start 补丁（原版祭坛火球零改动）
            string startPatch = ExtractMethodBody(sync, "private static void Postfix(MeteorSmash __instance)");
            Assert.Contains("MeteorFireballSync.IsOurFireball(view)", startPatch);
        }

        // ---------------- 源码读取助手（全仓单源 SourceLockKit） ----------------

        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        /// <summary>数子串出现次数（锁「全文件只允许一处 Instantiate / 一处 DestroyImmediate」这类计数不变式）。</summary>
        private static int CountOccurrences(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int count = 0;
            int at = text.IndexOf(needle, StringComparison.Ordinal);
            while (at >= 0)
            {
                count++;
                at = text.IndexOf(needle, at + needle.Length, StringComparison.Ordinal);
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
