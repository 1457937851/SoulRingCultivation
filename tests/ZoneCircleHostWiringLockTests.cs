using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 旋转法阵 Slice 3 · 本地宿主接入（DdPersistentZone）源码锁：
    ///   ① 所有显式销毁点走统一出口 BeginFadeAndDestroy（无裸 Destroy(gameObject) / Object.Destroy(zone.gameObject) 残留）
    ///      + OnDestroy 兜底带卸载守卫（ZNetScene.instance != null）；
    ///   ② D14 外圈色 = EffectiveRingYear → ZoneCircleRules.TryOuterRingColor → year<=0 回退 _vfxColor 单源；
    ///   ③ 挂起联动消费同一份 suspended（SetBoundaryVisible + _circle.SetShown(!suspended)，不新增距离判定）；
    ///   ④ ZoneCircleVfx.Spawn 只在 ZoneBoundaryVisible() 开关块内，元素走 ctx.Element → InferElementFromPlan 单源。
    /// xUnit 不引 Unity 程序集，仍为源码锁（SourceLockKit.StripComments 后断言）。
    /// </summary>
    public sealed class ZoneCircleHostWiringLockTests
    {
        private const string ComponentsFile = "SkillPrimitiveComponents.cs";

        // ---------------- ① 淡出/超载收编：统一出口 + 无裸销毁残留 + OnDestroy 卸载守卫 ----------------

        [Fact]
        public void SourceLock01_AllExplicitDestroySitesGoThroughBeginFadeAndDestroy()
        {
            string zone = ZoneClassBody();
            Assert.Contains("private void BeginFadeAndDestroy()", zone);
            string helper = SourceLockKit.ExtractMethodBody(zone, "private void BeginFadeAndDestroy()");
            Assert.Contains("if (_circle != null) _circle.BeginFade();", helper);
            Assert.Contains("Destroy(gameObject);", helper);
            // Slice 11：陷阱引爆/手动引爆走法阵超载爆炸统一出口（第二出口，内也有 Destroy(gameObject)）
            Assert.Contains("private void BeginOverloadAndDestroy()", zone);
            string overloadHelper = SourceLockKit.ExtractMethodBody(zone, "private void BeginOverloadAndDestroy()");
            Assert.Contains("if (_circle != null) _circle.BeginOverloadBurst(_shockColor);", overloadHelper);
            Assert.Contains("Destroy(gameObject);", overloadHelper);

            // 类体去掉两个统一出口本体后，不得残留任何裸销毁（显式销毁点全部收编）
            string rest = zone.Replace(helper, "").Replace(overloadHelper, "");
            Assert.DoesNotContain("Destroy(gameObject)", rest);
            Assert.DoesNotContain("Destroy(zone.gameObject)", zone);
            Assert.DoesNotContain("UnityEngine.Object.Destroy(zone.gameObject)", zone);

            // 非引爆路径（4 处）仍走 0.5s 淡出；引爆路径（FireTrap + Detonate×2）走超载爆炸
            Assert.Contains("zone.BeginFadeAndDestroy();", SourceLockKit.ExtractMethodBody(zone, "public static int RecallOwnedBy("));
            Assert.Contains("BeginFadeAndDestroy();", SourceLockKit.ExtractMethodBody(zone, "void Update()"));
            Assert.Contains("BeginFadeAndDestroy();", SourceLockKit.ExtractMethodBody(zone, "public void Recall()"));
            // [规格同步 · Slice 11] FireTrap 次数用尽与 Detonate（手动引爆）改走 BeginOverloadAndDestroy（法阵超载爆炸）
            Assert.Contains("BeginOverloadAndDestroy();", SourceLockKit.ExtractMethodBody(zone, "private void FireTrap("));
            Assert.Contains("BeginOverloadAndDestroy();", SourceLockKit.ExtractMethodBody(zone, "public void Detonate()"));
            Assert.Equal(4, CountOf(zone, "BeginFadeAndDestroy();"));
            Assert.Equal(3, CountOf(zone, "BeginOverloadAndDestroy();"));
        }

        [Fact]
        public void SourceLock02_OnDestroyHasFadeFallbackWithUnloadGuard()
        {
            string zone = ZoneClassBody();
            string onDestroy = SourceLockKit.ExtractMethodBody(zone, "void OnDestroy()");
            Assert.Contains("_circle.BeginFade()", onDestroy);
            // 卸载守卫：ZNetScene.instance != null 时（世界仍在）才淡出；卸载时直接不淡出
            int guardAt = onDestroy.IndexOf("ZNetScene.instance != null", StringComparison.Ordinal);
            int fadeAt = onDestroy.IndexOf("_circle.BeginFade()", StringComparison.Ordinal);
            Assert.True(guardAt >= 0 && fadeAt > guardAt, "OnDestroy 兜底必须先过卸载守卫（ZNetScene.instance != null）再 BeginFade");
            // 既有结构 token 不破：s_live 出表与 CleanupSkillOwnedState 各恰 1
            Assert.Contains("s_live.Remove(this);", onDestroy);
            Assert.Equal(1, CountOf(onDestroy, "SkillSystem.CleanupSkillOwnedState("));
        }

        // ---------------- ② D14 外圈色：年份色单源 + year<=0 回退 _vfxColor ----------------

        [Fact]
        public void SourceLock03_OuterRingColorUsesRingYearSingleSourceWithFallback()
        {
            string zone = ZoneClassBody();
            Assert.Contains("private Color _boundaryColor;", zone);
            string init = SourceLockKit.ExtractMethodBody(zone, "private void Init(");
            Assert.Contains("SkillSystem.EffectiveRingYear(ctx.Soul, ctx.Skill)", init);
            Assert.Contains("ZoneCircleRules.TryOuterRingColor(ringYear", init);
            // 失败/回退路径：先落 _vfxColor，再按 year>0 && TryOuterRingColor 为真覆盖
            Assert.Contains("_boundaryColor = _vfxColor;", init);
            Assert.Contains("ringYear > 0 && ZoneCircleRules.TryOuterRingColor(ringYear", init);
            Assert.Contains("new Color(ringR, ringG, ringB, _vfxColor.a)", init);
            // 边界实参用 _boundaryColor；_vfxColor 字段语义不动（天降仍吃 _vfxColor）；
            // [规格同步 · Slice 11] 陷阱冲击波改 _shockColor（元素色/回退年份色），不再用 _vfxColor。
            Assert.Contains("DdZoneBoundaryVfx.Spawn(transform, _radius, _boundaryColor)", init);
            Assert.Contains("DdSkyfallVfx.Spawn(transform, _radius, _vfxColor", init);
            Assert.Contains("DdNovaRing.Spawn(transform.position, _shockColor, _radius", zone);
            Assert.DoesNotContain("DdNovaRing.Spawn(transform.position, _vfxColor", zone);
        }

        // ---------------- ③ 挂起联动：消费同一份 suspended（不新增距离判定） ----------------

        [Fact]
        public void SourceLock04_SuspensionDrivesCircleWithSameSuspendedBool()
        {
            string zone = ZoneClassBody();
            string update = SourceLockKit.ExtractMethodBody(zone, "void Update()");
            Assert.Contains("SetBoundaryVisible(!suspended)", update);
            Assert.Contains("if (_circle != null) _circle.SetShown(!suspended);", update);
            Assert.Equal(1, CountOf(update, "DdEntityLifecycleRules.ShouldSuspend("));
            Assert.Equal(1, CountOf(update, "CasterDistanceMeters()"));
            Assert.Equal(1, CountOf(update, "SetBoundaryVisible("));
            // 顺序：先算 suspended → 摆边界/法阵显隐 → 再早退
            int decl = update.IndexOf("bool suspended =", StringComparison.Ordinal);
            int visible = update.IndexOf("SetBoundaryVisible(!suspended)", StringComparison.Ordinal);
            int circle = update.IndexOf("_circle.SetShown(!suspended)", StringComparison.Ordinal);
            int earlyReturn = update.IndexOf("if (suspended)", StringComparison.Ordinal);
            Assert.True(decl < visible && visible < circle && circle < earlyReturn,
                "同一 suspended 顺序应为：声明 → 边界显隐 → 法阵显隐 → 挂起早退");
        }

        // ---------------- ④ 法阵挂点在 ZoneBoundaryVisible 块内 + 元素推断单源 ----------------

        [Fact]
        public void SourceLock05_CircleSpawnOnlyInsideZoneBoundaryVisibleBlock_AndElementSingleSource()
        {
            string zone = ZoneClassBody();
            Assert.Contains("private ZoneCircleVfx _circle;", zone);
            string init = SourceLockKit.ExtractMethodBody(zone, "private void Init(");
            string gateBlock = SourceLockKit.ExtractBracedBlockAfter(init,
                "if (SkillGovernanceConfig.ZoneBoundaryVisible())", "领域边界开关块");
            Assert.Contains("DdZoneBoundaryVfx.Spawn(transform, _radius, _boundaryColor)", gateBlock);
            Assert.Contains("ZoneCircleVfx.Spawn(transform, _radius, _triggerOnEnter ? \"trap\" : \"zone\", zoneElement)", gateBlock);
            // [规格同步 · Slice 4c] 元素单源前置到 Init 顶部（法阵徽章 + 远端扩展载荷共用同一份 zoneElement）：
            // 原断言钉 gateBlock 内含 ctx.Element/InferElementFromPlan，现改钉 Init 顶部单源 + gateBlock 消费同一变量。
            Assert.Contains("string zoneElement = !string.IsNullOrEmpty(ctx.Element) ? ctx.Element : SoulSkillFx.InferElementFromPlan(ctx.Plan);", init);
            Assert.Contains("ctx.Element", init);
            Assert.Contains("SoulSkillFx.InferElementFromPlan(ctx.Plan)", init);
            // 法阵生成全类只此一处（且必须在开关块内，块外为 0）
            Assert.Equal(1, CountOf(zone, "ZoneCircleVfx.Spawn("));
            Assert.Equal(0, CountOf(init.Replace(gateBlock, ""), "ZoneCircleVfx.Spawn("));

            // 推断单源已公开（原 private 提为 public；宿主不再写第三份 HasDamageType 推断）
            string soulFx = ReadStripped("SoulSkillFx.cs");
            Assert.Contains("public static string InferElementFromPlan(SkillPrimitivePlan plan)", soulFx);
            Assert.DoesNotContain("HasDamageType", zone);
        }

        // ---------------- 辅助 ----------------

        private static string ZoneClassBody()
        {
            string src = ReadStripped(ComponentsFile);
            int start = src.IndexOf("public sealed class DdPersistentZone", StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到 DdPersistentZone");
            int end = src.IndexOf("public static class SkillDashSweep", start, StringComparison.Ordinal);
            Assert.True(end > start, "找不到 DdPersistentZone 的类尾锚点");
            return src.Substring(start, end - start);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadStripped(string fileName)
        {
            string path = Path.Combine(RepoRoot(), "src", fileName);
            string raw = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
            return SourceLockKit.StripComments(raw);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int idx = 0;
            while (true)
            {
                int found = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (found < 0) break;
                count++;
                idx = found + needle.Length;
            }
            return count;
        }
    }
}
