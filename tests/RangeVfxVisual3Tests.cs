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
    /// 伤害范围可视化波次 · 视觉改造第 3 批（visual3）回归锁：
    /// <list type="number">
    /// <item><b>① 指示器描边实色 + 中间高透明填充</b>：扇/线投影拆两件叠放（填充件低 alpha、描边件实色），
    ///   描边件为填充件子节点（无第二份摆位）、描边网格生成器不写 UV、填充 alpha 落在拍板区间。</item>
    /// <item><b>② 近战演出特效抬到腰部</b>：<see cref="MeleeFxRules.MeleeFxHeight"/> 单源 + 四类消费点存在性；
    ///   地面范围投影（法阵/领域/余留轮廓/引导指示器）**禁**引用该常量（负向锁）。</item>
    /// <item><b>③ 新月细长重做 + 腰部高度</b>：几何单源 <see cref="CrescentWaveRules"/> 的尺寸/站点/朝向语义；
    ///   网格构建器消费单源且不写 UV；两处摆位吃 MeleeFxHeight 且只做 LookRotation（禁额外倾角）。</item>
    /// </list>
    /// 源码锁口径：宿主程序集引用 Unity，测试项目只编 Core ⇒ 读源码文本断言（先剔注释，禁注释满足锁）。
    /// </summary>
    public sealed class RangeVfxVisual3Tests
    {
        // ============================================================================================
        // ① 描边 + 填充（LoL 式双件）
        // ============================================================================================

        [Fact]
        public void ProjectionSkeletonAlpha_IsInsidePlantedBand()
        {
            // 【规格同步 · Stage C】预览改画 skeleton 纹样贴图（纹样自身透空），旧「实心填充 alpha=0」口径作废；
            // 新低透明度单源 AimFeedbackRules.ProjectionSkeletonAlpha 必须落在 [0.35, 0.50]。
            Assert.True(AimFeedbackRules.IsProjectionSkeletonAlphaInBand(AimFeedbackRules.ProjectionSkeletonAlpha),
                "skeleton 投影 alpha 越出拍板区间：" + AimFeedbackRules.ProjectionSkeletonAlpha);
            Assert.Equal(0.35f, AimFeedbackRules.ProjectionSkeletonAlphaMin);
            Assert.Equal(0.5f, AimFeedbackRules.ProjectionSkeletonAlphaMax);
            Assert.True(AimFeedbackRules.IsProjectionSkeletonAlphaInBand(0.35f));
            Assert.True(AimFeedbackRules.IsProjectionSkeletonAlphaInBand(0.5f));
            Assert.False(AimFeedbackRules.IsProjectionSkeletonAlphaInBand(0.01f));
            Assert.False(AimFeedbackRules.IsProjectionSkeletonAlphaInBand(0.15f));
            Assert.False(AimFeedbackRules.IsProjectionSkeletonAlphaInBand(0.51f));
        }

        [Fact]
        public void SourceLock_PreviewUsesSkeletonAreaPieces_NoOutline()
        {
            // 【规格同步 · Stage C】visual4 的「填充件 + 描边件」双件结构被 skeleton 纹样皮肤取代；
            // 三形状各自换共享/缓存网格 + skeleton 贴图，全程不再有 Outline 件。
            string preview = StripComments(ReadRepoText("src", "AimFeedbackPreview.cs"));
            string ensure = ExtractMethodBody(preview, "private void EnsureVisuals()");
            Assert.Contains("_areaGo = NewBareVisual(\"Area\"", ensure);
            Assert.DoesNotContain("Outline", preview);
            Assert.DoesNotContain("NewChildVisual", preview);

            string swap = ExtractMethodBody(preview, "private void SwapAreaMesh(AimShapeSpec shape)");
            Assert.Contains("SoulRingVisual.GetUnitDiscMesh()", swap);
            Assert.Contains("ZoneCircleRules.SkeletonZoneKey", swap);
            Assert.Contains("ZoneCircleRules.SkeletonLineKey", swap);
            Assert.Contains("ZoneCircleRules.SkeletonConeKey", swap);
            Assert.Contains("ProcAssets.GetOrCreateAimPreviewLineMesh()", swap);
            Assert.Contains("ProcAssets.GetOrCreateAimPreviewConeMesh(shape.AngleDeg)", swap);
            Assert.Contains("ZoneCircleTextureLibrary.GetVfxTexture(texKey)", swap);
            Assert.Contains("SoulRingVisual.CreateTintedDiscMaterial(", swap);
            Assert.DoesNotContain("GetOrCreateUnitTorusMesh", swap);
            Assert.DoesNotContain("GetOrCreateConeSectorMesh", swap);
            Assert.DoesNotContain("GetOrCreateLineRibbonMesh", swap);
        }

        [Fact]
        public void SourceLock_AreaUsesSkeletonAlphaAndTint()
        {
            // 【规格同步 · Stage C】投影件 alpha 改吃 ProjectionSkeletonAlpha；目标/落点/射程圈仍吃原 tint alpha。
            string preview = StripComments(ReadRepoText("src", "AimFeedbackPreview.cs"));
            string applyTint = ExtractMethodBody(preview, "private void ApplyTint(Color tint)");
            Assert.Contains("ProcAssets.SetMaterialColor(_areaMat, WithAlpha(tint, AimFeedbackRules.ProjectionSkeletonAlpha))", applyTint);
            Assert.Contains("ProcAssets.SetMaterialColor(_targetMat, tint)", applyTint);
            Assert.Contains("ProcAssets.SetMaterialColor(_aimMat, tint)", applyTint);
            Assert.Contains("ProcAssets.SetMaterialColor(_rangeMat, tint)", applyTint);
            Assert.DoesNotContain("ProjectionFillAlpha", applyTint);
            Assert.DoesNotContain("_outlineMat", preview);
            // 负向：投影件禁回裸 tint（alpha 0.85 会盖过纹样）
            Assert.DoesNotContain("SetMaterialColor(_areaMat, tint)", applyTint);
        }

        [Fact]
        public void SourceLock_OutlineMeshesCarryNoUv()
        {
            // 描边件与填充件同走线框材质（无 UV 纪律）：生成器禁写 UV，预览侧禁出现第二份材质函数。
            // **随动记录（2026-12-05 几何下沉 Core）**：两个描边网格生成器原本在 ProcAssets 里手拼窄带
            // （AddDoubleSidedDiamond / AddOutlineEdge），现已改为只拷贝 Core
            // RangeIndicatorGeometryRules 的顶点/三角（米制、固定带宽、菱形中空）；
            // 形状与带宽的断言从「源码文本存在性」升级为**顶点级几何锁**，见
            // tests/RangeVfxCrescentIndicatorTests（LineRhombus_* / ConeOutline_EdgeBandWidthIsFixedAtAnyDepth）。
            string assets = StripComments(ReadRepoText("src", "ProcAssets.cs"));
            string cone = ExtractMethodBody(assets, "public static Mesh GetOrCreateConeOutlineMesh(float totalAngleDeg, float depthMeters)");
            string line = ExtractMethodBody(assets, "public static Mesh GetOrCreateLineOutlineMesh(float lengthMeters, float halfWidthMeters)");
            Assert.DoesNotContain("SetUVs", cone);
            Assert.DoesNotContain("SetUVs", line);
            Assert.Contains("RangeIndicatorGeometryRules.BuildConeOutline(", cone);
            Assert.Contains("RangeIndicatorGeometryRules.BuildLineRhombus(", line);

            string preview = StripComments(ReadRepoText("src", "AimFeedbackPreview.cs"));
            Assert.DoesNotContain("ProcAssets.GetGlowMaterial(", preview);   // 回退即复发「隐形」
        }

        [Fact]
        public void SourceLock_NewSkinMaterialsAreReleased()
        {
            // 【规格同步 · Stage C】Outline 件移除；投影/目标/落点/射程圈四份实例材质仍统一销毁，
            // 且换形换贴图时旧投影材质即时释放。
            string preview = StripComments(ReadRepoText("src", "AimFeedbackPreview.cs"));
            string destroy = ExtractMethodBody(preview, "private void DestroyVisuals()");
            Assert.Contains("DestroyVisual(ref _areaGo, ref _areaMat, ref _areaFilter);", destroy);
            Assert.Contains("DestroyVisual(ref _targetGo, ref _targetMat, ref _targetFilter);", destroy);
            Assert.Contains("DestroyVisual(ref _aimGo, ref _aimMat, ref _aimFilter);", destroy);
            Assert.Contains("DestroyVisual(ref _rangeGo, ref _rangeMat, ref _rangeFilter);", destroy);
            Assert.DoesNotContain("ref _outline", destroy);
            string swap = ExtractMethodBody(preview, "private void SwapAreaMesh(AimShapeSpec shape)");
            Assert.Contains("UnityEngine.Object.Destroy(_areaMat);", swap);
        }

        // ============================================================================================
        // ② 近战特效腰部高度单源
        // ============================================================================================

        [Fact]
        public void MeleeFxHeight_IsInsideBandAndSane()
        {
            Assert.True(MeleeFxRules.IsInBand(MeleeFxRules.MeleeFxHeight),
                "近战特效高度越出 [0.9,1.1] 拍板区间：" + MeleeFxRules.MeleeFxHeight);
            Assert.Equal(0.9f, MeleeFxRules.MeleeFxHeightMin);
            Assert.Equal(1.1f, MeleeFxRules.MeleeFxHeightMax);
            Assert.True(MeleeFxRules.IsInBand(0.9f));
            Assert.True(MeleeFxRules.IsInBand(1.1f));
            Assert.False(MeleeFxRules.IsInBand(0.89f));
            Assert.False(MeleeFxRules.IsInBand(1.11f));
        }

        [Fact]
        public void MeleeFxHeight_DeclaredExactlyOnceRepoWide()
        {
            // 单源：`MeleeFxHeight` 常量只许在 Core 声明一份；其它文件只能引用（MeleeFxRules.MeleeFxHeight）
            var declaring = new List<string>();
            foreach (string file in SourceFiles("src"))
            {
                string code = StripComments(File.ReadAllText(file, Encoding.UTF8).Replace("\r\n", "\n"));
                if (code.Contains("const float MeleeFxHeight =")) declaring.Add(RelativeToRepo(file));
            }
            Assert.Equal(new[] { "src/Core/MeleeFxRules.cs" }, declaring);
        }

        [Fact]
        public void SourceLock_MeleeClassesConsumeHeightSingleSource()
        {
            // [规格同步 · Stage E] 预设 switch 全换新法阵系 → 不再调用旧挥击视觉类；
            // 旧类体保留且高度仍只吃 MeleeFxHeight 单源（DdShieldVfx 首摆/跟随两处）；锁面改为
            // 「switch 零旧调用 + 旧类体单源不丢 + 旧手写字面量不复活」。
            string fx = StripComments(ReadRepoText("src", "SoulSkillFx.cs"));
            string preset = ExtractMethodBody(fx, "public static void SpawnPresetVfx(");
            Assert.DoesNotContain("DdConeSweepVfx.Spawn(", preset);
            Assert.DoesNotContain("DdSlashArcVfx.Spawn(", preset);
            Assert.DoesNotContain("DdPierceThrustVfx.Spawn(", preset);
            Assert.DoesNotContain("DdShieldVfx.Spawn(", preset);

            Assert.Contains("public sealed class DdConeSweepVfx", fx);
            Assert.Contains("public sealed class DdShieldVfx", fx);
            string shieldSpawn = ExtractMethodBody(fx,
                "public static void Spawn(Player caster, Vector3 forward, Color color, float scale, float duration)");
            Assert.Contains("caster.transform.position + Vector3.up * MeleeFxRules.MeleeFxHeight", shieldSpawn);
            Assert.Contains("_follow.position + Vector3.up * MeleeFxRules.MeleeFxHeight", fx);

            // 负向：旧手写字面量必须绝迹（0.25f 贴地 / 1.15f / 1.12f 胸口）
            Assert.DoesNotContain("DdConeSweepVfx.Spawn(origin + Vector3.up * 0.25f", fx);
            Assert.DoesNotContain("Vector3.up * 1.15f, fwd, color, 1.85f", fx);
            Assert.DoesNotContain("Vector3.up * 1.12f", fx);
        }

        [Fact]
        public void SourceLock_GroundProjectionsStayFlat()
        {
            // 地面范围投影语义（法阵/领域边界/余留轮廓/引导指示器/脉冲环）**禁**吃 MeleeFxHeight：
            // 它们的高度口径是贴地间隙 RangeVfxBudgetRules.GroundGapMeters，抬高会让「地上这一片」变成「悬空的圈」。
            string fx = StripComments(ReadRepoText("src", "SoulSkillFx.cs"));
            string seal = ExtractMethodBody(fx, "public static void Spawn(Vector3 pos, Color color, float radius, float duration)");
            Assert.DoesNotContain("MeleeFxHeight", seal);
            Assert.Contains("Vector3.up * 0.06f", seal);   // 法阵贴地间隙维持原值

            string rangeVfx = StripComments(ReadRepoText("src", "RangeVfx.cs"));
            Assert.DoesNotContain("MeleeFxHeight", rangeVfx);
            Assert.Contains("RangeVfxBudgetRules.GroundGapMeters", rangeVfx);

            string channel = StripComments(ReadRepoText("src", "ChannelRangeVfx.cs"));
            Assert.DoesNotContain("MeleeFxHeight", channel);

            // Core 名单对账：贴地类名单必须覆盖这四类，且与抬高名单不重叠
            foreach (string name in MeleeFxRules.GroundProjectionClasses)
            {
                Assert.DoesNotContain(name, MeleeFxRules.RaisedClasses);
            }
            Assert.Contains("DdSealVfx", MeleeFxRules.GroundProjectionClasses);
            Assert.Contains("DdRangeLingerVfx", MeleeFxRules.GroundProjectionClasses);
            Assert.Contains("DdZoneBoundaryVfx", MeleeFxRules.GroundProjectionClasses);
        }

        [Fact]
        public void SourceLock_ChainArcIsNotRaised()
        {
            // 链弧 = 两个世界坐标点之间的能量链接（不是武器轨迹）⇒ 保持原高度不易被误抬。
            // 判断依据写进 Core 名单注释；这里钉「它没有吃 MeleeFxHeight」。
            string fx = StripComments(ReadRepoText("src", "SoulSkillFx.cs"));
            int cls = fx.IndexOf("public sealed class DdChainArcVfx", StringComparison.Ordinal);
            Assert.True(cls > 0, "找不到 DdChainArcVfx");
            string body = fx.Substring(cls, Math.Min(6000, fx.Length - cls));
            Assert.DoesNotContain("MeleeFxHeight", body);
        }

        // ============================================================================================
        // ③ 新月细长重做 + 腰部高度
        // ============================================================================================

        [Fact]
        public void Crescent_ProfileMatchesRework()
        {
            // **随动记录（2026-12-05 弧带重做）**：旧口径「横向 1.4m / 竖直 0.5m / 弧深 0.28m / 13 站点 + 竖直薄带」
            // 端内实测是一块白板/领结，尘改判为「细弧带月牙（参考图）」⇒ 参数换成
            // 弦长 1.4m（竖直）/ 拱高 0.5m（横向）/ R=0.74m / 半张角 ≈71° / 带厚 tmax 0.12m 收尖 / 板厚 0.05m / 碗深 0.12m。
            // 本锁只保留「这份 profile 的常量与单调性」这层，几何轮廓（包围盒/镂空/厚度/颜色/朝向）
            // 全部落到顶点级新锁 tests/RangeVfxCrescentIndicatorTests。
            Assert.Equal(1.4f, CrescentWaveRules.ChordMeters, 4);
            Assert.Equal(0.5f, CrescentWaveRules.SagittaMeters, 4);
            Assert.Equal(0.74f, CrescentWaveRules.RadiusMeters, 4);
            Assert.InRange(CrescentWaveRules.HalfAngleDeg, 71.0f, 71.2f);
            Assert.True(CrescentWaveRules.StationCount >= 17, "站点太少会把弧带画成折线");
            Assert.True(CrescentWaveRules.IsProfileSane());

            // 站点角度单调递增（中心线不许打结），越界显式无效（构建器据此中止，不静默错形）
            float prev = float.MinValue;
            for (int i = 0; i < CrescentWaveRules.StationCount; i++)
            {
                Assert.True(CrescentWaveRules.IsValidStation(i));
                float theta = CrescentWaveRules.StationTheta(i);
                Assert.True(theta > prev, "站点角度非单调：i=" + i);
                prev = theta;
            }
            Assert.False(CrescentWaveRules.IsValidStation(-1));
            Assert.False(CrescentWaveRules.IsValidStation(CrescentWaveRules.StationCount));

            // 两端尖角：y = ±半弦、带厚 → 0；弧顶：y = 0、带厚 = tmax
            Assert.Equal(CrescentWaveRules.ChordMeters * 0.5f,
                CrescentWaveRules.CenterlineY(CrescentWaveRules.HalfAngleRad), 4);
            Assert.Equal(-CrescentWaveRules.ChordMeters * 0.5f,
                CrescentWaveRules.CenterlineY(-CrescentWaveRules.HalfAngleRad), 4);
            Assert.Equal(0f, CrescentWaveRules.CenterlineY(0f), 5);
            Assert.Equal(0f, CrescentWaveRules.ThicknessAt(CrescentWaveRules.HalfAngleRad), 4);
            Assert.Equal(CrescentWaveRules.MaxThicknessMeters, CrescentWaveRules.ThicknessAt(0f), 4);
        }

        [Fact]
        public void SourceLock_CrescentMeshConsumesProfileSingleSource()
        {
            // **随动记录（2026-12-05 弧带重做）**：本锁原名同一签名 "CreateCrescentMesh()"；现在构建器带基色参数
            // （顶点色需要元素色），且顶点生成整体搬进 Core ⇒ 断言从「按站点挤出」升级为
            // 「宿主只拷贝 Core 的顶点表/三角表/顶点色」（派单口径：宿主不再是形状作者）。
            string proj = StripComments(ReadRepoText("src", "SkillProjectiles.cs"));
            string mesh = ExtractMethodBody(proj, "private static Mesh CreateCrescentMesh(Color baseColor)");
            // 正锁：顶点/三角/顶点色三样都吃单源
            Assert.Contains("CrescentWaveRules.BuildVertices(baseColor.r, baseColor.g, baseColor.b)", mesh);
            Assert.Contains("CrescentWaveRules.BuildTriangles()", mesh);
            Assert.Contains("mesh.SetColors(", mesh);
            // 无 UV（线框材质纪律）
            Assert.DoesNotContain("SetUVs", mesh);
            // 负向：旧「大拱环」参数必须绝迹（外径 1.0 / 内径 0.52 / 张角 1.45）
            Assert.DoesNotContain("halfAngle", mesh);
            Assert.DoesNotContain("float inner = 0.52f", mesh);
            Assert.DoesNotContain("float outer = 1.0f", mesh);
            // 负向：v2「竖直薄带站点挤出」也必须绝迹
            Assert.DoesNotContain("StationX", mesh);
            Assert.DoesNotContain("EdgeY", mesh);
            // 负向：宿主侧不许再出现手工三角拼装（形状只在 Core）
            Assert.DoesNotContain("tris.Add(", mesh);
        }

        [Fact]
        public void SourceLock_CrescentSpawnsAtWaistAndFacesForward()
        {
            // ① SpawnCrescent：腰部高度 + 米制缩放 + 只做 LookRotation（禁额外倾角）
            string proj = StripComments(ReadRepoText("src", "SkillProjectiles.cs"));
            string spawn = ExtractMethodBody(proj,
                "public static void SpawnCrescent(Player player, SoulState soul, LearnedSkill skill, float speed, float radius)");
            // **随动记录（2026-12-05 月牙定高平飞）**：原断言靶面是宿主字面量
            // `Vector3.up * MeleeFxRules.MeleeFxHeight` 与 `Quaternion.LookRotation(player.transform.forward, …)`。
            // 端内缺陷「月牙从脚底飞出」把起手高度与朝向都收进 Core 单源（CrescentFlightRules.LaunchPosition
            // + DdHorizontalAim.Flatten，俯仰不再污染 y 与前移），**语义不变**（腰高 1.0m + 只做 LookRotation），
            // 故断言改为「吃单源」；真值/每帧定高的行为锁见 tests/RangeVfxCrescentFlightTests。
            Assert.Contains("CrescentFlightRules.LaunchPosition(", spawn);
            Assert.Contains("Quaternion.LookRotation(flatFwd, Vector3.up)", spawn);
            Assert.Contains("go.transform.localScale = Vector3.one", spawn);
            // 负向：旧的大小/高度/额外欧拉角必须绝迹
            Assert.DoesNotContain("new Vector3(2.4f, 1.9f, 2.4f)", spawn);
            Assert.DoesNotContain("Vector3.up * 1.15f", spawn);
            Assert.DoesNotContain("Quaternion.Euler", spawn);

            // ② 通用弹道 isCrescent 分支同口径（腰部 y + 米制缩放，禁旧 2.0 系数/0.8 压扁）
            string comp = StripComments(ReadRepoText("src", "SkillPrimitiveComponents.cs"));
            // **随动记录（2026-12-05 melee-empower-qi S2）**：签名新增可选参（void→bool），锁钡点改前缀；
            // 月牙分支的腰部 y / 米制缩放断言一字未动（launch 剑气另一支，不影响既有月牙）。
            string single = ExtractMethodBody(comp, "private static bool SpawnSingle(");
            // **随动记录（2026-12-05 月牙定高平飞）**：起手 y 改吃 Core 单源 LaunchHeightWorld（同值 1.0m 相对脚底）。
            Assert.Contains("spawnPos.y = CrescentFlightRules.LaunchHeightWorld(ctx.Origin.y)", single);
            // **随动记录（联机表现 C · Wave 2 批 B）**：造型段整体抽到单源 SkillProjectileVisualBuilder（本地/远端共用），
            // 月牙米制缩放断言随靶面迁到 builder（语义不变：只吃 vfxScale 的 0.8~1.8 夹值，禁旧 2.0 系数/0.8 压扁）。
            string builder = StripComments(ReadRepoText("src", "SkillProjectileVisualBuilder.cs"));
            Assert.Contains("root.transform.localScale = Vector3.one * cs", builder);
            Assert.DoesNotContain("cs * 0.8f", builder);
            Assert.DoesNotContain("2.0f * Mathf.Clamp(vfxScale", builder);
        }

        [Fact]
        public void SourceLock_CrescentMeshStillSharedAcrossConsumers()
        {
            // 几何单源：三处消费点都取共享网格，禁各自再造一份新月
            string proj = StripComments(ReadRepoText("src", "SkillProjectiles.cs"));
            Assert.Contains("internal static Mesh GetOrCreateCrescentMesh()", proj);
            string fx = StripComments(ReadRepoText("src", "SoulSkillFx.cs"));
            Assert.Contains("SkillProjectiles.GetOrCreateCrescentMesh()", fx);
            // 随动记录（联机表现 C · Wave 2 批 B）：通用弹道消费点随造型段迁到单源 SkillProjectileVisualBuilder
            string comp = StripComments(ReadRepoText("src", "SkillProjectileVisualBuilder.cs"));
            Assert.Contains("SkillProjectiles.GetOrCreateCrescentMesh()", comp);
        }

        [Fact]
        public void SourceLock_LineLingerStaysFlatOnGround()
        {
            // 顺带排查结论（端内「从手到地面竖直白楔片」）：那是旧月牙弹道（XY 大拱环 + 2.4 倍缩放），
            // 不是线带余留。线带余留本身是贴地的：y = 贴地间隙 + 十字半跨×压扁×带宽，且 y 缩放被 LineYSquash 压扁。
            string rangeVfx = StripComments(ReadRepoText("src", "RangeVfx.cs"));
            string spawnFor = ExtractMethodBody(rangeVfx,
                "public static void SpawnFor(SkillExecutionContext ctx, Color color, Vector3 impactPoint)");
            Assert.Contains("RangeVfxBudgetRules.GroundGapMeters", spawnFor);
            Assert.Contains("AimFeedbackRules.LineCrossHalfSpan * AimFeedbackRules.LineYSquash * shape.Width", spawnFor);
            Assert.Contains("new Vector3(shape.Width, shape.Width * AimFeedbackRules.LineYSquash, shape.Length)", spawnFor);
            // 负向：线形余留禁出现第二个 y 常量（MeleeFxHeight 或字面量抬升）
            Assert.DoesNotContain("MeleeFxHeight", spawnFor);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static IEnumerable<string> SourceFiles(string relativeDir)
        {
            string dir = Path.Combine(RepoRoot(), relativeDir);
            foreach (string file in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string parent = Path.GetDirectoryName(file) ?? "";
                if (parent.IndexOf("obj", StringComparison.OrdinalIgnoreCase) >= 0
                    || parent.IndexOf("bin", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                yield return file;
            }
        }

        private static string RelativeToRepo(string absolutePath)
        {
            string root = RepoRoot();
            string full = Path.GetFullPath(absolutePath);
            string rel = full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? full.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, '/')
                : full;
            return rel.Replace('\\', '/');
        }

        /// <summary>计数；<paramref name="atLeast"/> 为 true 时断言 ≥。</summary>
        private static int CountOf(string text, string needle, int atLeast = 0)
        {
            int count = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) break;
                count++;
                at = hit + needle.Length;
            }
            if (atLeast == 0) Assert.True(count >= 1, "未找到：" + needle);
            return count;
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ReadRepoText(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
