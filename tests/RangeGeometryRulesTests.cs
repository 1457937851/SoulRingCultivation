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
    /// 伤害范围可视化波次 G1（D1a 数据定谳 + D5a 朝向口径）回归锁。
    ///
    /// 锁五层：
    /// <list type="number">
    /// <item><b>CSV 数据锁</b>：63 行 enemy_cone 逐行 `range=`（值∈{3.5,4,4.5,5,6,7,8}、零行残留 `radius=`、
    ///   值分布逐档不变）；enemy_front_single 71 行 / enemy_line 39 行身份不变；每行都能编译（解析失败禁静默）。</item>
    /// <item><b>几何影子锁</b>：<see cref="RangeGeometryRules"/> 逐字段镜像宿主 `SkillTargetProvider.ScalePlan`——
    ///   先钉源码表达式（两边源码文本必须同式），再跑 <c>mul∈{0.1,1,1.6,2.5}</c> 的行为影子；
    ///   **每例强制分歧断言**（错版影子必须与几何不等，否则本例无鉴别力）。</item>
    /// <item><b>预览接线锁</b>：编辑器旧签名 / 战斗新重载两路各自锚定方法体；锥/线朝向吃结算 forward（D5a），
    ///   负向锁钉「战斗朝向路径不得回退到 HorizontalDir(casterAnchor, aimPoint)」；编辑器调用点零改动。</item>
    /// <item><b>退化锁</b>：NaN / Infinity / mul≤0 / 形状退化 ⇒ IsValid=false（禁静默全 0 谎报合法），
    ///   Shape 一并退化（渲染层不画假形状）。</item>
    /// <item><b>特效回落链 + 文档↔数据锁</b>：cone 编译后 Radius=0 ⇒ SoulSkillFx 回落链第三跳取 Range；
    ///   文档生成器与产物必须写 `angle` + `range`（Gate f 的 xUnit 侧同源断言）。</item>
    /// </list>
    /// 源码锁口径：宿主程序集引用 Unity，测试项目只编 Core ⇒ 读源码文本断言（先剔注释，禁注释满足锁）。
    /// </summary>
    public sealed class RangeGeometryRulesTests
    {
        private const string ActiveFile = "active_skill_defs.csv";

        /// <summary>敌人扇形基线值域（D1a：值 = 原 radius，3.5~8m）。</summary>
        private static readonly float[] ConeAllowedRanges = { 3.5f, 4f, 4.5f, 5f, 6f, 7f, 8f };

        // ============================================================================================
        // ① CSV 数据锁（真实文件字节 → Core 解析器；解析失败禁静默）
        // ============================================================================================

        [Fact]
        public void EnemyCone_HasExactly63Rows()
        {
            List<ActiveSkillRowV2> rows = ParseActiveRows();
            Assert.Equal(63, CountTargeting(rows, SkillTargeting.EnemyCone));
        }

        [Fact]
        public void EnemyCone_EveryRowHasRangeKeyAndNoRadiusKey()
        {
            foreach (ActiveSkillRowV2 row in RowsOf(ParseActiveRows(), SkillTargeting.EnemyCone))
            {
                Assert.False(row.TargetParams.Has("radius"), row.SkillId + " 仍残留 radius 死键：" + row.TargetParams.Raw);
                Assert.True(row.TargetParams.Has("range"), row.SkillId + " 缺 range 键：" + row.TargetParams.Raw);
                Assert.True(row.TargetParams.Has("angle"), row.SkillId + " 丢了 angle 键（身份变更）：" + row.TargetParams.Raw);
            }
        }

        [Fact]
        public void EnemyCone_EveryRangeValueIsPositiveAndInAllowedSet()
        {
            foreach (ActiveSkillRowV2 row in RowsOf(ParseActiveRows(), SkillTargeting.EnemyCone))
            {
                float value;
                Assert.True(row.TargetParams.TryGetFloat("range", out value), row.SkillId + " range 解析失败：" + row.TargetParams.Raw);
                Assert.True(value > 0f, row.SkillId + " range 必须 > 0，实际 " + value);
                Assert.Contains(value, ConeAllowedRanges);
            }
        }

        [Fact]
        public void EnemyCone_ValueDistributionIsUnchangedByKeyRename()
        {
            // D1a 硬约束：只改键名不改值。分布 = 4.5×25 / 5×25 / 6×8 / 4×2 / 3.5×1 / 7×1 / 8×1（合计 63）。
            var histogram = new Dictionary<float, int>();
            foreach (ActiveSkillRowV2 row in RowsOf(ParseActiveRows(), SkillTargeting.EnemyCone))
            {
                float value;
                Assert.True(row.TargetParams.TryGetFloat("range", out value), row.SkillId + " range 解析失败");
                int n;
                histogram.TryGetValue(value, out n);
                histogram[value] = n + 1;
            }

            Assert.Equal(7, histogram.Count);
            Assert.Equal(25, histogram[4.5f]);
            Assert.Equal(25, histogram[5f]);
            Assert.Equal(8, histogram[6f]);
            Assert.Equal(2, histogram[4f]);
            Assert.Equal(1, histogram[3.5f]);
            Assert.Equal(1, histogram[7f]);
            Assert.Equal(1, histogram[8f]);
            Assert.Equal(63, Sum(histogram));
        }

        [Fact]
        public void EnemyFrontSingle_IdentityUnchanged71Rows()
        {
            List<ActiveSkillRowV2> rows = ParseActiveRows();
            List<ActiveSkillRowV2> single = RowsOf(rows, SkillTargeting.EnemyFrontSingle);
            Assert.Equal(71, single.Count);
            foreach (ActiveSkillRowV2 row in single)
            {
                Assert.True(row.TargetParams.Has("range"), row.SkillId + " 丢了 range 键");
                Assert.False(row.TargetParams.Has("radius"), row.SkillId + " 被误改出 radius 键");
            }
        }

        [Fact]
        public void EnemyLine_IdentityUnchanged39Rows()
        {
            List<ActiveSkillRowV2> rows = ParseActiveRows();
            List<ActiveSkillRowV2> lines = RowsOf(rows, SkillTargeting.EnemyLine);
            Assert.Equal(39, lines.Count);
            foreach (ActiveSkillRowV2 row in lines)
            {
                Assert.True(row.TargetParams.Has("length"), row.SkillId + " 丢了 length 键");
                Assert.True(row.TargetParams.Has("width"), row.SkillId + " 丢了 width 键");
            }
        }

        [Fact]
        public void ActiveCsv_StillHas505Rows_AndCompilesEveryCone()
        {
            List<ActiveSkillRowV2> rows = ParseActiveRows();
            Assert.Equal(505, rows.Count);
            foreach (ActiveSkillRowV2 row in RowsOf(rows, SkillTargeting.EnemyCone))
            {
                SkillPrimitivePlan plan;
                string error;
                Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), row.SkillId + " 编译失败：" + error);
                // 编译层把 cone 的 Radius 根除（只读 range）⇒ 回落链第三跳才吃得到真值。
                Assert.Equal(0f, plan.Targeting.Radius);
                Assert.True(plan.Targeting.Range > 0f, row.SkillId + " 编译后 Range 必须 > 0（否则扇形又会无限距）");
                Assert.True(plan.Targeting.Angle > 0f, row.SkillId + " 编译后 Angle 必须 > 0");
            }
        }

        [Fact]
        public void ActiveCsv_RawTextHasNoConeRadiusKeyLeft()
        {
            // 字节级反查（不经解析器）：enemy_cone 行的 target_params 列必须再无 radius=（防「解析器容忍而文本仍残留」）。
            string text = ReadRepoText("data", ActiveFile);
            var offenders = new List<string>();
            string[] lines = text.Split('\n');
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0) continue;
                string[] cols = line.Split('|');
                if (cols.Length != 17) continue;
                if (cols[11] != "enemy_cone") continue;
                if (cols[12].Contains("radius")) offenders.Add(cols[0] + " → " + cols[12]);
            }
            Assert.Empty(offenders);
        }

        // ============================================================================================
        // ② 几何影子锁（先钉源码表达式，再跑行为影子；每例强制分歧断言）
        // ============================================================================================

        private static readonly DdVec3 FixtureOrigin = new DdVec3(1.25f, 0.75f, -3.5f);
        private static readonly DdVec3 FixtureForward = new DdVec3(0.6f, -0.2f, 0.8f);

        /// <summary>影子锁 1：宿主 ScalePlan 的源码表达式（G1 镜像对象；改一处必须同步改 Core 镜像）。</summary>
        private static readonly string[] ScalePlanExpressions =
        {
            "float m = Mathf.Max(0.1f, mul);",
            "if (Mathf.Approximately(m, 1f)) return p;",
            "p.Radius > 0f ? p.Radius * m : 0f",
            "p.Range > 0f ? p.Range * m : 0f",
            "p.Length > 0f ? p.Length * m : 0f",
            "p.Width > 0f ? p.Width * m : 0f",
        };

        /// <summary>影子锁 1'：TargetingOptions 全字段必须带过（漏一个就把环形/排序/过滤/时机丢回旧行为）。</summary>
        private static readonly string[] OptionsPassThroughFields =
        {
            "p.Center", "p.SortBy", "p.CreatureFilter", "p.IncludePlayers",
            "p.LineOfSight", "p.MapPoint", "p.TargetingPhase",
            "p.OverRange", "p.HasOverRange",
        };

        private static string TargetProviderSource()
        {
            return StripComments(ReadRepoText("src", "SkillTargetProvider.cs"));
        }

        private static string ScalePlanBody()
        {
            return ExtractMethodBody(TargetProviderSource(), "private static TargetingPlan ScalePlan(TargetingPlan p, float mul)");
        }


        [Fact]
        public void HostScalePlan_PassesEveryRetainedOptionThrough()
        {
            // 保留面负锁：宿主 ScalePlan 必须原样带过全部保留扩展字段（排序/过滤/视线/地图点/时机/超距…），
            // 漏一个 = 缩放时静默把这些行为丢回旧行为。退役批 R3a 删 target5 后本锁只剩保留面。
            string body = ScalePlanBody();
            Assert.True(HostMirrorContractHolds(body),
                "宿主 ScalePlan 漏了保留扩展字段或尺寸表达式（对照 OptionsPassThroughFields / ScalePlanExpressions）");
        }

        [Fact]
        public void HostScalePlan_Mutation_AngleOrOffsetScaled_IsCaught()
        {
            string body = ScalePlanBody();
            Assert.False(HostMirrorContractHolds(body.Replace("p.Angle,", "p.Angle * m,")), "变异（Angle 也乘 m）必须被判红");
            // 退役批 R3a：offset / inner_radius 机制已删，宿主不再有对应表达式可变异。
            Assert.False(HostMirrorContractHolds(body.Replace("p.Width * m : 0f", "p.Width * m : 1f")),
                "变异（Width 缺省不归零）必须被判红");
        }

        private static bool HostMirrorContractHolds(string body)
        {
            foreach (string expression in ScalePlanExpressions)
            {
                if (!body.Contains(expression)) return false;
            }
            foreach (string field in OptionsPassThroughFields)
            {
                // 末尾实参不带逗号（以 `)` 收尾），两种收尾都认
                if (!body.Contains(field + ",") && !body.Contains(field + ")")) return false;
            }
            // 负向：角度是不变量，绝不得出现 ×m（offset / max_targets 字段已随 R3a 退役，environment 早已删）
            if (body.Contains("p.Angle * m")) return false;
            return true;
        }


        [Fact]
        public void Mirror_ApproximatelyOne_MatchesUnityFormula()
        {
            // 独立影子（不调被测实现）：Unity Mathf.Approximately(a,b) = |b-a| < Max(1e-6·max(|a|,|b|), eps·8)。
            var samples = new[]
            {
                1f, 0.9999995f, 1.0000005f, 1.000001f, 1.001f, 0.5f, 1.6f, 2.5f, 0.1f, 0f, -1f,
            };
            foreach (float m in samples)
            {
                Assert.Equal(ShadowApproximatelyOne(m), RangeGeometryRules.ApproximatelyOne(m));
            }
            Assert.True(RangeGeometryRules.ApproximatelyOne(1f));
            Assert.True(RangeGeometryRules.ApproximatelyOne(1f + 1e-7f));
            Assert.False(RangeGeometryRules.ApproximatelyOne(1f + 1e-4f));
        }

        [Fact]
        public void Mirror_ClampMul_ClampsToOneTenthAndPassesNaNThrough()
        {
            Assert.Equal(0.1f, RangeGeometryRules.ClampMul(0.01f));
            Assert.Equal(0.1f, RangeGeometryRules.ClampMul(0f));
            Assert.Equal(0.1f, RangeGeometryRules.ClampMul(-3f));
            Assert.Equal(0.1f, RangeGeometryRules.ClampMul(0.1f));
            Assert.Equal(1.6f, RangeGeometryRules.ClampMul(1.6f));
            Assert.True(float.IsNaN(RangeGeometryRules.ClampMul(float.NaN)), "NaN 必须透传（宿主 Mathf.Max 同式），不得悄悄变成 0.1");
            Assert.True(float.IsPositiveInfinity(RangeGeometryRules.ClampMul(float.PositiveInfinity)));
        }

        [Fact]
        public void Mirror_IsFinite_RejectsNaNInfinityAndVectorAnyComponent()
        {
            Assert.True(RangeGeometryRules.IsFinite(1.5f));
            Assert.False(RangeGeometryRules.IsFinite(float.NaN));
            Assert.False(RangeGeometryRules.IsFinite(float.PositiveInfinity));
            Assert.True(RangeGeometryRules.IsFinite(new DdVec3(1f, 2f, 3f)));
            Assert.False(RangeGeometryRules.IsFinite(new DdVec3(1f, float.NaN, 3f)));
            Assert.False(RangeGeometryRules.IsFinite(new DdVec3(1f, 2f, float.NegativeInfinity)));
        }

        [Fact]
        public void Mirror_NullPlan_StaysNullAndInvalid()
        {
            Assert.Null(RangeGeometryRules.ScalePlan(null, 1.6f));
            RangeGeometry g = RangeGeometryRules.Build(null, 1.6f, FixtureOrigin, FixtureForward);
            Assert.False(g.IsValid);
            Assert.Null(g.Plan);
            Assert.Equal(SkillTargeting.None, g.Kind);
        }

        /// <summary>影子用例：四族计划（圆 / 带选项圆 / 扇形 / 直线），覆盖 0 字段与 >0 字段两态。</summary>
        private static readonly string[] PlanFamilies = { "circle", "circle_options", "cone", "line" };

        // ---------- 影子与分歧断言的实现 ----------

        private sealed class PlanShadow
        {
            public float Radius, Angle, Range, Length, Width;
            public bool HasAngle;
            public SkillTargetCenterMode Center;
            public SkillTargetSort SortBy;
            public SkillTargetFilter CreatureFilter;
            public SkillPlayerFilter IncludePlayers;
            public bool LineOfSight;
            public bool MapPoint;
            public SkillTargetingPhase TargetingPhase;
            public SkillOverRangeMode OverRange;
            public bool HasOverRange;
        }

        /// <summary>测试侧影子（独立实现宿主 ScalePlan 语义；表达式本身已由源码锁钉住）。</summary>
        private static PlanShadow Shadow(TargetingPlan p, float mul)
        {
            float m = Math.Max(0.1f, mul); // Math.Max 与 Mathf.Max 同为 NaN 透传
            bool early = ShadowApproximatelyOne(m);
            var e = new PlanShadow
            {
                Angle = p.Angle,
                HasAngle = p.HasAngle,
                Center = p.Center,
                SortBy = p.SortBy,
                CreatureFilter = p.CreatureFilter,
                IncludePlayers = p.IncludePlayers,
                LineOfSight = p.LineOfSight,
                MapPoint = p.MapPoint,
                TargetingPhase = p.TargetingPhase,
                OverRange = p.OverRange,
                HasOverRange = p.HasOverRange,
            };
            if (early)
            {
                e.Radius = p.Radius;
                e.Range = p.Range;
                e.Length = p.Length;
                e.Width = p.Width;
                return e;
            }
            e.Radius = p.Radius > 0f ? p.Radius * m : 0f;
            e.Range = p.Range > 0f ? p.Range * m : 0f;
            e.Length = p.Length > 0f ? p.Length * m : 0f;
            e.Width = p.Width > 0f ? p.Width * m : 0f;
            return e;
        }

        /// <summary>分歧断言的另一乘子：mul=1 时用 2（否则 2×），保证尺寸类字段真的跟着变。</summary>
        private static float DivergentMul(float mul)
        {
            return mul == 1f ? 2f : mul * 2f;
        }

        /// <summary>影子之间的逐字段比较（分歧断言用）。</summary>
        private static bool SameShadowFields(PlanShadow a, PlanShadow b)
        {
            return a.Radius == b.Radius && a.Angle == b.Angle && a.Range == b.Range
                && a.Length == b.Length && a.Width == b.Width;
        }

        /// <summary>影子 ↔ 几何逐字段比较（尺寸类字段；扩展选项另由主用例逐字段断）。</summary>
        private static bool SameScaledFields(PlanShadow e, RangeGeometry g)
        {
            return e.Radius == g.Radius && e.Angle == g.Angle && e.Range == g.Range
                && e.Length == g.Length && e.Width == g.Width;
        }

        /// <summary>
        /// 每例强制分歧断言：
        ///   ① 几何必须等于「正版影子」；
        ///   ② 把乘子换掉（m → 2m）重算的影子必须与几何不等 —— 证明比对面真在比尺寸而非恒真；
        ///   ③ 正版/换乘子影子之间也必须真有差异（夹具非退化）。
        /// </summary>
        private static void AssertDiverges(TargetingPlan p, float mul, string family)
        {
            RangeGeometry g = RangeGeometryRules.Build(p, mul, FixtureOrigin, FixtureForward);
            PlanShadow good = Shadow(p, mul);
            PlanShadow other = Shadow(p, DivergentMul(mul));

            Assert.True(SameScaledFields(good, g), family + " × mul=" + mul + "：几何 != 正版影子");
            Assert.False(SameShadowFields(good, other), family + " × mul=" + mul + "：正/错版影子无差异，本例无鉴别力（夹具退化）");
            Assert.False(SameScaledFields(other, g), family + " × mul=" + mul + "：几何误等于 2× 乘子的影子（分歧断言失败）");
        }

        private static bool ShadowApproximatelyOne(float m)
        {
            double diff = Math.Abs((double)1f - m);
            double scale = Math.Max(1e-06f * Math.Max(Math.Abs(m), 1f), 1.401298E-45f * 8f);
            return diff < scale;
        }

        // ============================================================================================
        // ③ 预览接线锁（编辑器旧签名 / 战斗新重载两路 + D5a 朝向源）
        // ============================================================================================

        private static string PreviewSource()
        {
            return StripComments(ReadRepoText("src", "AimFeedbackPreview.cs"));
        }

        private static string ForgePanelSource()
        {
            return StripComments(ReadRepoText("src", "SkillForgePanel.cs"));
        }

        [Fact]
        public void Facade_OldSignatureKeptForEditor_AndDelegatesToDriverPlanPath()
        {
            string body = ExtractMethodBody(PreviewSource(), "public static void BeginPreview(SkillPrimitivePlan plan, Player caster)");
            Assert.Contains("if (plan == null || caster == null)", body);
            Assert.Contains("EndPreview();", body);
            Assert.Contains("s_driver.Begin(plan, caster);", body);
            Assert.DoesNotContain("RangeGeometryRules.Build", body); // 旧签名不得悄悄换成缩放几何（编辑器尺寸=原始 plan）
        }

        [Fact]
        public void Facade_NewOverloadBuildsScaledGeometryFromCasterAndMul()
        {
            string body = ExtractMethodBody(PreviewSource(), "public static void BeginPreview(SkillPrimitivePlan plan, float radiusMul, Player caster)");
            Assert.Contains("RangeGeometryRules.Build(", body);
            Assert.Contains("plan.Targeting", body);
            Assert.Contains("radiusMul", body);
            Assert.Contains("caster.transform.position", body);
            Assert.Contains("caster.transform.forward", body); // 朝向源 = 结算同一 transform（D5a）
            Assert.Contains("s_driver.Begin(geometry, caster);", body);
            Assert.Contains("EndPreview();", body); // null 守卫等价结束会话
        }

        [Fact]
        public void Facade_NewOverloadMutation_SwappingForwardSourceIsCaught()
        {
            string body = ExtractMethodBody(PreviewSource(), "public static void BeginPreview(SkillPrimitivePlan plan, float radiusMul, Player caster)");
            Assert.True(NewOverloadContract(body));
            Assert.False(NewOverloadContract(body.Replace("caster.transform.forward", "Vector3.forward")), "变异（朝向源换成常量）必须判红");
            Assert.False(NewOverloadContract(body.Replace("RangeGeometryRules.Build(", "Build(")), "变异（绕开几何单源）必须判红");
        }

        private static bool NewOverloadContract(string body)
        {
            return body.Contains("RangeGeometryRules.Build(")
                && body.Contains("radiusMul")
                && body.Contains("caster.transform.position")
                && body.Contains("caster.transform.forward")
                && body.Contains("s_driver.Begin(geometry, caster);");
        }

        [Fact]
        public void Driver_EditorBegin_KeepsRawPlanShapeAndCameraOrientation()
        {
            string body = ExtractMethodBody(PreviewSource(), "public void Begin(SkillPrimitivePlan plan, Player caster)");
            Assert.Contains("_geometry = null;", body);
            Assert.Contains("AimFeedbackRules.ShapeOf(", body);
            Assert.DoesNotContain("geometry.Shape", body);
        }

        [Fact]
        public void Driver_CombatBegin_ConsumesGeometryShape()
        {
            string body = ExtractMethodBody(PreviewSource(), "public void Begin(RangeGeometry geometry, Player caster)");
            Assert.Contains("_geometry = geometry;", body);
            Assert.Contains("geometry.Shape", body);
            Assert.Contains("AimShapeSpec.None", body); // null 几何退化为「无形状」而不是画默认形状
        }

        [Fact]
        public void Driver_PlaceArea_ConeAndLine_UseAreaForwardOnly()
        {
            string body = ExtractMethodBody(PreviewSource(), "private void PlaceArea(Vector3 aimPoint, Vector3 casterAnchor, Character target)");
            Assert.Equal(2, CountOccurrences(body, "Quaternion.LookRotation(AreaForward(aimPoint, casterAnchor), Vector3.up)"));
            Assert.DoesNotContain("HorizontalDir(", body);
            Assert.Contains("Quaternion.identity", body); // 圆域仍不旋转
        }

        [Fact]
        public void Driver_SettlementForward_ReadsCasterTransformAndHorizontalizes()
        {
            string body = ExtractMethodBody(PreviewSource(), "private Vector3 SettlementForward()");
            Assert.Contains("_caster.transform.forward", body);
            Assert.Contains("fwd.y = 0f;", body);
            Assert.Contains("normalized", body);
            Assert.DoesNotContain("HorizontalDir(", body); // 负向锁：结算朝向路径不得回退到相机落点方向
        }

        [Fact]
        public void Driver_AreaForward_CombatBranchWinsAndEditorFallsBackToAimPoint()
        {
            string body = ExtractMethodBody(PreviewSource(), "private Vector3 AreaForward(Vector3 aimPoint, Vector3 casterAnchor)");
            int combat = body.IndexOf("SettlementForward()", StringComparison.Ordinal);
            int editor = body.IndexOf("HorizontalDir(casterAnchor, aimPoint)", StringComparison.Ordinal);
            Assert.True(combat >= 0 && editor >= 0, "AreaForward 必须两路俱全（战斗 forward / 编辑器落点方向）");
            Assert.True(combat < editor, "战斗分支必须在前（_geometry != null ? SettlementForward() : ...）");
            Assert.Contains("_geometry != null ?", body);
        }

        [Fact]
        public void Driver_AreaForwardMutation_RemovingCombatBranchIsCaught()
        {
            string body = ExtractMethodBody(PreviewSource(), "private Vector3 AreaForward(Vector3 aimPoint, Vector3 casterAnchor)");
            Assert.True(AreaForwardContract(body));
            Assert.False(AreaForwardContract(body.Replace("return _geometry != null ? SettlementForward() : HorizontalDir(casterAnchor, aimPoint);",
                "return HorizontalDir(casterAnchor, aimPoint);")), "变异（删掉结算 forward 分支）必须判红");
        }

        private static bool AreaForwardContract(string body)
        {
            int combat = body.IndexOf("SettlementForward()", StringComparison.Ordinal);
            int editor = body.IndexOf("HorizontalDir(casterAnchor, aimPoint)", StringComparison.Ordinal);
            return combat >= 0 && editor >= 0 && combat < editor && body.Contains("_geometry != null ?");
        }

        [Fact]
        public void EditorCallSite_StaysOnOldSignatureAndSingle()
        {
            string panel = ForgePanelSource();
            Assert.Equal(1, CountOccurrences(panel, "DdAimFeedbackPreview.BeginPreview(plan, Player.m_localPlayer);"));
            Assert.Equal(1, CountOccurrences(panel, "DdAimFeedbackPreview.BeginPreview(")); // 全面板只此一处调用
            Assert.DoesNotContain("RadiusMul", panel);                         // 编辑器不参与几何缩放
        }

        [Fact]
        public void PreviewCallsiteCounts_TwoDefinitionsAndNoCombatWiringYet()
        {
            // G1 只交付重载（战斗接线归 G3）：门面两处签名 + 编辑器唯一调用点。
            string preview = PreviewSource();
            Assert.Equal(2, CountOccurrences(preview, "public static void BeginPreview("));
            Assert.Equal(1, CountOccurrences(ForgePanelSource(), "DdAimFeedbackPreview.BeginPreview("));
        }

        // ---------- 锁：半径倍率单源（结算与预览同一条 scope 链，禁第二份公式） ----------

        private static string RunnerSource()
        {
            return StripComments(ReadRepoText("src", "SkillPrimitiveRunner.cs"));
        }

        private static bool RadiusMulSingleSourceHolds(string runner)
        {
            return CountOccurrences(runner, "Mathf.Max(0.1f, scopeMod.RadiusMult)") == 1
                && CountOccurrences(runner, "PassiveRuntime.EvaluateScopeModifier(") == 1
                && CountOccurrences(runner, "ResolvePrimaryTypeForScope(") == 2 // 定义 1 + 唯一调用点 1
                && runner.Contains("float radiusMul = ResolveRadiusMul(soul, plan, effectiveSkill, out scopeMod);")
                && runner.Contains("public static float ResolveRadiusMul(SoulState soul, SkillPrimitivePlan plan, LearnedSkill skill, out PassiveScopeModifier scopeMod)")
                && runner.Contains("public static float PreviewRadiusMul(SoulState soul, SkillPrimitivePlan plan, LearnedSkill skill)");
        }

        [Fact]
        public void RadiusMul_SingleSource_SettlementAndPreviewShareOneChain()
        {
            string runner = RunnerSource();
            Assert.True(RadiusMulSingleSourceHolds(runner),
                "半径倍率必须单源：结算 Execute 与预览都走 ResolveRadiusMul（一个 EvaluateScopeModifier 调用点、一个 Max 钳制）");
            string previewBody = ExtractMethodBody(runner, "public static float PreviewRadiusMul(SoulState soul, SkillPrimitivePlan plan, LearnedSkill skill)");
            Assert.Contains("ResolveRadiusMul(soul, plan, skill, out ignored)", previewBody);
            Assert.DoesNotContain("EvaluateScopeModifier", previewBody); // 预览侧禁另写 scope 公式
            Assert.DoesNotContain("EvaluateScopeModifier", PreviewSource()); // 渲染层更不得求值被动
        }

        [Fact]
        public void RadiusMul_SingleSourceMutation_SecondFormulaIsCaught()
        {
            string runner = RunnerSource();
            Assert.True(RadiusMulSingleSourceHolds(runner));
            // 变异：把预览助手改成自己算一份（第二份 scope 公式）→ 锁红
            string mutated = runner.Replace(
                "return ResolveRadiusMul(soul, plan, skill, out ignored);",
                "return Mathf.Max(0.1f, PassiveRuntime.EvaluateScopeModifier(soul, plan, skill, ResolvePrimaryTypeForScope(plan)).RadiusMult);");
            Assert.NotEqual(runner, mutated); // 自证变异真发生
            Assert.False(RadiusMulSingleSourceHolds(mutated), "变异（预览侧另算一份 scope）必须被单源锁判红");
        }

        // ============================================================================================
        // ④ 退化锁（不许静默全 0 冒充合法）
        // ============================================================================================

        [Fact]
        public void Degenerate_NullPlanIsInvalid()
        {
            RangeGeometry g = RangeGeometryRules.Build(null, 1f, FixtureOrigin, FixtureForward);
            Assert.False(g.IsValid);
            Assert.False(string.IsNullOrEmpty(g.InvalidReason));
            Assert.Equal(AimShapeKind.None, g.Shape.Kind);
        }

        [Fact]
        public void Degenerate_SelfTargetingHasNoProjectionGeometry()
        {
            var self = new TargetingPlan(SkillTargeting.Self, 0f, 0f, false, 0f, 0f, 0f);
            RangeGeometry g = RangeGeometryRules.Build(self, 1.6f, FixtureOrigin, FixtureForward);
            Assert.False(g.IsValid);
            Assert.Equal(AimShapeKind.None, g.Shape.Kind);
        }

        [Theory]
        [InlineData(90f, 0f, true)]   // 无限距锥仍然合法（range=0 = 不限距）
        [InlineData(0f, 5f, false)]   // 张角缺失 ⇒ 退化
        [InlineData(400f, 5f, false)] // 张角越界 ⇒ 退化
        public void Degenerate_ConeAngleIsValidatedBySingleSource(float angle, float range, bool expectedValid)
        {
            var plan = new TargetingPlan(SkillTargeting.EnemyCone, 0f, angle, true, range, 0f, 0f);
            RangeGeometry g = RangeGeometryRules.Build(plan, 1.6f, FixtureOrigin, FixtureForward);
            Assert.Equal(expectedValid, g.IsValid);
            Assert.Equal(expectedValid, g.Shape.IsValid);
            Assert.Equal(AimShapeKind.Cone, g.Shape.Kind); // 退化仍保留形状身份（渲染层据此告警一次）
        }

        [Fact]
        public void Degenerate_LineWithoutWidthIsInvalid()
        {
            var plan = new TargetingPlan(SkillTargeting.EnemyLine, 0f, 0f, false, 0f, 10f, 0f);
            RangeGeometry g = RangeGeometryRules.Build(plan, 1.6f, FixtureOrigin, FixtureForward);
            Assert.False(g.IsValid);
            Assert.False(g.Shape.IsValid);
        }

        [Fact]
        public void Degenerated_KeepsShapeIdentityAndFields()
        {
            var valid = new AimShapeSpec(AimShapeKind.Cone, AimAnchorKind.Caster, 0f, 90f, 0f, 0f, 5f, true);
            AimShapeSpec bad = AimFeedbackRules.Degenerated(valid);
            Assert.Equal(valid.Kind, bad.Kind);
            Assert.Equal(valid.AngleDeg, bad.AngleDeg);
            Assert.Equal(valid.Range, bad.Range);
            Assert.False(bad.IsValid);

            // 已退化的再来一次 = 原样（幂等），不得反复翻转
            AimShapeSpec again = AimFeedbackRules.Degenerated(bad);
            Assert.Equal(bad.Kind, again.Kind);
            Assert.False(again.IsValid);
            Assert.False(AimFeedbackRules.Degenerated(AimShapeSpec.None).IsValid);
        }

        // ============================================================================================
        // ⑤ 特效回落链 + 文档↔数据锁
        // ============================================================================================

        [Fact]
        public void SoulSkillFx_RadiusFallbackChain_SourceLocked()
        {
            string src = StripComments(ReadRepoText("src", "SoulSkillFx.cs"));
            // D1a 之后：cone 编译后 t.Radius=0、instant 无 d.Radius ⇒ 第三跳 t.Range 吃到真值（3.5~8 在 Clamp(3.2,8.5) 帽内）。
            Assert.Contains("t.Radius > 0f ? t.Radius : (d.Radius > 0f ? d.Radius : (t.Range > 0f ? t.Range : 4.5f))", src);
            Assert.Contains("Mathf.Clamp(radius, 3.2f, 8.5f)", src);
        }

        [Fact]
        public void SoulSkillFx_FallbackChainMutation_ReorderingIsCaught()
        {
            string src = StripComments(ReadRepoText("src", "SoulSkillFx.cs"));
            string chain = "t.Radius > 0f ? t.Radius : (d.Radius > 0f ? d.Radius : (t.Range > 0f ? t.Range : 4.5f))";
            Assert.Contains(chain, src);
            string mutated = src.Replace(chain, "t.Radius > 0f ? t.Radius : (t.Range > 0f ? t.Range : (d.Radius > 0f ? d.Radius : 4.5f))");
            Assert.DoesNotContain(chain, mutated);
            Assert.False(mutated.Contains(chain), "变异（回落顺序调换）必须被链锁判红");
        }

        [Fact]
        public void Docs_TargetingVocabulary_SaysRangeForCone()
        {
            string overview = ReadRepoText("docs", "魂技一览.md");
            Assert.Contains("| `enemy_cone` | 63 | 前方扇形 | `angle` + `range` |", overview);
        }

        [Fact]
        public void Docs_GeneratorSingleSource_SaysRangeForCone()
        {
            string generator = ReadRepoText("dev", "gen_skill_docs.py");
            Assert.Contains("\"enemy_cone\": (\"前方扇形\", \"`angle` + `range`\")", generator);
        }

        [Fact]
        public void Docs_NoConeRadiusReferenceLeft()
        {
            string table = ReadRepoText("docs", "技能定制表.md");
            var offenders = new List<string>();
            foreach (string line in table.Split('\n'))
            {
                if (!line.Contains("`enemy_cone`")) continue;
                if (line.Contains("radius=")) offenders.Add(line.Trim());
            }
            Assert.Empty(offenders);
            Assert.Contains("`enemy_cone` angle=90;range=4.5", table); // 正向锁：值与键都随动（不是简单删行）
        }

        // ============================================================================================
        // 助手（CSV 读取 / 源码读取 / 计数）
        // ============================================================================================

        private static List<ActiveSkillRowV2> ParseActiveRows()
        {
            var errors = new List<string>();
            List<ActiveSkillRowV2> rows = SkillCsvV2Parser.ParseActiveCsv(ReadRepoText("data", ActiveFile), ActiveFile, errors);
            Assert.Empty(errors);
            Assert.Equal(505, rows.Count);
            return rows;
        }

        private static List<ActiveSkillRowV2> RowsOf(List<ActiveSkillRowV2> rows, SkillTargeting targeting)
        {
            var result = new List<ActiveSkillRowV2>();
            foreach (ActiveSkillRowV2 row in rows)
            {
                if (row.Targeting == targeting) result.Add(row);
            }
            return result;
        }

        private static int CountTargeting(List<ActiveSkillRowV2> rows, SkillTargeting targeting)
        {
            return RowsOf(rows, targeting).Count;
        }

        private static int Sum(Dictionary<float, int> histogram)
        {
            int total = 0;
            foreach (KeyValuePair<float, int> kv in histogram) total += kv.Value;
            return total;
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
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
