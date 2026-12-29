using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// Slice 11 源码/常量锁：陷阱引爆「法阵超载爆炸」演出 + 冲击波改元素色。
    ///   ① 三阶段常量（蓄闪 0.28 / 过曝白闪 0.12 / 爆散 0.22，总 ~0.62s；24Hz 闪；白化 0.6；1.0→1.10→1.35）；
    ///   ② ZoneCircleVfx.BeginOverloadBurst：脱离宿主 + 幂等 + 三阶段驱动 + 闪白时刻才出 DdNovaRing/fx_dynamite_explosion；
    ///   ③ FireTrap 次数用尽 / Detonate 走 BeginOverloadAndDestroy（_circle.BeginOverloadBurst），其它路径仍 BeginFadeAndDestroy；
    ///   ④ 冲击波色 = 元素色单源（空则回退 _boundaryColor），不得用 _vfxColor；法阵未开时保留直接爆炸回退。
    /// </summary>
    public sealed class ZoneCircleOverloadLockTests
    {
        private const string VfxFile = "ZoneCircleVfx.cs";
        private const string ComponentsFile = "SkillPrimitiveComponents.cs";

        [Fact]
        public void RuleLock_OverloadBurstConstants_MatchTimeline()
        {
            Assert.Equal(0.28f, ZoneCircleRules.OverloadBurstChargeSeconds);
            Assert.Equal(0.12f, ZoneCircleRules.OverloadBurstFlashSeconds);
            Assert.Equal(0.22f, ZoneCircleRules.OverloadBurstScatterSeconds);
            Assert.Equal(0.62f, ZoneCircleRules.OverloadBurstChargeSeconds
                + ZoneCircleRules.OverloadBurstFlashSeconds + ZoneCircleRules.OverloadBurstScatterSeconds, 4);
            Assert.Equal(24f, ZoneCircleRules.OverloadBurstFlickerHz);
            Assert.Equal(0.35f, ZoneCircleRules.OverloadBurstFlickerMinAlpha);
            Assert.Equal(0.6f, ZoneCircleRules.OverloadBurstWhiteningMax);
            Assert.Equal(1.10f, ZoneCircleRules.OverloadBurstFlashScale);
            Assert.Equal(1.35f, ZoneCircleRules.OverloadBurstScatterScale);
            Assert.Equal(0.45f, ZoneCircleRules.OverloadBurstShockwaveSeconds);
            Assert.True(ZoneCircleRules.OverloadBurstFlashScale > 1f
                        && ZoneCircleRules.OverloadBurstScatterScale > ZoneCircleRules.OverloadBurstFlashScale);
        }

        [Fact]
        public void SourceLock_BeginOverloadBurst_ThreePhases_ExplosionAtFlashMoment()
        {
            string zone = ReadStripped(VfxFile);
            Assert.DoesNotContain("catch", zone);
            string begin = SourceLockKit.ExtractMethodBody(zone, "public void BeginOverloadBurst(Color shockColor)");
            Assert.Contains("if (_bursting || _fading) return;", begin);
            Assert.Contains("_bursting = true;", begin);
            Assert.Contains("_burstExploded = false;", begin);
            Assert.Contains("transform.SetParent(null, true)", begin);
            Assert.DoesNotContain("Destroy", begin);

            string drive = SourceLockKit.ExtractMethodBody(zone, "private bool DriveOverloadBurst()");
            // 三阶段常量驱动
            Assert.Contains("ZoneCircleRules.OverloadBurstChargeSeconds", drive);
            Assert.Contains("ZoneCircleRules.OverloadBurstFlashSeconds", drive);
            Assert.Contains("ZoneCircleRules.OverloadBurstScatterSeconds", drive);
            // 蓄闪：方波闪烁 + 白化 + 缩放脉动
            Assert.Contains("ZoneCircleRules.OverloadBurstFlickerHz", drive);
            Assert.Contains("ZoneCircleRules.OverloadBurstFlickerMinAlpha", drive);
            Assert.Contains("ZoneCircleRules.OverloadBurstWhiteningMax", drive);
            Assert.Contains("ZoneCircleRules.OverloadBurstChargeScalePulse", drive);
            // 白闪：纯白 alpha=1 1.0→1.10；爆散：alpha 1→0、scale →1.35
            Assert.Contains("ApplyBurst(1f, 1f, scale);", drive);
            Assert.Contains("ZoneCircleRules.OverloadBurstFlashScale", drive);
            Assert.Contains("ZoneCircleRules.OverloadBurstScatterScale", drive);
            Assert.Contains("float alpha = 1f - u;", drive);
            // 闪白时刻才出爆炸演出（一次，跳帧也补发）
            Assert.Contains("if (t >= chargeEnd && !_burstExploded)", drive);
            Assert.Contains("_burstExploded = true;", drive);
            Assert.Contains("DdNovaRing.Spawn(center, _burstShockColor, ProbeRadius, ZoneCircleRules.OverloadBurstShockwaveSeconds);", drive);
            Assert.Contains("SkillSystem.SpawnVfx(\"fx_dynamite_explosion\", center + Vector3.up * 0.3f);", drive);
            // 零分配
            Assert.DoesNotContain("new ", drive);
            string apply = SourceLockKit.ExtractMethodBody(zone, "private void ApplyBurst(float whiten, float alphaScale, float scaleMul)");
            Assert.DoesNotContain("new ", apply);
            string applyLayer = SourceLockKit.ExtractMethodBody(zone, "private static void ApplyBurstLayer(Material mat, Color baseTint, float whiten, float alphaScale)");
            Assert.DoesNotContain("new ", applyLayer);
            Assert.Contains("Mathf.Lerp(baseTint.r, 1f, whiten)", applyLayer);

            string update = SourceLockKit.ExtractMethodBody(zone, "void Update()");
            Assert.Contains("if (_bursting)", update);
            Assert.Contains("DriveOverloadBurst()", update);
        }

        [Fact]
        public void SourceLock_TrapDetonateUseOverload_OtherPathsStillFade()
        {
            string zone = ZoneClassBody();
            Assert.Contains("private Color _shockColor;", zone);
            string init = SourceLockKit.ExtractMethodBody(zone, "private void Init(");
            // 冲击波色 = 元素色单源；空 ⇒ 回退年份色 _boundaryColor（不是 _vfxColor）
            Assert.Contains("_shockColor = string.IsNullOrEmpty(zoneElement) ? _boundaryColor : SkillProjectiles.ElementColor(zoneElement);", init);
            Assert.DoesNotContain("_shockColor = _vfxColor", init);

            // FireTrap：爆炸演出已挪进 overload（类内不再直接 fx_dynamite_explosion / DdNovaRing 在 FireTrap 内）
            string fireTrap = SourceLockKit.ExtractMethodBody(zone, "private void FireTrap(");
            Assert.Contains("BeginOverloadAndDestroy();", fireTrap);
            Assert.DoesNotContain("fx_dynamite_explosion", fireTrap);
            Assert.DoesNotContain("DdNovaRing.Spawn", fireTrap);
            Assert.Contains("PlayTrapExplosionFx();", fireTrap);   // 次数未尽再武装用普通爆炸

            // Detonate（手动引爆）：两分支都走 overload
            string detonate = SourceLockKit.ExtractMethodBody(zone, "public void Detonate()");
            Assert.Contains("BeginOverloadAndDestroy();", detonate);
            Assert.DoesNotContain("BeginFadeAndDestroy();", detonate);

            // overload 统一出口
            string overload = SourceLockKit.ExtractMethodBody(zone, "private void BeginOverloadAndDestroy()");
            Assert.Contains("if (_circle != null) _circle.BeginOverloadBurst(_shockColor);", overload);
            Assert.Contains("else PlayTrapExplosionFx();", overload);
            Assert.Contains("Destroy(gameObject);", overload);

            // 普通/回退爆炸：颜色必须是 _shockColor，不能是 _vfxColor
            string fx = SourceLockKit.ExtractMethodBody(zone, "private void PlayTrapExplosionFx()");
            Assert.Contains("SkillSystem.SpawnVfx(\"fx_dynamite_explosion\", transform.position + Vector3.up * 0.3f);", fx);
            Assert.Contains("DdNovaRing.Spawn(transform.position, _shockColor, _radius, ZoneCircleRules.OverloadBurstShockwaveSeconds);", fx);
            Assert.DoesNotContain("_vfxColor", fx);

            // 其它结束路径仍走 0.5s 淡出
            Assert.Contains("BeginFadeAndDestroy();", SourceLockKit.ExtractMethodBody(zone, "public void Recall()"));
            Assert.Contains("BeginFadeAndDestroy();", SourceLockKit.ExtractMethodBody(zone, "void Update()"));
            Assert.Contains("zone.BeginFadeAndDestroy();", SourceLockKit.ExtractMethodBody(zone, "public static int RecallOwnedBy("));
        }

        // ---------------- 辅助 ----------------

        private static string ZoneClassBody()
        {
            string src = ReadStripped(ComponentsFile);
            int start = src.IndexOf("public sealed class DdPersistentZone", StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到 DdPersistentZone");
            int end = src.IndexOf("public static class SkillDashSweep", start, StringComparison.Ordinal);
            Assert.True(end > start, "找不到 DdPersistentZone 类尾锚点");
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
    }
}
