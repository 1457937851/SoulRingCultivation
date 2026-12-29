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
    /// 伤害范围可视化波次 · G6a：**物理骨墙视觉从自拼几何体换成原版骨头拼装**的 xUnit。
    ///
    /// 本类守三件事：
    ///   ① **拼装表本身**（<see cref="BoneWallVisualLayoutRules"/>，纯 Core、可离线真跑）：件数/选材/填充盒/确定性/
    ///      归一化缩放与长轴对齐的纯函数真值表；
    ///   ② **换皮存在性 + 禁令边界**（源码锁）：正常路径必须走「三级取件 + 单网格渲染器克隆 + 材质实例回收」，
    ///      程序化基元只准活在**紧急回落分支**里，且回落必须带一次性告警闸；
    ///   ③ **零行为改动**（源码锁）：碰撞盒赋值段、Destructible 血量接线、ZDO 键集合、BoneWallRules 调用点
    ///      全部逐字节不变——本片只换视觉子节点。
    ///
    /// **诚实声明**：Unity 侧运行时观感（骨件真实尺寸、堆出来的墙好不好看、连不联机端一致）在本工程里无法离线断言
    /// ——测试工程只引 Core（<c>tests/DouluoDalu.Tests.csproj</c> 仅 ProjectReference Core）。所以本类锁的是
    /// **结构、单源与数据口径**；尺寸/外观/双端一致由端内 spawn 目检 + 尘目检签字兜底。
    /// </summary>
    public sealed class BoneWallVanillaVisualTests
    {
        // ============================================================================================
        // ① 拼装表（真跑的纯数据断言）
        // ============================================================================================

        [Fact]
        public void Assembly_CountMatchesSingleSourceConstant_AndUsesOnlyBonePieces()
        {
            BoneWallVisualPiece[] pieces = BoneWallVisualLayoutRules.BuildAssembly();

            Assert.Equal(BoneWallVisualLayoutRules.PieceCount, pieces.Length);
            Assert.Equal(23, pieces.Length);   // 4 排 × 3 根横骨 + 2 骨柱 + 2 骨刺 + 7 头骨冠（端内第 1 轮 FAIL 后按实测重排）

            int bones = 0, skulls = 0;
            foreach (BoneWallVisualPiece piece in pieces)
            {
                // §0.2 选材语义原则：骨墙只用骨件；石墙件/他材件一律不允许混进来
                Assert.True(BoneWallVisualLayoutRules.IsKnownBonePrefab(piece.PrefabName),
                    "非本片背书的骨件混进了拼装表：" + piece.PrefabName);
                Assert.False(string.IsNullOrEmpty(piece.PrefabName));

                if (piece.PrefabName == BoneWallVisualLayoutRules.PrefabLargeBone) bones++;
                else skulls++;
            }

            // 冠部只用小头骨 Skull1（端内实测 Skull2 ≈2.5–3m 巨头骨，缩到墙尺度细节全丢 ⇒ 明令不入表）
            Assert.Equal(BoneWallVisualLayoutRules.CrownSkullCount, skulls);
            Assert.Equal(BoneWallVisualLayoutRules.PieceCount - BoneWallVisualLayoutRules.CrownSkullCount, bones);
            Assert.Contains(pieces, p => p.PrefabName == BoneWallVisualLayoutRules.PrefabSkull1);
            Assert.DoesNotContain(pieces, p => p.PrefabName == BoneWallVisualLayoutRules.PrefabSkull2);
        }

        [Fact]
        public void Assembly_EveryRowSpansTheWallWidth()
        {
            // 面密度不变量（第 1 轮端内 FAIL 缺陷③「骨栏不是墙」的机器防线）：
            // 每条主骨列（同一 Y = 一排）的横骨**目标长度之和**必须覆盖盒宽的 90% 以上——
            // 只调 BoneLongestMeters 或随手删件都会让这条红，逼着后人先看端内面密度再改表。
            var rows = new Dictionary<float, List<BoneWallVisualPiece>>();
            foreach (BoneWallVisualPiece piece in BoneWallVisualLayoutRules.BuildAssembly())
            {
                if (piece.AxisMode != BoneWallVisualAxisMode.Horizontal) continue;
                if (!rows.TryGetValue(piece.Y, out List<BoneWallVisualPiece> row))
                {
                    row = new List<BoneWallVisualPiece>();
                    rows[piece.Y] = row;
                }
                row.Add(piece);
            }

            Assert.Equal(BoneWallVisualLayoutRules.RowCount, rows.Count);
            float required = BoneWallVisualLayoutRules.WallHalfWidthMeters * 2f * 0.9f;
            foreach (KeyValuePair<float, List<BoneWallVisualPiece>> kv in rows)
            {
                Assert.Equal(BoneWallVisualLayoutRules.RowBonesPerRow, kv.Value.Count);
                float covered = 0f;
                foreach (BoneWallVisualPiece piece in kv.Value) covered += piece.TargetLongestMeters;
                Assert.True(covered >= required,
                    "第 y=" + kv.Key + " 排骨列只覆盖 " + covered.ToString("0.00") + "m，低于盒宽 90%（" + required.ToString("0.00") + "m）");
            }

            // 分歧断言：把一排砍到 2 根，同一套判据必须判不合格（证明这条锁真的会咬）
            float twoBones = BoneWallVisualLayoutRules.BoneLongestMeters * 2f;
            Assert.True(twoBones < required, "两根本该盖不住——若这里成立，说明阈值算错了");
        }

        [Fact]
        public void Assembly_PiecesStayInsideTheColliderFootprint()
        {
            // 所见即所伤的反向要求：视觉必须**填满**碰撞盒（4.2×2.6×0.9，center y=1.3），但不许溢出到盒外骗人
            //（溢出的部分看起来挡路却打不到，等于「所见非所伤」）。
            BoneWallVisualPiece[] pieces = BoneWallVisualLayoutRules.BuildAssembly();
            AssertInsideFootprint(pieces);
        }

        [Fact]
        public void FootprintLock_BitesWhenAPieceLeavesTheBox()
        {
            // 「锁自称 ≠ 锁有效」（W2b-1 教训的递归适用）：上面那条断言必须真的会咬人。
            // 把一件挪出盒外 / 挪到地下，同一个断言助手必须抛——否则那条锁只是装饰。
            BoneWallVisualPiece[] outside = BoneWallVisualLayoutRules.BuildAssembly();
            outside[0] = new BoneWallVisualPiece(
                BoneWallVisualLayoutRules.PrefabLargeBone,
                BoneWallVisualLayoutRules.WallHalfWidthMeters + 1f, outside[0].Y, outside[0].Z, outside[0].AxisMode,
                outside[0].PitchDegrees, outside[0].YawDegrees, outside[0].RollDegrees,
                outside[0].TargetLongestMeters, outside[0].SoulTint);
            Assert.ThrowsAny<Exception>(() => AssertInsideFootprint(outside));

            BoneWallVisualPiece[] buried = BoneWallVisualLayoutRules.BuildAssembly();
            buried[1] = new BoneWallVisualPiece(
                BoneWallVisualLayoutRules.PrefabLargeBone, buried[1].X, -0.5f, buried[1].Z, buried[1].AxisMode,
                buried[1].PitchDegrees, buried[1].YawDegrees, buried[1].RollDegrees,
                buried[1].TargetLongestMeters, buried[1].SoulTint);
            Assert.ThrowsAny<Exception>(() => AssertInsideFootprint(buried));

            BoneWallVisualPiece[] deep = BoneWallVisualLayoutRules.BuildAssembly();
            deep[2] = new BoneWallVisualPiece(
                BoneWallVisualLayoutRules.PrefabLargeBone, deep[2].X, deep[2].Y,
                BoneWallVisualLayoutRules.WallHalfDepthMeters + 0.3f, deep[2].AxisMode,
                deep[2].PitchDegrees, deep[2].YawDegrees, deep[2].RollDegrees,
                deep[2].TargetLongestMeters, deep[2].SoulTint);
            Assert.ThrowsAny<Exception>(() => AssertInsideFootprint(deep));
        }

        [Fact]
        public void Assembly_IsDeterministic_AndFreshPerCall()
        {
            BoneWallVisualPiece[] first = BoneWallVisualLayoutRules.BuildAssembly();
            BoneWallVisualPiece[] second = BoneWallVisualLayoutRules.BuildAssembly();

            Assert.NotSame(first, second);
            Assert.Equal(first.Length, second.Length);
            for (int i = 0; i < first.Length; i++) AssertSamePiece(first[i], second[i]);

            // 每次都是新数组：调用方（端内热调/实验）改了拿到的表，不影响下一次构建
            first[0] = new BoneWallVisualPiece("", 99f, 99f, 99f, BoneWallVisualAxisMode.Natural, 0f, 0f, 0f, 0f, false);
            BoneWallVisualPiece[] third = BoneWallVisualLayoutRules.BuildAssembly();
            Assert.NotEqual("", third[0].PrefabName);
            Assert.True(BoneWallVisualLayoutRules.IsKnownBonePrefab(third[0].PrefabName));
        }

        [Fact]
        public void Assembly_CrownSharesTheSoulTint_AndSitsAboveTheBoneColumns()
        {
            BoneWallVisualPiece[] pieces = BoneWallVisualLayoutRules.BuildAssembly();

            float maxBoneY = float.MinValue;
            float minSkullY = float.MaxValue;
            float maxSkullY = float.MinValue;
            float maxAbsX = 0f;
            float maxAbsZ = 0f;

            foreach (BoneWallVisualPiece piece in pieces)
            {
                maxAbsX = Math.Max(maxAbsX, Math.Abs(piece.X));
                maxAbsZ = Math.Max(maxAbsZ, Math.Abs(piece.Z));

                if (piece.PrefabName == BoneWallVisualLayoutRules.PrefabLargeBone)
                {
                    Assert.False(piece.SoulTint, "长骨走骨色（头骨冠才是魂力色），否则整面墙失去「骨」的可识别性");
                    maxBoneY = Math.Max(maxBoneY, piece.Y);
                }
                else
                {
                    Assert.True(piece.SoulTint, "头骨冠必须是魂力染色（术法产物标识）");
                    minSkullY = Math.Min(minSkullY, piece.Y);
                    maxSkullY = Math.Max(maxSkullY, piece.Y);
                }
            }

            Assert.True(minSkullY > maxBoneY, "头骨冠必须整体坐在骨列之上（拱在墙顶），不许混进骨列里");
            // 填满：横向要顶到墙宽两端（≥ 80% 半宽），顶到墙顶（头骨上沿接近 2.6）
            Assert.True(maxAbsX >= BoneWallVisualLayoutRules.WallHalfWidthMeters * 0.8f, "横向没铺开，墙会显得比碰撞盒窄");
            Assert.True(maxSkullY + BoneWallVisualLayoutRules.SkullLongestMeters * 0.5f >= BoneWallVisualLayoutRules.WallHeightMeters * 0.9f,
                "墙顶没填到接近碰撞盒高度（2.6m）");
            Assert.True(maxAbsZ <= BoneWallVisualLayoutRules.WallHalfDepthMeters, "厚度方向溢出碰撞盒");
        }

        [Fact]
        public void PieceSizeTargets_ComeFromTheTwoCoreConstants()
        {
            // 尺寸单源：端内调大小只该动这两个常量，表里不许各写各的米数（否则调一处漏一处）
            Assert.True(BoneWallVisualLayoutRules.BoneLongestMeters > 0.2f && BoneWallVisualLayoutRules.BoneLongestMeters < 4f);
            Assert.True(BoneWallVisualLayoutRules.SkullLongestMeters > 0.1f && BoneWallVisualLayoutRules.SkullLongestMeters < 2f);
            Assert.True(BoneWallVisualLayoutRules.BoneLongestMeters > BoneWallVisualLayoutRules.SkullLongestMeters,
                "长骨应比头骨长（否则一层「骨列」跨不过墙宽）");

            foreach (BoneWallVisualPiece piece in BoneWallVisualLayoutRules.BuildAssembly())
            {
                float expected = piece.PrefabName == BoneWallVisualLayoutRules.PrefabLargeBone
                    ? BoneWallVisualLayoutRules.BoneLongestMeters
                    : BoneWallVisualLayoutRules.SkullLongestMeters;
                Assert.Equal(expected, piece.TargetLongestMeters, 5);
            }
        }

        // ============================================================================================
        // ② 两个纯函数（归一化缩放 / 长轴对齐）的真值表
        // ============================================================================================

        [Fact]
        public void ResolvePieceFitScale_NormalizesTheLongestEdge_AndDegradesSafely()
        {
            // 最长边归一到目标米数：把「原版件未知的原始大小」变成确定口径（这就是端内只调两个常量就够的原因）
            Assert.Equal(0.525f, BoneWallVisualLayoutRules.ResolvePieceFitScale(2f, 0.5f, 0.5f, 1.05f), 5);
            Assert.Equal(1.05f, BoneWallVisualLayoutRules.ResolvePieceFitScale(1f, 1f, 1f, 1.05f), 5);
            Assert.Equal(2f, BoneWallVisualLayoutRules.ResolvePieceFitScale(-0.5f, -0.5f, 0.5f, 1f), 5);   // 负的包围盒尺寸取绝对值
            // 不变式（影子口径）：fit × 最长边 == 目标
            foreach (float target in new[] { 0.42f, 1.05f, 2.5f })
            {
                float fit = BoneWallVisualLayoutRules.ResolvePieceFitScale(3.4f, 1.2f, 0.8f, target);
                Assert.Equal(target, 3.4f * fit, 4);
            }

            // 退化输入一律回 1（不缩放、绝不 NaN —— NaN 缩放会让整个 holder 从渲染里静默消失）
            Assert.Equal(1f, BoneWallVisualLayoutRules.ResolvePieceFitScale(float.NaN, 1f, 1f, 1.05f));
            Assert.Equal(1f, BoneWallVisualLayoutRules.ResolvePieceFitScale(1f, float.PositiveInfinity, 1f, 1.05f));
            Assert.Equal(1f, BoneWallVisualLayoutRules.ResolvePieceFitScale(0f, 0f, 0f, 1.05f));
            Assert.Equal(1f, BoneWallVisualLayoutRules.ResolvePieceFitScale(1f, 1f, 1f, 0f));
            Assert.Equal(1f, BoneWallVisualLayoutRules.ResolvePieceFitScale(1f, 1f, 1f, float.NaN));
            Assert.Equal(1f, BoneWallVisualLayoutRules.ResolvePieceFitScale(1f, 1f, 1f, -3f));
            // 分歧断言：退化输入**不是**「按 0 缩放」也不是「按目标缩放」
            Assert.NotEqual(0f, BoneWallVisualLayoutRules.ResolvePieceFitScale(0f, 0f, 0f, 1.05f));
            Assert.NotEqual(1.05f, BoneWallVisualLayoutRules.ResolvePieceFitScale(0f, 0f, 0f, 1.05f));
        }

        [Fact]
        public void ResolveLongestAxisIndex_TruthTable_WithYTieBreak()
        {
            Assert.Equal(0, BoneWallVisualLayoutRules.ResolveLongestAxisIndex(2f, 1f, 1f));   // X 最长
            Assert.Equal(1, BoneWallVisualLayoutRules.ResolveLongestAxisIndex(1f, 2f, 1f));   // Y 最长
            Assert.Equal(2, BoneWallVisualLayoutRules.ResolveLongestAxisIndex(1f, 1f, 2f));   // Z 最长
            Assert.Equal(2, BoneWallVisualLayoutRules.ResolveLongestAxisIndex(1f, 1f, -2f));  // 负尺寸取绝对值
            // 并列优先 Y（骨件最常見的长轴；近等轴件取谁都一样，但必须是**确定**的，不能随手而变）
            Assert.Equal(1, BoneWallVisualLayoutRules.ResolveLongestAxisIndex(1f, 1f, 1f));
            Assert.Equal(1, BoneWallVisualLayoutRules.ResolveLongestAxisIndex(2f, 2f, 1f));
            // 非有限 ⇒ 同一条 Y 缺省
            Assert.Equal(1, BoneWallVisualLayoutRules.ResolveLongestAxisIndex(float.NaN, 1f, 1f));
            Assert.Equal(1, BoneWallVisualLayoutRules.ResolveLongestAxisIndex(1f, 1f, float.PositiveInfinity));
        }

        [Fact]
        public void ResolveAxisFix_MapsEveryModeAndAxis_ToTheRightQuarterTurn()
        {
            // Natural：怎么长就怎么摆（头骨）
            for (int axis = 0; axis < 3; axis++)
            {
                Assert.Equal(BoneWallVisualAxisFix.None, BoneWallVisualLayoutRules.ResolveAxisFix(BoneWallVisualAxisMode.Natural, axis));
            }

            // Horizontal（长轴要沿 X）：已在 X 不转 / 在 Y 绕 Z+90 / 在 Z 绕 Y+90
            Assert.Equal(BoneWallVisualAxisFix.None, BoneWallVisualLayoutRules.ResolveAxisFix(BoneWallVisualAxisMode.Horizontal, 0));
            Assert.Equal(BoneWallVisualAxisFix.RollPlus90, BoneWallVisualLayoutRules.ResolveAxisFix(BoneWallVisualAxisMode.Horizontal, 1));
            Assert.Equal(BoneWallVisualAxisFix.YawPlus90, BoneWallVisualLayoutRules.ResolveAxisFix(BoneWallVisualAxisMode.Horizontal, 2));

            // Vertical（长轴要沿 Y）：已在 Y 不转 / 在 X 绕 Z+90 / 在 Z 绕 X−90
            Assert.Equal(BoneWallVisualAxisFix.None, BoneWallVisualLayoutRules.ResolveAxisFix(BoneWallVisualAxisMode.Vertical, 1));
            Assert.Equal(BoneWallVisualAxisFix.RollPlus90, BoneWallVisualLayoutRules.ResolveAxisFix(BoneWallVisualAxisMode.Vertical, 0));
            Assert.Equal(BoneWallVisualAxisFix.PitchMinus90, BoneWallVisualLayoutRules.ResolveAxisFix(BoneWallVisualAxisMode.Vertical, 2));

            // 未知枚举值不抛（视觉退化也不空手）
            Assert.Equal(BoneWallVisualAxisFix.None, BoneWallVisualLayoutRules.ResolveAxisFix((BoneWallVisualAxisMode)99, 1));
            // 分歧断言：三个修正互不相同（否则枚举翻译把它们混成一个，长轴永远转不过去）
            Assert.NotEqual(BoneWallVisualAxisFix.RollPlus90, BoneWallVisualAxisFix.YawPlus90);
            Assert.NotEqual(BoneWallVisualAxisFix.YawPlus90, BoneWallVisualAxisFix.PitchMinus90);
        }

        // ============================================================================================
        // ③ BoneWallRuntime 源码锁：换皮存在性 + 回落分支锚定 + 告警闸
        // ============================================================================================

        [Fact]
        public void Builder_NormalPathClonesVanillaBones_AndWiresTheMaterialRecycler()
        {
            string src = ReadSource("src", "BoneWallRuntime.cs");
            string builder = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(src, "private static void BuildBoneWallVisuals(Transform parent, int layer, BoneWallSkin skin)"));
            string vanilla = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                src, "private static bool TryBuildVanillaBoneWallVisuals(Transform visualRoot, int layer, BoneWallSkin skin)"));

            // 正常路径消费：拼装表（按皮肤）→ 三级取件 + 单网格克隆（经包装器）→ holder 摆位
            // B 波 V 片：骨档的拼装表**仍然是旧表**（BoneWallSkinRules.BuildAssembly 在 Bone 分派到它），
            // 所以这条断言从「直接调旧表」改成「调皮肤层单源」，守的还是同一件事：正常路径只用背书原版件。
            Assert.Contains("BoneWallSkinRules.BuildAssembly(skin)", vanilla);
            Assert.Contains("SkillProjectiles.CloneVanillaVisualTo(", vanilla);
            Assert.Contains("FitVanillaBonePiece(holder.transform, clone.transform, piece);", vanilla);
            Assert.Contains("BoneWallSkinRules.IsKnownPrefabFor(skin, piece.PrefabName)", vanilla);

            // 构建器：原版路径判定 → （否则）回落 → 材质归属登记 → 材质体检
            Assert.Contains("if (!TryBuildVanillaBoneWallVisuals(visualRoot.transform, layer, skin))", builder);
            Assert.Contains("visualRoot.AddComponent<DdStructureVisualLifetime>()", builder);
            Assert.Contains("lifetime.Track(CollectVisualMaterials(visualRoot));", builder);
            Assert.Contains("ValidateVisualMaterials(visualRoot);", builder);
            Assert.Contains("new GameObject(VisualRootName)", builder);   // 视觉根名继续走单源常量（幂等 Find 依赖它）

            // **洋红根因面收口（第 1 轮端内 FAIL 修复）**：正常路径绝不 Destroy 任何克隆材质——
            // 视觉是每面墙自己的，销毁由 DdStructureVisualLifetime 按列表在墙体销毁时做；
            // 构建期唯一的 Destroy 只准出现在失败清理那个 finally 里（见下一例）。
            Assert.DoesNotContain("DestroyClonedMaterials", builder);

            // 两条正常路径方法体都禁程序化基元（唯一豁免边=回落方法体，见 PiecesOnlyInFallback 一例）
            Assert.DoesNotContain("GameObject.CreatePrimitive", builder);
            Assert.DoesNotContain("GameObject.CreatePrimitive", vanilla);
            Assert.DoesNotContain("ProcAssets.GetMaterial", builder);
            Assert.DoesNotContain("ProcAssets.GetMaterial", vanilla);

            // 失败路径不许泄漏克隆材质（staging 未被收养 ⇒ 连材质一起释放）
            Assert.Contains("SkillProjectiles.DestroyClonedMaterials(staging);", vanilla);
        }

        [Fact]
        public void ProceduralPrimitives_SurviveOnlyInsideTheFallbackBranch()
        {
            string src = ReadSource("src", "BoneWallRuntime.cs");
            string code = SourceLockKit.StripComments(src);

            string builder = SourceLockKit.ExtractMethodBody(src, "private static void BuildBoneWallVisuals(Transform parent, int layer, BoneWallSkin skin)");
            string fallback = SourceLockKit.ExtractMethodBody(src, "private static void BuildProceduralBoneWallVisuals(Transform visualRoot, int layer)");

            // 分支级锚定：回落调用必须排在「原版路径判定」之后（谁把它搬回主路径立刻红）
            int vanillaGate = builder.IndexOf("if (!TryBuildVanillaBoneWallVisuals(", StringComparison.Ordinal);
            int fallbackCall = builder.IndexOf("BuildProceduralBoneWallVisuals(visualRoot.transform, layer)", StringComparison.Ordinal);
            Assert.True(vanillaGate >= 0, "构建器里找不到原版骨件路径的判定");
            Assert.True(fallbackCall > vanillaGate, "程序化回落必须是原版路径之后的分支");

            // 全文件口径：剔注释后 CreatePrimitive 只准出现在回落方法体里（件数对齐=没有第二个自拼点）
            int fileCount = CountOccurrences(code, "GameObject.CreatePrimitive");
            int fallbackCount = CountOccurrences(SourceLockKit.StripComments(fallback), "GameObject.CreatePrimitive");
            Assert.Equal(2, fallbackCount);              // 底座 Cube + 魂力光柱 Cube（旧实现原样）
            Assert.Equal(fallbackCount, fileCount);      // 别处一个都不许有
            Assert.Contains("GetOrCreateSpikeMesh()", fallback);

            // 回落仍要看得见东西：不空手、也不悄悄换语义
            Assert.Contains("ApplyMaterial(plinth, darkBoneMat)", fallback);
            Assert.Contains("ApplyMaterial(core, glowMat)", fallback);
        }

        [Fact]
        public void FallbackWarnLatch_ChecksTheLogChannelBeforeBurningTheLatch()
        {
            string src = ReadSource("src", "BoneWallRuntime.cs");
            string warn = SourceLockKit.ExtractMethodBody(src, "private static void WarnVanillaBoneFallbackOnce()");

            // 一次性闸：闸位存在且三处消费（判 → 置 → 用）
            Assert.Contains("private static bool s_vanillaBoneFallbackWarned;", src);
            int earlyReturn = warn.IndexOf("if (s_vanillaBoneFallbackWarned) return;", StringComparison.Ordinal);
            int logNull = warn.IndexOf("if (DouluoPlugin.Log == null) return;", StringComparison.Ordinal);
            int burn = warn.IndexOf("s_vanillaBoneFallbackWarned = true;", StringComparison.Ordinal);

            Assert.True(earlyReturn >= 0 && earlyReturn < logNull, "先判闸");
            Assert.True(logNull >= 0 && logNull < burn, "必须先判日志通道再占闸（否则日志不可用那次把闸白吃了）");
            Assert.Contains("回落到旧程序化拼块", warn);

            // 回落分支确实调它（告警不是死代码）
            string builder = SourceLockKit.ExtractMethodBody(src, "private static void BuildBoneWallVisuals(Transform parent, int layer, BoneWallSkin skin)");
            Assert.Contains("WarnVanillaBoneFallbackOnce();", builder);
            Assert.Equal(2, CountOccurrences(SourceLockKit.StripComments(src), "WarnVanillaBoneFallbackOnce"));   // 声明 + 唯一调用点
        }

        [Fact]
        public void VisualRootName_IsSingleSourced_SoTheIdempotentFindKeepsWorking()
        {
            string src = ReadSource("src", "BoneWallRuntime.cs");

            // 字面量只准出现一次（常量定义处）；幂等 Find 与构建器都走常量
            Assert.Equal(1, CountOccurrences(src, "\"dd_bonewall_visual\""));
            Assert.Contains("public const string VisualRootName = \"dd_bonewall_visual\";", src);
            Assert.Contains("if (wallRoot.transform.Find(VisualRootName) != null) return;", src);
            Assert.Contains("new GameObject(VisualRootName)", src);

            // 视觉根必须挂在**墙体根**下（不是世界坐标孤儿）
            string builder = SourceLockKit.ExtractMethodBody(src, "private static void BuildBoneWallVisuals(Transform parent, int layer, BoneWallSkin skin)");
            Assert.Contains("visualRoot.transform.SetParent(parent, false);", builder);

            // 视觉改在**实例期**建（每面墙一份材质）：行为 Start 必须先补视觉，prefab 上不再建
            string startBody = SourceLockKit.ExtractMethodBody(src, "void Start()");
            Assert.Contains("BoneWallRuntime.EnsureInstanceVisuals(gameObject);", startBody);
            string configure = SourceLockKit.ExtractMethodBody(src, "private static void ConfigurePrefabComponents(GameObject root)");
            Assert.DoesNotContain("BuildBoneWallVisuals", configure);
        }

        // ============================================================================================
        // ④ 零改动锁：碰撞盒 / 血量 / ZDO 键 / 行为规则调用点
        // ============================================================================================

        [Fact]
        public void ShellCollisionHealthAndZdoKeys_AreByteIdentical()
        {
            string src = ReadSource("src", "BoneWallRuntime.cs");

            // 视觉子节点之外一个字节都不许动：碰撞盒（4.2×2.6×0.9 @ y=1.3）与血量接线逐字节在位
            Assert.Contains("box.center = new Vector3(0f, 1.3f, 0f);", src);
            Assert.Contains("box.size = new Vector3(4.2f, 2.6f, 0.9f);", src);
            Assert.Contains("box.isTrigger = false;", src);
            Assert.Contains("dest.m_health = BoneWallRules.ComputeBoneWallHp(0, 0, 1f);", src);
            Assert.Contains("nv.m_persistent = false;", src);
            Assert.Contains("nv.m_type = ZDO.ObjectType.Solid;", src);

            // ZDO 键集合：写入点恰 5 个（B 波 V 片 +1 个**非持久**皮肤键 dd_wall_skin，规格 §6.4），
            // 前 4 个名字与值逐字节不变（负向锁：多一个 Set 立刻红）。
            // 皮肤键的存在理由：同一个 prefab 的两套视觉要能被远端看见（§6.2 T4），又不能落盘（墙 Persistent=false）。
            Assert.Equal(5, CountOccurrences(src, "zdo.Set("));
            Assert.Contains("zdo.Set(\"health\", (float)hp);", src);
            Assert.Contains("zdo.Set(ZdoHpKey, (float)hp);", src);
            Assert.Contains("zdo.Set(ZdoTtlKey, lifetime);", src);
            Assert.Contains("zdo.Set(ZdoExpireNetKey, SoulRing.NetNow() + lifetime);", src);
            Assert.Contains("public const string ZdoHpKey = \"dd_wall_hp\";", src);
            Assert.Contains("public const string ZdoTtlKey = \"dd_wall_ttl\";", src);
            Assert.Contains("public const string ZdoExpireNetKey = \"dd_wall_expire_net\";", src);

            // V 片新增的唯一键：写点紧跟在三个旧键之后、值走 Core 编解码单源、缺省 0 = 骨（旧墙读到 0）
            Assert.Contains("zdo.Set(ZdoSkinKey, BoneWallSkinRules.ToZdoInt(skin));", src);
            Assert.Contains("public const string ZdoSkinKey = \"dd_wall_skin\";", src);
            Assert.Equal(0, BoneWallSkinRules.ToZdoInt(BoneWallSkin.Bone));
            Assert.Equal(BoneWallSkin.Bone, BoneWallSkinRules.FromZdoInt(0));

            // 壳组件挂载顺序/身份不变（ZNetView → BoxCollider → Destructible → Behaviour → 视觉）
            int nvAt = src.IndexOf("nv.m_persistent = false;", StringComparison.Ordinal);
            int boxAt = src.IndexOf("box.center = new Vector3(0f, 1.3f, 0f);", StringComparison.Ordinal);
            int destAt = src.IndexOf("dest.m_health = BoneWallRules.ComputeBoneWallHp(0, 0, 1f);", StringComparison.Ordinal);
            int behaviourAt = src.IndexOf("root.AddComponent<DdBoneWallBehaviour>()", StringComparison.Ordinal);
            int stripAt = src.IndexOf("StripRootPrimitiveVisual(root);", StringComparison.Ordinal);
            Assert.True(nvAt > 0 && boxAt > nvAt && destAt > boxAt && behaviourAt > destAt && stripAt > behaviourAt,
                "壳段的构建顺序变了（壳零改动，根基元剥离在最后）");

            // prefab 根自带的那颗 Cube（Jotunn CreateEmptyPrefab 的 CreatePrimitive）必须被剥掉：
            // 它就是第 1 轮端内看到的「中央 ~1.2×1.0m 平板件」（Unity Default-Material ⇒ 纯洋红）。
            string strip = SourceLockKit.ExtractMethodBody(src, "private static void StripRootPrimitiveVisual(GameObject root)");
            Assert.Contains("root.GetComponent<MeshFilter>()", strip);
            Assert.Contains("root.GetComponent<MeshRenderer>()", strip);
            // 同步剥（DestroyImmediate）：否则同帧实例化的第一面墙仍带洋红方块
            Assert.Contains("DestroyImmediate(filter)", strip);
            Assert.Contains("DestroyImmediate(renderer)", strip);
            Assert.DoesNotContain("BoxCollider", strip);   // 碰撞盒是壳，不许被顺手剥掉
        }

        [Fact]
        public void BehaviorRules_StillConsumedFromTheSingleSource()
        {
            string src = ReadSource("src", "BoneWallRuntime.cs");

            // 行为零改动：施法距离/落点/寿命/血量的取值链仍只走 BoneWallRules 单源（本片不碰规则）
            Assert.Equal(1, CountOccurrences(src, "BoneWallRules.ResolveMaxCastDistance("));
            Assert.Equal(1, CountOccurrences(src, "BoneWallRules.ResolvePlacement("));
            Assert.Equal(1, CountOccurrences(src, "BoneWallRules.MinSafeDistanceFromCaster"));
            Assert.Equal(3, CountOccurrences(src, "BoneWallRules.ClampLifetime("));
            Assert.Equal(2, CountOccurrences(src, "BoneWallRules.ComputeBoneWallHp("));

            // 规则本体未被本片改动（Core 侧常量仍在原值；67 例纯规则测试另有一套断言）
            Assert.Equal(18f, BoneWallRules.MaxCastDistance);
            Assert.Equal(2f, BoneWallRules.MinSafeDistanceFromCaster);
            Assert.Equal(6f, BoneWallRules.MinLifetimeSeconds);
            Assert.Equal(8f, BoneWallRules.MaxLifetimeSeconds);

            // NaN/非有限坐标仍判不可施放（换皮不许顺手"修"行为）
            Assert.False(BoneWallRules.ResolvePlacement(
                new DdVec3(float.NaN, 0f, 0f), new DdVec3(0f, 0f, 1f), new DdVec3(0f, 0f, 5f), 18f, 2f).IsValid);
        }

        // ============================================================================================
        // ⑤ SkillProjectiles 包装器 + 回收组件源码锁（守该文件既有负向锁）
        // ============================================================================================

        [Fact]
        public void Wrapper_UsesThreeTierResolve_AndTheSingleMeshCloner()
        {
            string src = ReadSource("src", "SkillProjectiles.cs");
            string body = SourceLockKit.ExtractMethodBody(src,
                "public static GameObject CloneVanillaVisualTo(Transform parent, string prefabName, Color color)");

            // 三级取件（注册表 → m_prefabs → 已加载资产）+ 单网格口径克隆
            Assert.Contains("VanillaAssetLookup.Resolve(prefabName)", body);
            Assert.Contains("CloneRenderers(prefab.transform, holder.transform, color, includeVfx: false)", body);
            Assert.Contains("holder.transform.SetParent(parent, false);", body);
            Assert.Contains("UnityEngine.Object.Destroy(holder);", body);
            Assert.Contains("return null;", body);

            // 该文件既有负向锁的延续：绝不实例化整份 prefab / 绝不造交互组件 / 也不许用 `got =`（那条计数锁钉住 3）
            Assert.DoesNotContain("Instantiate(", body);
            foreach (string banned in new[]
            {
                "AddComponent<Projectile>", "AddComponent<ZNetView>", "AddComponent<ZSyncTransform>",
                "AddComponent<Collider>", "AddComponent<Rigidbody>", "AddComponent<Aoe>", "AddComponent<HitArea>"
            })
            {
                Assert.DoesNotContain(banned, body);
            }
            Assert.DoesNotContain("got = CloneRenderers(", body);
            // 包装器自己不碰材质/缩放（材质在 CloneTintedMaterial 单源，尺寸由调用方单点决定）
            Assert.DoesNotContain("new Material(", body);
            Assert.DoesNotContain("localScale", body);
        }

        [Fact]
        public void WallMaterials_HaveAListOwner_AndTheBuildPathNeverDestroysThem()
        {
            // 第 1 轮端内洋红（阻断①）的修复面：视觉与材质改成**每面墙一份**，
            // 由 G6b 的归属组件按**显式列表**在墙体销毁时释放；构建路径一个 Destroy 都不许有。
            string src = ReadSource("src", "BoneWallRuntime.cs");
            string builder = SourceLockKit.ExtractMethodBody(src, "private static void BuildBoneWallVisuals(Transform parent, int layer, BoneWallSkin skin)");
            Assert.Contains("DdStructureVisualLifetime", builder);
            Assert.Contains("lifetime.Track(CollectVisualMaterials(visualRoot));", builder);
            Assert.DoesNotContain("DestroyClonedMaterials", builder);

            // 构建期唯一的清理只准在 staging 失败分支（未收养才连材质一起销毁）
            string vanilla = SourceLockKit.ExtractMethodBody(src, "private static bool TryBuildVanillaBoneWallVisuals(Transform visualRoot, int layer, BoneWallSkin skin)");
            int guardAt = vanilla.IndexOf("if (staging != null && staging.transform.parent == null)", StringComparison.Ordinal);
            int destroyAt = vanilla.IndexOf("SkillProjectiles.DestroyClonedMaterials(staging);", StringComparison.Ordinal);
            Assert.True(guardAt >= 0 && destroyAt > guardAt, "失败清理必须挂在「staging 未被收养」的守卫里，绝不能无条件执行");

            // 归属组件本体（G6b 单源）：只销毁登记在案的实例，绝不盲扫
            string lifetime = SourceLockKit.ExtractMethodBody(ReadSource("src", "VanillaStructureClone.cs"), "void OnDestroy()");
            Assert.Contains("_ownedMaterials", lifetime);
            Assert.DoesNotContain("GetComponentsInChildren", lifetime);
        }

        [Fact]
        public void MagentaDiagnostics_AreWiredIntoTheClonePath_AndCoverAllFourTiers()
        {
            // 第 1 轮端内 ① 的第二半（诊断盲区）：洋红必须能在日志里定位到**哪一环**。
            string src = ReadSource("src", "SkillProjectiles.cs");
            string validator = SourceLockKit.ExtractMethodBody(src, "public static bool ValidateClonedMaterials(GameObject root, string label)");
            string problem = SourceLockKit.ExtractMethodBody(src, "private static string MaterialProblemOf(Material mat)");

            // 四档判据：材质空 / shader 空 / shader 不受支持 / 回落 Unity 内置默认材质
            Assert.Contains("if (mat == null) return \"材质为空\";", problem);
            Assert.Contains("if (shader == null) return \"shader 为空\";", problem);
            Assert.Contains("if (!shader.isSupported)", problem);
            Assert.Contains("Default-Material", problem);
            // 判据单源（四档只此一处）
            Assert.Equal(1, CountOccurrences(src, "private static string MaterialProblemOf(Material mat)"));

            // 无渲染器 / 无材质槽两档也要点名（第 1 轮「件数目视不符」的机器线索）
            Assert.Contains("子树里一个渲染器都没有", validator);
            Assert.Contains("没有任何材质槽", validator);
            Assert.Contains("WarnVisualCloneOnce(", validator);

            // 三个调用点：单件克隆包装器（克隆后立刻体检）、骨墙实例视觉构建、出生 1s 复检
            string wrapper = SourceLockKit.ExtractMethodBody(src, "public static GameObject CloneVanillaVisualTo(Transform parent, string prefabName, Color color)");
            Assert.Contains("ValidateClonedMaterials(holder, ", wrapper);
            Assert.Contains("WarnSourceMaterialSlotsOnce(prefab, prefabName);", wrapper);
            string runtime = ReadSource("src", "BoneWallRuntime.cs");
            Assert.Contains("SkillProjectiles.ValidateClonedMaterials(visualRoot, \"骨墙视觉\");", runtime);

            // 出生 1s 复检（活着的墙自己看自己）：一次性闩 + 在 Update 里、且在 nview 分支之前
            string update = SourceLockKit.ExtractMethodBody(runtime, "void Update()");
            int checkAt = update.IndexOf("if (!_visualChecked && Time.time >= _spawnedAt + 1f)", StringComparison.Ordinal);
            int ownerBranch = update.IndexOf("if (!_nview.IsOwner()) return;", StringComparison.Ordinal);
            Assert.True(checkAt >= 0, "骨墙缺出生 1s 材质复检（第 1 轮洋红无日志=盲区）");
            Assert.True(ownerBranch > checkAt, "复检必须对非 owner 的客户端也跑（否则客机看不到诊断）");
            Assert.Contains("_visualChecked = true;", update);
        }

        [Fact]
        public void DestructibleProbes_ReadZdoHealth_TheOnlyRealHpSource()
        {
            // 第 1 轮端内缺陷②「可拆无效」的定谳：Destructible.Damage 只走 RPC，HP 真源是 ZDO 的 health 键，
            // m_health 只有初始化值 ⇒ 旧探针读数恒 2086（误判「打不动」）。探针必须读 ZDO。
            string src = ReadSource("src", "ConsoleCommands.cs");
            string helper = SourceLockKit.ExtractMethodBody(src, "private static float BoneWallZdoHealth(DdBoneWallBehaviour wall, float fallback)");
            Assert.Contains("zdo.GetFloat(\"health\", fallback)", helper);
            Assert.Equal(2, CountOccurrences(src, "BoneWallZdoHealth(best,"));

            string walls = SourceLockKit.ExtractMethodBody(src, "private static void DdBoneWalls(Terminal.ConsoleEventArgs args)");
            Assert.Contains("zdoHp.GetFloat(\"health\", hp)", walls);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>拼装件的「填充碰撞盒」影子断言（供正向锁与「锁会咬人」的分歧用例共用一份）。</summary>
        private static void AssertInsideFootprint(BoneWallVisualPiece[] pieces)
        {
            Assert.NotNull(pieces);
            Assert.True(pieces.Length > 0, "拼装表为空");

            foreach (BoneWallVisualPiece piece in pieces)
            {
                Assert.True(BoneWallVisualLayoutRules.IsKnownBonePrefab(piece.PrefabName), "未知拼装件：" + piece.PrefabName);
                Assert.True(piece.TargetLongestMeters > 0f, "件目标尺寸必须为正：" + piece.PrefabName);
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

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
