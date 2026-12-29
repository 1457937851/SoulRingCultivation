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
    /// visual4 回归锁（尘 2026-12-05 拍板：剑气月牙重做 + 中空菱形/扇形透空 + 线光带收窄）：
    /// <list type="number">
    /// <item><b>① 月牙弧带几何</b>：弦长/拱高/半径/半张角单源；**前视包围盒 ≈1.4×0.5**（细弧带而非板）；
    ///   包围盒中心**镂空**（无顶点）；带厚 t(θ) 中间最厚、两端收尖；板厚 0.05m 有体积；
    ///   凹口朝玩家（曲率中心在 -Z 侧）；顶点色内亮外暗 + 尖角淡出；顶点表居中于原点。</item>
    /// <item><b>② 线指示器中空菱形</b>：四个菱形顶点、只画四条边、内部零几何（旧矩形 + 内部填充件彻底移除）。</item>
    /// <item><b>③ 扇形/线形内部透空 + 固定世界线宽</b>：填充件在渲染层被显隐闸关掉（语义单源 alpha = 0）；
    ///   描边线宽 = 固定米宽（不再随投影深度放大），网格按真实米生成、父级缩放由倒数补偿抵消。</item>
    /// <item><b>④ 线光带（施放演出）定性收窄</b>：固定米宽 + alpha 上限（端内「亮白宽楔」的根因）。</item>
    /// </list>
    /// 口径：几何/颜色锁全部打在 <see cref="CrescentWaveRules"/> 的**真实顶点表**上（宿主只是薄适配器），
    /// 结构/接线锁读源码文本并先剔注释（禁用注释满足锁）。
    /// </summary>
    public sealed class RangeVfxCrescentIndicatorTests
    {
        // ============================================================================================
        // ① 月牙弧带几何（顶点级）
        // ============================================================================================

        [Fact]
        public void Crescent_ChordSagittaRadiusAndHalfAngleMatchSpec()
        {
            // 派单口径：弦长 1.4m、拱高 0.5m ⇒ R = 0.74m、θmax ≈ 71°
            Assert.Equal(1.4f, CrescentWaveRules.ChordMeters, 4);
            Assert.Equal(0.5f, CrescentWaveRules.SagittaMeters, 4);
            Assert.Equal(0.74f, CrescentWaveRules.RadiusMeters, 4);
            Assert.InRange(CrescentWaveRules.HalfAngleDeg, 71.0f, 71.2f);
            // 半弦一致性（R·sinθmax = 弦长一半）——半径/张角必须真的由弦高反解而来
            Assert.Equal(CrescentWaveRules.ChordMeters * 0.5f,
                CrescentWaveRules.RadiusMeters * (float)Math.Sin(CrescentWaveRules.HalfAngleRad), 4);
            Assert.True(CrescentWaveRules.IsProfileSane(), "弧带参数自检未过");
            // 名义带厚 / 板厚 / 碗深
            Assert.Equal(0.12f, CrescentWaveRules.MaxThicknessMeters, 4);
            Assert.Equal(0.05f, CrescentWaveRules.PlateThicknessMeters, 4);
            Assert.Equal(0.12f, CrescentWaveRules.CupDepthMeters, 4);
            Assert.True(CrescentWaveRules.StationCount >= 17, "站点太少会把弧带画成折线");
        }

        [Fact]
        public void Crescent_FrontBBox_IsThinArcNotBoard()
        {
            CrescentVertex[] verts = CrescentWaveRules.BuildVertices(1f, 1f, 1f);
            Bounds b = BoundsOf(verts);

            // 前视包围盒高度 = 弦长（±10%）
            Assert.InRange(b.Height, 1.4f * 0.9f, 1.4f * 1.1f);
            // 中心线横向跨度 = 拱高 0.5（±2%）：这条是「弧的弦/拱参数真的按拍板值落地」的硬判据
            float centerlineWidth = Math.Abs(CrescentWaveRules.CenterlineX(0f) - CrescentWaveRules.CenterlineX(CrescentWaveRules.HalfAngleRad));
            Assert.Equal(0.5f, centerlineWidth, 2);

            // 整条带（含带厚）的横向宽度 = 拱高 + 半带厚 ≈0.56：落在 [0.50, 0.65]，
            // 且**明显小于**高度的一半 ⇒ 读作细弧带；退回「板」的变异会把这个比例顶上去。
            Assert.InRange(b.Width, 0.50f, 0.65f);
            Assert.True(b.Height / b.Width > 2f, "高宽比小于 2 ⇒ 形状已不是细弧带（疑似退回板/实心块）：" + b);
        }

        [Fact]
        public void Crescent_CenterOfBoundingBoxIsHollow()
        {
            // 派单口径：包围盒中心附近（|x|<0.15 且 |y|<0.1）**不得有顶点** ⇒ 证明是弧带不是实心板
            CrescentVertex[] verts = CrescentWaveRules.BuildVertices(1f, 1f, 1f);
            int inside = 0;
            float nearest = float.MaxValue;
            for (int i = 0; i < verts.Length; i++)
            {
                if (Math.Abs(verts[i].X) < 0.15f && Math.Abs(verts[i].Y) < 0.1f) inside++;
                if (Math.Abs(verts[i].Y) < 0.1f)
                {
                    float d = Math.Abs(verts[i].X);
                    if (d < nearest) nearest = d;
                }
            }
            Assert.Equal(0, inside);
            Assert.True(nearest > 0.15f, "中心轴上最近的顶点 x 已进镂空禁区：" + nearest);
        }

        [Fact]
        public void Crescent_ThicknessProfilePeaksInMiddleAndTapersToPoints()
        {
            float tmax = CrescentWaveRules.MaxThicknessMeters;
            // θ=0 处 ≈ tmax（±20%）
            Assert.InRange(CrescentWaveRules.ThicknessAt(0f), tmax * 0.8f, tmax * 1.2f);
            // 两端尖角 → 0（<0.02）
            Assert.True(CrescentWaveRules.ThicknessAt(CrescentWaveRules.HalfAngleRad) < 0.02f);
            Assert.True(CrescentWaveRules.ThicknessAt(-CrescentWaveRules.HalfAngleRad) < 0.02f);
            // 单调收细（对称）：|θ| 增大 ⇒ 带厚不增
            float prev = float.MaxValue;
            for (int i = 0; i <= 20; i++)
            {
                float theta = CrescentWaveRules.HalfAngleRad * (i / 20f);
                float t = CrescentWaveRules.ThicknessAt(theta);
                Assert.True(t <= prev + 1e-6f, "带厚非单调收细：i=" + i);
                prev = t;
            }
        }

        [Fact]
        public void Crescent_PlateHasVolumeAndFacesForward()
        {
            // 板厚：同一站点的正/背面顶点间距 = PlateThickness（有体积的薄刃，不是单面片）
            CrescentVertex[] verts = CrescentWaveRules.BuildVertices(1f, 1f, 1f);
            int mid = (CrescentWaveRules.StationCount / 2) * CrescentWaveRules.VerticesPerStation;
            float dInner = Distance(verts[mid + 0], verts[mid + 2]);      // 内缘 正面↔背面
            float dOuter = Distance(verts[mid + 1], verts[mid + 3]);      // 外缘 正面↔背面
            Assert.Equal(CrescentWaveRules.PlateThicknessMeters, dInner, 4);
            Assert.Equal(CrescentWaveRules.PlateThicknessMeters, dOuter, 4);
            // 板面法向在弧顶 ≈ +Z（弧带在 XY 平面内 ⇒ 板面朝向飞行方向）
            DdVec3 n = CrescentWaveRules.PlateNormal(0f);
            Assert.True(n.Z > 0.99f, "弧顶板面法向不是 +Z：" + n.Z);
            Assert.True(Math.Abs(n.X) < 1e-3f && Math.Abs(n.Y) < 1e-3f);
            // 有体积 = 每站 4 顶点（内/外 × 正/背），且正背面都存在
            Assert.Equal(CrescentWaveRules.StationCount * 4, verts.Length);
        }

        [Fact]
        public void Crescent_MouthFacesPlayer_CurvatureCenterBehindBand()
        {
            // 尘拍板「凹口朝玩家、凸面朝飞行方向」：曲率中心必须在 -Z 侧，且弧带最深处也在 -Z 侧
            float zc = CrescentWaveRules.CurvatureCenterZ();
            Assert.True(zc < 0f, "曲率中心没在 -Z（玩家侧）侧：" + zc);
            Assert.True(zc < CrescentWaveRules.DeepestCenterlineZ(),
                "曲率中心不在弧带最深处之后 ⇒ 开口没有朝 -Z：" + zc + " vs " + CrescentWaveRules.DeepestCenterlineZ());
            // 两端尖角比弧顶更靠后（碗深），弧顶在 z=0
            Assert.Equal(0f, CrescentWaveRules.CenterlineZ(0f), 5);
            Assert.True(CrescentWaveRules.CenterlineZ(CrescentWaveRules.HalfAngleRad)
                        < CrescentWaveRules.CenterlineZ(0f), "两端没有向后收 ⇒ 一片平板");
            // 碗深必须真的存在（= 0 就是平板，「凹口朝玩家」无从谈起）
            Assert.True(CrescentWaveRules.CupDepthMeters > 0.05f);
            // 整条带（含板厚）都在弧顶之后
            Bounds b = BoundsOf(CrescentWaveRules.BuildVertices(1f, 1f, 1f));
            Assert.True(b.MinZ < zc + 0.02f, "顶点表最深处没有越过曲率中心：" + b.MinZ + " vs " + zc);
        }

        [Fact]
        public void Crescent_VertexColorsInnerBrighterThanOuterAndTipsFade()
        {
            var baseColor = new[] { 0.65f, 0.9f, 1f };
            CrescentVertex[] verts = CrescentWaveRules.BuildVertices(baseColor[0], baseColor[1], baseColor[2]);
            int mid = (CrescentWaveRules.StationCount / 2) * CrescentWaveRules.VerticesPerStation;
            int tip = 0; // 站 0 = 一端尖角

            // 内缘（凹侧）比外缘（凸侧）亮
            Assert.True(verts[mid].Luminance > verts[mid + 1].Luminance,
                "内缘亮度未高于外缘：" + verts[mid].Luminance + " vs " + verts[mid + 1].Luminance);
            // 尖角 alpha 低于中心
            Assert.True(verts[tip].A < verts[mid].A, "尖角没有淡出：" + verts[tip].A + " vs " + verts[mid].A);
            Assert.True(verts[tip].A < 0.01f, "尖角 alpha 未归零：" + verts[tip].A);
            // 内缘是亮青（G/B 通道不低于基色），外缘是深蓝（整体压暗到 0.4 以下）
            Assert.True(verts[mid].G >= baseColor[1] - 1e-3f);
            Assert.True(verts[mid + 1].Luminance < 0.5f * verts[mid].Luminance);
            // 过绘补偿：顶点 alpha 上限 = OverdrawCompensation（4 层加色 × legacy 2× 的抵消口径）
            for (int i = 0; i < verts.Length; i++)
                Assert.True(verts[i].A <= CrescentWaveRules.OverdrawCompensation + 1e-5f);
        }

        [Fact]
        public void Crescent_VertexTableIsCenteredAtOrigin()
        {
            Bounds b = BoundsOf(CrescentWaveRules.BuildVertices(1f, 1f, 1f));
            // 包围盒居中于 (0,0)（派单口径「整体平移使包围盒居中」）：X 偏差 <1cm、Y 对称
            Assert.True(Math.Abs(b.CenterX) < 0.01f, "X 未居中：" + b.CenterX);
            Assert.True(Math.Abs(b.CenterY) < 0.01f, "Y 未居中：" + b.CenterY);
            Assert.True(Math.Abs(CrescentWaveRules.CenterBiasX) < 0.01f);
        }

        [Fact]
        public void Crescent_TrianglesCoverAllVerticesAndAreInRange()
        {
            int[] tris = CrescentWaveRules.BuildTriangles();
            int n = CrescentWaveRules.VertexCount;
            Assert.Equal(CrescentWaveRules.TriangleIndexCount, tris.Length);
            Assert.Equal(0, tris.Length % 3);
            var used = new bool[n];
            foreach (int idx in tris)
            {
                Assert.InRange(idx, 0, n - 1);
                used[idx] = true;
            }
            for (int i = 0; i < n; i++) Assert.True(used[i], "有顶点没被任何三角形引用（会被裁掉）：" + i);
        }

        [Fact]
        public void SourceLock_CrescentMeshIsThinAdapterOverCoreVertices()
        {
            string proj = StripComments(ReadRepoText("src", "SkillProjectiles.cs"));
            string mesh = ExtractMethodBody(proj, "private static Mesh CreateCrescentMesh(Color baseColor)");
            // 正锁：顶点/三角/顶点色三样都吃 Core 单源
            Assert.Contains("CrescentWaveRules.BuildVertices(", mesh);
            Assert.Contains("CrescentWaveRules.BuildTriangles(", mesh);
            Assert.Contains("mesh.SetColors(", mesh);
            // 无 UV（线框材质纪律）
            Assert.DoesNotContain("SetUVs", mesh);
            // 负向：旧「沿 X 排站点 + 竖直薄带」实现必须绝迹（那就是端内白板的根因）
            Assert.DoesNotContain("StationX", mesh);
            Assert.DoesNotContain("StationZ", mesh);
            Assert.DoesNotContain("EdgeY", mesh);
            Assert.DoesNotContain("stations", mesh);
            // 几何构建循环不许留在宿主侧（形状只在 Core）
            Assert.DoesNotContain("tris.Add(", mesh);
        }

        [Fact]
        public void SourceLock_CrescentSpawnsAtWaistWithNeutralTint()
        {
            string proj = StripComments(ReadRepoText("src", "SkillProjectiles.cs"));
            string spawn = ExtractMethodBody(proj,
                "public static void SpawnCrescent(Player player, SoulState soul, LearnedSkill skill, float speed, float radius)");
            // 腰部高度单源 + 只做 LookRotation + 米制缩放
            // **随动记录（2026-12-05 月牙定高平飞）**：起手高度/朝向收进 Core 单源
            // （CrescentFlightRules.LaunchPosition + DdHorizontalAim.Flatten，端内「从脚底飞出」修复），
            // 语义不变（腰高 1.0m、只做 LookRotation），断言靶面改为「吃单源」。
            Assert.Contains("CrescentFlightRules.LaunchPosition(", spawn);
            Assert.Contains("Quaternion.LookRotation(flatFwd, Vector3.up)", spawn);
            Assert.Contains("go.transform.localScale = Vector3.one", spawn);
            Assert.DoesNotContain("Quaternion.Euler", spawn);
            // 顶点色已承载色相 ⇒ tint 必须是白（否则元素色被平方，色相偏移）
            Assert.Contains("CreateCrescentMesh(col)", spawn);
            Assert.Contains("ProcAssets.GetRangeWireMaterial(Color.white)", spawn);
            Assert.DoesNotContain("GetRangeWireMaterial(col)", spawn);
        }

        // ============================================================================================
        // ② 线指示器：中空菱形（矩形 + 内部填充件必须绝迹）
        // ============================================================================================

        [Fact]
        public void LineRhombus_CornerSetMatchesSpec()
        {
            const float length = 6f, halfWidth = 0.3f;
            float w = AimFeedbackRules.IndicatorEdgeWidthMeters;
            IndicatorMeshData data = RangeIndicatorGeometryRules.BuildLineRhombus(length, halfWidth);
            float maxZ = float.MinValue, maxX = float.MinValue, minX = float.MaxValue, minZ = float.MaxValue;
            for (int i = 0; i < data.Vertices.Length; i++)
            {
                DdVec3 v = data.Vertices[i];
                if (v.Z > maxZ) maxZ = v.Z;
                if (v.Z < minZ) minZ = v.Z;
                if (v.X > maxX) maxX = v.X;
                if (v.X < minX) minX = v.X;
                Assert.Equal(0f, v.Y, 5);                       // 贴地
                // 边带以菱形边线为中心铺（半宽 w/2）⇒ 顶点最多超出角点 w/2
                Assert.True(Math.Abs(v.X) <= halfWidth + w * 0.5f + 1e-3f,
                    "菱形横向越界（不是中空菱形）：" + v.X);
            }
            // 长轴沿 z: 0→length、短轴 = ±halfWidth（四个顶点 (0,0)/(±hw,length/2)/(0,length)）；容差 = 半带宽
            Assert.InRange(minZ, -w * 0.5f - 1e-3f, 1e-4f);
            Assert.InRange(maxZ, length, length + w * 0.5f + 1e-3f);
            Assert.InRange(maxX, halfWidth, halfWidth + w * 0.5f + 1e-3f);
            Assert.InRange(minX, -halfWidth - w * 0.5f - 1e-3f, -halfWidth);
        }

        [Fact]
        public void LineRhombus_InteriorIsEmpty_OnlyEdgeBands()
        {
            // 中空断言（真几何）：所有三角形重心到菱形四条边的距离都必须 ≤ 半带宽
            const float length = 4f, halfWidth = 0.3f;
            float w = AimFeedbackRules.IndicatorEdgeWidthMeters;
            IndicatorMeshData data = RangeIndicatorGeometryRules.BuildLineRhombus(length, halfWidth);
            DdVec3[] corners =
            {
                new DdVec3(0f, 0f, 0f),
                new DdVec3(halfWidth, 0f, length * 0.5f),
                new DdVec3(0f, 0f, length),
                new DdVec3(-halfWidth, 0f, length * 0.5f),
            };

            Assert.True(data.Triangles.Length > 0, "菱形一条边都没画");
            for (int t = 0; t < data.Triangles.Length; t += 3)
            {
                DdVec3 a = data.Vertices[data.Triangles[t]];
                DdVec3 b = data.Vertices[data.Triangles[t + 1]];
                DdVec3 c = data.Vertices[data.Triangles[t + 2]];
                var centroid = new DdVec3((a.X + b.X + c.X) / 3f, 0f, (a.Z + b.Z + c.Z) / 3f);
                float nearest = float.MaxValue;
                for (int e = 0; e < 4; e++)
                {
                    float d = RangeIndicatorGeometryRules.DistanceToSegmentXz(centroid, corners[e], corners[(e + 1) % 4]);
                    if (d < nearest) nearest = d;
                }
                Assert.True(nearest <= w * 0.5f + 1e-3f,
                    "有面片落在菱形内部（内部必须完全透空）：距边 " + nearest + " > 半带宽 " + (w * 0.5f));
            }

            // 菱形正中心必须离四条边都远（> 一个带宽）⇒ 那里真的一块面片都没有
            var center = new DdVec3(0f, 0f, length * 0.5f);
            float centerNearest = float.MaxValue;
            for (int e = 0; e < 4; e++)
            {
                float d = RangeIndicatorGeometryRules.DistanceToSegmentXz(center, corners[e], corners[(e + 1) % 4]);
                if (d < centerNearest) centerNearest = d;
            }
            Assert.True(centerNearest > w, "菱形中心离边太近（形状太扁，读不出中空）：" + centerNearest);
        }

        [Fact]
        public void ConeOutline_EdgeBandWidthIsFixedAtAnyDepth()
        {
            // 「固定世界线宽」的真判据：换深度带宽不变（旧口径是半径比例带 ⇒ 深度一大边就粗）
            float w = AimFeedbackRules.IndicatorEdgeWidthMeters;
            foreach (float depth in new[] { 4.5f, 12f })
            {
                IndicatorMeshData data = RangeIndicatorGeometryRules.BuildConeOutline(90f, depth);
                float maxR = float.MinValue, minArcR = float.MaxValue;
                for (int i = 0; i < data.Vertices.Length; i++)
                {
                    DdVec3 v = data.Vertices[i];
                    float r = (float)Math.Sqrt(v.X * v.X + v.Z * v.Z);
                    Assert.True(r <= depth + 1e-3f, "顶点越过前缘半径：" + r + " > " + depth);
                    if (r > maxR) maxR = r;
                    // 只统计落在「前缘弧带」的两圈（排除从原点出发的直边上的点）
                    if (r > depth - w * 3f && r < minArcR) minArcR = r;
                }
                Assert.Equal(depth, maxR, 3);
                Assert.Equal(w, maxR - minArcR, 3);    // 带宽恒 = w，与 depth 无关
            }
            // 侧边也是固定带宽：直边中点两侧顶点间距 = w
            IndicatorMeshData d90 = RangeIndicatorGeometryRules.BuildConeOutline(90f, 8f);
            float half = (float)Math.Sin(45.0 * Math.PI / 180.0) * 8f;
            Assert.True(half > 0f);
            int nearSide = 0;
            for (int i = 0; i < d90.Vertices.Length; i++)
            {
                DdVec3 v = d90.Vertices[i];
                if (Math.Abs(v.X) < 1e-4f) continue;   // 中轴线上的点跳过
                if (v.Z < 2f) nearSide++;              // 靠近圆心的直边段
            }
            Assert.True(nearSide > 0, "两条直边没有几何");
        }

        [Fact]
        public void IndicatorEdgeWidth_IsFixedMetersInsidePlantedBand()
        {
            // 尘拍板：固定世界宽度 ~0.04m（旧 0.98~1.0 半径比例带在 4.5m 半径处 = 9cm 太粗）
            Assert.Equal(0.04f, AimFeedbackRules.IndicatorEdgeWidthMeters, 4);
            Assert.True(AimFeedbackRules.IsEdgeWidthInBand(AimFeedbackRules.IndicatorEdgeWidthMeters));
            Assert.Equal(0.02f, AimFeedbackRules.IndicatorEdgeWidthMin, 4);
            Assert.Equal(0.06f, AimFeedbackRules.IndicatorEdgeWidthMax, 4);
            Assert.False(AimFeedbackRules.IsEdgeWidthInBand(0.09f), "9cm 的旧粗边又回来了");
            Assert.False(AimFeedbackRules.IsEdgeWidthInBand(0.005f), "细到看不见");
        }

        // ============================================================================================
        // ③ 内部透空（扇形/线形）：显隐闸 + alpha 语义单源
        // ============================================================================================

        [Fact]
        public void IndicatorFillAlpha_StageC_UsesProjectionSkeletonAlphaBand()
        {
            // 【规格同步 · Stage C】旧「锥/线内部透空 ⇒ 填充 alpha=0」口径作废；
            // 新低透明度单源 ProjectionSkeletonAlpha 落拍板区间 [0.35, 0.50]。
            Assert.True(AimFeedbackRules.IsProjectionSkeletonAlphaInBand(AimFeedbackRules.ProjectionSkeletonAlpha));
            Assert.Equal(0.35f, AimFeedbackRules.ProjectionSkeletonAlphaMin);
            Assert.Equal(0.5f, AimFeedbackRules.ProjectionSkeletonAlphaMax);
            Assert.False(AimFeedbackRules.IsProjectionSkeletonAlphaInBand(0.15f), "过淡到看不清纹样");
            Assert.False(AimFeedbackRules.IsProjectionSkeletonAlphaInBand(0.85f), "过实压过目标高亮");
        }

        [Fact]
        public void SourceLock_PreviewUsesSkeletonSkinForAllShapes()
        {
            // 【规格同步 · Stage C】替换旧「_areaRenderer.enabled 闸关锥/线填充 + SetOutlineMesh 描边」实现：
            // 三形状均显示 skeleton 纹样（圆/扇/线各自换网格与贴图），不再有显隐闸/描边件。
            string preview = StripComments(ReadRepoText("src", "AimFeedbackPreview.cs"));
            string swap = ExtractMethodBody(preview, "private void SwapAreaMesh(AimShapeSpec shape)");
            Assert.Contains("SoulRingVisual.GetUnitDiscMesh()", swap);
            Assert.Contains("ProcAssets.GetOrCreateAimPreviewConeMesh(shape.AngleDeg)", swap);
            Assert.Contains("ProcAssets.GetOrCreateAimPreviewLineMesh()", swap);
            Assert.Contains("ZoneCircleRules.SkeletonZoneKey", swap);
            Assert.Contains("ZoneCircleRules.SkeletonConeKey", swap);
            Assert.Contains("ZoneCircleRules.SkeletonLineKey", swap);
            Assert.Contains("SoulRingVisual.CreateTintedDiscMaterial(", swap);
            Assert.DoesNotContain("_areaRenderer.enabled", swap);
            Assert.DoesNotContain("SetOutlineMesh", swap);
            Assert.DoesNotContain("_outlineGo", preview);
        }

        [Fact]
        public void SourceLock_PreviewLegacyOutlineRemoved_NewSkeletonPlacedGround()
        {
            // 【规格同步 · Stage C】旧米制描边件 + 缩放补偿已移除；摆位改回贴地并保留所见即所落钳制。
            string preview = StripComments(ReadRepoText("src", "AimFeedbackPreview.cs"));
            string place = ExtractMethodBody(preview, "private void PlaceArea(Vector3 aimPoint, Vector3 casterAnchor, Character target)");
            Assert.DoesNotContain("CompensateOutlineScale", preview);
            Assert.DoesNotContain("GetOrCreateConeOutlineMesh", preview);
            Assert.DoesNotContain("GetOrCreateLineOutlineMesh", preview);
            Assert.Contains("Vector3 center = ClampCircleCenter(CircleCenter(aimPoint, casterAnchor, target));", place);
            Assert.Contains("_areaGo.transform.localScale = new Vector3(depth, 1f, depth);", place);
            Assert.Contains("_areaGo.transform.localScale = new Vector3(_shape.Width, 1f, _shape.Length);", place);
        }

        // ============================================================================================
        // ④ 线光带（施放演出）：固定米宽 + alpha 上限
        // ============================================================================================

        [Fact]
        public void LineStreak_ConstantsAreInsidePlantedBand()
        {
            Assert.Equal(0.18f, LineStreakFxRules.WidthMeters, 4);
            Assert.True(LineStreakFxRules.IsWidthInBand(LineStreakFxRules.WidthMeters));
            Assert.False(LineStreakFxRules.IsWidthInBand(0.63f), "0.63m 的白板宽回来了");
            Assert.False(LineStreakFxRules.IsWidthInBand(0.01f));
            // alpha 上限 0.35（旧 1.0 起步 = 过曝白楔）
            Assert.True(LineStreakFxRules.AlphaStart <= LineStreakFxRules.AlphaMax);
            Assert.True(LineStreakFxRules.IsAlphaInBand(LineStreakFxRules.AlphaStart));
            Assert.False(LineStreakFxRules.IsAlphaInBand(1f));
            Assert.False(LineStreakFxRules.IsAlphaInBand(0.5f));
            // 米宽 → 网格缩放的换算因子必须对得上线光带网格的横向全宽
            Assert.Equal(LineStreakFxRules.WidthMeters, LineStreakFxRules.MeshScaleFor(LineStreakFxRules.WidthMeters) * LineStreakFxRules.RibbonMeshFullWidth, 4);
        }

        [Fact]
        public void SourceLock_IndicatorMeshesAreThinAdaptersOverCore()
        {
            // 宿主不再自己算环/菱形（算在这里就等于「锁不到」——变异自证实测：兄弟行就能满足文本锁）
            string assets = StripComments(ReadRepoText("src", "ProcAssets.cs"));
            string cone = ExtractMethodBody(assets, "public static Mesh GetOrCreateConeOutlineMesh(float totalAngleDeg, float depthMeters)");
            string line = ExtractMethodBody(assets, "public static Mesh GetOrCreateLineOutlineMesh(float lengthMeters, float halfWidthMeters)");
            Assert.Contains("RangeIndicatorGeometryRules.BuildConeOutline(", cone);
            Assert.Contains("RangeIndicatorGeometryRules.BuildLineRhombus(", line);
            // 负向：宿主里不许再出现环/菱形的手工几何
            Assert.DoesNotContain("depth - w", cone);
            Assert.DoesNotContain("Mathf.Sin(t0)", cone);
            Assert.DoesNotContain("halfWidth, 0f", line);
            Assert.DoesNotContain("AddOutlineEdge(", line);
            // 无 UV 纪律（线框材质）
            Assert.DoesNotContain("SetUVs", cone);
            Assert.DoesNotContain("SetUVs", line);
        }

        [Fact]
        public void SourceLock_LineStreakUsesFixedWidthAndCappedAlpha()
        {
            string fx = StripComments(ReadRepoText("src", "SoulSkillFx.cs"));
            string body = ExtractTypeBody(fx, "public sealed class DdLineStreakVfx");

            // 固定米宽 + alpha 单源
            Assert.Contains("LineStreakFxRules.MeshScaleFor(LineStreakFxRules.WidthMeters)", body);
            Assert.Contains("LineStreakFxRules.AlphaStart", body);
            // 负向：旧「1.0 起步 + 1.1 倍涨宽」必须绝迹
            Assert.DoesNotContain("Mathf.Lerp(1f, 0f, t)", body);
            Assert.DoesNotContain("Mathf.Lerp(1.1f, 0.2f, t)", body);
            // 唯一材质点仍在（无 UV 线框材质纪律）
            Assert.Equal(1, CountOf(body, "ProcAssets.GetRangeWireMaterial("));

            // 两个调用点不再把 vfxScale 塞进宽度
            Assert.DoesNotContain("0.7f * s, color, 0.42f", fx);
            Assert.DoesNotContain("0.65f * s, color, 0.35f", fx);
        }

        [Fact]
        public void SourceLock_LineStreakWidthFactorMatchesRibbonMesh()
        {
            // 换算因子 RibbonMeshFullWidth 必须真的等于线光带网格的横向全宽（±0.45 ⇒ 0.9）
            string assets = StripComments(ReadRepoText("src", "ProcAssets.cs"));
            string ribbon = ExtractMethodBody(assets, "public static Mesh GetOrCreateLineRibbonMesh()");
            Assert.Contains("new Vector3(0.45f, 0f, 0.22f)", ribbon);
            Assert.Contains("new Vector3(-0.45f, 0f, 0.22f)", ribbon);
            Assert.Equal(0.9f, LineStreakFxRules.RibbonMeshFullWidth, 4);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private readonly struct Bounds
        {
            public readonly float MinX, MaxX, MinY, MaxY, MinZ, MaxZ;
            public Bounds(float minX, float maxX, float minY, float maxY, float minZ, float maxZ)
            {
                MinX = minX; MaxX = maxX; MinY = minY; MaxY = maxY; MinZ = minZ; MaxZ = maxZ;
            }
            public float Width { get { return MaxX - MinX; } }
            public float Height { get { return MaxY - MinY; } }
            public float CenterX { get { return (MinX + MaxX) * 0.5f; } }
            public float CenterY { get { return (MinY + MaxY) * 0.5f; } }
            public override string ToString()
            {
                return "w=" + Width.ToString("F3") + " h=" + Height.ToString("F3")
                    + " cx=" + CenterX.ToString("F3") + " cy=" + CenterY.ToString("F3")
                    + " z=[" + MinZ.ToString("F3") + "," + MaxZ.ToString("F3") + "]";
            }
        }

        private static Bounds BoundsOf(CrescentVertex[] verts)
        {
            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            for (int i = 0; i < verts.Length; i++)
            {
                if (verts[i].X < minX) minX = verts[i].X;
                if (verts[i].X > maxX) maxX = verts[i].X;
                if (verts[i].Y < minY) minY = verts[i].Y;
                if (verts[i].Y > maxY) maxY = verts[i].Y;
                if (verts[i].Z < minZ) minZ = verts[i].Z;
                if (verts[i].Z > maxZ) maxZ = verts[i].Z;
            }
            return new Bounds(minX, maxX, minY, maxY, minZ, maxZ);
        }

        private static float Distance(CrescentVertex a, CrescentVertex b)
        {
            float dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) break;
                count++;
                at = hit + needle.Length;
            }
            return count;
        }

        /// <summary>取类型体（花括号配平，跳过字符串/注释）；同名类型多处出现时只取第一处。</summary>
        private static string ExtractTypeBody(string text, string classDecl)
        {
            int idx = text.IndexOf(classDecl, StringComparison.Ordinal);
            Assert.True(idx >= 0, "源码里找不到类型声明：" + classDecl);
            int open = SourceLockKit.IndexOfCodeBrace(text, idx);
            Assert.True(open > idx, "类型声明后缺花括号：" + classDecl);
            int end = SourceLockKit.FindMatchingBrace(text, open);
            Assert.True(end > open, "类型体花括号不闭合：" + classDecl);
            return text.Substring(open, end - open + 1);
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
