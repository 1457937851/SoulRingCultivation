using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // M4 工单 02 整改切片 R1（宿主层静态网格工厂）：
    //  - 6 种闭合有厚度的归一化单位网格，全部带完整 [0,1] UV；
    //  - 每个三角形使用独立顶点并以外法线期望朝向自动矫正绕序（AddTri），正反面绝不共用索引，
    //    因此 RecalculateNormals() 后法线不可能互相抵消归零，阴影/明暗完美；
    //  - 静态缓存只建一次，部件 MeshFilter 走 sharedMesh 引用，不随部件销毁；
    //  - 整文件 0 catch（Gate b 只降不升）。
    public static class FormMeshes
    {
        private static Mesh s_antler;
        private static Mesh s_wing;
        private static Mesh s_fin;
        private static Mesh s_horn;
        private static Mesh s_crystal;
        private static Mesh s_tailSeg;

        /// <summary>
        /// 鹿角/枝角：总高 ~1.0 沿 +Y，根在 (0,0,0)。闭合立体多棱主枝略向后(-Z)外(+X)微弧，
        /// 加 3 条自然斜伸的闭合分叉小枝，全部带端盖截面、外表面独立法线（绝不是横排锯齿片）。
        /// </summary>
        public static Mesh Antler()
        {
            if (s_antler == null) s_antler = BuildAntler();
            return s_antler;
        }

        /// <summary>
        /// 膜翼：沿 +X 从 (0,0,0) 翼根展开至 x=1.0，y ∈ [-0.25, +0.35]。前/后两面独立顶点、
        /// 前后完全对称且各自法线朝向 +Z 与 -Z，含 3 条略凸立体翼骨棱 + 柔和翼膜弧边。
        /// 因正反对称，左翼可绕 Y 轴旋转 180° 指向 -X 展开，绝不需要负缩放。
        /// </summary>
        public static Mesh Wing()
        {
            if (s_wing == null) s_wing = BuildWing();
            return s_wing;
        }

        /// <summary>
        /// 背鳍/背棘：纵向沿 +Y 长 1.0，根前缘在 z=0 脊背处、刺峰向后 -Z 突 0.30，
        /// 左右对称闭合棱片厚度 0.06，3 个大小递减相连的流线龙脊峰，不旋转直接竖立贴合脊柱。
        /// </summary>
        public static Mesh Fin()
        {
            if (s_fin == null) s_fin = BuildFin();
            return s_fin;
        }

        /// <summary>
        /// 角/獠牙/锐刺：根在原点，沿 +Y 高 1.0 微向前(+Z)/微内(+X)弧弯曲的闭合 8 棱尖锥带底盖。
        /// </summary>
        public static Mesh Horn()
        {
            if (s_horn == null) s_horn = BuildHorn();
            return s_horn;
        }

        /// <summary>
        /// 岩棘/冰晶簇：中心在原点，总高 1.0，由 3 根交错斜插、硬切面独立三角顶点的
        /// 闭合 6 棱晶柱组成，呈硬朗多面晶体反光。
        /// </summary>
        public static Mesh Crystal()
        {
            if (s_crystal == null) s_crystal = BuildCrystal();
            return s_crystal;
        }

        /// <summary>
        /// 蛇/狼/龙尾节：根在原点，沿 +Y 长 1.0 的闭合锥台带两端盖，根粗端细便于逐节拼接。
        /// </summary>
        public static Mesh TailSeg()
        {
            if (s_tailSeg == null) s_tailSeg = BuildTailSeg();
            return s_tailSeg;
        }

        // ---------- 构建器 ----------

        private static Mesh BuildAntler()
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            // 主枝：根部 (0,0,0) 起沿 +Y 略向后外微弧，总高 ~1.0
            AddClosedTube(verts, uvs, tris, new Vector3[]
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(0.02f, 0.28f, -0.02f),
                new Vector3(0.04f, 0.55f, -0.06f),
                new Vector3(0.055f, 0.78f, -0.10f),
                new Vector3(0.05f, 0.98f, -0.13f)
            }, new float[] { 0.055f, 0.046f, 0.036f, 0.022f, 0.004f }, 8);

            // 分叉 1：向前左上方斜伸
            AddClosedTube(verts, uvs, tris, new Vector3[]
            {
                new Vector3(0.02f, 0.30f, -0.02f),
                new Vector3(0.10f, 0.52f, -0.01f),
                new Vector3(0.19f, 0.68f, 0.02f),
                new Vector3(0.24f, 0.76f, 0.04f)
            }, new float[] { 0.030f, 0.022f, 0.014f, 0.004f }, 8);

            // 分叉 2：向右上方斜伸
            AddClosedTube(verts, uvs, tris, new Vector3[]
            {
                new Vector3(0.035f, 0.45f, -0.05f),
                new Vector3(0.14f, 0.62f, -0.10f),
                new Vector3(0.25f, 0.72f, -0.13f),
                new Vector3(0.31f, 0.78f, -0.14f)
            }, new float[] { 0.026f, 0.019f, 0.012f, 0.004f }, 8);

            // 分叉 3：向后上方斜伸
            AddClosedTube(verts, uvs, tris, new Vector3[]
            {
                new Vector3(0.05f, 0.62f, -0.08f),
                new Vector3(0.08f, 0.78f, -0.20f),
                new Vector3(0.09f, 0.88f, -0.27f),
                new Vector3(0.10f, 0.94f, -0.31f)
            }, new float[] { 0.020f, 0.015f, 0.009f, 0.004f }, 8);

            return BuildMesh("dd_form_antler", verts, uvs, tris);
        }

        private static Mesh BuildWing()
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            // 翼展方向 +X（0..1），弦向 +Y（前缘在上/后缘在下），膜面法线 ±Z
            const int stations = 4;
            const int chords = 4; // 弦向分段 0..4，共 5 条弦线
            float[] xs = new float[] { 0f, 0.35f, 0.70f, 1.00f };
            float[] yBot = new float[] { -0.12f, -0.22f, -0.25f, 0.00f };
            float[] yTop = new float[] { 0.24f, 0.35f, 0.32f, 0.12f };
            // 弦线 j=1/2/3 抬升形成 3 条略凸立体翼骨棱；前后两面按 ±h 完全对称
            float[] hChord = new float[] { 0.012f, 0.038f, 0.050f, 0.040f, 0.014f };

            // 前面（独立顶点，法线 +Z）
            for (int i = 0; i < stations - 1; i++)
            {
                for (int j = 0; j < chords; j++)
                {
                    Vector3 a = new Vector3(xs[i], Mathf.Lerp(yBot[i], yTop[i], j / (float)chords), hChord[j]);
                    Vector3 b = new Vector3(xs[i + 1], Mathf.Lerp(yBot[i + 1], yTop[i + 1], j / (float)chords), hChord[j]);
                    Vector3 c = new Vector3(xs[i + 1], Mathf.Lerp(yBot[i + 1], yTop[i + 1], (j + 1) / (float)chords), hChord[j + 1]);
                    Vector3 d = new Vector3(xs[i], Mathf.Lerp(yBot[i], yTop[i], (j + 1) / (float)chords), hChord[j + 1]);
                    AddQuad(verts, uvs, tris, a, b, c, d,
                        new Vector2(xs[i], j / (float)chords), new Vector2(xs[i + 1], j / (float)chords),
                        new Vector2(xs[i + 1], (j + 1) / (float)chords), new Vector2(xs[i], (j + 1) / (float)chords),
                        Vector3.forward);
                }
            }

            // 后面（独立顶点，与前面完全对称，法线 -Z）
            for (int i = 0; i < stations - 1; i++)
            {
                for (int j = 0; j < chords; j++)
                {
                    Vector3 a = new Vector3(xs[i], Mathf.Lerp(yBot[i], yTop[i], j / (float)chords), -hChord[j]);
                    Vector3 b = new Vector3(xs[i + 1], Mathf.Lerp(yBot[i + 1], yTop[i + 1], j / (float)chords), -hChord[j]);
                    Vector3 c = new Vector3(xs[i + 1], Mathf.Lerp(yBot[i + 1], yTop[i + 1], (j + 1) / (float)chords), -hChord[j + 1]);
                    Vector3 d = new Vector3(xs[i], Mathf.Lerp(yBot[i], yTop[i], (j + 1) / (float)chords), -hChord[j + 1]);
                    AddQuad(verts, uvs, tris, a, b, c, d,
                        new Vector2(xs[i], j / (float)chords), new Vector2(xs[i + 1], j / (float)chords),
                        new Vector2(xs[i + 1], (j + 1) / (float)chords), new Vector2(xs[i], (j + 1) / (float)chords),
                        Vector3.back);
                }
            }

            // 四边围合：后缘(-Y)、前缘(+Y)、翼根(-X)、翼尖(+X)，闭合有厚度
            for (int i = 0; i < stations - 1; i++)
            {
                // 后缘（y 最小侧，朝 -Y）
                AddQuad(verts, uvs, tris,
                    new Vector3(xs[i], yBot[i], hChord[0]), new Vector3(xs[i], yBot[i], -hChord[0]),
                    new Vector3(xs[i + 1], yBot[i + 1], -hChord[0]), new Vector3(xs[i + 1], yBot[i + 1], hChord[0]),
                    new Vector2(xs[i], 0f), new Vector2(xs[i], 0.02f),
                    new Vector2(xs[i + 1], 0.02f), new Vector2(xs[i + 1], 0f),
                    Vector3.down);
                // 前缘（y 最大侧，朝 +Y）
                AddQuad(verts, uvs, tris,
                    new Vector3(xs[i], yTop[i], hChord[4]), new Vector3(xs[i + 1], yTop[i + 1], hChord[4]),
                    new Vector3(xs[i + 1], yTop[i + 1], -hChord[4]), new Vector3(xs[i], yTop[i], -hChord[4]),
                    new Vector2(xs[i], 0.98f), new Vector2(xs[i + 1], 0.98f),
                    new Vector2(xs[i + 1], 1f), new Vector2(xs[i], 1f),
                    Vector3.up);
            }
            for (int j = 0; j < chords; j++)
            {
                // 翼根（x=0，朝 -X）
                AddQuad(verts, uvs, tris,
                    new Vector3(xs[0], Mathf.Lerp(yBot[0], yTop[0], j / (float)chords), hChord[j]),
                    new Vector3(xs[0], Mathf.Lerp(yBot[0], yTop[0], (j + 1) / (float)chords), -hChord[j + 1]),
                    new Vector3(xs[0], Mathf.Lerp(yBot[0], yTop[0], j / (float)chords), -hChord[j]),
                    new Vector3(xs[0], Mathf.Lerp(yBot[0], yTop[0], (j + 1) / (float)chords), hChord[j + 1]),
                    new Vector2(0f, j / (float)chords), new Vector2(0.02f, (j + 1) / (float)chords),
                    new Vector2(0.02f, j / (float)chords), new Vector2(0f, (j + 1) / (float)chords),
                    Vector3.left);
                // 翼尖（x=1，朝 +X）
                AddQuad(verts, uvs, tris,
                    new Vector3(xs[3], Mathf.Lerp(yBot[3], yTop[3], j / (float)chords), hChord[j]),
                    new Vector3(xs[3], Mathf.Lerp(yBot[3], yTop[3], j / (float)chords), -hChord[j]),
                    new Vector3(xs[3], Mathf.Lerp(yBot[3], yTop[3], (j + 1) / (float)chords), -hChord[j + 1]),
                    new Vector3(xs[3], Mathf.Lerp(yBot[3], yTop[3], (j + 1) / (float)chords), hChord[j + 1]),
                    new Vector2(1f, j / (float)chords), new Vector2(0.98f, j / (float)chords),
                    new Vector2(0.98f, (j + 1) / (float)chords), new Vector2(1f, (j + 1) / (float)chords),
                    Vector3.right);
            }

            return BuildMesh("dd_form_wing", verts, uvs, tris);
        }

        private static Mesh BuildFin()
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            const float halfThick = 0.03f; // 左右对称闭合棱片总厚度 0.06
            // 3 个大小递减的流线龙脊峰（Vector2 = (y, z)），z <= 0 向后 -Z 突出，最大 -0.30
            Vector2[] profile = new Vector2[]
            {
                new Vector2(0.00f, 0.00f),
                new Vector2(0.10f, -0.20f),
                new Vector2(0.24f, -0.30f),
                new Vector2(0.36f, -0.13f),
                new Vector2(0.46f, -0.26f),
                new Vector2(0.58f, -0.11f),
                new Vector2(0.68f, -0.19f),
                new Vector2(0.82f, -0.08f),
                new Vector2(1.00f, -0.03f)
            };
            int np = profile.Length;
            const float zSpan = 0.30f;

            // 左右两面（±X 独立顶点）：沿轮廓与基线 z=0 之间逐段铺四边面，
            // 完整保留 3 峰轮廓剪影（凹谷绝不被扇形对角线填死）
            for (int side = 0; side < 2; side++)
            {
                float x = side == 0 ? halfThick : -halfThick;
                Vector3 desired = side == 0 ? Vector3.right : Vector3.left;
                for (int k = 0; k < np - 1; k++)
                {
                    Vector3 a = new Vector3(x, profile[k].x, profile[k].y);
                    Vector3 b = new Vector3(x, profile[k + 1].x, profile[k + 1].y);
                    Vector3 c = new Vector3(x, profile[k + 1].x, 0f);
                    Vector3 d = new Vector3(x, profile[k].x, 0f);
                    AddQuad(verts, uvs, tris, a, b, c, d,
                        new Vector2(profile[k].x, (profile[k].y + zSpan) / zSpan),
                        new Vector2(profile[k + 1].x, (profile[k + 1].y + zSpan) / zSpan),
                        new Vector2(profile[k + 1].x, 1f),
                        new Vector2(profile[k].x, 1f),
                        desired);
                }
            }

            // 周边围合（左/右面之间），保持闭合有厚度
            for (int i = 0; i < np - 1; i++)
            {
                Vector2 seg = profile[i + 1] - profile[i];
                Vector3 desired = seg.sqrMagnitude > 1e-12f
                    ? new Vector3(0f, seg.y, -seg.x).normalized
                    : Vector3.back;
                AddRimSegment(verts, uvs, tris, halfThick, profile[i], profile[i + 1],
                    i / (float)(np - 1), (i + 1) / (float)(np - 1), desired);
            }
            // 尖端封口 (1.0,-0.03) -> (1.0, 0.0)：朝 +Y
            AddRimSegment(verts, uvs, tris, halfThick, profile[np - 1], new Vector2(1f, 0f), 0.98f, 1f, Vector3.up);
            // 基线 z=0（贴脊背一侧）：朝 +Z
            AddRimSegment(verts, uvs, tris, halfThick, new Vector2(1f, 0f), new Vector2(0f, 0f), 1f, 0f, Vector3.forward);

            return BuildMesh("dd_form_fin", verts, uvs, tris);
        }

        private static Mesh BuildHorn()
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            // 根在原点，沿 +Y 高 1.0，微向前(+Z)/微内(+X)弧弯曲的闭合 8 棱尖锥带底盖
            AddClosedTube(verts, uvs, tris, new Vector3[]
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(0.02f, 0.25f, 0.03f),
                new Vector3(0.045f, 0.50f, 0.06f),
                new Vector3(0.06f, 0.75f, 0.08f),
                new Vector3(0.065f, 1.00f, 0.085f)
            }, new float[] { 0.075f, 0.055f, 0.038f, 0.020f, 0.004f }, 8);

            return BuildMesh("dd_form_horn", verts, uvs, tris);
        }

        private static Mesh BuildCrystal()
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            // 中心在原点，总高 ~1.0：3 根交错斜插的闭合 6 棱晶柱，硬朗多面晶体反光
            AddClosedTube(verts, uvs, tris, new Vector3[]
            {
                new Vector3(-0.10f, -0.35f, -0.08f),
                new Vector3(-0.04f, 0.05f, -0.04f),
                new Vector3(0.01f, 0.38f, 0.00f),
                new Vector3(0.05f, 0.65f, 0.02f)
            }, new float[] { 0.130f, 0.085f, 0.045f, 0.004f }, 6);

            AddClosedTube(verts, uvs, tris, new Vector3[]
            {
                new Vector3(0.12f, -0.30f, 0.06f),
                new Vector3(0.05f, 0.08f, 0.02f),
                new Vector3(-0.02f, 0.32f, -0.02f),
                new Vector3(-0.10f, 0.50f, -0.04f)
            }, new float[] { 0.110f, 0.070f, 0.040f, 0.004f }, 6);

            AddClosedTube(verts, uvs, tris, new Vector3[]
            {
                new Vector3(0.02f, -0.18f, 0.10f),
                new Vector3(0.06f, 0.10f, 0.02f),
                new Vector3(0.12f, 0.25f, -0.06f),
                new Vector3(0.16f, 0.38f, -0.12f)
            }, new float[] { 0.090f, 0.055f, 0.030f, 0.004f }, 6);

            return BuildMesh("dd_form_crystal", verts, uvs, tris);
        }

        private static Mesh BuildTailSeg()
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            // 根在原点，沿 +Y 长 1.0 的闭合锥台带两端盖，根粗端细便于逐节拼接
            AddClosedTube(verts, uvs, tris, new Vector3[]
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(0f, 0.5f, 0f),
                new Vector3(0f, 1.0f, 0f)
            }, new float[] { 0.100f, 0.075f, 0.050f }, 8);

            return BuildMesh("dd_form_tailseg", verts, uvs, tris);
        }

        // ---------- 通用几何辅助（全部无 catch，判空/退化走早退） ----------

        // 添加一个三角面：每个三角形使用独立顶点（不与任何相邻面共用），并按期望朝向自动矫正绕序。
        // 由于顶点不共享，RecalculateNormals() 后每面法线即精确等于面法线，正反面永不抵消归零。
        private static void AddTri(List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            Vector3 a, Vector3 b, Vector3 c,
            Vector2 ua, Vector2 ub, Vector2 uc,
            Vector3 desiredNormal)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            int i = verts.Count;
            if (n.sqrMagnitude > 1e-12f && Vector3.Dot(n, desiredNormal) < 0f)
            {
                verts.Add(a); verts.Add(c); verts.Add(b);
                uvs.Add(ua); uvs.Add(uc); uvs.Add(ub);
            }
            else
            {
                verts.Add(a); verts.Add(b); verts.Add(c);
                uvs.Add(ua); uvs.Add(ub); uvs.Add(uc);
            }
            tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
        }

        private static void AddQuad(List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d,
            Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud,
            Vector3 desiredNormal)
        {
            AddTri(verts, uvs, tris, a, b, c, ua, ub, uc, desiredNormal);
            AddTri(verts, uvs, tris, a, c, d, ua, uc, ud, desiredNormal);
        }

        // 闭合有厚度管体：沿 centers 折线以 radii 半径收放、sides 棱边，带两端盖。
        // 侧面期望外法线 = 面中心相对轴线的径向方向；底面 = -轴方向、顶面 = +轴方向。
        private static void AddClosedTube(List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            Vector3[] centers, float[] radii, int sides)
        {
            int n = centers != null ? centers.Length : 0;
            if (n < 2 || radii == null || radii.Length < n || sides < 3) return;

            // 每个截面的正交框架：cross(u, w) = d（右手系）
            Vector3[] dirs = new Vector3[n];
            Vector3[] us = new Vector3[n];
            Vector3[] ws = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 d = i < n - 1 ? (centers[i + 1] - centers[i]) : (centers[n - 1] - centers[n - 2]);
                d = d.sqrMagnitude > 1e-12f ? d.normalized : Vector3.up;
                dirs[i] = d;
                Vector3 refUp = Mathf.Abs(d.y) > 0.98f ? Vector3.forward : Vector3.up;
                Vector3 u = Vector3.Cross(d, refUp);
                u = u.sqrMagnitude > 1e-12f ? u.normalized : Vector3.right;
                Vector3 w = Vector3.Cross(d, u).normalized;
                us[i] = u;
                ws[i] = w;
            }

            // 预计算全部环顶点（θ = k * 2π / sides）
            Vector3[][] rings = new Vector3[n][];
            for (int i = 0; i < n; i++)
            {
                rings[i] = new Vector3[sides];
                for (int k = 0; k < sides; k++)
                {
                    float th = (k / (float)sides) * Mathf.PI * 2f;
                    rings[i][k] = centers[i] + (us[i] * Mathf.Cos(th) + ws[i] * Mathf.Sin(th)) * radii[i];
                }
            }

            // 侧面
            for (int i = 0; i < n - 1; i++)
            {
                float v0 = i / (float)(n - 1);
                float v1 = (i + 1) / (float)(n - 1);
                Vector3 axis = centers[i + 1] - centers[i];
                float axisSq = Mathf.Max(1e-6f, axis.sqrMagnitude);
                for (int k = 0; k < sides; k++)
                {
                    int k1 = (k + 1) % sides;
                    Vector3 a = rings[i][k];
                    Vector3 b = rings[i][k1];
                    Vector3 c = rings[i + 1][k1];
                    Vector3 d = rings[i + 1][k];
                    Vector3 mid = (a + b + c + d) * 0.25f;
                    float t = Vector3.Dot(mid - centers[i], axis) / axisSq;
                    Vector3 axisPoint = centers[i] + axis * Mathf.Clamp01(t);
                    Vector3 outward = (mid - axisPoint).sqrMagnitude > 1e-12f
                        ? (mid - axisPoint).normalized
                        : dirs[i];
                    AddQuad(verts, uvs, tris, a, b, c, d,
                        new Vector2(k / (float)sides, v0), new Vector2((k + 1) / (float)sides, v0),
                        new Vector2((k + 1) / (float)sides, v1), new Vector2(k / (float)sides, v1),
                        outward);
                }
            }

            // 两端盖（扇面）
            for (int k = 0; k < sides; k++)
            {
                int k1 = (k + 1) % sides;
                float th = (k / (float)sides) * Mathf.PI * 2f;
                float th1 = (k1 / (float)sides) * Mathf.PI * 2f;
                Vector2 uv0 = new Vector2(0.5f, 0.5f);
                Vector2 uvk = new Vector2(0.5f + 0.5f * Mathf.Cos(th), 0.5f + 0.5f * Mathf.Sin(th));
                Vector2 uvk1 = new Vector2(0.5f + 0.5f * Mathf.Cos(th1), 0.5f + 0.5f * Mathf.Sin(th1));
                AddTri(verts, uvs, tris, centers[0], rings[0][k], rings[0][k1], uv0, uvk, uvk1, -dirs[0]);
                AddTri(verts, uvs, tris, centers[n - 1], rings[n - 1][k], rings[n - 1][k1], uv0, uvk, uvk1, dirs[n - 1]);
            }
        }

        // 左右面之间的一段围合棱（a/b 为 YZ 平面轮廓点）
        private static void AddRimSegment(List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            float halfThick, Vector2 a, Vector2 b, float ua, float ub, Vector3 desired)
        {
            Vector3 al = new Vector3(halfThick, a.x, a.y);
            Vector3 bl = new Vector3(halfThick, b.x, b.y);
            Vector3 ar = new Vector3(-halfThick, a.x, a.y);
            Vector3 br = new Vector3(-halfThick, b.x, b.y);
            AddQuad(verts, uvs, tris, al, bl, br, ar,
                new Vector2(ua, 0f), new Vector2(ub, 0f),
                new Vector2(ub, 1f), new Vector2(ua, 1f),
                desired);
        }

        private static Mesh BuildMesh(string name, List<Vector3> verts, List<Vector2> uvs, List<int> tris)
        {
            var mesh = new Mesh();
            mesh.name = name;
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
