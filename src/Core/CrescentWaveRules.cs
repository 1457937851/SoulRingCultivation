using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 伤害范围可视化波次 · visual4 ①：**剑气斩飞行月牙的弧带几何单源（含顶点与顶点色）**。
    //
    // 为什么整个顶点生成都搬进 Core（而不只是「参数」）：
    //   · 上一版只把「13 站点 + 竖直薄带」的**参数**放这里，网格构建器在外面按站点挤出竖直带
    //     ⇒ 端内实测是一块「大白板/领结」，而任何源码锁都拦不住（形状错误发生在宿主侧的构建循环里）。
    //   · 本版把顶点、三角、顶点色**全部**作为纯函数放在本类（返回 <see cref="CrescentVertex"/> 浮点数组，
    //     零 UnityEngine）：xUnit 拿到的是**网格真正要上传的那份顶点表**，轮廓/镂空/厚度/色阶
    //     全部可以在离线断言（锁的是几何本身，不是「源码里出现过某个字符串」）。
    //   · 宿主侧 src/SkillProjectiles.CreateCrescentMesh 退化为一层薄适配器（拷贝浮点到 Unity 结构）。
    //
    // 形状语义（尘 2026-12-04 端内拍板，参考图 = 细弧带月牙，开口朝左、两端收尖、中间最厚）：
    //   · **弧带在 XY 平面内**（该平面垂直于飞行方向 +Z）⇒ 玩家从背后看到完整的新月轮廓；
    //   · **弦竖直**（两尖角间距 = <see cref="ChordMeters"/>）、**拱高/凹陷深度** = <see cref="SagittaMeters"/>
    //     ⇒ 圆弧半径由弦高公式反解（<see cref="RadiusMeters"/>），半张角 <see cref="HalfAngleRad"/> ≈71°；
    //   · **带厚渐变** t(θ) = tmax·(1-(|θ|/θmax)²)：中间最厚 <see cref="MaxThicknessMeters"/>、两端收成尖（t→0），
    //     正是参考图那条「中间厚、两头细成线」的弧带（旧版「等厚竖直薄带」= 白板的根因）；
    //   · **板厚** <see cref="PlateThicknessMeters"/>：整条弧带沿自身法向再给一层前后两面的薄刃，
    //     侧面看是一条细线、正面看不穿帮（避免单面片被地形/敌人截断）；
    //   · **凹口朝玩家、凸面朝飞行方向**：弧带的两端尖角比弧顶更靠后（−Z，<see cref="CupDepthMeters"/>），
    //     即弧的**曲率中心落在 −Z 侧**（<see cref="CurvatureCenterZ"/> < 弧带 Z）⇒ 开口朝玩家、
    //     凸面朝飞行方向（旧版语义正好相反：中点向后凹、开口朝 +Z，已由负向锁钉死禁回）。
    //   · **顶点色**：内缘（凹侧）亮青 → 外缘（凸侧）深蓝（Color.Lerp 语义由 GPU 在带内插值完成），
    //     两端尖角 alpha → 0 淡出；亮度基数取元素色（剑系冷白偏青）。
    //   · 平飞不旋转：摆位只做 LookRotation(施放瞬间 forward)，**且飞行期间不绕飞行轴滚转**
    //     （2026-12-04 复闸 N-1：两条弹道路径的 +720°/s transform.Rotate 已删，源码锁 tests/RangeVfxNoRollTests 钉死禁回）。
    // ============================================================================================

    /// <summary>
    /// 月牙网格顶点（纯浮点，零 Unity 依赖）：位置 + 顶点色（RGBA 线性空间原样交给宿主）。
    /// </summary>
    public readonly struct CrescentVertex
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly float R;
        public readonly float G;
        public readonly float B;
        public readonly float A;

        public CrescentVertex(float x, float y, float z, float r, float g, float b, float a)
        {
            X = x;
            Y = y;
            Z = z;
            R = r;
            G = g;
            B = b;
            A = a;
        }

        /// <summary>亮度（Rec.709 权重）：顶点色阶锁用它比较「内缘亮 / 外缘暗」，不看单一通道。</summary>
        public float Luminance
        {
            get { return 0.2126f * R + 0.7152f * G + 0.0722f * B; }
        }
    }

    /// <summary>
    /// 剑气斩新月的几何单源：弧带参数 + 顶点/三角/顶点色生成（纯数字，零 Unity）。
    /// </summary>
    public static class CrescentWaveRules
    {
        // ------------------------------------------------------------------------------------------
        // 形状参数（改值 = 改端内观感，须尘拍板；常量锁见 tests/RangeVfxCrescentIndicatorTests）
        // ------------------------------------------------------------------------------------------

        /// <summary>弦长（米）：两尖角之间的直线距离（= 月牙竖直方向的开口跨度）。</summary>
        public const float ChordMeters = 1.4f;

        /// <summary>拱高 / 凹陷深度（米）：弧顶比弦往凸侧多伸出的距离（= 弧带的横向宽度量级）。</summary>
        public const float SagittaMeters = 0.5f;

        /// <summary>中间最厚处的带厚（米）：两端按二次曲线收到 0（尖角）。</summary>
        public const float MaxThicknessMeters = 0.12f;

        /// <summary>板厚（米，前后两层面）：沿弧带自身法向挤出，给薄刃一点体积、防单面穿帮。</summary>
        public const float PlateThicknessMeters = 0.05f;

        /// <summary>
        /// 碗深（米，−Z）：两端尖角比弧顶更靠后多少。这是「凹口朝玩家」的几何实现——
        /// 为 0 就退回「一片平板」（弧心与弧带同 Z，无开口朝向可言）。
        /// </summary>
        public const float CupDepthMeters = 0.12f;

        /// <summary>站点数（含两端）：33 站点 = 32 段，弧长 ≈1.84m ⇒ 每段 ≈0.057m，肉眼平滑。</summary>
        public const int StationCount = 33;

        /// <summary>内缘（凹侧）亮度倍率：元素色 × 本值 = 亮青侧（参考图靠内缘的那道亮边）。</summary>
        public const float InnerEdgeBrightness = 1.2f;

        /// <summary>外缘（凸侧）亮度倍率：元素色 × 本值 = 深蓝侧。</summary>
        public const float OuterEdgeBrightness = 0.35f;

        /// <summary>
        /// 顶点 alpha 的过绘补偿：一块弧带在屏幕上同时有 **4 层**加色贡献
        /// （正/背两层面 × 每层双向绕序，见 <see cref="BuildTriangles"/>），
        /// 而 GetRangeWireMaterial 走的 legacy 粒子片元是 **2 × 顶点色 × _TintColor** 的加色混合。
        /// 不补偿的话内缘 1.2×4×2 直接打满成白板、内外色阶（参考图的蓝青渐变）会被亮度饱和吃掉。
        /// 端内若看偏暗/偏亮，**只调本常量**（其余亮度倍率保持参考图口径）。
        /// </summary>
        public const float OverdrawCompensation = 0.25f;

        /// <summary>尖角淡出的幂次：alpha = 1-(|θ|/θmax)^本值（越大 ⇒ 只有最后一段才淡出）。</summary>
        public const float TipAlphaExponent = 4f;

        // ------------------------------------------------------------------------------------------
        // 派生量（由弦高反解，禁另写第二份半径/张角）
        // ------------------------------------------------------------------------------------------

        /// <summary>
        /// 圆弧半径（米）：弦高公式 R = (c²/4)/(2h) + h/2（c = 弦长、h = 拱高）⇒ 1.4/0.5 ⇒ 0.74m。
        /// </summary>
        public static readonly float RadiusMeters =
            (ChordMeters * ChordMeters * 0.25f) / (2f * SagittaMeters) + SagittaMeters * 0.5f;

        /// <summary>半张角（弧度）：asin(半弦 / R) ⇒ 总弧约 142°（与参考图的开口张角一致）。</summary>
        public static readonly float HalfAngleRad = (float)Math.Asin((ChordMeters * 0.5f) / RadiusMeters);

        /// <summary>半张角（度，供诊断/文档读）：≈71.1°。</summary>
        public static readonly float HalfAngleDeg = (float)(HalfAngleRad * (180.0 / Math.PI));

        /// <summary>
        /// 弧带的横向居中偏移（米）：让整条弧带的包围盒中心落在局部原点
        /// （= 摆位时 y 只需抬到 MeleeFxHeight，不需要再补偿形状偏心）。
        /// </summary>
        public static readonly float CenterOffsetMeters = ComputeCenterOffset();

        /// <summary>顶点的局部包围盒中心 X（居中后应 ≈0；锁用它证明「平移使包围盒居中」真的做了）。</summary>
        public static readonly float CenterBiasX = ComputeCenterBiasX();

        // ------------------------------------------------------------------------------------------
        // 站点 / 中心线 / 带厚 / 法向 / 顶点色（全部纯函数）
        // ------------------------------------------------------------------------------------------

        /// <summary>第 i 个站点的极角（弧度）：从 -HalfAngle 到 +HalfAngle 等分。</summary>
        public static float StationTheta(int i)
        {
            if (i <= 0) return -HalfAngleRad;
            if (i >= StationCount - 1) return HalfAngleRad;
            return -HalfAngleRad + 2f * HalfAngleRad * (i / (float)(StationCount - 1));
        }

        /// <summary>站点下标是否有效（越界显式 false，构建器据此中止，防静默错形）。</summary>
        public static bool IsValidStation(int i)
        {
            return i >= 0 && i < StationCount;
        }

        /// <summary>中心线 X（米，居中后）：弧顶在 +X（凸侧），两端尖角在 -X（开口侧）。</summary>
        public static float CenterlineX(float theta)
        {
            return RadiusMeters * (float)Math.Cos(theta) - CenterOffsetMeters;
        }

        /// <summary>中心线 Y（米）：弦竖直 ⇒ y = R·sinθ，两端 ±半弦。</summary>
        public static float CenterlineY(float theta)
        {
            return RadiusMeters * (float)Math.Sin(theta);
        }

        /// <summary>中心线 Z（米）：弧顶 0、两端 -CupDepth ⇒ 开口朝 -Z（玩家侧）、凸面朝 +Z（飞行方向）。</summary>
        public static float CenterlineZ(float theta)
        {
            float u = theta / HalfAngleRad;
            return -CupDepthMeters * u * u;
        }

        /// <summary>中心线上一点（居中后的局部坐标）。</summary>
        public static DdVec3 CenterlinePoint(float theta)
        {
            return new DdVec3(CenterlineX(theta), CenterlineY(theta), CenterlineZ(theta));
        }

        /// <summary>带厚的一半（米）：t(θ)/2 = tmax/2 · (1-(|θ|/θmax)²)，两端 → 0。</summary>
        public static float HalfThickness(float theta)
        {
            float u = theta / HalfAngleRad;
            return MaxThicknessMeters * 0.5f * (1f - u * u);
        }

        /// <summary>整条带的法向厚度（米）：θ=0 处 = tmax，±θmax 处 = 0。</summary>
        public static float ThicknessAt(float theta)
        {
            return 2f * HalfThickness(theta);
        }

        /// <summary>带内径向单位向量（指向凸侧/外缘）：r̂ = (cosθ, sinθ, 0)。</summary>
        public static DdVec3 RadialDir(float theta)
        {
            return new DdVec3((float)Math.Cos(theta), (float)Math.Sin(theta), 0f);
        }

        /// <summary>
        /// 弧带的板面法向（单位向量）：n̂ = normalize(r̂ × T)，T = 中心线切向（含碗深的 Z 分量）。
        /// 平直时恒等于 +Z；两端因碗深略向内倾（≈15°），板厚因此贴合刃面而不是竖直切一刀。
        /// </summary>
        public static DdVec3 PlateNormal(float theta)
        {
            float c = -2f * CupDepthMeters * theta / (HalfAngleRad * HalfAngleRad);
            float nx = c * (float)Math.Sin(theta);
            float ny = -c * (float)Math.Cos(theta);
            float nz = RadiusMeters;
            float len = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len < 1e-6f) return new DdVec3(0f, 0f, 1f);
            return new DdVec3(nx / len, ny / len, nz / len);
        }

        /// <summary>尖角淡出权重：1 → 0（|θ| 从 0 到 θmax）。</summary>
        public static float TipAlpha(float theta)
        {
            float u = (float)Math.Abs(theta) / HalfAngleRad;
            return 1f - (float)Math.Pow(u, TipAlphaExponent);
        }

        /// <summary>边缘亮度倍率：outer=true ⇒ 凸侧（深蓝）、false ⇒ 凹侧（亮青）。</summary>
        public static float EdgeBrightness(bool outer)
        {
            return outer ? OuterEdgeBrightness : InnerEdgeBrightness;
        }

        // ------------------------------------------------------------------------------------------
        // 凹口朝向（锁用判据，纯函数）
        // ------------------------------------------------------------------------------------------

        /// <summary>
        /// 弧顶处（θ=0）密切圆的曲率中心 Z（米）：由中心线二阶导反解，
        /// Zc = -R²·c/(R²+c²)，c = 2·CupDepth/θmax²。
        /// 该值必须 &lt; 弧带的 Z（= 在 -Z 侧）才叫「凹口朝玩家」；碗深翻号的变异会让它变正 ⇒ 锁红。
        /// </summary>
        public static float CurvatureCenterZ()
        {
            float c = 2f * CupDepthMeters / (HalfAngleRad * HalfAngleRad);
            float r2 = RadiusMeters * RadiusMeters;
            return -r2 * c / (r2 + c * c);
        }

        /// <summary>弧带最低（最靠后）的中心线 Z：碗深为 0 时 = 0（与弧顶同 Z，无开口朝向）。</summary>
        public static float DeepestCenterlineZ()
        {
            return CenterlineZ(HalfAngleRad);
        }

        // ------------------------------------------------------------------------------------------
        // 顶点 / 三角（宿主网格构建器唯一消费入口）
        // ------------------------------------------------------------------------------------------

        /// <summary>每个站点 4 个顶点：0=内缘正面 1=外缘正面 2=内缘背面 3=外缘背面。</summary>
        public const int VerticesPerStation = 4;

        /// <summary>每段 4 张四边形（正面/背面/外缘侧条/内缘侧条），每张 2 三角 × 双向绕序 = 16 三角。</summary>
        public const int TrianglesPerSegment = 16;

        /// <summary>顶点总数。</summary>
        public static int VertexCount
        {
            get { return StationCount * VerticesPerStation; }
        }

        /// <summary>三角索引总数。</summary>
        public static int TriangleIndexCount
        {
            get { return (StationCount - 1) * TrianglesPerSegment * 3; }
        }

        /// <summary>
        /// 生成顶点表（含顶点色）。<paramref name="baseR/G/B"/> = 元素色（0~1，剑系冷白偏青）；
        /// alpha 走「尖角淡出 × 过绘补偿」（<see cref="OverdrawCompensation"/>），亮度走
        /// <see cref="InnerEdgeBrightness"/> / <see cref="OuterEdgeBrightness"/> 两级。
        /// </summary>
        public static CrescentVertex[] BuildVertices(float baseR, float baseG, float baseB)
        {
            var verts = new CrescentVertex[VertexCount];
            for (int i = 0; i < StationCount; i++)
            {
                float theta = StationTheta(i);
                float h = HalfThickness(theta);
                float px = CenterlineX(theta);
                float py = CenterlineY(theta);
                float pz = CenterlineZ(theta);
                DdVec3 r = RadialDir(theta);
                DdVec3 n = PlateNormal(theta);
                float halfPlate = PlateThicknessMeters * 0.5f;
                float alpha = TipAlpha(theta) * OverdrawCompensation;

                for (int s = 0; s < 2; s++)
                {
                    // s = 0 内缘（凹侧，亮青）/ s = 1 外缘（凸侧，深蓝）
                    bool outer = s == 1;
                    float sign = outer ? 1f : -1f;
                    float brightness = EdgeBrightness(outer);
                    float cr = Clamp01(baseR * brightness);
                    float cg = Clamp01(baseG * brightness);
                    float cb = Clamp01(baseB * brightness);
                    for (int layer = 0; layer < 2; layer++)
                    {
                        // layer = 0 正面（+n̂）/ layer = 1 背面（-n̂）
                        float w = layer == 0 ? halfPlate : -halfPlate;
                        int idx = i * VerticesPerStation + (layer * 2) + s;
                        verts[idx] = new CrescentVertex(
                            px + sign * h * r.X + w * n.X,
                            py + sign * h * r.Y + w * n.Y,
                            pz + w * n.Z,
                            cr, cg, cb, alpha);
                    }
                }
            }
            return verts;
        }

        /// <summary>
        /// 生成三角索引（**双向绕序**：正/背两层面 + 内外侧条，全部正反各一套 ⇒ 任何 cull 模式都看得见）。
        /// </summary>
        public static int[] BuildTriangles()
        {
            var tris = new int[TriangleIndexCount];
            int at = 0;
            for (int i = 0; i < StationCount - 1; i++)
            {
                int b = i * VerticesPerStation;
                int n = (i + 1) * VerticesPerStation;
                // 内缘正面 b+0 / 外缘正面 b+1 / 内缘背面 b+2 / 外缘背面 b+3
                AddQuad(tris, ref at, b + 0, b + 1, n + 1, n + 0);   // 正面（带面）
                AddQuad(tris, ref at, b + 2, n + 2, n + 3, b + 3);   // 背面（带面）
                AddQuad(tris, ref at, b + 1, b + 3, n + 3, n + 1);   // 外缘侧条（刃口）
                AddQuad(tris, ref at, b + 0, n + 0, n + 2, b + 2);   // 内缘侧条（刃口）
            }
            return tris;
        }

        private static void AddQuad(int[] tris, ref int at, int v0, int v1, int v2, int v3)
        {
            // 正绕序
            tris[at++] = v0; tris[at++] = v1; tris[at++] = v2;
            tris[at++] = v0; tris[at++] = v2; tris[at++] = v3;
            // 反绕序（双面可见，与仓内 AddDoubleSidedDiamond 同口径）
            tris[at++] = v0; tris[at++] = v2; tris[at++] = v1;
            tris[at++] = v0; tris[at++] = v3; tris[at++] = v2;
        }

        /// <summary>
        /// 自检（纯函数，供常量锁与端内诊断调用）：三轴几何必须为正、半径/张角由弦高反解一致、
        /// 站点数至少 3、碗深 > 0（= 真的「凹口朝玩家」，不是一块平板）。
        /// <para>参数化重载存在的理由：直接在方法体里比较本类 `const` 会被编译器当常量折叠，
        /// 条件恒真/恒假 ⇒ CS0162（本仓 TreatWarningsAsErrors 会直接红）。走参数既躲开折叠，
        /// 也让变异自证可以「喂坏参数必须 false」——判据本身也能被负向测试。</para>
        /// </summary>
        public static bool IsProfileSane()
        {
            return IsProfileSane(ChordMeters, SagittaMeters, MaxThicknessMeters, PlateThicknessMeters,
                CupDepthMeters, StationCount);
        }

        /// <summary>自检的参数化版本（同 <see cref="IsProfileSane()"/> 判据，喂什么判什么）。</summary>
        public static bool IsProfileSane(float chord, float sagitta, float maxThickness, float plateThickness,
            float cupDepth, int stations)
        {
            if (chord <= 0f || sagitta <= 0f || maxThickness <= 0f) return false;
            if (plateThickness <= 0f || cupDepth <= 0f) return false;
            if (stations < 3) return false;
            if (sagitta >= chord * 0.5f) return false;          // 拱高 ≥ 半弦 ⇒ 已是半圆筒，不是细月牙
            if (maxThickness >= sagitta) return false;          // 带厚比拱高还厚 ⇒ 读作实心块
            // 半径/张角必须真的由「当前这组弦长/拱高」反解而来（禁出现与参数脱钩的写死值）
            float expectedRadius = (chord * chord * 0.25f) / (2f * sagitta) + sagitta * 0.5f;
            if (Math.Abs(RadiusMeters - expectedRadius) > 1e-4f) return false;
            float expectedHalfAngle = (float)Math.Asin((chord * 0.5f) / RadiusMeters);
            if (Math.Abs(HalfAngleRad - expectedHalfAngle) > 1e-4f) return false;
            if (Math.Abs(RadiusMeters * (float)Math.Sin(HalfAngleRad) - chord * 0.5f) > 1e-3f) return false;
            if (ThicknessAt(0f) <= 0f || ThicknessAt(HalfAngleRad) > 1e-4f) return false;
            if (CurvatureCenterZ() >= DeepestCenterlineZ()) return false;    // 曲率中心必须在带的最深处之后
            return true;
        }

        // ------------------------------------------------------------------------------------------
        // 内部：居中偏移（静态一次扫描；纯算术，无随机无 IO）
        // ------------------------------------------------------------------------------------------

        private static float ComputeCenterOffset()
        {
            const int samples = 721;
            float min = float.MaxValue;
            float max = float.MinValue;
            for (int i = 0; i < samples; i++)
            {
                float theta = -HalfAngleRad + 2f * HalfAngleRad * (i / (float)(samples - 1));
                float h = HalfThickness(theta);
                float u = RadiusMeters * (float)Math.Cos(theta);
                if (u - h < min) min = u - h;
                if (u + h > max) max = u + h;
            }
            return (min + max) * 0.5f;
        }

        private static float ComputeCenterBiasX()
        {
            var verts = BuildVertices(1f, 1f, 1f);
            float min = float.MaxValue;
            float max = float.MinValue;
            for (int i = 0; i < verts.Length; i++)
            {
                if (verts[i].X < min) min = verts[i].X;
                if (verts[i].X > max) max = verts[i].X;
            }
            return (min + max) * 0.5f;
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }
    }
}
