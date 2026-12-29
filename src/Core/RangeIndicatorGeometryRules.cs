using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // visual4 ②③：**范围指示器描边几何的单源（扇形前缘弧+直边 / 线形中空菱形）**。
    //
    // 为什么几何也要进 Core（而不是只在宿主里建网格）：
    //   · 「固定世界线宽 0.04m」这条拍板如果只写在宿主构建器里，任何锁都只能断言「源码里出现过
    //     某个表达式」——变异的兄弟行就能满足它（本批变异自证实测：把 a0 改成 depth*0.98f 仍全绿）。
    //   · 把顶点/三角搬进 Core 后，锁可以打**真几何**：任意深度下线带宽都是 0.04、菱形内部零面片。
    //   宿主（ProcAssets.GetOrCreate*OutlineMesh）退化为「拷浮点 + 缓存网格」。
    //
    // 坐标系：XZ 平面（贴地投影），锥的顶点锚点在原点、沿 +Z 张开；
    //        线的长轴沿 +Z（z: 0→length）、短轴沿 ±X（±halfWidth）。
    // ============================================================================================

    /// <summary>程序化指示器网格数据（纯浮点，零 Unity）：顶点 + 三角索引（已含双面绕序）。</summary>
    public readonly struct IndicatorMeshData
    {
        public readonly DdVec3[] Vertices;
        public readonly int[] Triangles;

        public IndicatorMeshData(DdVec3[] vertices, int[] triangles)
        {
            Vertices = vertices;
            Triangles = triangles;
        }
    }

    /// <summary>范围指示器描边几何单源：扇形（前缘弧 + 两条直边）与线形（中空菱形四条边）。</summary>
    public static class RangeIndicatorGeometryRules
    {
        /// <summary>扇形前缘弧的分段数（24 段 ⇒ 180° 张角时每段 7.5°，肉眼平滑）。</summary>
        public const int ConeArcSegments = 24;

        /// <summary>三角索引数上限自检用（防病态参数把网格撑爆）。</summary>
        public const int MaxTriangles = 4096;

        /// <summary>
        /// 扇形投影描边件（世界米）：① 前缘弧带 = 半径 [depth-w, depth] 的环带（**带宽恒 = w**）；
        /// ② 两条侧边直边 = 圆心 → 前缘弧两端，**带宽恒 = w**（半宽 w/2 铺在两侧）。
        /// 与投影深度解耦：depth 只缩弧的半径，不改带宽。
        /// </summary>
        public static IndicatorMeshData BuildConeOutline(float totalAngleDeg, float depthMeters)
        {
            float depth = Sanitize(depthMeters);
            float halfAngleDeg = Clamp(Math.Abs(totalAngleDeg), 1f, 360f) * 0.5f;
            float halfRad = (float)(halfAngleDeg * Math.PI / 180.0);
            float w = AimFeedbackRules.IndicatorEdgeWidthMeters;
            if (depth <= w * 2f) depth = w * 2f;   // 退化深度：至少留得下一条带宽，不产生负半径

            var verts = new List<DdVec3>();
            var tris = new List<int>();

            // ① 前缘弧带
            float innerR = depth - w;
            for (int i = 0; i < ConeArcSegments; i++)
            {
                float t0 = -halfRad + 2f * halfRad * (i / (float)ConeArcSegments);
                float t1 = -halfRad + 2f * halfRad * ((i + 1) / (float)ConeArcSegments);
                AddQuad(verts, tris,
                    Ring(innerR, t0), Ring(depth, t0), Ring(depth, t1), Ring(innerR, t1));
            }

            // ② 两条侧边直边（带宽 w ⇒ 半宽 w/2，沿地面法向铺）
            AddEdge(verts, tris, DdVec3.Zero, Ring(depth, -halfRad), w * 0.5f);
            AddEdge(verts, tris, DdVec3.Zero, Ring(depth, halfRad), w * 0.5f);

            return new IndicatorMeshData(verts.ToArray(), tris.ToArray());
        }

        /// <summary>
        /// 线形投影描边件（世界米）：**中空菱形**四条边
        /// (0,0) → (halfWidth, length/2) → (0, length) → (-halfWidth, length/2)，带宽恒 = w，**内部零面片**。
        /// </summary>
        public static IndicatorMeshData BuildLineRhombus(float lengthMeters, float halfWidthMeters)
        {
            float length = Sanitize(lengthMeters);
            float halfWidth = Sanitize(halfWidthMeters);
            float w = AimFeedbackRules.IndicatorEdgeWidthMeters;
            if (length <= w) length = w;
            if (halfWidth <= 1e-4f) halfWidth = 1e-4f;

            DdVec3[] corners =
            {
                new DdVec3(0f, 0f, 0f),
                new DdVec3(halfWidth, 0f, length * 0.5f),
                new DdVec3(0f, 0f, length),
                new DdVec3(-halfWidth, 0f, length * 0.5f),
            };

            var verts = new List<DdVec3>();
            var tris = new List<int>();
            for (int i = 0; i < 4; i++) AddEdge(verts, tris, corners[i], corners[(i + 1) % 4], w * 0.5f);
            return new IndicatorMeshData(verts.ToArray(), tris.ToArray());
        }

        /// <summary>环上一点（XZ 平面，+Z 为角度 0）：半径 r、角度 t（rad）。</summary>
        public static DdVec3 Ring(float r, float thetaRad)
        {
            return new DdVec3((float)Math.Sin(thetaRad) * r, 0f, (float)Math.Cos(thetaRad) * r);
        }

        /// <summary>点到线段的最短距离（XZ 平面）——「菱形内部是否真的透空」的判据。</summary>
        public static float DistanceToSegmentXz(DdVec3 p, DdVec3 a, DdVec3 b)
        {
            float abx = b.X - a.X, abz = b.Z - a.Z;
            float apx = p.X - a.X, apz = p.Z - a.Z;
            float len2 = abx * abx + abz * abz;
            float t = len2 < 1e-8f ? 0f : (apx * abx + apz * abz) / len2;
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            float dx = apx - abx * t, dz = apz - abz * t;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        private static void AddEdge(List<DdVec3> verts, List<int> tris, DdVec3 a, DdVec3 b, float halfWidth)
        {
            float dx = b.X - a.X, dz = b.Z - a.Z;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-6f) return;
            // 地面法向（垂直边线、贴地）
            float nx = -dz / len * halfWidth;
            float nz = dx / len * halfWidth;
            var a0 = new DdVec3(a.X - nx, 0f, a.Z - nz);
            var a1 = new DdVec3(a.X + nx, 0f, a.Z + nz);
            var b0 = new DdVec3(b.X - nx, 0f, b.Z - nz);
            var b1 = new DdVec3(b.X + nx, 0f, b.Z + nz);
            AddQuad(verts, tris, a0, a1, b1, b0);
        }

        private static void AddQuad(List<DdVec3> verts, List<int> tris, DdVec3 v0, DdVec3 v1, DdVec3 v2, DdVec3 v3)
        {
            int idx = verts.Count;
            verts.Add(v0);
            verts.Add(v1);
            verts.Add(v2);
            verts.Add(v3);
            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
            tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
            tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
            tris.Add(idx); tris.Add(idx + 3); tris.Add(idx + 2);
        }

        private static float Sanitize(float meters)
        {
            if (float.IsNaN(meters) || float.IsInfinity(meters) || meters <= 0f) return 1f;
            return meters;
        }

        private static float Clamp(float v, float min, float max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}
