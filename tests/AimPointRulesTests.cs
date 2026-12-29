using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 瞄准落点水平定位（2026-12-20 尘拍板：凹凸地形上瞄准指示器被近处凸起卡住）· 规则真值表 + 宿主接线锁。
    ///
    /// <para><b>改前</b>：<c>SkillProjectiles.AimPoint</c> 直接返回相机射线 <c>Physics.Raycast(ray, out hit, 80f)</c>
    /// 的命中点 ⇒ 凹凸地形上鼠标射线先被近处凸起/物件/自身/敌人 collider 截住，落点钉死不动，越过顶部才突跳。</para>
    ///
    /// <para><b>改后口径</b>：水平坐标 = 相机射线与「施法者脚下高度」水平面的交点（与 collider 无关 ⇒ 不卡）；
    /// 高度向下采样贴地（物理射线 → 高度图 → 兜底）；准星悬停活体角色（非施法者）时水平坐标取该角色位置、
    /// 高度取敌人身上射线命中点（<b>不贴地</b>，2026-12-20 尘二次拍板 B 案）；
    /// 既有 fallback 原值保留（UI/打字 = 正前方 15m + 抬 1.15m；射线朝天/超距 = 沿射线 25m）。</para>
    ///
    /// <para><b>锁不住的边</b>：Unity 相机/物理射线/ZoneSystem 只能靠源码锁＋端内回归兜底；
    /// 规则层（<see cref="AimPointRules"/>）是可离线真跑的真值表。</para>
    /// </summary>
    public sealed class AimPointRulesTests
    {
        // ============================================================================================
        // 一、常量锁（既有 fallback 原值与贴地探测几何）
        // ============================================================================================

        [Fact]
        public void Constants_KeepLegacyFallbacksAndProbeGeometry()
        {
            Assert.Equal(80f, AimPointRules.MaxRayDistance);          // 旧 Physics.Raycast(ray, out hit, 80f)
            Assert.Equal(25f, AimPointRules.RayFallbackDistance);     // 旧 ray.origin + ray.direction * 25f
            Assert.Equal(15f, AimPointRules.ModalForwardDistance);    // 旧正前方 15m
            Assert.Equal(1.15f, AimPointRules.ModalUpOffset);         // 旧抬 1.15m
            Assert.Equal(2f, AimPointRules.GroundProbeUpMeters);      // 贴地探测起点上抬（不越屋顶）
            Assert.Equal(24f, AimPointRules.GroundProbeDownMeters);   // 与全仓 SnapToGround 的 24m 同口径
            Assert.Equal(26f, AimPointRules.GroundProbeLengthMeters); // 2 + 24
            Assert.Equal(1e-4f, AimPointRules.MinDownwardSlope);
        }

        // ============================================================================================
        // 二、水平面投影真值表
        // ============================================================================================

        [Fact]
        public void FlatGround_AimingAtGroundPoint_ProjectsExactlyToThatPoint()
        {
            // 平地上相机射线「本来的命中点」= (x, 0, z)，参考平面也是 0 ⇒ 新旧实现同点（零偏移）
            DdVec3 cam = new DdVec3(-4f, 2.6f, 0f);
            DdVec3 target = new DdVec3(6f, 0f, 2f);
            DdVec3 dir = Normalize(target - cam);

            AimPointSolution sol = AimPointRules.Solve(cam, dir, 0f);

            Assert.Equal(AimPointBranch.HorizontalPlane, sol.Branch);
            Assert.True(sol.NeedsGroundSnap);
            Assert.Equal(6f, sol.Point.X, 2);
            Assert.Equal(2f, sol.Point.Z, 2);
            Assert.Equal(0f, sol.Point.Y, 5);   // 交点 Y 恒 = 参考面高度
        }

        [Fact]
        public void BumpyTerrain_NearBumpDoesNotBlock_ProjectionIsSmoothAndMonotonic()
        {
            // 核心病灶：旧实现打中近处凸起就钉住。水平投影与 collider 无关 ⇒ 鼠标小幅移动落点必连续前进。
            DdVec3 cam = new DdVec3(-4f, 2.6f, 0f);
            float prevX = float.PositiveInfinity;
            for (int i = 0; i <= 10; i++)
            {
                // 鼠标在屏幕上往下压：射线俯角 10°..30°（同一相机）⇒ 落点必须连续「变近」，中途绝不停在同一处
                float pitchDeg = 10f + i * 2f;
                float rad = pitchDeg * (float)(Math.PI / 180.0);
                DdVec3 dir = new DdVec3((float)Math.Cos(rad), -(float)Math.Sin(rad), 0f);

                AimPointSolution sol = AimPointRules.Solve(cam, dir, 0f);

                Assert.Equal(AimPointBranch.HorizontalPlane, sol.Branch);
                Assert.True(sol.Point.X < prevX, "俯角越大（往下压）落点越近，必须严格单调：i=" + i);
                prevX = sol.Point.X;
            }
        }

        [Fact]
        public void RayPointingUp_OrHorizontal_FallsBackToLegacyRayPoint()
        {
            DdVec3 cam = new DdVec3(-4f, 2.6f, 0f);
            DdVec3 up = new DdVec3(0.6f, 0.8f, 0f);
            AimPointSolution a = AimPointRules.Solve(cam, up, 0f);
            Assert.Equal(AimPointBranch.RayFallback, a.Branch);
            Assert.False(a.NeedsGroundSnap);
            Assert.Equal(cam.X + up.X * 25f, a.Point.X, 4);
            Assert.Equal(cam.Y + up.Y * 25f, a.Point.Y, 4);
            Assert.Equal(cam.Z + up.Z * 25f, a.Point.Z, 4);

            // 纯水平射线（dir.y == 0）同样回落
            DdVec3 flat = new DdVec3(1f, 0f, 0f);
            Assert.Equal(AimPointBranch.RayFallback, AimPointRules.Solve(cam, flat, 0f).Branch);

            // 近平（|dy| 低于阈值）同样回落，不产生除零/超远点
            DdVec3 almostFlat = new DdVec3(1f, -5e-5f, 0f);
            Assert.Equal(AimPointBranch.RayFallback, AimPointRules.Solve(cam, almostFlat, 0f).Branch);

            // 强制分歧：同样的回退公式在「下方有确实交点」的向上分支不成立（证明上面的 fallback 来自方向判定而非实现恒回退）
            Assert.Equal(AimPointBranch.HorizontalPlane, AimPointRules.Solve(cam, new DdVec3(0.6f, -0.8f, 0f), 0f).Branch);
        }

        [Fact]
        public void IntersectionBeyondMaxRayDistance_FallsBack()
        {
            DdVec3 cam = new DdVec3(0f, 10f, 0f);
            // 未归一化射线只为把 t 掐在边界上：t = (planeY - camY) / dy = -10 / dy
            // dy = -0.1 ⇒ t = 100m > 80m ⇒ 回落
            AimPointSolution far = AimPointRules.Solve(cam, new DdVec3(1f, -0.1f, 0f), 0f);
            Assert.Equal(AimPointBranch.RayFallback, far.Branch);

            // 边界：t 恰为 80m（dy = -0.125）⇒ 仍算命中
            AimPointSolution edge = AimPointRules.Solve(cam, new DdVec3(1f, -0.125f, 0f), 0f);
            Assert.Equal(AimPointBranch.HorizontalPlane, edge.Branch);
            Assert.Equal(80f, edge.Point.X, 3);

            // 略超边界（dy = -0.12 ⇒ t ≈ 83.3m）⇒ 回落
            AimPointSolution beyond = AimPointRules.Solve(cam, new DdVec3(1f, -0.12f, 0f), 0f);
            Assert.Equal(AimPointBranch.RayFallback, beyond.Branch);
        }

        [Fact]
        public void IntersectionBehindCamera_FallsBack()
        {
            // 相机在参考面下方 + 射线继续向下 ⇒ t < 0（交点在身后）⇒ 回落
            DdVec3 cam = new DdVec3(0f, -1f, 0f);
            DdVec3 dir = Normalize(new DdVec3(1f, -0.2f, 0f));
            Assert.Equal(AimPointBranch.RayFallback, AimPointRules.Solve(cam, dir, 0f).Branch);
        }

        [Fact]
        public void NonFiniteDirectionOrPlane_FallsBackWithoutNaN()
        {
            DdVec3 cam = new DdVec3(0f, 4f, 0f);
            Assert.Equal(AimPointBranch.RayFallback,
                AimPointRules.Solve(cam, new DdVec3(float.NaN, -0.5f, 0f), 0f).Branch);
            Assert.Equal(AimPointBranch.RayFallback,
                AimPointRules.Solve(cam, new DdVec3(0.5f, -0.5f, 0f), float.NaN).Branch);
            Assert.Equal(AimPointBranch.RayFallback,
                AimPointRules.Solve(cam, new DdVec3(0.5f, float.NegativeInfinity, 0f), 0f).Branch);

            DdVec3 at;
            Assert.False(AimPointRules.TryProjectToHorizontalPlane(cam, new DdVec3(1f, -0.5f, 0f), float.PositiveInfinity, 80f, out at));
        }

        [Fact]
        public void RayOriginAtPlaneHeight_PointingDown_ProjectsiAtT0()
        {
            // 相机恰在参考面高度（贴地极限）且向下：t = 0 ⇒ 水平位置 = 相机位置（合法、不炸）
            DdVec3 cam = new DdVec3(2f, 0f, 3f);
            AimPointSolution sol = AimPointRules.Solve(cam, Normalize(new DdVec3(0.3f, -0.9f, 0.1f)), 0f);
            Assert.Equal(AimPointBranch.HorizontalPlane, sol.Branch);
            Assert.Equal(2f, sol.Point.X, 5);
            Assert.Equal(3f, sol.Point.Z, 5);
        }

        [Fact]
        public void ElevatedTarget_CursorOverCharacterUsesCharacterAnchor_NotPlaneOvershoot()
        {
            // 敌人站在平地 8m 外、胸口高 1.2m：射线打到胸口后若继续推到脚下参考面会落到 ~18m 之外（甩到敌人身后）。
            // 这条用纯几何量化「必须保留角色锚点」的理由，并给出反向断言（平面投影确实会大幅过冲）。
            DdVec3 cam = new DdVec3(-4f, 2.6f, 0f);
            DdVec3 chest = new DdVec3(8f, 1.2f, 0f);
            DdVec3 dir = Normalize(chest - cam);
            AimPointSolution sol = AimPointRules.Solve(cam, dir, 0f);
            Assert.Equal(AimPointBranch.HorizontalPlane, sol.Branch);
            Assert.True(sol.Point.X > 8f + 5f, "纯平面投影应交在敌人身后远处（过冲 ≥ 5m），实得 X=" + sol.Point.X);

            // 悬停角色分支的判据：非法自身/死体/无角色一律不认（回平面投影）
            Assert.True(AimPointRules.ShouldAnchorToCharacter(true, false, false));
            Assert.False(AimPointRules.ShouldAnchorToCharacter(true, true, false));   // 施法者本人（旧实现会钉在自己身上）
            Assert.False(AimPointRules.ShouldAnchorToCharacter(true, false, true));   // 尸体
            Assert.False(AimPointRules.ShouldAnchorToCharacter(false, false, false)); // 射线没命中角色

            // B 案（2026-12-20 二次拍板）：悬停角色落点 = 角色水平位置 + 敌人身上命中点高度（不贴地到脚下）
            DdVec3 anchor = AimPointRules.SolveCharacterAnchor(new DdVec3(8f, 0f, 2f), chest);
            Assert.Equal(8f, anchor.X, 5);    // 水平 = 角色位置（不是平面投影的 ~18m）
            Assert.Equal(2f, anchor.Z, 5);
            Assert.Equal(1.2f, anchor.Y, 5);  // 高度 = 命中点（胸口 1.2m），不是脚下地面 0
        }

        [Fact]
        public void HoverCharacter_AnchorUsesCharacterXZ_AndHitPointHeight_NotGround()
        {
            // 敌人在斜坡上站得比脚下地面高：射线从相机（偏高）打到身体点 hit.point，而不是重直向下命中地面
            DdVec3 characterPos = new DdVec3(12f, 3.4f, -5f);
            DdVec3 hitPoint = new DdVec3(11.72f, 4.61f, -5.18f); // 命中点水平可以略偏（打中胶囊侧面）

            DdVec3 anchor = AimPointRules.SolveCharacterAnchor(characterPos, hitPoint);

            // 水平坐标取角色位置（保住「点谁打谁」，不取命中点水平也不取平面投影交点）
            Assert.Equal(12f, anchor.X, 5);
            Assert.Equal(-5f, anchor.Z, 5);
            // 高度 = 敌人身上命中点高度（旧行为 ≈ 1.0~1.4m 身体高），不是脚下地面（= 角色 Y 减去自身半高），也不是 0
            Assert.Equal(4.61f, anchor.Y, 5);
            Assert.NotEqual(characterPos.Y, anchor.Y, 3);

            // 平方地（脚下 = 0）对照：命中点高度仍不降为地面
            DdVec3 flat = AimPointRules.SolveCharacterAnchor(new DdVec3(8f, 0f, 0f), new DdVec3(7.8f, 1.25f, 0.1f));
            Assert.Equal(8f, flat.X, 5);
            Assert.Equal(0f, flat.Z, 5);
            Assert.Equal(1.25f, flat.Y, 5);

            // 脏高度（NaN/±Infinity）⇒ 退角色自身 Y，不产出 NaN 落点
            Assert.Equal(3.4f, AimPointRules.SolveCharacterAnchor(characterPos, new DdVec3(0f, float.NaN, 0f)).Y, 5);
            Assert.Equal(3.4f, AimPointRules.SolveCharacterAnchor(characterPos, new DdVec3(0f, float.PositiveInfinity, 0f)).Y, 5);
        }

        // ============================================================================================
        // 三、贴地高度三档回落
        // ============================================================================================

        [Fact]
        public void ResolveGroundY_Priority_RaycastThenZoneThenFallback()
        {
            AimGroundSource src;

            // ① 物理射线命中优先（即便高度图也给值）
            Assert.Equal(3.5f, AimPointRules.ResolveGroundY(true, 3.5f, true, 9f, 1f, out src));
            Assert.Equal(AimGroundSource.Raycast, src);

            // ② 射线未命中 ⇒ 高度图（斜坡高处：探测起点在坡体内部打不到，靠它兜住）
            Assert.Equal(9f, AimPointRules.ResolveGroundY(false, 0f, true, 9f, 1f, out src));
            Assert.Equal(AimGroundSource.ZoneHeightmap, src);

            // ③ 两档都拿不到 ⇒ 保留兜底高度（不硬钳到 0）
            Assert.Equal(1f, AimPointRules.ResolveGroundY(false, 0f, false, 0f, 1f, out src));
            Assert.Equal(AimGroundSource.Fallback, src);
        }

        [Fact]
        public void ResolveGroundY_NonFiniteSamples_SkipThatTier()
        {
            AimGroundSource src;

            // 命中高度 NaN（脏值）⇒ 不吃，退到高度图
            Assert.Equal(9f, AimPointRules.ResolveGroundY(true, float.NaN, true, 9f, 1f, out src));
            Assert.Equal(AimGroundSource.ZoneHeightmap, src);

            // 高度图也给 NaN/Infinity ⇒ 退到兜底
            Assert.Equal(1f, AimPointRules.ResolveGroundY(true, float.PositiveInfinity, true, float.NaN, 1f, out src));
            Assert.Equal(AimGroundSource.Fallback, src);

            // 强制分歧：有效命中不落这两条退化支
            Assert.Equal(2f, AimPointRules.ResolveGroundY(true, 2f, true, 9f, 1f, out src));
            Assert.Equal(AimGroundSource.Raycast, src);
        }

        [Fact]
        public void GroundProbeStartY_IsReferencePlusUpMeters()
        {
            Assert.Equal(12f, AimPointRules.GroundProbeStartY(10f), 5);
            Assert.Equal(-0.5f, AimPointRules.GroundProbeStartY(-2.5f), 5);
        }

        // ============================================================================================
        // 四、宿主接线锁（Unity 侧无法离线跑 ⇒ 锁源码事实）
        // ============================================================================================

        [Fact]
        public void Host_AimPoint_UsesCoreRules_AndKeepsBothLegacyFallbacks()
        {
            string sp = Code("src", "SkillProjectiles.cs");
            string body = SourceLockKit.ExtractMethodBody(sp, "public static Vector3 AimPoint(Player player)");

            // 判据与数学在 Core（单源），宿主只取数
            Assert.Contains("AimPointRules.Solve(", body);
            Assert.Contains("SnapAimPointToGround(", body);
            Assert.Contains("ResolveAimHoverCharacter(ray, player, out hitPoint)", body);
            // B 案：悬停角色分支走 SolveCharacterAnchor（角色水平 + 命中点高度），不得贴地
            Assert.Contains("AimPointRules.SolveCharacterAnchor(", body);
            string hoverBranch = SourceLockKit.ExtractBracedBlockAfter(body, "if (hover != null)", "悬停角色分支");
            Assert.Contains("hover.transform.position", hoverBranch);
            Assert.Contains("hitPoint.x", hoverBranch);
            Assert.Contains("hitPoint.y", hoverBranch);
            Assert.Contains("hitPoint.z", hoverBranch);
            Assert.DoesNotContain("SnapAimPointToGround(", hoverBranch);
            // 贴地采样只在平面分支调用（全方法仅 1 处调用点）
            Assert.Equal(1, CountOf(body, "SnapAimPointToGround("));
            // 旧的「相机射线打谁算谁」必须消失（病灶本体）
            Assert.DoesNotContain("return hit.point;", body);
            Assert.DoesNotContain("Physics.Raycast(ray, out hit, 80f)", body);
            // 既有 fallback：打字/UI ⇒ 正前方 15m + 抬 1.15m
            Assert.Contains("AimPointRules.ModalForwardDistance", body);
            Assert.Contains("AimPointRules.ModalUpOffset", body);
            // 既有 fallback：朝天/超距 ⇒ 沿射线 25m（逐位同旧表达式）
            Assert.Contains("ray.origin + ray.direction * AimPointRules.RayFallbackDistance", body);

            // 贴地采样：四层地面掩码（不含 character/item ⇒ 不会落在怪物/掉落物上），射线未命中回落高度图
            string snap = SourceLockKit.ExtractMethodBody(sp, "private static Vector3 SnapAimPointToGround(");
            Assert.Contains("LayerMask.GetMask(\"terrain\", \"static_solid\", \"piece\", \"Default\")", snap);
            Assert.DoesNotContain("character", snap);
            Assert.Contains("AimPointRules.GroundProbeStartY(referenceY)", snap);
            Assert.Contains("AimPointRules.GroundProbeLengthMeters", snap);
            Assert.Contains("ZoneSystem.instance.GetGroundHeight", snap);
            Assert.Contains("AimPointRules.ResolveGroundY(", snap);

            // 悬停角色探测：同旧射线（80m、全层最近命中）→ 取 Character 组件 → Core 判据 → 命中点经 out 传出作高度
            string hover = SourceLockKit.ExtractMethodBody(sp, "private static Character ResolveAimHoverCharacter(");
            Assert.Contains("Physics.Raycast(ray, out hit, AimPointRules.MaxRayDistance)", hover);
            Assert.Contains("GetComponentInParent<Character>()", hover);
            Assert.Contains("AimPointRules.ShouldAnchorToCharacter(", hover);
            Assert.Contains("hitPoint = hit.point;", hover);
            string hoverSig = SourceLockKit.ExtractMethodBlockIncludingSignature(sp, "private static Character ResolveAimHoverCharacter(");
            Assert.Contains("out Vector3 hitPoint", hoverSig);
        }

        [Fact]
        public void SingleSource_OnlySkillProjectilesResolvesAimPoint_NoSecondLocatorInPreview()
        {
            // 严禁第二条定位逻辑：Core 的水平定位只允许 SkillProjectiles 调用；
            // 预览（AimFeedbackPreview）只准读 SkillProjectiles.AimPoint，不得自己算投影。
            string sp = Code("src", "SkillProjectiles.cs");
            Assert.Equal(1, CountOf(sp, "AimPointRules.Solve("));

            string preview = Code("src", "AimFeedbackPreview.cs");
            Assert.Equal(1, CountOf(preview, "SkillProjectiles.AimPoint("));
            Assert.DoesNotContain("AimPointRules.Solve(", preview);
            Assert.DoesNotContain("TryProjectToHorizontalPlane(", preview);

            // 全仓（src/*.cs，不含 Core 自身实现）只有 SkillProjectiles.cs 用 Solve
            string srcDir = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(srcDir, "*.cs"))
            {
                if (string.Equals(Path.GetFileName(file), "SkillProjectiles.cs", StringComparison.Ordinal)) continue;
                string text = SourceLockKit.StripComments(File.ReadAllText(file, Encoding.UTF8).Replace("\r\n", "\n"));
                Assert.DoesNotContain("AimPointRules.Solve(", text);
            }
            foreach (string file in Directory.GetFiles(Path.Combine(srcDir, "Core"), "*.cs"))
            {
                if (string.Equals(Path.GetFileName(file), "AimPointRules.cs", StringComparison.Ordinal)) continue;
                string text = SourceLockKit.StripComments(File.ReadAllText(file, Encoding.UTF8).Replace("\r\n", "\n"));
                Assert.DoesNotContain("AimPointRules.Solve(", text);
            }
        }

        // ============================================================================================
        // 五、小工具
        // ============================================================================================

        private static DdVec3 Normalize(DdVec3 v)
        {
            float len = (float)Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
            return new DdVec3(v.X / len, v.Y / len, v.Z / len);
        }

        private static string Code(params string[] parts)
        {
            return SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts)), Encoding.UTF8)
                .Replace("\r\n", "\n"));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int i = 0;
            while (true)
            {
                int at = text.IndexOf(needle, i, StringComparison.Ordinal);
                if (at < 0) return n;
                n++;
                i = at + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
