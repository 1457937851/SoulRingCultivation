using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 伤害范围可视化波次 · G6b 片 xUnit：DdBossObstacle 三套视觉从「自拼几何」换成「原版资产克隆」。
    ///
    /// <para><b>本类锁什么、不锁什么（诚实声明）</b>：测试工程只引 Core（tests/DouluoDalu.Tests.csproj 无 UnityEngine 引用），
    /// 所以运行时事实（真的克隆出几根 IceSpike02、点光在不在、材质是不是独立实例、观感对不对）**离线断言不了**，
    /// 由 G6b 端内目检 + 视觉终把关签字兜底。本类锁的是四件能离线钉死的事：
    /// ① <b>行为零改动面</b>：碰撞盒赋值行、ZDO 键集合、视觉根名逐字未动（diff 面锁）；
    /// ② <b>换皮存在性</b>：三个构建器正常路径消费原版克隆入口，回落只活在 <c>*Fallback</c> 分支里；
    /// ③ <b>材质归属</b>：冰/根走独立实例并按「谁 new 谁销毁」登记，岩走原版共享资产且绝不盲扫；
    /// ④ <b>确定性与布局</b>：换皮只由 (visual, size) 与资产几何决定（零随机/零时间/零群系），
    ///    子树内部相对 TRS 一个都不写（唯一写根变换的地方只有 <c>ApplyFit</c>）。
    /// </para>
    /// </summary>
    public sealed class BossObstacleReskinTests
    {
        // ============================================================================================
        // 1. 行为零改动面（壳/碰撞/ZDO/视觉根名）
        // ============================================================================================

        [Fact]
        public void ObstacleShell_ColliderAssignment_IsByteIdentical()
        {
            string file = Source("src/BossObstacleRuntime.cs");

            // 碰撞盒赋值段：本片**一个字符都没动**（改它就是行为改动，必须另走拍板）
            Assert.Contains("box.center = new Vector3(0f, 1.0f * s, 0f);", file);
            Assert.Contains("box.size = new Vector3(1.1f * s, 2.0f * s, 1.1f * s);", file);
            Assert.Equal(1, Count(file, "box.center = new Vector3(0f, 1.0f * s, 0f);"));
            Assert.Equal(1, Count(file, "box.size = new Vector3(1.1f * s, 2.0f * s, 1.1f * s);"));

            // 视觉盒常量必须与上面两行逐字对齐（视觉填满碰撞盒 = 所见即所伤；任一侧改动另一侧必红）
            Assert.Contains(
                "new Vector3(0f, " + Fmt1(StructureVisualFitRules.ObstacleColliderCenterYMeters) + "f * s, 0f)",
                file);
            Assert.Contains(
                "new Vector3(" + Fmt1(StructureVisualFitRules.ObstacleColliderWidthMeters) + "f * s, "
                + Fmt1(StructureVisualFitRules.ObstacleColliderHeightMeters) + "f * s, "
                + Fmt1(StructureVisualFitRules.ObstacleColliderWidthMeters) + "f * s)",
                file);
        }

        [Fact]
        public void ObstacleShell_ZdoKeySet_Unchanged_AndReskinFilesTouchNoZdo()
        {
            string file = Source("src/BossObstacleRuntime.cs");

            // 只有 SpawnObstacleObject 里这 6 次写入（health + 5 个 dd_obstacle_* 键）；换皮不得新增任何键
            Assert.Equal(6, Count(file, "zdo.Set("));
            foreach (string literal in new[]
            {
                "zdo.Set(\"health\", (float)hp);",
                "zdo.Set(ZdoHpKey, (float)hp);",
                "zdo.Set(ZdoTtlKey, ttl);",
                "zdo.Set(ZdoExpireNetKey, SoulRing.NetNow() + ttl);",
                "zdo.Set(ZdoVisualKey, (int)visual);",
                "zdo.Set(ZdoSizeKey, size);"
            })
            {
                Assert.Contains(literal, file);
            }

            // 键名常量值一字未动（远端 Start 重建链读的就是这五个）
            Assert.Contains("public const string ZdoVisualKey = \"dd_obstacle_visual\";", file);
            Assert.Contains("public const string ZdoSizeKey = \"dd_obstacle_size\";", file);
            Assert.Contains("public const string ZdoTtlKey = \"dd_obstacle_ttl\";", file);
            Assert.Contains("public const string ZdoExpireNetKey = \"dd_obstacle_expire_net\";", file);
            Assert.Contains("public const string ZdoHpKey = \"dd_obstacle_hp\";", file);

            // 新的换皮文件零 ZDO / 零 cfg / 零 RPC（纯本地视觉，不建任何联网面）
            foreach (string path in new[] { "src/VanillaStructureClone.cs", "src/Core/StructureCloneRules.cs" })
            {
                string code = Code(path);
                Assert.DoesNotContain("zdo.Set", code);
                Assert.DoesNotContain("GetZDO", code);
                Assert.DoesNotContain("Config.Bind", code);
                Assert.DoesNotContain("ConfigEntry", code);
                Assert.DoesNotContain("RPC_", code);
            }
        }

        [Fact]
        public void ObstacleVisualRootName_IsPreserved_ForIdempotentRebuild()
        {
            string file = Source("src/BossObstacleRuntime.cs");
            Assert.Contains("go.transform.Find(\"dd_obstacle_visual\")", file);
            Assert.Contains("new GameObject(\"dd_obstacle_visual\")", file);
            Assert.Equal(1, Count(file, "new GameObject(\"dd_obstacle_visual\")"));
        }

        // ============================================================================================
        // 2. 换皮存在性：正常路径走原版克隆，自拼几何只活在回落分支
        // ============================================================================================

        [Fact]
        public void ThreeBuilders_NormalPath_ConsumeVanillaReskin()
        {
            string file = Source("src/BossObstacleRuntime.cs");

            Assert.Contains("VanillaStructureVisual.TryBuild(parent, layer, BossObstacleVisual.Ice, s, VisualTintColor(BossObstacleVisual.Ice))",
                Body(file, "private static void BuildIceVisual(Transform parent, int layer, float s)"));
            Assert.Contains("VanillaStructureVisual.TryBuild(parent, layer, BossObstacleVisual.Root, s, VisualTintColor(BossObstacleVisual.Root))",
                Body(file, "private static void BuildRootVisual(Transform parent, int layer, float s)"));
            Assert.Contains("VanillaStructureVisual.TryBuild(parent, layer, BossObstacleVisual.Rock, s, VisualTintColor(BossObstacleVisual.Rock))",
                Body(file, "private static void BuildRockVisual(Transform parent, int layer, float s)"));

            // 染色源保留（规格书 §5-G6 施工面 2：VisualTintColor/VisualDisplayName 是染色源，不随换皮删掉）
            Assert.Contains("private static Color VisualTintColor(BossObstacleVisual visual)", file);
            Assert.Contains("private static string VisualDisplayName(BossObstacleVisual visual)", file);
            Assert.Contains("case BossObstacleVisual.Ice: return \"冰柱\";", file);

            // 取件走三级回落单源（VanillaAssetLookup.Resolve），不走只会漏「已加载但未注册」资产的单级 GetPrefab
            string reskin = Code("src/VanillaStructureClone.cs");
            Assert.Contains("VanillaAssetLookup.Resolve(prefabName)", reskin);
            Assert.Contains("VanillaAssetLookup.Resolve(candidates[i])", reskin);
            Assert.DoesNotContain("ZNetScene", reskin);
            Assert.DoesNotContain("m_prefabs", reskin);
        }

        [Fact]
        public void ThreeBuilders_NormalPath_NeverCreatePrimitives()
        {
            string file = Source("src/BossObstacleRuntime.cs");

            foreach (string signature in new[]
            {
                "private static void BuildIceVisual(Transform parent, int layer, float s)",
                "private static void BuildRootVisual(Transform parent, int layer, float s)",
                "private static void BuildRockVisual(Transform parent, int layer, float s)"
            })
            {
                string body = Body(file, signature);
                Assert.DoesNotContain("CreatePrimitive", body);
                Assert.DoesNotContain("CreatePrimitiveNoCollider", body);
                Assert.DoesNotContain("ProcAssets.GetMaterial", body);
                Assert.DoesNotContain("ProcAssets.GetGlowMaterial", body);
            }

            // 新换皮文件本身零自拼几何（它没有回落分支：回落责任在调用方）
            Assert.DoesNotContain("CreatePrimitive", Code("src/VanillaStructureClone.cs"));
        }

        [Fact]
        public void FallbackBranches_KeepProceduralVisual_WithWarnLatch()
        {
            string file = Source("src/BossObstacleRuntime.cs");

            // 三个构建器都把「告警一次 → 旧程序化外观」写成显式回落分支（禁令的唯一豁免边，不许静默）
            string ice = Body(file, "private static void BuildIceVisual(Transform parent, int layer, float s)");
            string root = Body(file, "private static void BuildRootVisual(Transform parent, int layer, float s)");
            string rock = Body(file, "private static void BuildRockVisual(Transform parent, int layer, float s)");
            Assert.Contains("WarnReskinFallbackOnce(BossObstacleVisual.Ice);", ice);
            Assert.Contains("BuildIceVisualFallback(parent, layer, s);", ice);
            Assert.Contains("WarnReskinFallbackOnce(BossObstacleVisual.Root);", root);
            Assert.Contains("BuildRootVisualFallback(parent, layer, s);", root);
            Assert.Contains("WarnReskinFallbackOnce(BossObstacleVisual.Rock);", rock);
            Assert.Contains("BuildRockVisualFallback(parent, layer, s);", rock);

            // 回落分支里确实还是旧自拼几何（冰 4 件 / 根 4 件 / 岩 3 件）
            Assert.Equal(4, Count(Body(file, "private static void BuildIceVisualFallback(Transform parent, int layer, float s)"),
                "CreatePrimitiveNoCollider("));
            Assert.Equal(4, Count(Body(file, "private static void BuildRootVisualFallback(Transform parent, int layer, float s)"),
                "CreatePrimitiveNoCollider("));
            Assert.Equal(3, Count(Body(file, "private static void BuildRockVisualFallback(Transform parent, int layer, float s)"),
                "CreatePrimitiveNoCollider("));

            // 告警闩：先占槽再记日志（日志通道不可用那次不能把槽白吃掉）
            string latch = Body(file, "private static void WarnReskinFallbackOnce(BossObstacleVisual visual)");
            int logNull = latch.IndexOf("if (DouluoPlugin.Log == null) return;", StringComparison.Ordinal);
            int add = latch.IndexOf("s_reskinFallbackWarned.Add(key)", StringComparison.Ordinal);
            int log = latch.IndexOf("LogWarning(", StringComparison.Ordinal);
            Assert.True(logNull >= 0 && add > logNull && log > add,
                "闩顺序必须是：判 Log null → 占去重槽 → 才写日志（否则槽被吞、之后再也喊不出来）");
            Assert.Contains("private static readonly HashSet<string> s_reskinFallbackWarned", file);
        }

        [Fact]
        public void TryBuildCatch_LogsDirectly_AndWarnLatchKeepsOrder()
        {
            // G5 收口批 1：TryBuild 的 catch 从「转发 WarnOnce」改成「catch 内直呼 LogWarning」——
            // Gate b catch 双棘轮只认 catch 块内的日志调用，转发写法会被计成 silent（基线里本文件的 silent 额度已随之删除）。
            // 这里同时钉住「行为一字不差」的三条：去重 key、最终文案、告警闩顺序（先判 Log null 再占槽）。
            string code = Code("src/VanillaStructureClone.cs");
            string tryBuild = Body(code,
                "public static bool TryBuild(Transform parent, int layer, BossObstacleVisual visual, float s, Color tint)");
            Assert.Contains("string warnKey = \"build-\" + visual;", tryBuild);                    // 去重 key 一字不差
            Assert.Contains("if (TakeWarnSlot(warnKey))", tryBuild);
            Assert.Contains("DouluoPlugin.Log.LogWarning(\"[Obstacle] 原版 \" + visual", tryBuild);  // 日志就在 catch 块内
            Assert.DoesNotContain("WarnOnce(", tryBuild);                                            // 负向：禁再转发

            // 闩单源：TakeWarnSlot 只剩「判 Log null → 占去重槽」，WarnOnce 只剩「占得到槽 ⇒ 写日志」
            string latch = Body(code, "private static bool TakeWarnSlot(string key)");
            int logNull = latch.IndexOf("if (DouluoPlugin.Log == null) return false;", StringComparison.Ordinal);
            int add = latch.IndexOf("s_warned.Add(key)", StringComparison.Ordinal);
            Assert.True(logNull >= 0 && add > logNull,
                "闩顺序必须是：判 Log null → 占去重槽（日志通道不可用那次不能把槽白吃掉）");
            string warnOnce = Body(code, "private static void WarnOnce(string key, string message)");
            Assert.Contains("if (!TakeWarnSlot(key)) return;", warnOnce);
            Assert.Contains("DouluoPlugin.Log.LogWarning(\"[Obstacle] \" + message);", warnOnce);
        }

        // ============================================================================================
        // 2.5 prefab 根基元视觉剥离（端内回归 regC 缺陷：冰障碍底座洋红方块）
        // ============================================================================================

        /// <summary>
        /// regC 缺陷「冰障碍底座洋红方块」的回归锁。
        ///
        /// <para>
        /// 病根（与 G6a 骨墙同源）：Jotunn <c>PrefabManager.CreateEmptyPrefab</c> 用
        /// <c>GameObject.CreatePrimitive(PrimitiveType.Cube)</c> 造 prefab 根 ⇒ 根上带着一颗 1m Cube 的
        /// <c>MeshFilter</c>+<c>MeshRenderer</c>，材质是 Unity 内置 <c>Default-Material</c>（Unity 6 Valheim 下 = 纯洋红）。
        /// 换皮前它被自拼视觉（Cube 底座类）遮住大半，换成原版冰刺簇后裸露 ⇒ 端内看到「冰刺正确但底座洋红」。
        /// </para>
        /// <para>
        /// 锁四件事：① 调用点在 prefab 配置段（三套视觉共用同一个 prefab 根 ⇒ 一次剥离覆盖冰/根/岩）；
        /// ② 三个视觉构建器里不得再各自添加（防只给一种视觉补，另两种继续带洋红）；
        /// ③ 剥离体用**同步** <c>DestroyImmediate</c>（延迟 <c>Destroy</c> 会让同帧实例化的第一件仍带方块——G6a 实证）；
        /// ④ 不许动碰撞盒（BoxCollider 是壳，形状由 ApplyObstacleShape 按 s 覆写）。
        /// </para>
        /// </summary>
        [Fact]
        public void PrefabRootPrimitiveVisual_IsStrippedSynchronously_InPrefabConfigOnly()
        {
            string code = Code("src/BossObstacleRuntime.cs");

            // ① 调用点在 prefab 配置段，且在壳段之后（壳零改动，根基元剥离收尾——与 G6a 同序）
            string configure = Body(code, "private static void ConfigurePrefabComponents(GameObject root)");
            Assert.Equal(1, Count(configure, "StripRootPrimitiveVisual(root);"));
            int behaviourAt = configure.IndexOf("root.AddComponent<DdBossObstacleBehaviour>()", StringComparison.Ordinal);
            int stripCallAt = configure.IndexOf("StripRootPrimitiveVisual(root);", StringComparison.Ordinal);
            Assert.True(behaviourAt >= 0 && stripCallAt > behaviourAt,
                "剥离必须在壳段之后（ZNetView→BoxCollider→Destructible→Behaviour→根基元剥离）");

            // ② 视觉构建器里一律不得出现（三套共用一个 prefab 根，补在分支里就是漏剥）
            foreach (string signature in new[]
            {
                "private static void BuildIceVisual(Transform parent, int layer, float s)",
                "private static void BuildRootVisual(Transform parent, int layer, float s)",
                "private static void BuildRockVisual(Transform parent, int layer, float s)"
            })
            {
                Assert.DoesNotContain("StripRootPrimitiveVisual", Body(code, signature));
            }

            // ③ 剥离体：同步剥根 MeshFilter / MeshRenderer
            string strip = Body(code, "private static void StripRootPrimitiveVisual(GameObject root)");
            Assert.Contains("root.GetComponent<MeshFilter>()", strip);
            Assert.Contains("root.GetComponent<MeshRenderer>()", strip);
            Assert.Contains("DestroyImmediate(filter)", strip);
            Assert.Contains("DestroyImmediate(renderer)", strip);
            // 负向锁：禁延迟 Destroy（同帧实例化的第一件仍会带洋红方块）
            Assert.DoesNotContain(".Destroy(", strip);
            Assert.DoesNotContain("Object.Destroy(", strip);
            // 碰撞盒是壳，不许被顺手剥掉
            Assert.DoesNotContain("Collider", strip);

            // ④ 全文件只此一处调用 + 只此一份定义（防重复定义/多处调用漂移）
            Assert.Equal(1, Count(code, "StripRootPrimitiveVisual(root);"));
            Assert.Equal(1, Count(code, "private static void StripRootPrimitiveVisual(GameObject root)"));
        }

        // ============================================================================================
        // 3. 材质归属：冰/根独立实例且有人回收；岩共享资产且绝不盲扫
        // ============================================================================================

        [Fact]
        public void ClonedSubtree_InstancesTintedMaterials_AndRegistersOwnership()
        {
            string code = Code("src/VanillaStructureClone.cs");

            // 复用 SkillProjectiles 的材质单源（不在这里再抄一份 _Color/_EmissionColor 配方）
            Assert.Contains("SkillProjectiles.InstanceClonedMaterials(clone, tint)", code);
            Assert.DoesNotContain("new Material(", code);
            Assert.DoesNotContain("_EmissionColor", code);
            Assert.DoesNotContain("_Color", code);

            // 归属移交回收组件（谁 new 谁销毁）
            Assert.Contains("DdStructureVisualLifetime", code);
            Assert.Contains("lifetime.Track(owned);", code);

            // 回收组件只销毁登记在案的实例（绝不盲扫——盲扫会把陨石石体的共享材质删掉）
            string lifetime = Body(code, "void OnDestroy()");
            Assert.Contains("_ownedMaterials", lifetime);
            Assert.Contains("UnityEngine.Object.Destroy(owned[i]);", lifetime);
            Assert.DoesNotContain("GetComponentsInChildren", lifetime);
            Assert.DoesNotContain("DestroyClonedMaterials", lifetime);
        }

        /// <summary>
        /// 闸门打回条目②（探针 M5）：<b>移交后必须清引用</b>。
        ///
        /// <para>
        /// M5 实测：删掉 <c>owned = null;</c> 这一行，17 例全绿——而运行时后果是规格书明言的最坏情形：
        /// <c>finally</c> 见 <c>owned ≠ null</c> 就把**刚移交的材质连同克隆一起 Destroy**，可 <c>TryBuild</c> 已经返回 true
        /// ⇒ 调用方不会建回落 ⇒ **隐形障碍 + 无告警**（玩家被一道看不见的墙拦住）。
        /// </para>
        /// <para>
        /// 所以「Track 之后立刻清引用」是归属链的承重单行，必须同时钉：存在性、唯一性、顺序（Track → 清引用 → return true）、
        /// 以及两行之间不得夹提前返回。
        /// </para>
        /// </summary>
        [Fact]
        public void MaterialOwnershipHandover_ClearsReferenceAfterTrack()
        {
            string code = Code("src/VanillaStructureClone.cs");
            string body = Body(code, "private static bool TryBuildClonedSubtree(");

            const string track = "lifetime.Track(owned);";
            // 清引用是 try 内层语句（16 空格缩进）；不能写成裸 "owned = null;"——那个子串会先命中方法头的
            // 局部声明 "Material[] owned = null;"，把「声明」误当成「清理」（反向假绿口）
            const string declaration = "Material[] owned = null;";
            const string clear = "\n                owned = null;";
            Assert.Contains(declaration, body);
            Assert.Equal(1, Count(body, track));
            Assert.Equal(1, Count(body, clear));

            int trackAt = body.IndexOf(track, StringComparison.Ordinal);
            int clearAt = body.IndexOf(clear, StringComparison.Ordinal);
            Assert.True(trackAt >= 0, "归属移交调用必须存在（材质回收的唯一入口）");
            Assert.True(clearAt > trackAt, "Track 之后必须紧跟 owned = null（移交语义的承重单行，删了就是隐形障碍）");

            // 两行之间不得夹任何提前返回（否则后面的清引用永远不执行，finally 照旧销毁已移交的东西）
            string between = body.Substring(trackAt + track.Length, clearAt - trackAt - track.Length);
            Assert.DoesNotContain("return", between);

            // 成功返回必须发生在清引用之后（顺序反了同样等于没清）
            int returnTrueAt = body.IndexOf("return true;", StringComparison.Ordinal);
            Assert.True(returnTrueAt > clearAt, "return true 必须在清引用之后（否则 finally 会拆掉刚移交的克隆）");

            // finally 仍以 owned 判空回收；清引用正是让它成为空操作
            Assert.Equal(1, Count(body, "if (owned != null)"));
            int guardAt = body.IndexOf("if (owned != null)", StringComparison.Ordinal);
            int finallyAt = body.IndexOf("finally", StringComparison.Ordinal);
            Assert.True(finallyAt > clearAt && guardAt > finallyAt,
                "回收守卫必须在 finally 里、且在清引用之后（守卫读的就是被清掉的那个引用）");
        }

        /// <summary>
        /// 闸门观察项 N-2（可选窄锁）：「Track 是**赋值**不是追加」⇒ 同一视觉根被登记第二次时，首批实例会静默泄漏。
        /// 现网不变量（G6a 协同改锁后）：引用面收敛为 **2 个允许文件**（BoneWallRuntime.cs + VanillaStructureClone.cs），
        /// 各恰一处 <c>.Track(</c> 调用点（2 个视觉根 = 2 处登记）；计数先经 StripComments 剔注释，零盲扫。
        /// 多一个文件/多一处登记都要在这里显式过账——赋值语义下多一次 Track 就泄漏一批；要改追加语义须先改实现再改锁。
        /// </summary>
        [Fact]
        public void MaterialOwnership_IsRegisteredExactlyOnce_PerVisualRoot()
        {
            string srcRoot = Path.Combine(RepoRoot(), "src");
            var referencingFiles = new List<string>();
            int trackCallSites = 0;
            foreach (string path in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string text = SourceLockKit.StripComments(File.ReadAllText(path).Replace("\r\n", "\n"));
                if (!text.Contains("DdStructureVisualLifetime")) continue;
                referencingFiles.Add(Path.GetFileName(path));
                trackCallSites += Count(text, ".Track(");
            }

            // 引用面收敛（G6a 协同改锁 2026-12-04：骨墙实例视觉复用同一归属组件，故多一个允许文件）：
            // 语义仍是「每个视觉根恰好一处 .Track(...)、全程零盲扫」；多一个文件/多一处登记都要在这里显式过账。
            referencingFiles.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "BoneWallRuntime.cs", "VanillaStructureClone.cs" }, referencingFiles.ToArray());
            Assert.Equal(2, trackCallSites);   // 2 个视觉根 = 2 处登记（赋值语义下多一次就泄漏一批）

            // 每个引用文件各自恰好一处（防「一个文件里登记两次」）
            foreach (string name in referencingFiles)
            {
                string text = SourceLockKit.StripComments(File.ReadAllText(Path.Combine(srcRoot, name)));
                Assert.Equal(1, Count(text, ".Track("));
            }

            string component = Body(Code("src/VanillaStructureClone.cs"), "public void Track(Material[] owned)");
            Assert.Contains("_ownedMaterials = owned;", component);
        }

        [Fact]
        public void RockPath_UsesSharedVanillaAsset_AndNeverDestroysSharedMaterials()
        {
            string code = Code("src/VanillaStructureClone.cs");
            string rock = Body(code, "private static bool TryBuildMeteorRock(Transform parent, int layer, float s)");

            // 单网格共享资产（MeteorDescentRuntime 先例：只读 prefab 资产，零 Instantiate、零新材质）
            Assert.Contains("FaderEntranceFx.TryGetMeteorRockModel(out mesh, out material)", rock);
            Assert.Contains("filter.sharedMesh = mesh;", rock);
            Assert.Contains("renderer.sharedMaterial = material;", rock);
            Assert.DoesNotContain("Instantiate(", rock);
            Assert.DoesNotContain("InstanceClonedMaterials", rock);
            Assert.DoesNotContain("DestroyClonedMaterials", rock);
            // 拿到网格就走同一个拟合落位口径（视觉填满碰撞盒）
            Assert.Contains("StructureVisualFitRules.Resolve(", rock);
            Assert.Contains("ApplyFit(go.transform, fit);", rock);
        }

        [Fact]
        public void MaterialEntryPoint_IsThin_AndDelegatesToSingleRecipe()
        {
            string file = Source("src/SkillProjectiles.cs");

            Assert.Equal(1, Count(file, "public static Material[] InstanceClonedMaterials(GameObject root, Color color)"));
            string wrapper = Body(file, "public static Material[] InstanceClonedMaterials(GameObject root, Color color)");
            Assert.Contains("InstanceRendererMaterials(root, color);", wrapper);   // 唯一材质克隆口径
            Assert.DoesNotContain("new Material(", wrapper);
            Assert.DoesNotContain("CloneTintedMaterial(", wrapper);
            // 本入口只读渲染器材质做引用对比，绝不自己写共享材质（写入面单源在 InstanceRendererMaterials）
            Assert.DoesNotContain("sharedMaterial = ", wrapper);
            Assert.DoesNotContain("sharedMaterials = ", wrapper);

            // 单源仍是一份（既有锁的反锁：本片不得顺手复制染色配方）
            Assert.Equal(1, Count(file, "private static Material CloneTintedMaterial(Material baseMat, Color color)"));
            Assert.Equal(1, Count(file, "private static void InstanceRendererMaterials(GameObject go, Color color)"));

            // 返回「本次 new 出来的实例」：调用前后逐渲染器引用对比，绝不把原版共享材质算成自己的
            Assert.Contains("ReferenceEquals(prev[m], mat)", wrapper);
        }

        /// <summary>
        /// 闸门打回条目①（探针 M4）：<b>归属快照必须读「换材质之前」的基线</b>。
        ///
        /// <para>
        /// M4 实测：把 <c>Material[] prev = before[i];</c> 改成自比较（读换完之后的现值），17 例全绿——
        /// 而运行时后果是 before 快照失效 ⇒ 每个槽都「相等」⇒ <c>owned</c> 恒空 ⇒ <c>owned.Length == 0</c> 分支 ⇒
        /// **换皮恒回落程序化**（功能静默死亡，只靠一次告警兜底）。
        /// </para>
        /// <para>
        /// 因此三件事缺一不可：① 快照数组按渲染器数预分配并一次性取齐；② 快照循环**先于**
        /// <c>InstanceRendererMaterials</c> 的换材质调用；③ 引用对比只许读快照 <c>before[i]</c>，禁读现值。
        /// </para>
        /// </summary>
        [Fact]
        public void MaterialOwnershipSnapshot_ReadsBaselineBeforeSwapping()
        {
            string wrapper = Body(Source("src/SkillProjectiles.cs"),
                "public static Material[] InstanceClonedMaterials(GameObject root, Color color)");

            const string snapshot = "before[i] = renderers[i] != null ? renderers[i].sharedMaterials : null;";
            const string swap = "InstanceRendererMaterials(root, color);";
            const string read = "Material[] prev = before[i];";

            Assert.Contains("var before = new Material[renderers.Length][];", wrapper);
            Assert.Equal(1, Count(wrapper, snapshot));
            Assert.Equal(1, Count(wrapper, read));

            // 自比较是这条链最阴的退化：代码照旧跑、ReferenceEquals 照旧在，只是永远判「相等」
            Assert.DoesNotContain("Material[] prev = r.sharedMaterials", wrapper);
            Assert.DoesNotContain("Material[] prev = after", wrapper);

            int snapshotAt = wrapper.IndexOf(snapshot, StringComparison.Ordinal);
            int swapAt = wrapper.IndexOf(swap, StringComparison.Ordinal);
            int readAt = wrapper.IndexOf(read, StringComparison.Ordinal);
            Assert.True(snapshotAt >= 0 && swapAt > snapshotAt && readAt > swapAt,
                "顺序必须是：取 before 快照 → 换材质 → 读 before[i] 做引用对比（顺序错 = 归属判定失真）");
        }

        // ============================================================================================
        // 4. 确定性 + 布局（子树相对 TRS 保持）
        // ============================================================================================

        [Fact]
        public void Reskin_IsDeterministic_NoRandomNoTimeNoBiome()
        {
            string code = Code("src/VanillaStructureClone.cs");
            foreach (string banned in new[] { "Random", "Time.", "DateTime", "ZoneSystem", "Biome", "WorldSeed" })
            {
                Assert.DoesNotContain(banned, code);
            }

            // 候选件按固定顺序取第一个命中的（顺序本身是确定性契约）
            Assert.Equal(new[] { "HugeRoot1", "HoleRock_rootWall1" },
                new List<string>(StructureCloneRules.RootSubtreePrefabCandidates).ToArray());

            string core = Code("src/Core/StructureCloneRules.cs");
            Assert.DoesNotContain("Random", core);
        }

        [Fact]
        public void CloneRoute_InstantiatesWholeSubtree_AndOnlyRootTransformIsWritten()
        {
            string code = Code("src/VanillaStructureClone.cs");

            // 非激活 staging → Instantiate 整节点 → 剥离 → 激活（顺序即安全前提：Awake 必须在剥离之后）
            int deactivate = code.IndexOf("staging.SetActive(false)", StringComparison.Ordinal);
            int instantiate = code.IndexOf("Instantiate(prefab, staging.transform)", StringComparison.Ordinal);
            int strip = code.IndexOf("StripStructureComponents(clone);", StringComparison.Ordinal);
            int activate = code.IndexOf("clone.transform.SetParent(parent, false);", StringComparison.Ordinal);
            Assert.True(deactivate >= 0 && instantiate > deactivate, "必须先挂起 staging 再 Instantiate（否则 ZNetView.Awake 先跑）");
            Assert.True(strip > instantiate, "剥离必须在实例化之后");
            Assert.True(activate > strip, "脱离 staging = 激活，必须在剥离之后");

            // 整节点路线：不走会拍平的逐网格克隆，也不遍历子树改 TRS
            Assert.DoesNotContain("CloneRenderers(", code);
            Assert.DoesNotContain("GetComponentsInChildren<Transform>", code);

            // 唯一写根变换的地方（子树内部相对 TRS 一个都不写）
            Assert.Equal(1, Count(code, ".localPosition = "));
            Assert.Equal(1, Count(code, ".localRotation = "));
            Assert.Equal(1, Count(code, ".localScale = "));
            string apply = Body(code, "private static void ApplyFit(Transform t, StructureVisualFit fit)");
            Assert.Contains("t.localPosition = new Vector3(fit.Offset.X, fit.Offset.Y, fit.Offset.Z);", apply);
            Assert.Contains("t.localScale = new Vector3(fit.Scale.X, fit.Scale.Y, fit.Scale.Z);", apply);
            Assert.Contains("t.localRotation = Quaternion.identity;", apply);

            // SetParent 必须保局部（worldPositionStays=true 会反算并打乱局部 TRS）
            Assert.Contains("clone.transform.SetParent(parent, false);", code);
            Assert.Contains("go.transform.SetParent(parent, false);", code);
            Assert.DoesNotContain("SetParent(parent, true)", code);
        }

        [Fact]
        public void StripList_IsNewCoreList_AndNeverPollutesFxList()
        {
            // 新表：建筑/世界道具 10 条按名字剥（Collider/Rigidbody 由运行时按基类剥，不列名字）
            foreach (string name in new[]
            {
                "Piece", "WearNTear", "ZNetView", "ZSyncTransform", "TimedDestruction", "CamShaker",
                "Destructible", "ZSFX", "FootStep", "StaticPhysics"
            })
            {
                Assert.True(StructureCloneRules.IsCloneStripName(name), name + " 必须在新剥离名单里");
            }
            Assert.Equal(10, StructureCloneRules.CloneStrippedComponentNames.Count);
            Assert.False(StructureCloneRules.IsCloneStripName("Projectile"));
            Assert.False(StructureCloneRules.IsCloneStripName(""));

            // fx 名单一格未动（四条），且建筑侧独有的名字没有渗进去（两张语义不同的表不合并）
            Assert.Equal(4, DragonBreathFxRules.CloneStrippedComponentNames.Count);
            foreach (string name in new[] { "Piece", "WearNTear", "Destructible", "ZSFX", "FootStep", "StaticPhysics" })
            {
                Assert.False(DragonBreathFxRules.ShouldStripComponent(name), name + " 不许进 fx 剥离名单");
                Assert.True(StructureCloneRules.IsCloneStripName(name), name + " 应在新剥离名单里");
            }
            foreach (string name in new[] { "ZNetView", "ZSyncTransform", "TimedDestruction", "CamShaker" })
            {
                Assert.True(DragonBreathFxRules.ShouldStripComponent(name));
                Assert.True(StructureCloneRules.IsCloneStripName(name));
            }
        }

        [Fact]
        public void StripList_RuntimeStripsPhysicsByBaseType_AndMutesResidualAudio()
        {
            string code = Code("src/VanillaStructureClone.cs");
            string strip = Body(code, "private static void StripStructureComponents(GameObject clone)");

            Assert.Contains("StructureCloneRules.IsCloneStripName(c.GetType().Name)", strip);
            Assert.Contains("UnityEngine.Object.DestroyImmediate(c);", strip);
            // 物理组件走基类判定（覆盖 Box/Sphere/Mesh/Capsule 全部子类）
            Assert.Contains("GetComponentsInChildren<Collider>(true)", strip);
            Assert.Contains("GetComponentsInChildren<Rigidbody>(true)", strip);
            Assert.Contains("UnityEngine.Object.DestroyImmediate(colliders[i]);", strip);
            Assert.Contains("UnityEngine.Object.DestroyImmediate(bodies[i]);", strip);
            // 残余 AudioSource 静音（不走 ZSFX 的 prefab 兜底）
            Assert.Contains(".mute = true;", strip);
        }

        // ============================================================================================
        // 5. 拟合数学（纯 Core：填满碰撞盒 / 拉伸上限 / 底边贴地 / 退化显式无效）
        // ============================================================================================

        [Fact]
        public void FitRules_FillBoxProportionally_AndCenterHorizontally()
        {
            StructureVisualFit fit = StructureVisualFitRules.Resolve(
                new DdVec3(1f, 2f, 1f), new DdVec3(0f, 1f, 0f), new DdVec3(1.1f, 2f, 1.1f));

            Assert.True(fit.IsValid);
            Assert.Equal(1.1f, fit.Scale.X, 3);
            Assert.Equal(1.0f, fit.Scale.Y, 3);
            Assert.Equal(1.1f, fit.Scale.Z, 3);
            Assert.Equal(0f, fit.Offset.X, 3);
            Assert.Equal(0f, fit.Offset.Y, 3);   // 底边已在 0
            Assert.Equal(0f, fit.Offset.Z, 3);
        }

        [Fact]
        public void FitRules_BottomAlignsAndCapsAxisStretch()
        {
            // 偏移中心 + 薄片件：最扁轴（0.1m）决定 kMin，其余轴最多放大到 2× ⇒ 不被吹成柱子
            StructureVisualFit fit = StructureVisualFitRules.Resolve(
                new DdVec3(0.1f, 4f, 4f), new DdVec3(0f, 2f, 0f), new DdVec3(1.1f, 2f, 1.1f));

            Assert.True(fit.IsValid);
            Assert.Equal(0.55f, fit.Scale.X, 3);   // 11 → 封顶 0.275×2
            Assert.Equal(0.5f, fit.Scale.Y, 3);
            Assert.Equal(0.275f, fit.Scale.Z, 3);

            // 非零中心：水平对齐轴心 + 底边贴 y=0
            StructureVisualFit offsetFit = StructureVisualFitRules.Resolve(
                new DdVec3(2f, 1f, 2f), new DdVec3(0.5f, 3f, -0.5f), new DdVec3(1.1f, 2f, 1.1f));
            Assert.True(offsetFit.IsValid);
            Assert.Equal(-0.275f, offsetFit.Offset.X, 3);
            Assert.Equal(0.275f, offsetFit.Offset.Z, 3);
            // 缩放后底边 = (center - size/2) × sy + offsetY 必须为 0
            float bottom = (3f - 1f * 0.5f) * offsetFit.Scale.Y + offsetFit.Offset.Y;
            Assert.Equal(0f, bottom, 3);
        }

        [Fact]
        public void FitRules_RejectsDegenerate_AndCapsDirtySmallBounds()
        {
            // 退化（0/负/NaN）一律显式无效：绝不静默生成全 0 缩放的实体
            Assert.False(StructureVisualFitRules.Resolve(
                new DdVec3(0f, 2f, 2f), DdVec3.Zero, new DdVec3(1.1f, 2f, 1.1f)).IsValid);
            Assert.False(StructureVisualFitRules.Resolve(
                new DdVec3(-1f, 2f, 2f), DdVec3.Zero, new DdVec3(1.1f, 2f, 1.1f)).IsValid);
            Assert.False(StructureVisualFitRules.Resolve(
                new DdVec3(float.NaN, 2f, 2f), DdVec3.Zero, new DdVec3(1.1f, 2f, 1.1f)).IsValid);
            Assert.False(StructureVisualFitRules.Resolve(
                new DdVec3(1f, 2f, 1f), new DdVec3(float.PositiveInfinity, 1f, 0f), new DdVec3(1.1f, 2f, 1.1f)).IsValid);
            Assert.False(StructureVisualFitRules.Resolve(
                new DdVec3(1f, 2f, 1f), DdVec3.Zero, new DdVec3(0f, 2f, 1.1f)).IsValid);

            // 脏包围盒（厘米级装饰小件）：最小轴封顶 MaxUniformScale，形状类型不变
            StructureVisualFit dirty = StructureVisualFitRules.Resolve(
                new DdVec3(0.1f, 0.1f, 0.1f), DdVec3.Zero, new DdVec3(1.1f, 2f, 1.1f));
            Assert.True(dirty.IsValid);
            Assert.Equal(StructureVisualFitRules.MaxUniformScale, dirty.Scale.X, 3);
            Assert.Equal(StructureVisualFitRules.MaxUniformScale, dirty.Scale.Z, 3);
            Assert.True(dirty.Scale.Y > dirty.Scale.X, "原件的长轴比例必须保留（Y 相对 X 仍更大）");
        }

        // ============================================================================================
        // 6. 与既有链路的隔离面
        // ============================================================================================

        [Fact]
        public void Reskin_DoesNotTouchBossMechanicRulesOrEnum()
        {
            // 枚举三值语义不重命名、不新增（tests/BossObstacleRuntimeTests.cs 钉死 layout 与枚举对应）
            Assert.Equal(3, Enum.GetValues(typeof(BossObstacleVisual)).Length);
            Assert.Equal(BossObstacleVisual.Ice, (BossObstacleVisual)0);
            Assert.Equal(BossObstacleVisual.Root, (BossObstacleVisual)1);
            Assert.Equal(BossObstacleVisual.Rock, (BossObstacleVisual)2);

            // 布局表与钳制函数签名不变（行为规则零触碰）
            Assert.Equal(1.1f, BossMechanicRules.ClampObstacleSize(1.1f), 3);
            Assert.Equal(0.5f, BossMechanicRules.ClampObstacleSize(0.1f), 3);
            Assert.Equal(3.0f, BossMechanicRules.ClampObstacleSize(99f), 3);

            // 本片不改 data/ 任何 CSV（零数据面改动）
            string csv = File.ReadAllText(Path.Combine(RepoRoot(), "data", "active_skill_defs.csv"));
            Assert.DoesNotContain("dd_obstacle", csv);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static string Source(string relativePath)
        {
            string text = File.ReadAllText(Path.Combine(RepoRoot(), relativePath)).Replace("\r\n", "\n");
            return text;
        }

        /// <summary>取源码并剥注释（负向锁靶面：解释性中文注释里的关键词不该把断言弄假红）。</summary>
        private static string Code(string relativePath)
        {
            return SourceLockKit.StripComments(Source(relativePath));
        }

        private static string Body(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static int Count(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                at += needle.Length;
            }
        }

        private static string Fmt1(float value)
        {
            return value.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
