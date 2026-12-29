using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 范围可视化追加片：<b>点选技最大释放范围圈 + 落点预览钳制</b>（所见即所落）回归锁。
    ///
    /// 锁四层：
    /// <list type="number">
    /// <item><b>Core 纯函数</b>：射程圈显隐三条件（战斗路径 / enemy_circle_point / 射程 &gt; 0 且有限）、
    ///   钳制闸（额外要求圆心锚点 = 落点）、<see cref="AimFeedbackRules.ClampPointToRange"/> 的水平钳制行为
    ///   （**保留落点原高度**、重合原样返回、坏值不钳）。每例带**强制分歧断言**（错版影子必须与正解不等，
    ///   否则该例无鉴别力）。</item>
    /// <item><b>宿主镜像锁</b>：从 <c>src/SkillTargetProvider.cs</c> 提取 `ClampToRange` 方法体，
    ///   逐字钉住四条表达式（水平 flat / 1e-4f 重合闸 / 原高度回写 / 缩放式），并钉住调用点的三条件守卫；
    ///   Core 镜像文件必须保留同值常量与同式算法（两边改一处即红）。变异自证：改 y 来源 / 改阈值 / 改 3D 距离
    ///   三种**真实代码**变异必须被判红（不是注释变异）。</item>
    /// <item><b>驱动接线锁</b>：第 4 视觉槽（射程圈）用**薄管径**网格 + 线框材质；圆心必须取
    ///   <c>_caster.transform.position</c> 且**禁 <c>CasterAnchor()</c>**（含 Offset）；scale 源必须是
    ///   <c>_shape.Range</c>（已缩放，禁再乘倍率）；染色链与销毁链各含射程圈一行；圆圈摆位必须先过钳制。</item>
    /// <item><b>数据/口径锁</b>：四表**零行**声明 <c>over_range</c>（预览统一按「会钳制」呈现的依据），
    ///   并锁死「本闸不吃 over_range」——将来真启用 over_range=reject 时必须回来补口径，不许静默漂移。</item>
    /// </list>
    ///
    /// 口径写死（宿主语义，勿改预览去「修正」宿主）：
    ///   · 钳制原点 = <c>overrideOrigin ?? caster.transform.position</c>，**不是**含 <c>Offset</c> 的自身锚点；
    ///   · 钳制射程 = <c>targeting.Range * Max(0.1f, radiusMultiplier)</c> = 几何快照里已缩放的 <c>Shape.Range</c>；
    ///   · <c>overridePoint != null</c>（Boss 机制 / 组件波次显式给点）**跳过**宿主钳制 —— 预览会话只服务玩家点选技，
    ///     不覆盖那条路径；这条是宿主守卫，不是预览漏洞。
    ///
    /// 源码锁口径：宿主程序集引用 Unity、测试项目只编 Core ⇒ 读源码文本断言；断言前先 StripComments
    /// （注释满足锁 = 假绿），方法体一律用 SourceLockKit 提取（字符串/字面量里的花括号不会错配）。
    /// </summary>
    public sealed class RangeCirclePreviewTests
    {
        // ============================================================================================
        // ① 射程圈显隐（Core 纯函数）
        // ============================================================================================

        [Theory]
        // combatPath, kind, range → 期望
        [InlineData(true, SkillTargeting.EnemyCirclePoint, 10f, true)]   // 唯一画圈组合
        [InlineData(true, SkillTargeting.EnemyCirclePoint, 3f, true)]    // 近射程照样画（W02_A01 range=3）
        [InlineData(true, SkillTargeting.EnemyCirclePoint, 25f, true)]   // 远射程（W01_A02 range=25）
        [InlineData(false, SkillTargeting.EnemyCirclePoint, 10f, false)] // 编辑器零变化（无几何快照）
        [InlineData(true, SkillTargeting.EnemyCircleSelf, 10f, false)]   // 自身圆域没有「释放距离」
        [InlineData(true, SkillTargeting.AlliesRadius, 10f, false)]      // 友方圆域同理
        [InlineData(true, SkillTargeting.EnemyCone, 10f, false)]         // 锥的 range 是选敌闸不是释放距离
        [InlineData(true, SkillTargeting.EnemyLine, 10f, false)]         // 线吃 length 矩形带
        [InlineData(true, SkillTargeting.EnemyFrontSingle, 10f, false)]
        [InlineData(true, SkillTargeting.WorldTerrain, 10f, false)]
        [InlineData(true, SkillTargeting.Self, 10f, false)]
        [InlineData(true, SkillTargeting.None, 10f, false)]
        [InlineData(true, SkillTargeting.EnemyCirclePoint, 0f, false)]   // range=0 = 不限制，不画
        [InlineData(true, SkillTargeting.EnemyCirclePoint, -1f, false)]  // 脏值不画
        [InlineData(true, SkillTargeting.EnemyCirclePoint, float.NaN, false)]
        [InlineData(true, SkillTargeting.EnemyCirclePoint, float.PositiveInfinity, false)]
        [InlineData(true, SkillTargeting.EnemyCirclePoint, float.NegativeInfinity, false)]
        public void ShouldShowRangeRing_TruthTable(bool combatPath, SkillTargeting kind, float range, bool expected)
        {
            Assert.Equal(expected, AimFeedbackRules.ShouldShowRangeRing(combatPath, kind, range));
        }

        [Theory]
        // combatPath, kind, anchor, range → 期望
        [InlineData(true, SkillTargeting.EnemyCirclePoint, AimAnchorKind.AimPoint, 10f, true)]   // 主机路径：钳
        [InlineData(true, SkillTargeting.EnemyCirclePoint, AimAnchorKind.Caster, 10f, false)]    // center=self 不钳
        [InlineData(true, SkillTargeting.EnemyCirclePoint, AimAnchorKind.Target, 10f, false)]    // center=target 不钳
        [InlineData(false, SkillTargeting.EnemyCirclePoint, AimAnchorKind.AimPoint, 10f, false)] // 编辑器不钳
        [InlineData(true, SkillTargeting.EnemyCircleSelf, AimAnchorKind.AimPoint, 10f, false)]   // 非点选技不钳
        [InlineData(true, SkillTargeting.EnemyCone, AimAnchorKind.AimPoint, 10f, false)]         // 锥不钳
        [InlineData(true, SkillTargeting.EnemyLine, AimAnchorKind.AimPoint, 10f, false)]         // 线不钳
        [InlineData(true, SkillTargeting.EnemyCirclePoint, AimAnchorKind.AimPoint, 0f, false)]   // 无射程不钳
        [InlineData(true, SkillTargeting.EnemyCirclePoint, AimAnchorKind.AimPoint, float.NaN, false)]
        public void ShouldClampPointToRange_TruthTable(bool combatPath, SkillTargeting kind, AimAnchorKind anchor, float range, bool expected)
        {
            Assert.Equal(expected, AimFeedbackRules.ShouldClampPointToRange(combatPath, kind, anchor, range));
        }

        [Fact]
        public void ShouldClampPointToRange_IsStrictSubsetOfRangeRingGate()
        {
            // 射程圈显隐 ⇒ 钳制闸必要非充分：两闸共享同一射程/形态/路径口径，钳制只多一条「锚点 = 落点」。
            foreach (SkillTargeting kind in Enum.GetValues(typeof(SkillTargeting)))
            {
                foreach (AimAnchorKind anchor in Enum.GetValues(typeof(AimAnchorKind)))
                {
                    foreach (float range in new[] { -1f, 0f, 5f, float.NaN, float.PositiveInfinity })
                    {
                        bool ring = AimFeedbackRules.ShouldShowRangeRing(true, kind, range);
                        bool clamp = AimFeedbackRules.ShouldClampPointToRange(true, kind, anchor, range);
                        if (clamp) Assert.True(ring, "钳制闸成立时射程圈必须也在：" + kind + "/" + anchor + "/" + range);
                    }
                }
            }
        }

        // ============================================================================================
        // ② 落点水平钳制（Core 纯函数 vs 宿主公式）
        // ============================================================================================

        private static DdVec3 V(float x, float y, float z)
        {
            return new DdVec3(x, y, z);
        }

        /// <summary>错版影子 1：拿 3D 距离钳（把高度也算进射程）——正解只看水平面。</summary>
        private static DdVec3 WrongShadow_ThreeDimensional(DdVec3 origin, DdVec3 aim, float range)
        {
            float dx = aim.X - origin.X;
            float dy = aim.Y - origin.Y;
            float dz = aim.Z - origin.Z;
            float dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            if (dist <= 1e-4f) return aim;
            float s = range / dist;
            return new DdVec3(origin.X + dx * s, origin.Y + dy * s, origin.Z + dz * s);
        }

        /// <summary>错版影子 2：钳完把高度改写成原点高度（丢失落点原高度）——地堡/山坡上会陷进地面或悬空。</summary>
        private static DdVec3 WrongShadow_OriginHeight(DdVec3 origin, DdVec3 aim, float range)
        {
            DdVec3 clamped = AimFeedbackRules.ClampPointToRange(origin, aim, range);
            return new DdVec3(clamped.X, origin.Y, clamped.Z);
        }

        [Fact]
        public void ClampPointToRange_OutsideRange_LandsExactlyOnTheRingAndKeepsAimHeight()
        {
            DdVec3 origin = V(0f, 0f, 0f);
            DdVec3 aim = V(30f, 5f, 40f); // 水平 50m，高度 +5
            DdVec3 clamped = AimFeedbackRules.ClampPointToRange(origin, aim, 10f);
            Assert.Equal(6f, clamped.X, 4);
            Assert.Equal(5f, clamped.Y, 4);   // 原高度保留（宿主：clampedPoint.y = aimPoint.y）
            Assert.Equal(8f, clamped.Z, 4);
            // 落点恰在射程环上（水平距离 = range）
            Assert.Equal(10f, MathF.Sqrt(clamped.X * clamped.X + clamped.Z * clamped.Z), 3);
            // 方向不变（同一象限、比例一致）
            Assert.Equal(clamped.X / clamped.Z, aim.X / aim.Z, 4);

            // 每例强制分歧断言：两个错版影子在这例上都必须与正解不等
            Assert.NotEqual(clamped.X, WrongShadow_ThreeDimensional(origin, aim, 10f).X, 3);
            Assert.NotEqual(clamped.Y, WrongShadow_OriginHeight(origin, aim, 10f).Y, 3);
        }

        [Fact]
        public void ClampPointToRange_InsideRange_ReturnsAimUnchanged()
        {
            DdVec3 origin = V(1f, 2f, 3f);
            DdVec3 aim = V(4f, 6f, 7f); // 水平 5m < 10
            DdVec3 clamped = AimFeedbackRules.ClampPointToRange(origin, aim, 10f);
            Assert.Equal(aim.X, clamped.X);
            Assert.Equal(aim.Y, clamped.Y);
            Assert.Equal(aim.Z, clamped.Z);
            // 分歧断言：错版（3D 距离）在这例会「误钳」（3D 距离 = √(9+16+16)=6.4 仍 < 10，不钳）——
            // 故本例改用「近距但高差极大」的对照，保证错版真会动、正解真不动。
            DdVec3 highAim = V(4f, 40f, 7f); // 水平 5m，3D 距离 ≈ 38m
            Assert.Equal(highAim.X, AimFeedbackRules.ClampPointToRange(origin, highAim, 10f).X);
            Assert.NotEqual(highAim.X, WrongShadow_ThreeDimensional(origin, highAim, 10f).X, 3);
        }

        [Fact]
        public void ClampPointToRange_NegativeQuadrant_MirrorsSymmetrically()
        {
            DdVec3 origin = V(-5f, 1f, -5f);
            DdVec3 aim = V(-35f, 9f, -45f); // 相对 (-30, +8, -40) 水平 50m
            DdVec3 clamped = AimFeedbackRules.ClampPointToRange(origin, aim, 4f);
            Assert.Equal(-5f + (-30f * 4f / 50f), clamped.X, 3);
            Assert.Equal(-5f + (-40f * 4f / 50f), clamped.Z, 3);
            Assert.Equal(9f, clamped.Y, 3);
            Assert.NotEqual(clamped.Z, WrongShadow_ThreeDimensional(origin, aim, 4f).Z, 3);
        }

        [Fact]
        public void ClampPointToRange_CoincidentAim_ReturnsAimWithoutDivision()
        {
            // 水平重合但高度不同：必须原样返回（宿主 dist <= 1e-4f 早退），不得出 NaN/Inf
            DdVec3 origin = V(5f, 0f, 5f);
            DdVec3 aim = V(5f, 3f, 5f);
            DdVec3 clamped = AimFeedbackRules.ClampPointToRange(origin, aim, 10f);
            Assert.Equal(aim.X, clamped.X);
            Assert.Equal(aim.Y, clamped.Y);
            Assert.Equal(aim.Z, clamped.Z);
            Assert.False(float.IsNaN(clamped.X) || float.IsNaN(clamped.Y) || float.IsNaN(clamped.Z));
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-3f)]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void ClampPointToRange_DegenerateRange_ReturnsAimUnchanged(float range)
        {
            // 预览侧守卫（宿主靠调用点 range > 0 前置）：坏射程绝不把落点搬到 NaN/Inf
            DdVec3 origin = V(0f, 0f, 0f);
            DdVec3 aim = V(100f, 2f, 0f);
            DdVec3 clamped = AimFeedbackRules.ClampPointToRange(origin, aim, range);
            Assert.Equal(100f, clamped.X);
            Assert.Equal(2f, clamped.Y);
            Assert.Equal(0f, clamped.Z);
        }

        [Fact]
        public void ClampPointToRange_NaNAim_DoesNotLeakNaNPosition()
        {
            DdVec3 origin = V(0f, 0f, 0f);
            DdVec3 aim = V(float.NaN, 1f, 2f);
            DdVec3 clamped = AimFeedbackRules.ClampPointToRange(origin, aim, 10f);
            // 守卫口径：距离 NaN ⇒ 原样返回（不把 NaN 传播成新坐标，也不静默改成 0）
            Assert.True(float.IsNaN(clamped.X), "NaN 落点原样返回（渲染侧另有 hasShape 闸兜底），实际：" + clamped.X);
        }

        // ============================================================================================
        // ③ 宿主镜像锁（源码提取；注释先剔，禁注释满足锁）
        // ============================================================================================

        /// <summary>宿主 `ClampToRange` 必须逐字保留的四条表达式（改一处就得同步 Core 镜像 + 本锁）。</summary>
        private static readonly string[] HostClampExpressions =
        {
            "Vector3 delta = aimPoint - origin;",
            "Vector3 flat = new Vector3(delta.x, 0f, delta.z);",   // 只取水平面：高度不进射程
            "float dist = flat.magnitude;",
            "if (dist <= 1e-4f) return aimPoint;",                 // 重合闸（与 Core ClampDistanceEpsilon 同值）
            "Vector3 clampedPoint = origin + flat * (maxRange / dist);",
            "clampedPoint.y = aimPoint.y;",                        // 原高度保留
            "return clampedPoint;",
        };

        private static string SkillTargetProviderSource()
        {
            return StripComments(ReadRepoText("src", "SkillTargetProvider.cs"));
        }

        private static string HostClampBody()
        {
            return ExtractMethodBody(SkillTargetProviderSource(),
                "private static Vector3 ClampToRange(Vector3 origin, Vector3 aimPoint, float maxRange)");
        }

        [Fact]
        public void HostClampToRange_HasTheExactMirrorExpressions()
        {
            string body = HostClampBody();
            foreach (string expression in HostClampExpressions)
            {
                Assert.Contains(expression, body);
            }
            // 负向：射程绝不拿 3D 长度算（高度不算进释放距离）
            Assert.DoesNotContain("delta.magnitude", body);
            Assert.DoesNotContain("(aimPoint - origin).magnitude", body);
        }

        [Fact]
        public void HostClampToRange_RealCodeMutations_AreCaught()
        {
            string body = HostClampBody();
            Assert.False(HostClampInvariantHolds(body.Replace("clampedPoint.y = aimPoint.y;", "clampedPoint.y = origin.y;")),
                "变异（钳完改写成原点高度）必须被判红");
            Assert.False(HostClampInvariantHolds(body.Replace("if (dist <= 1e-4f) return aimPoint;", "if (dist <= 0f) return aimPoint;")),
                "变异（重合闸阈值从 1e-4f 改成 0）必须被判红");
            Assert.False(HostClampInvariantHolds(body.Replace(
                    "Vector3 flat = new Vector3(delta.x, 0f, delta.z);", "Vector3 flat = new Vector3(delta.x, delta.y, delta.z);")),
                "变异（把高度塞进 flat = 改 3D 距离）必须被判红");
            Assert.False(HostClampInvariantHolds(body.Replace("float dist = flat.magnitude;", "float dist = flat.sqrMagnitude;")),
                "变异（拿平方长度当距离）必须被判红");
        }

        private static bool HostClampInvariantHolds(string body)
        {
            foreach (string expression in HostClampExpressions)
            {
                if (!body.Contains(expression)) return false;
            }
            if (body.Contains("delta.magnitude")) return false;
            if (body.Contains("(aimPoint - origin).magnitude")) return false;
            return true;
        }

        [Fact]
        public void HostEnemyCirclePoint_ClampGuardStillRequiresNoOverridePoint()
        {
            // 宿主的静默钳制闸：Kind == EnemyCirclePoint && overridePoint == null && Range > 0。
            // overridePoint 传点（Boss 机制 / 组件波次）**跳过钳制**是宿主语义，预览不得「顺手补钳」。
            string source = SkillTargetProviderSource();
            Assert.Contains(
                "targeting.Kind == SkillTargeting.EnemyCirclePoint && overridePoint == null && targeting.Range > 0f",
                source);
            // 钳制射程 = 缩放后射程（与几何快照 Shape.Range 同值）——预览禁再乘一遍倍率
            Assert.Contains("float maxRange = targeting.Range * Mathf.Max(0.1f, radiusMultiplier);", source);
            // 钳制原点 = overrideOrigin ?? caster.transform.position（不是含 Offset 的锚点）
            Assert.Contains("Vector3 origin = overrideOrigin ?? caster.transform.position;", source);
        }

        [Fact]
        public void CoreMirror_KeepsTheSameFormulaAndEpsilon()
        {
            string core = StripComments(ReadRepoText("src", "Core", "AimFeedbackRules.cs"));
            Assert.Contains("public const float ClampDistanceEpsilon = 1e-4f;", core);
            string body = ExtractMethodBody(core, "public static DdVec3 ClampPointToRange(DdVec3 origin, DdVec3 aim, float range)");
            Assert.Contains("float dx = aim.X - origin.X;", body);
            Assert.Contains("float dz = aim.Z - origin.Z;", body);
            Assert.Contains("float dist = MathF.Sqrt(dx * dx + dz * dz);", body); // 水平距离
            Assert.Contains("float s = range / dist;", body);
            Assert.Contains("if (dist <= range) return aim;", body);   // 射程内早退（宿主由调用点 dist > maxRange 保证）
            Assert.Contains("return new DdVec3(origin.X + dx * s, aim.Y, origin.Z + dz * s);", body);
            Assert.DoesNotContain("aim.Y - origin.Y", body);      // 高度不进距离
            Assert.DoesNotContain("origin.Y +", body);            // 高度不改成原点高度
            Assert.True(CoreClampInvariantHolds(body), "Core 钳制体必须满足镜像不变量");
            // 变异自证（真实代码变异）
            Assert.False(CoreClampInvariantHolds(body.Replace("return new DdVec3(origin.X + dx * s, aim.Y, origin.Z + dz * s);",
                "return new DdVec3(origin.X + dx * s, origin.Y, origin.Z + dz * s);")), "变异（改写成原点高度）必须被判红");
            Assert.False(CoreClampInvariantHolds(body.Replace("float dist = MathF.Sqrt(dx * dx + dz * dz);",
                "float dist = MathF.Sqrt(dx * dx + dz * dz + (aim.Y - origin.Y) * (aim.Y - origin.Y));")),
                "变异（3D 距离）必须被判红");
            Assert.False(CoreClampInvariantHolds(body.Replace("if (dist <= range) return aim;", "")),
                "变异（删掉射程内早退 ⇒ 圈被反向放大到射程外）必须被判红");
        }

        private static bool CoreClampInvariantHolds(string body)
        {
            if (!body.Contains("float dist = MathF.Sqrt(dx * dx + dz * dz);")) return false;
            if (!body.Contains("if (dist <= range) return aim;")) return false;
            if (!body.Contains("return new DdVec3(origin.X + dx * s, aim.Y, origin.Z + dz * s);")) return false;
            if (body.Contains("aim.Y - origin.Y")) return false;
            return true;
        }

        [Fact]
        public void CoreClampGate_DoesNotConsumeOverRange()
        {
            // 口径锁：预览钳制闸不吃 over_range（四表零行声明，见下条数据锁）。
            // 将来若真启用 over_range=reject，必须回来补「拒施时预览怎么呈现」的口径，不许静默漂移。
            string core = StripComments(ReadRepoText("src", "Core", "AimFeedbackRules.cs"));
            string gate = ExtractMethodBody(core, "public static bool ShouldClampPointToRange(bool combatPath, SkillTargeting kind, AimAnchorKind anchor, float range)");
            Assert.DoesNotContain("OverRange", gate);
            string ring = ExtractMethodBody(core, "public static bool ShouldShowRangeRing(bool combatPath, SkillTargeting kind, float range)");
            Assert.DoesNotContain("OverRange", ring);
        }

        [Fact]
        public void FourTables_DeclareNoOverRange_SoRejectCornerHasNoData()
        {
            var errors = new List<string>();
            List<ActiveSkillRowV2> rows = SkillCsvV2Parser.ParseActiveCsv(
                ReadRepoText("data", "active_skill_defs.csv"), "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            var offenders = new List<string>();
            foreach (ActiveSkillRowV2 row in rows)
            {
                if (row.TargetParams.Has("over_range")) offenders.Add(row.SkillId + "：" + row.TargetParams.Raw);
            }
            Assert.Empty(offenders);
        }

        // ============================================================================================
        // ④ 驱动接线锁（视觉槽 / 摆位源 / 染色 / 释放 / 钳制调用点）
        // ============================================================================================

        private static string DriverSource()
        {
            return StripComments(ReadRepoText("src", "AimFeedbackPreview.cs"));
        }

        private static string RangeSlotCreateBlock()
        {
            return ExtractBracedBlockAfter(DriverSource(), "if (_rangeGo == null)", "射程圈创建块");
        }

        private static string RangeRefreshBlock()
        {
            return ExtractBracedBlockAfter(DriverSource(), "if (_rangeGo != null)", "射程圈刷新块");
        }

        private static string ClampCenterBody()
        {
            return ExtractMethodBody(DriverSource(), "private Vector3 ClampCircleCenter(Vector3 center)");
        }

        [Fact]
        public void RangeSlot_UsesGroundBandSkinAndIsCreatedOncePerSession()
        {
            // 【规格同步 · Stage C】原瘦管径 torus + 线框材质 → 魂环同款地面窄槽花纹环带
            // （单位盘 + GetOrCreateGroundBodyTexture(最窄桶) + CreateTintedDiscMaterial）。
            string block = RangeSlotCreateBlock();
            Assert.Contains("SoulRingVisual.GetUnitDiscMesh()", block);
            Assert.Contains("SoulRingVisual.GetOrCreateGroundBodyTexture(ZoneCircleRules.BoundaryRingBucketIndex)", block);
            Assert.Contains("SoulRingVisual.CreateTintedDiscMaterial(TintNeutral, bandTex)", block);
            Assert.DoesNotContain("ProcAssets.GetOrCreateUnitTorusThinMesh()", block);
            Assert.DoesNotContain("ProcAssets.GetOrCreateUnitTorusMesh()", block);
            Assert.Contains("_rangeGo.SetActive(false)", block);                   // 新建即隐藏，防一帧脏显示
            Assert.Contains("NewBareVisual(\"Range\"", block);
            // 目标/落点两槽仍用线框材质（行为不变；NewVisual 仍消费 GetRangeWireMaterial 一次）
            string newVisual = ExtractMethodBody(DriverSource(), "private GameObject NewVisual(string name, out MeshFilter filter, out Material mat, Color color)");
            Assert.Contains("ProcAssets.GetRangeWireMaterial(color)", newVisual);
        }

        [Fact]
        public void RangeSlot_Visibility_IsDecidedByTheCorePredicate()
        {
            string block = RangeRefreshBlock();
            Assert.Contains("AimFeedbackRules.ShouldShowRangeRing(_geometry != null, rangeKind, _shape.Range)", block);
            Assert.Contains("SkillTargeting rangeKind = _geometry != null ? _geometry.Kind : SkillTargeting.None;", block);
            Assert.Contains("_rangeGo.SetActive(showRange)", block);
        }

        [Fact]
        public void RangeSlot_PositionSource_IsCasterTransform_NotCasterAnchor()
        {
            string block = RangeRefreshBlock();
            Assert.Contains("_rangeGo.transform.position = _caster.transform.position + Vector3.up * GroundLift;", block);
            // 负向铁律：CasterAnchor() 含 TargetingPlan.Offset，点选技射程不是从偏移点量的
            Assert.DoesNotContain("CasterAnchor", block);
            Assert.False(RangeRefreshInvariantHolds(block.Replace(
                "_rangeGo.transform.position = _caster.transform.position + Vector3.up * GroundLift;",
                "_rangeGo.transform.position = CasterAnchor() + Vector3.up * GroundLift;")),
                "变异（圆心改用含 Offset 的 CasterAnchor）必须被判红");
        }

        [Fact]
        public void RangeSlot_ScaleSource_IsAlreadyScaledRange()
        {
            // 【规格同步 · Stage C】窄槽环带带心归一化 = GroundBandCenterNorm：
            // scale = 已缩放射程 / GroundBandCenterNorm（带心才落在真实射程上）；仍禁再乘倍率/钳制。
            string block = RangeRefreshBlock();
            Assert.Contains("float bandScale = _shape.Range / SoulRingVisual.GroundBandCenterNorm;", block);
            Assert.Contains("_rangeGo.transform.localScale = new Vector3(bandScale, bandScale, bandScale);", block);
            Assert.DoesNotContain("RadiusMultiplier", block); // 已缩放，禁再乘一遍
            Assert.DoesNotContain("radiusMul", block);
            Assert.False(RangeRefreshInvariantHolds(block.Replace(
                "float bandScale = _shape.Range / SoulRingVisual.GroundBandCenterNorm;",
                "float bandScale = _shape.Radius / SoulRingVisual.GroundBandCenterNorm;")),
                "变异（scale 误吃圆半径而不是射程）必须被判红");
            Assert.False(RangeRefreshInvariantHolds(block.Replace(
                "float bandScale = _shape.Range / SoulRingVisual.GroundBandCenterNorm;",
                "float bandScale = _shape.Range;")),
                "变异（漏除 GroundBandCenterNorm ⇒ 带心半径错位）必须被判红");
        }

        private static bool RangeRefreshInvariantHolds(string block)
        {
            if (!block.Contains("_rangeGo.transform.position = _caster.transform.position + Vector3.up * GroundLift;")) return false;
            if (!block.Contains("float bandScale = _shape.Range / SoulRingVisual.GroundBandCenterNorm;")) return false;
            if (!block.Contains("_rangeGo.transform.localScale = new Vector3(bandScale, bandScale, bandScale);")) return false;
            if (!block.Contains("AimFeedbackRules.ShouldShowRangeRing(_geometry != null, rangeKind, _shape.Range)")) return false;
            if (block.Contains("CasterAnchor")) return false;
            return true;
        }

        [Fact]
        public void RangeSlot_TintAndDestroyChains_AreWired()
        {
            string source = DriverSource();
            string tint = ExtractMethodBody(source, "private void ApplyTint(Color tint)");
            Assert.Contains("if (_rangeMat != null) ProcAssets.SetMaterialColor(_rangeMat, tint);", tint);
            string destroy = ExtractMethodBody(source, "private void DestroyVisuals()");
            Assert.Contains("DestroyVisual(ref _rangeGo, ref _rangeMat, ref _rangeFilter);", destroy);
            // 变异自证：漏掉释放行必须被判红（否则每会话泄漏一份实例材质）
            Assert.False(DestroyInvariantHolds(destroy.Replace(
                "DestroyVisual(ref _rangeGo, ref _rangeMat, ref _rangeFilter);", "")),
                "变异（删掉射程圈释放行）必须被判红");
        }

        private static bool DestroyInvariantHolds(string destroy)
        {
            return destroy.Contains("DestroyVisual(ref _areaGo, ref _areaMat, ref _areaFilter);")
                && destroy.Contains("DestroyVisual(ref _targetGo, ref _targetMat, ref _targetFilter);")
                && destroy.Contains("DestroyVisual(ref _aimGo, ref _aimMat, ref _aimFilter);")
                && destroy.Contains("DestroyVisual(ref _rangeGo, ref _rangeMat, ref _rangeFilter);");
        }

        [Fact]
        public void CirclePlacement_ClampsPreviewCenterBeforePositioning()
        {
            string placeArea = ExtractMethodBody(DriverSource(),
                "private void PlaceArea(Vector3 aimPoint, Vector3 casterAnchor, Character target)");
            Assert.Contains("Vector3 center = ClampCircleCenter(CircleCenter(aimPoint, casterAnchor, target));", placeArea);
            Assert.Contains("_areaGo.transform.position = center + Vector3.up * GroundLift;", placeArea);
            // 变异自证：绕过钳制必须被判红
            Assert.False(CirclePlacementInvariantHolds(placeArea.Replace(
                "Vector3 center = ClampCircleCenter(CircleCenter(aimPoint, casterAnchor, target));",
                "Vector3 center = CircleCenter(aimPoint, casterAnchor, target);")),
                "变异（删掉预览钳制调用）必须被判红");

            string clampBody = ClampCenterBody();
            Assert.Contains("AimFeedbackRules.ShouldClampPointToRange(_geometry != null, kind, _shape.Anchor, _shape.Range)", clampBody);
            Assert.Contains("Vector3 origin = _caster.transform.position;", clampBody);
            Assert.Contains("AimFeedbackRules.ClampPointToRange(", clampBody);
            Assert.DoesNotContain("CasterAnchor", clampBody);
        }

        private static bool CirclePlacementInvariantHolds(string placeArea)
        {
            return placeArea.Contains("Vector3 center = ClampCircleCenter(CircleCenter(aimPoint, casterAnchor, target));")
                && placeArea.Contains("_areaGo.transform.position = center + Vector3.up * GroundLift;");
        }

        // ============================================================================================
        // ⑤ 薄管径网格（ProcAssets）——单例复用 + 真的「薄」
        // ============================================================================================

        private static string ProcAssetsSource()
        {
            return StripComments(ReadRepoText("src", "ProcAssets.cs"));
        }

        [Fact]
        public void ThinTorus_IsCachedAndReallyThin()
        {
            string source = ProcAssetsSource();
            Assert.Contains("private static Mesh s_unitTorusThinMesh;", source);
            string body = ExtractMethodBody(source, "public static Mesh GetOrCreateUnitTorusThinMesh()");
            Assert.Contains("if (s_unitTorusThinMesh == null)", body);
            Assert.Contains("s_unitTorusThinMesh = CreateTorus(1f, 0.012f, 96, 6);", body);
            Assert.Contains("return s_unitTorusThinMesh;", body);
            // 负向：不得与通用环共用缓存（共用 = 薄版静默失效，端内又变回 0.6m 粗管）
            Assert.DoesNotContain("s_unitTorusMesh", body);
            Assert.DoesNotContain("return s_unitTorusMesh;", body);
            // 负向：不得每次新建（每会话三处调用 = 网格泄漏）
            Assert.DoesNotContain("return CreateTorus(", body);
            // 薄度硬闸：管径必须显著小于通用环的 0.05（读源码字面量，禁口头承诺）
            float thinMinor = ParseCreateTorusMinorRadius(body);
            float fatMinor = ParseCreateTorusMinorRadius(
                ExtractMethodBody(source, "public static Mesh GetOrCreateUnitTorusMesh()"));
            Assert.Equal(0.012f, thinMinor, 5);
            Assert.Equal(0.05f, fatMinor, 5);
            Assert.True(thinMinor <= fatMinor * 0.5f, "薄版管径必须 ≤ 通用环一半，实际：" + thinMinor + " vs " + fatMinor);
        }

        /// <summary>从创建体里取 <c>CreateTorus(1f, 0.012f, …)</c> 的 second 参数（管径）。</summary>
        private static float ParseCreateTorusMinorRadius(string body)
        {
            const string anchor = "CreateTorus(1f, ";
            int at = body.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(at >= 0, "未找到 CreateTorus(1f, …) 调用：" + body);
            int start = at + anchor.Length;
            int end = body.IndexOf(",", start, StringComparison.Ordinal);
            Assert.True(end > start, "CreateTorus 管径参数无法解析");
            string literal = body.Substring(start, end - start).Trim();
            Assert.EndsWith("f", literal);
            return float.Parse(literal.Substring(0, literal.Length - 1),
                System.Globalization.CultureInfo.InvariantCulture);
        }

        // ============================================================================================
        // 助手
        // ============================================================================================

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ExtractBracedBlockAfter(string text, string anchor, string label)
        {
            return SourceLockKit.ExtractBracedBlockAfter(text, anchor, label);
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
