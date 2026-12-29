using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B 波 · V 片：**藤蔓墙皮肤**（复用骨墙运行时）的 xUnit 契约。
    ///
    /// 本片五件事（规格 <c>b-wave-spec.md</c> §6）：
    ///   ① 皮肤选择通道 = 数据里的旗标声明 <c>set_cooldown_or_flag{flag=dd_w17_vine_wall}</c>
    ///      （<see cref="BoneWallSkinRules.ResolveFromFlag"/> / <see cref="BoneWallSkinRules.HasVineWallFlag"/>）；
    ///   ② 皮肤编解码走实例 ZDO 非持久键 <c>dd_wall_skin</c>（<see cref="BoneWallSkinRules.ToZdoInt"/> /
    ///      <see cref="BoneWallSkinRules.FromZdoInt"/>，未知值回落骨）；
    ///   ③ **骨档逐字节旧结果**：<see cref="BoneWallSkinRules.BuildAssembly"/> 在 <see cref="BoneWallSkin.Bone"/>
    ///      时直接回旧表 <see cref="BoneWallVisualLayoutRules.BuildAssembly"/>（不是抄一份数字）；
    ///   ④ 藤档自有拼装表 + 两套染色（藤绿主体 / 花点缀，绿分量 &gt; 红分量）；
    ///   ⑤ 宿主三处接线（计划声明 → ZDO 写、ZDO 读 → 视觉）与「藤件白名单」源码锁。
    ///
    /// **诚实声明**（与 <c>BoneWallVanillaVisualTests</c> 同一条）：tests 只引用 Core，Unity 侧真实观感
    /// （藤件真实尺度、两面墙同屏是否互不串、远端是否一致）离线断言不了——本类锁**结构、单源与数据口径**，
    /// 尺寸/外观/双端一致由端内 spawn 目检 + 尘目检签字兜底。
    /// </summary>
    public sealed class BoneWallSkinRulesTests
    {
        // ============================================================================================
        // ① 皮肤选择通道（规格 §6.6 用例 1、2）
        // ============================================================================================

        [Fact]
        public void ResolveFromFlag_NoDeclaration_IsBone_DeclarationIsVine()
        {
            // M-V-1 变异的靶面：缺省皮肤一旦改成 Vine，本用例立刻红（骨墙 B10/B28 会凭空变绿）
            Assert.Equal(BoneWallSkin.Bone, BoneWallSkinRules.ResolveFromFlag(false));
            Assert.Equal(BoneWallSkin.Vine, BoneWallSkinRules.ResolveFromFlag(true));

            // 数值口径：骨 = 0（= ZDO 缺省值，老墙与 CSV 骨墙读不到键时天然是骨）
            Assert.Equal(0, (int)BoneWallSkin.Bone);
            Assert.Equal(1, (int)BoneWallSkin.Vine);
            Assert.Equal(0, BoneWallSkinRules.ToZdoInt(BoneWallSkin.Bone));
            Assert.Equal(1, BoneWallSkinRules.ToZdoInt(BoneWallSkin.Vine));
        }

        [Fact]
        public void HasVineWallFlag_ReadsTheCompiledDeclaration_NotAnyOtherKind()
        {
            // 端到端：定义（V3 参数）→ 计划 → 声明判定（运行时读的是编译后的载荷，不是回读 CSV/JSON）
            SkillPrimitivePlan vine = Compile(DefWithPayloads("dd_skin_decl_1",
                FlagPayload(BoneWallSkinRules.VineWallFlag, "7")));
            Assert.True(BoneWallSkinRules.HasVineWallFlag(vine.Payloads));
            Assert.Equal(BoneWallSkin.Vine,
                BoneWallSkinRules.ResolveFromFlag(BoneWallSkinRules.HasVineWallFlag(vine.Payloads)));

            // 7 秒同块落位：与 D 片载体同一条链（duration 走 HookDurationRules，钳制仍归 ClampLifetime）
            Assert.Equal(7f, HookDurationRules.Resolve(vine.Delivery.Duration, vine.Payloads,
                BoneWallRules.DefaultLifetimeSeconds, 0f, float.MaxValue), 3);
            Assert.Equal(7f, BoneWallRules.ClampLifetime(HookDurationRules.Resolve(vine.Delivery.Duration,
                vine.Payloads, BoneWallRules.DefaultLifetimeSeconds, 0f, float.MaxValue)), 3);

            // 别的 flag / 别的 kind 都不许误判（骨墙 B10/B28 的 CSV 定义零改动 ⇒ 必须读成骨）
            Assert.False(BoneWallSkinRules.HasVineWallFlag(
                Compile(DefWithPayloads("dd_skin_decl_2", FlagPayload("w15_ore_bonus", "12"))).Payloads));
            Assert.False(BoneWallSkinRules.HasVineWallFlag(
                Compile(DefWithPayloads("dd_skin_decl_3", DamagePayload())).Payloads));
            // 空表 / null 一律不声明（骨墙纯骨件定义的真实形态）
            Assert.False(BoneWallSkinRules.HasVineWallFlag(null));
            Assert.False(BoneWallSkinRules.HasVineWallFlag(new List<PayloadPlan>()));

            // 带空白的 flag 在**编译层**就被拒（不是运行时才 Trim 掉）⇒ 运行时看到的旗标永远是无空白标识符；
            // HasVineWallFlag 里的 Trim 是对「编辑器直构计划」的防御，不改变数据面的结论。
            SkillPrimitivePlan padded;
            string padError;
            Assert.False(SkillDefV3Migrator.TryCompile(
                DefWithPayloads("dd_skin_decl_5", FlagPayload(" " + BoneWallSkinRules.VineWallFlag + " ", "7")),
                out padded, out padError), "带空白的 flag 必须被编译链拒收（否则两条 Trim 口径就会分叉）");
            Assert.False(string.IsNullOrEmpty(padError));
        }

        [Fact]
        public void ShippedLibrary_W17A09a_DeclaresVineSkin_AndItsDurationCarrier()
        {
            // 数据面：内置库里**恰一条**声明藤蔓皮肤，且它是 W17_A09a（别处顺手抄这条旗标 = 红）
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            Assert.Equal(1562, defs.Count);   // 【S 系落库波 2026-12-07】1010 → 1082（+72 条 S 系 Boss 主动技）（+495 条 CSV 被动）→ 1082（+72 条 S 系 Boss 主动）

            int declaring = 0;
            string declaringId = null;
            foreach (SkillDefV3 candidate in defs)
            {
                // 被动没有施放面（无 payloads / 无计划），不能进编译扫描：本用例的扫描域 = 主动定义。
                if (candidate.Kind != SkillDefKind.Active) continue;
                SkillPrimitivePlan plan = Compile(candidate);
                if (!BoneWallSkinRules.HasVineWallFlag(plan.Payloads)) continue;
                declaring++;
                declaringId = candidate.SkillId;
            }
            Assert.Equal(1, declaring);
            Assert.Equal("W17_A09a", declaringId);

            SkillDefV3 def = FindDef(defs, "W17_A09a");
            Assert.Equal(SkillSpecialHandler.SpawnObstacle, def.SpecialHandler);

            // 死载荷已删：break_terrain{radius=2} 恒被 skipBreakTerrain 跳过（规格 §6.1 的现有缺陷）
            foreach (SkillDefPayloadV3 payload in def.Payloads)
            {
                Assert.NotEqual(SkillPayloadKind.BreakTerrain, payload.Kind);
            }

            // 载荷换形后：一条 set_cooldown_or_flag，flag + duration=7 都在
            Assert.Single(def.Payloads);
            SkillDefPayloadV3 only = def.Payloads[0];
            Assert.Equal(SkillPayloadKind.SetCooldownOrFlag, only.Kind);
            Assert.Equal(BoneWallSkinRules.VineWallFlag, only.Params["flag"]);
            Assert.Equal("7", only.Params["duration"]);

            // 编译后：皮肤 = 藤；寿命 7s 是**声明值**而不是兜底巧合
            SkillPrimitivePlan wallPlan = Compile(def);
            Assert.Equal(BoneWallSkin.Vine,
                BoneWallSkinRules.ResolveFromFlag(BoneWallSkinRules.HasVineWallFlag(wallPlan.Payloads)));
            Assert.Equal(7f, wallPlan.Payloads[0].Duration, 3);
            Assert.Equal(7f, BoneWallRules.ClampLifetime(HookDurationRules.Resolve(wallPlan.Delivery.Duration,
                wallPlan.Payloads, BoneWallRules.DefaultLifetimeSeconds, 0f, float.MaxValue)), 3);

            // 玩家可见文案不许漏内部旗标名（desc_auto=false 是这条的前提，见数据补丁的取舍）
            Assert.False(def.DescAuto, "自动描述会把内部旗标名写进 tooltip ⇒ 本条必须是手写描述");
            Assert.Contains("7 秒", def.DisplayDesc);
            Assert.Contains("12 米", def.DisplayDesc);
            Assert.DoesNotContain(BoneWallSkinRules.VineWallFlag, def.DisplayDesc);
            Assert.DoesNotContain("待 C9", def.DisplayDesc);
        }

        // ============================================================================================
        // ② 骨档逐字节旧结果（规格 §6.6 用例 3）
        // ============================================================================================

        [Fact]
        public void BuildAssembly_Bone_IsTheLegacyTable_PieceForPiece()
        {
            BoneWallVisualPiece[] legacy = BoneWallVisualLayoutRules.BuildAssembly();
            BoneWallVisualPiece[] bone = BoneWallSkinRules.BuildAssembly(BoneWallSkin.Bone);

            Assert.NotSame(legacy, bone);   // 每次新数组（端内热调不串味）
            Assert.Equal(legacy.Length, bone.Length);
            Assert.Equal(BoneWallVisualLayoutRules.PieceCount, bone.Length);
            for (int i = 0; i < legacy.Length; i++) AssertSamePiece(legacy[i], bone[i]);

            // 骨档的件白名单也没变口径（藤件进骨墙 = 红）
            foreach (BoneWallVisualPiece piece in bone)
            {
                Assert.True(BoneWallSkinRules.IsKnownPrefabFor(BoneWallSkin.Bone, piece.PrefabName));
                Assert.False(BoneWallSkinRules.IsKnownVinePrefab(piece.PrefabName),
                    "骨墙里混进了藤件：" + piece.PrefabName);
            }
        }

        // ============================================================================================
        // ③ 藤档拼装表（规格 §6.6 用例 4）
        // ============================================================================================

        [Fact]
        public void BuildAssembly_Vine_UsesOnlyVinePieces_AndCoversTheWall()
        {
            BoneWallVisualPiece[] pieces = BoneWallSkinRules.BuildAssembly(BoneWallSkin.Vine);

            // 件数走单源常量（两侧各写一份 = 断环根因）
            Assert.Equal(BoneWallSkinRules.VinePieceCount, pieces.Length);
            Assert.Equal(BoneWallSkinRules.VineFrontStrandCount + BoneWallSkinRules.VineBackStrandCount
                + BoneWallSkinRules.VineEdgeStrandCount + BoneWallSkinRules.VineBudCount, pieces.Length);

            int front = 0, buds = 0;
            foreach (BoneWallVisualPiece piece in pieces)
            {
                // 选材纪律：藤墙只用背书的两个藤件（骨件/石墙件/特效件一律不许混进来）
                Assert.True(BoneWallSkinRules.IsKnownVinePrefab(piece.PrefabName),
                    "非本片背书的件混进了藤墙拼装表：" + piece.PrefabName);
                Assert.False(BoneWallVisualLayoutRules.IsKnownBonePrefab(piece.PrefabName),
                    "藤墙里混进了骨件：" + piece.PrefabName);
                Assert.False(string.IsNullOrEmpty(piece.PrefabName));
                Assert.True(piece.TargetLongestMeters > 0f);

                // 所有件都竖直长轴：离线取不到藤件几何，靠「长轴归一 + 竖直」保证拼出来是藤帘不是篱笆
                Assert.Equal(BoneWallVisualAxisMode.Vertical, piece.AxisMode);

                if (piece.PrefabName == BoneWallSkinRules.PrefabVineGreen) front++;
                if (piece.SoulTint) buds++;
            }
            Assert.True(front > 0, "主藤件（VineGreen）一件都没有");
            Assert.Equal(BoneWallSkinRules.VineBudCount, buds);

            AssertInsideFootprint(pieces);
            AssertFrontStrandsAreDense(pieces);
            AssertVerticalCoverage(pieces);
        }

        [Fact]
        public void BuildAssembly_Vine_IsDeterministic_AndFreshPerCall()
        {
            BoneWallVisualPiece[] first = BoneWallSkinRules.BuildAssembly(BoneWallSkin.Vine);
            BoneWallVisualPiece[] second = BoneWallSkinRules.BuildAssembly(BoneWallSkin.Vine);
            Assert.NotSame(first, second);
            for (int i = 0; i < first.Length; i++) AssertSamePiece(first[i], second[i]);

            // 改拿到的表不影响下一次构建（与骨表同一条纪律）
            first[0] = new BoneWallVisualPiece("", 99f, 99f, 99f, BoneWallVisualAxisMode.Natural, 0f, 0f, 0f, 0f, false);
            BoneWallVisualPiece[] third = BoneWallSkinRules.BuildAssembly(BoneWallSkin.Vine);
            Assert.Equal(BoneWallSkinRules.PrefabVineGreen, third[0].PrefabName);
            Assert.True(BoneWallSkinRules.IsKnownVinePrefab(third[0].PrefabName));
        }

        [Fact]
        public void FootprintLock_BitesWhenAVineStrandLeavesTheBox()
        {
            // 「锁自称 ≠ 锁有效」：三条不变量各造一个坏表，断言助手必须真的抛
            BoneWallVisualPiece[] outside = BoneWallSkinRules.BuildAssembly(BoneWallSkin.Vine);
            outside[0] = With(outside[0], BoneWallVisualLayoutRules.WallHalfWidthMeters + 1f, outside[0].Y, outside[0].Z);
            Assert.ThrowsAny<Exception>(() => AssertInsideFootprint(outside));

            BoneWallVisualPiece[] buried = BoneWallSkinRules.BuildAssembly(BoneWallSkin.Vine);
            buried[1] = With(buried[1], buried[1].X, -0.5f, buried[1].Z);
            Assert.ThrowsAny<Exception>(() => AssertInsideFootprint(buried));

            BoneWallVisualPiece[] sparse = StripEveryOtherFrontStrand(BoneWallSkinRules.BuildAssembly(BoneWallSkin.Vine));
            Assert.ThrowsAny<Exception>(() => AssertFrontStrandsAreDense(sparse));

            BoneWallVisualPiece[] shorties = ShrinkAllStrands(BoneWallSkinRules.BuildAssembly(BoneWallSkin.Vine), 0.4f);
            Assert.ThrowsAny<Exception>(() => AssertVerticalCoverage(shorties));
        }

        // ============================================================================================
        // ④ 染色（规格 §6.6 用例 5、6）
        // ============================================================================================

        [Fact]
        public void TintOf_Vine_IsGreenDominant_BoneKeepsTheLegacyLiterals()
        {
            BoneWallTint vineBody = BoneWallSkinRules.TintOf(BoneWallSkin.Vine);
            Assert.True(vineBody.G > vineBody.R, "藤绿必须绿分量 > 红分量（否则墙会发黄/发红）");
            Assert.True(vineBody.G > vineBody.B);
            Assert.True(vineBody.IsSane());
            Assert.Equal("3F8F4A", vineBody.ToHexRgb());   // 规格 §6.3 给的藤绿

            BoneWallTint vineAccent = BoneWallSkinRules.AccentTintOf(BoneWallSkin.Vine);
            Assert.True(vineAccent.IsSane());
            Assert.Equal("C8E66A", vineAccent.ToHexRgb()); // 规格 §6.3 给的花点缀
            Assert.NotEqual(vineBody.ToHexRgb(), vineAccent.ToHexRgb());

            // 骨档两色与 V 片之前的两个常量**逐位相同**（0.90/0.86/0.74 与 0.65/0.45/0.95）
            BoneWallTint boneBody = BoneWallSkinRules.TintOf(BoneWallSkin.Bone);
            Assert.Equal(0.90f, boneBody.R, 6);
            Assert.Equal(0.86f, boneBody.G, 6);
            Assert.Equal(0.74f, boneBody.B, 6);
            BoneWallTint boneAccent = BoneWallSkinRules.AccentTintOf(BoneWallSkin.Bone);
            Assert.Equal(0.65f, boneAccent.R, 6);
            Assert.Equal(0.45f, boneAccent.G, 6);
            Assert.Equal(0.95f, boneAccent.B, 6);

            // 消费端单点：第二染色位由 piece.SoulTint 选（骨=紫冠 / 藤=花点缀），两条皮肤共用这一个入口
            Assert.Equal(BoneWallSkinRules.AccentTintOf(BoneWallSkin.Vine).ToHexRgb(),
                BoneWallSkinRules.TintOf(BoneWallSkin.Vine, true).ToHexRgb());
            Assert.Equal(BoneWallSkinRules.TintOf(BoneWallSkin.Bone).ToHexRgb(),
                BoneWallSkinRules.TintOf(BoneWallSkin.Bone, false).ToHexRgb());
        }

        [Fact]
        public void IsKnownPrefabFor_IsPerSkin_AndRejectsEverythingElse()
        {
            Assert.True(BoneWallSkinRules.IsKnownVinePrefab(BoneWallSkinRules.PrefabVineGreen));
            Assert.True(BoneWallSkinRules.IsKnownVinePrefab(BoneWallSkinRules.PrefabVines));

            // 幼苗/种子/特效件都不是藤条（清单实读：VineGreen_sapling / VineGreenSeeds / fx_vinegreen_destruction）
            Assert.False(BoneWallSkinRules.IsKnownVinePrefab("VineGreen_sapling"));
            Assert.False(BoneWallSkinRules.IsKnownVinePrefab("VineGreenSeeds"));
            Assert.False(BoneWallSkinRules.IsKnownVinePrefab("fx_vinegreen_destruction"));
            Assert.False(BoneWallSkinRules.IsKnownVinePrefab("LargeBone"));
            Assert.False(BoneWallSkinRules.IsKnownVinePrefab(""));
            Assert.False(BoneWallSkinRules.IsKnownVinePrefab(null));

            // 骨架同形：未知 prefab ⇒ 两条皮肤的 IsKnown* 都 false
            Assert.False(BoneWallSkinRules.IsKnownPrefabFor(BoneWallSkin.Bone, "NoSuchPiece"));
            Assert.False(BoneWallSkinRules.IsKnownPrefabFor(BoneWallSkin.Vine, "NoSuchPiece"));
            Assert.True(BoneWallSkinRules.IsKnownPrefabFor(BoneWallSkin.Bone, BoneWallVisualLayoutRules.PrefabLargeBone));
            Assert.False(BoneWallSkinRules.IsKnownPrefabFor(BoneWallSkin.Bone, BoneWallSkinRules.PrefabVines));
            Assert.False(BoneWallSkinRules.IsKnownPrefabFor(BoneWallSkin.Vine, BoneWallVisualLayoutRules.PrefabLargeBone));
        }

        // ============================================================================================
        // ⑤ 宿主接线与单源源码锁（规格 §6.6「源码锁」三条 + 本片新增两条）
        // ============================================================================================

        [Fact]
        public void Host_WritesTheSkinIntoTheInstanceZdo_AndReadsItBack()
        {
            string src = ReadSource("src", "BoneWallRuntime.cs");
            string code = SourceLockKit.StripComments(src);

            // 键字面量只准出现一次：写点与读点都必须走同一个常量（两处各写一份 = 断环根因）
            Assert.Equal(1, CountOccurrences(code, "\"dd_wall_skin\""));

            // 写点：SpawnWallObject 里紧跟其它三个 ZDO 键之后写皮肤（骨档也写 0 ⇒ 与缺省同值、不改变老行为）
            string spawn = SourceLockKit.ExtractMethodBody(src, "private static GameObject SpawnWallObject(Vector3 pos, Quaternion rot, int hp, float lifetime, BoneWallSkin skin)");
            Assert.Contains("zdo.Set(ZdoSkinKey, BoneWallSkinRules.ToZdoInt(skin));", spawn);
            Assert.Contains("zdo.Persistent = false;", spawn);   // 非持久：皮肤不落盘

            // 读点：视觉构建入口从实例 ZDO 取皮肤（远端代理实例同样走这一条）
            string ensure = SourceLockKit.ExtractMethodBody(src, "public static void EnsureInstanceVisuals(GameObject wallRoot)");
            Assert.Contains("ResolveInstanceSkin(wallRoot)", ensure);
            Assert.Contains("BuildBoneWallVisuals(wallRoot.transform, layer, ResolveInstanceSkin(wallRoot));", ensure);

            string resolve = SourceLockKit.ExtractMethodBody(src, "private static BoneWallSkin ResolveInstanceSkin(GameObject wallRoot)");
            Assert.Contains("zdo.GetInt(ZdoSkinKey, BoneWallSkinRules.ToZdoInt(BoneWallSkin.Bone))", resolve);
            Assert.Contains("BoneWallSkinRules.FromZdoInt(", resolve);
            Assert.DoesNotContain("GetInt(\"dd_wall_skin\"", resolve);   // 不许绕开常量
        }

        [Fact]
        public void Host_DecidesTheSkinFromThePlanDeclaration_NotFromLeftoverFlags()
        {
            string src = ReadSource("src", "BoneWallRuntime.cs");
            string handle = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(src, "public static bool Handle(SkillExecutionContext ctx)"));

            // 判定读**本发计划里的声明**（施法编排里 special_handler 在第 1 步分发、载荷第 3 步才结算，
            // 入口 TryConsumeFlag 只会读到上一发残留 ⇒ 第一发藤蔓墙会变骨墙；取证见 BoneWallSkinRules 类头）
            Assert.Contains("BoneWallSkinRules.ResolveFromFlag(BoneWallSkinRules.HasVineWallFlag(ctx.Plan.Payloads))", handle);
            Assert.DoesNotContain("TryConsumeFlag(ctx.Soul, BoneWallSkinRules.VineWallFlag, out skin", handle);

            // 皮肤必须继续贯穿到落墙与提示：漏传 = 端内永远建骨件
            Assert.Contains("SpawnWallObject(pos, rot, hp, lifetime, skin)", handle);
            Assert.Contains("BoneWallSkinRules.DescribeWallNoun(skin)", handle);
            Assert.Contains("BoneWallSkinRules.SlugOf(skin)", handle);

            // 旗标零残留：声明用旗标在载荷结算后即清（不留在魂力标志表里躺 7 秒被误读）
            int payloads = handle.IndexOf("ExecuteSecondaryPayloads(ctx, pos);", StringComparison.Ordinal);
            int consume = handle.IndexOf("SkillPrimitiveRunner.TryConsumeFlag(ctx.Soul, BoneWallSkinRules.VineWallFlag", StringComparison.Ordinal);
            Assert.True(payloads >= 0, "Handle 里找不到载荷结算调用");
            Assert.True(consume > payloads, "旗标清理必须排在载荷结算之后（结算前旗标还没写进去）");

            // 时长仍走 D 片单源（本片只加数据声明，不另开一条时长路径）
            Assert.Contains("HookDurationRules.Resolve(", handle);
            Assert.Contains("BoneWallRules.ClampLifetime(requestedLife)", handle);
        }

        [Fact]
        public void LegacyParameterlessAssembly_StillExists_AndTheSkinLayerDelegatesToIt()
        {
            // 规格 §6.6 ①：`BuildAssembly()` 无参重载仍存在（旧调用零变化的证据）
            string layout = ReadSource("src", "Core", "BoneWallVisualLayoutRules.cs");
            Assert.Contains("public static BoneWallVisualPiece[] BuildAssembly()", layout);

            // 骨档不是「抄一份同样数字」，而是真的委托旧表
            string rules = ReadSource("src", "Core", "BoneWallSkinRules.cs");
            string build = SourceLockKit.ExtractMethodBody(rules, "public static BoneWallVisualPiece[] BuildAssembly(BoneWallSkin skin)");
            Assert.Contains("BoneWallVisualLayoutRules.BuildAssembly()", build);

            // 皮肤层零 Unity 依赖（Core 硬约束）：剔掉注释后一个 Unity 类型字面量都不许出现
            // （注释里刻意提 UnityEngine.Color 说明「为什么不用它」，那是反例叙述，不是依赖）
            string code = SourceLockKit.StripComments(rules);
            Assert.DoesNotContain("UnityEngine", code);
            Assert.DoesNotContain("GameObject", code);
            Assert.DoesNotContain("new Color(", code);
            Assert.DoesNotContain("CreatePrimitive", code);
            // 结构体本体也不许出现 Material/MeshRenderer 一类 Unity 命名空间类型
            Assert.DoesNotContain("Material", code);
            Assert.DoesNotContain("Mesh", code);
        }

        [Fact]
        public void NormalPath_NeverBuildsPrimitives_ForEitherSkin()
        {
            string src = ReadSource("src", "BoneWallRuntime.cs");
            string code = SourceLockKit.StripComments(src);

            // 规格 §6.6 ③：全文件 CreatePrimitive 计数 == 回落方法体计数（新皮肤路径零新增自拼件）
            string fallback = SourceLockKit.ExtractMethodBody(
                src, "private static void BuildProceduralBoneWallVisuals(Transform visualRoot, int layer)");
            int fileCount = CountOccurrences(code, "GameObject.CreatePrimitive");
            int fallbackCount = CountOccurrences(SourceLockKit.StripComments(fallback), "GameObject.CreatePrimitive");
            Assert.Equal(2, fallbackCount);
            Assert.Equal(fallbackCount, fileCount);

            // 正常路径（两条皮肤共用）只经「三级取件 + 单网格克隆 + 材质实例」这一条链
            string vanilla = SourceLockKit.ExtractMethodBody(
                src, "private static bool TryBuildVanillaBoneWallVisuals(Transform visualRoot, int layer, BoneWallSkin skin)");
            Assert.Contains("BoneWallSkinRules.BuildAssembly(skin)", vanilla);
            Assert.Contains("BoneWallSkinRules.IsKnownPrefabFor(skin, piece.PrefabName)", vanilla);
            Assert.Contains("SkillProjectiles.CloneVanillaVisualTo(", vanilla);
            Assert.Contains("TintOf(skin, piece)", vanilla);
            Assert.DoesNotContain("GameObject.CreatePrimitive", vanilla);
            Assert.DoesNotContain("ProcAssets.GetMaterial", vanilla);

            // 皮肤只影响「拼哪些件 + 什么色」，壳/机制/联网零分叉：视觉构建器里不许出现 zhp/ttl/碰撞赋值
            string builder = SourceLockKit.ExtractMethodBody(
                src, "private static void BuildBoneWallVisuals(Transform parent, int layer, BoneWallSkin skin)");
            Assert.DoesNotContain("m_health", builder);
            Assert.DoesNotContain("BoxCollider", builder);
            Assert.Contains("TryBuildVanillaBoneWallVisuals(visualRoot.transform, layer, skin)", builder);

            // 材质归属纪律不变：每面墙自己的视觉根 + 材质列表回收 + 建完体检
            Assert.Contains("visualRoot.AddComponent<DdStructureVisualLifetime>()", builder);
            Assert.Contains("lifetime.Track(CollectVisualMaterials(visualRoot));", builder);
            Assert.Contains("ValidateVisualMaterials(visualRoot);", builder);
        }

        // ============================================================================================
        // 助手
        // ============================================================================================

        /// <summary>拼装件的「填充碰撞盒」影子断言（骨表与藤表共用同一组盒常量）。</summary>
        private static void AssertInsideFootprint(BoneWallVisualPiece[] pieces)
        {
            Assert.NotNull(pieces);
            Assert.True(pieces.Length > 0, "拼装表为空");

            foreach (BoneWallVisualPiece piece in pieces)
            {
                Assert.True(piece.X >= -BoneWallVisualLayoutRules.WallHalfWidthMeters
                            && piece.X <= BoneWallVisualLayoutRules.WallHalfWidthMeters,
                    "件横向超出墙宽：" + piece.PrefabName + " x=" + piece.X);
                Assert.True(piece.Y >= 0f && piece.Y <= BoneWallVisualLayoutRules.WallHeightMeters,
                    "件高度超出墙高：" + piece.PrefabName + " y=" + piece.Y);
                Assert.True(piece.Z >= -BoneWallVisualLayoutRules.WallHalfDepthMeters
                            && piece.Z <= BoneWallVisualLayoutRules.WallHalfDepthMeters,
                    "件厚度超出墙厚：" + piece.PrefabName + " z=" + piece.Z);
                foreach (float angle in new[] { piece.PitchDegrees, piece.YawDegrees, piece.RollDegrees })
                {
                    Assert.False(float.IsNaN(angle) || float.IsInfinity(angle), "摆位角出现非有限值：" + piece.PrefabName);
                }
            }
        }

        /// <summary>面密度：前排主藤条的相邻中心间距不得超过 <see cref="BoneWallSkinRules.VineMaxStrandSpacingMeters"/>。</summary>
        private static void AssertFrontStrandsAreDense(BoneWallVisualPiece[] pieces)
        {
            var xs = new List<float>();
            foreach (BoneWallVisualPiece piece in pieces)
            {
                if (piece.PrefabName != BoneWallSkinRules.PrefabVineGreen) continue;
                if (piece.SoulTint) continue;              // 花点缀不参与填充
                if (piece.Z <= 0f) continue;               // 前排 = z 靠前的那一层
                xs.Add(piece.X);
            }
            Assert.Equal(BoneWallSkinRules.VineFrontStrandCount, xs.Count);
            xs.Sort();
            for (int i = 1; i < xs.Count; i++)
            {
                float gap = xs[i] - xs[i - 1];
                Assert.True(gap <= BoneWallSkinRules.VineMaxStrandSpacingMeters + 1e-4f,
                    "前排藤条间距 " + gap.ToString("0.00") + "m 超过阈值（帘面会漏风）");
            }
            // 横向要顶到墙宽两端（≥ 85% 半宽），否则墙看起来比碰撞盒窄
            Assert.True(Math.Abs(xs[0]) >= BoneWallVisualLayoutRules.WallHalfWidthMeters * 0.85f);
            Assert.True(Math.Abs(xs[xs.Count - 1]) >= BoneWallVisualLayoutRules.WallHalfWidthMeters * 0.85f);
        }

        /// <summary>竖向填充：最长藤条的目标长度 ≥ 墙高的 90%（「藤帘」不是「藤裙」）。</summary>
        private static void AssertVerticalCoverage(BoneWallVisualPiece[] pieces)
        {
            float longest = 0f;
            foreach (BoneWallVisualPiece piece in pieces) longest = Math.Max(longest, piece.TargetLongestMeters);
            Assert.True(longest >= BoneWallVisualLayoutRules.WallHeightMeters * 0.9f,
                "最高藤条只有 " + longest.ToString("0.00") + "m，拢不到墙顶");
        }

        private static BoneWallVisualPiece With(BoneWallVisualPiece piece, float x, float y, float z)
        {
            return new BoneWallVisualPiece(piece.PrefabName, x, y, z, piece.AxisMode,
                piece.PitchDegrees, piece.YawDegrees, piece.RollDegrees, piece.TargetLongestMeters, piece.SoulTint);
        }

        private static BoneWallVisualPiece[] StripEveryOtherFrontStrand(BoneWallVisualPiece[] pieces)
        {
            var kept = new List<BoneWallVisualPiece>();
            int front = 0;
            foreach (BoneWallVisualPiece piece in pieces)
            {
                if (piece.PrefabName == BoneWallSkinRules.PrefabVineGreen && !piece.SoulTint && piece.Z > 0f)
                {
                    front++;
                    if (front % 2 == 0) kept.Add(piece);   // 隔一根留一根 ⇒ 间距翻倍
                    continue;
                }
                kept.Add(piece);
            }
            return kept.ToArray();
        }

        private static BoneWallVisualPiece[] ShrinkAllStrands(BoneWallVisualPiece[] pieces, float meters)
        {
            var shrunken = new List<BoneWallVisualPiece>(pieces.Length);
            foreach (BoneWallVisualPiece piece in pieces)
            {
                shrunken.Add(new BoneWallVisualPiece(piece.PrefabName, piece.X, piece.Y, piece.Z, piece.AxisMode,
                    piece.PitchDegrees, piece.YawDegrees, piece.RollDegrees, meters, piece.SoulTint));
            }
            return shrunken.ToArray();
        }

        private static void AssertSamePiece(BoneWallVisualPiece a, BoneWallVisualPiece b)
        {
            Assert.Equal(a.PrefabName, b.PrefabName);
            Assert.Equal(a.X, b.X, 6);
            Assert.Equal(a.Y, b.Y, 6);
            Assert.Equal(a.Z, b.Z, 6);
            Assert.Equal(a.AxisMode, b.AxisMode);
            Assert.Equal(a.PitchDegrees, b.PitchDegrees, 6);
            Assert.Equal(a.YawDegrees, b.YawDegrees, 6);
            Assert.Equal(a.RollDegrees, b.RollDegrees, 6);
            Assert.Equal(a.TargetLongestMeters, b.TargetLongestMeters, 6);
            Assert.Equal(a.SoulTint, b.SoulTint);
        }

        /// <summary>极简可用定义（instant / self）+ 若干条载荷（走运行时同一条编译链）。</summary>
        private static SkillDefV3 DefWithPayloads(string skillId, params SkillDefPayloadV3[] payloads)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = "皮肤声明测试技",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3
            };
            if (payloads != null) def.Payloads.AddRange(payloads);
            return def;
        }

        private static SkillDefPayloadV3 FlagPayload(string flag, string duration)
        {
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag };
            payload.Params["flag"] = flag;
            if (duration != null) payload.Params["duration"] = duration;
            return payload;
        }

        private static SkillDefPayloadV3 DamagePayload()
        {
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            payload.Params["type"] = "blunt";
            return payload;
        }

        private static SkillPrimitivePlan Compile(SkillDefV3 def)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), error);
            Assert.NotNull(plan);
            return plan;
        }

        private static SkillDefV3 FindDef(IReadOnlyList<SkillDefV3> defs, string skillId)
        {
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("内置库里找不到 " + skillId);
            return null;
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static int CountOccurrences(string text, string needle)
        {
            Assert.NotNull(text);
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

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
