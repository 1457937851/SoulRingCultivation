using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// Stage D（2026-12-20）持续无实体效果 `damage_redirect` 的常驻法阵源码锁 + Core 判据锁：
    ///   · Core 判据：半径可用/到期 Time.time&gt;=ExpireAt/四类关闭源/重建判定；
    ///   · 宿主：Register 成功（本地玩家、非试放）建/更新（zone 法阵 + 年份色外圈）；ClearFor/ClearAll 立即收尾；
    ///   · 轮询：到期/死亡/换魂/档案消失收尾（幂等 BeginFade + 宿主销毁）；Update 零分配；零 catch；
    ///   · 单源：半径直接吃 profile.RadiusMeters（不乘 RadiusMultiplier）、元素色走 ElementColor、年份色走 TryOuterRingColor；
    ///   · 只本地玩家、试放抑制不建、不挂粒子。
    /// </summary>
    public sealed class DamageRedirectAuraTests
    {
        // ---------------- Core 判据（值级） ----------------

        [Fact]
        public void IsUsableRadius_AcceptsOnlyPositiveFinite()
        {
            Assert.True(DamageRedirectAuraRules.IsUsableRadius(8f));
            Assert.True(DamageRedirectAuraRules.IsUsableRadius(0.01f));
            Assert.False(DamageRedirectAuraRules.IsUsableRadius(0f));
            Assert.False(DamageRedirectAuraRules.IsUsableRadius(-1f));
            Assert.False(DamageRedirectAuraRules.IsUsableRadius(float.NaN));
            Assert.False(DamageRedirectAuraRules.IsUsableRadius(float.PositiveInfinity));
            Assert.False(DamageRedirectAuraRules.IsUsableRadius(float.NegativeInfinity));
        }

        [Fact]
        public void IsExpired_UsesGreaterOrEqual_AndStaysFalseForInfinite()
        {
            Assert.False(DamageRedirectAuraRules.IsExpired(9.99f, 10f));
            Assert.True(DamageRedirectAuraRules.IsExpired(10f, 10f));   // Time.time >= ExpireAt
            Assert.True(DamageRedirectAuraRules.IsExpired(10.01f, 10f));
            Assert.False(DamageRedirectAuraRules.IsExpired(9999f, float.PositiveInfinity));
            Assert.True(DamageRedirectAuraRules.IsExpired(float.NaN, 10f)); // NaN 保守判到期
            Assert.True(DamageRedirectAuraRules.IsExpired(1f, float.NaN));
        }

        [Fact]
        public void ShouldClose_AnyOfFourSources()
        {
            Assert.False(DamageRedirectAuraRules.ShouldClose(false, false, false, false));
            Assert.True(DamageRedirectAuraRules.ShouldClose(true, false, false, false));
            Assert.True(DamageRedirectAuraRules.ShouldClose(false, true, false, false));
            Assert.True(DamageRedirectAuraRules.ShouldClose(false, false, true, false));
            Assert.True(DamageRedirectAuraRules.ShouldClose(false, false, false, true));
        }

        [Fact]
        public void NeedsRebuild_OnlyWhenRadiusElementOrRingYearChanges()
        {
            Assert.False(DamageRedirectAuraRules.NeedsRebuild(8f, "fire", 10000, "W12_A09a", 8f, "fire", 10000, "W12_A09a"));
            Assert.False(DamageRedirectAuraRules.NeedsRebuild(8f, "", 0, "", 8f, null, 0, null));
            Assert.True(DamageRedirectAuraRules.NeedsRebuild(8f, "fire", 10000, "W12_A09a", 8.01f, "fire", 10000, "W12_A09a"));
            Assert.True(DamageRedirectAuraRules.NeedsRebuild(8f, "fire", 10000, "W12_A09a", 8f, "frost", 10000, "W12_A09a"));
            Assert.True(DamageRedirectAuraRules.NeedsRebuild(8f, "fire", 10000, "W12_A09a", 8f, "fire", 100000, "W12_A09a"));
            Assert.True(DamageRedirectAuraRules.NeedsRebuild(8f, "fire", 10000, "W12_A09a", 8f, "fire", 10000, "W16_A08a"));
        }

        // ---------------- 源码锁：视觉与生命周期 ----------------

        [Fact]
        public void Aura_SpawnsZoneCircleAndYearColoredBoundary_NoParticles_NoRadiusMultiply()
        {
            string aura = ReadStripped("src", "DamageRedirectAura.cs");
            Assert.False(string.IsNullOrEmpty(aura));
            Assert.DoesNotContain("catch", aura);
            Assert.DoesNotContain("ZoneCircleParticles", aura);
            Assert.DoesNotContain("RadiusMultiplier", aura);

            string build = ExtractMethodBody(aura, "private void BuildVisuals()");
            Assert.Contains("ZoneCircleVfx.Spawn(transform, _radiusMeters, DamageRedirectAuraRules.ZoneKind, _element)", build);
            Assert.Contains("DdZoneBoundaryVfx.Spawn(transform, _radiusMeters, outerColor)", build);
            Assert.Contains("SkillProjectiles.ElementColor(_element)", build);
            Assert.Contains("ZoneCircleRules.TryOuterRingColor(_ringYear", build);
            Assert.Contains("Color outerColor = elementColor;", build);
            Assert.Equal("zone", DamageRedirectAuraRules.ZoneKind);
        }

        [Fact]
        public void Aura_LocalPlayerOnly_AndRegisterNotifiesAfterPreviewGate()
        {
            string aura = ReadStripped("src", "DamageRedirectAura.cs");
            string ensure = ExtractMethodBody(aura,
                "public static void EnsureFor(Player player, SoulState soul, float radiusMeters, string element, int ringYear, string skillId)");
            Assert.Contains("player != Player.m_localPlayer", ensure);
            Assert.Contains("DamageRedirectAuraRules.IsUsableRadius(radiusMeters)", ensure);
            Assert.Contains("new GameObject(\"dd_damage_redirect_aura\")", ensure);
            Assert.Contains("_radiusMeters = radiusMeters;", ensure);

            string runtime = ReadStripped("src", "DamageRedirectRuntime.cs");
            // [规格同步 · 荆棘领域改开关型] 领域载体（persistent_zone）自带领域法阵，不另建重定向法阵
            // ⇒ Register 末尾追加可选参 bool spawnAura = true（判据单源 DamageRedirectRules.ShouldSpawnAura）；
            // 锁的意图（试放门之后才建视觉）不变。
            string reg = ExtractMethodBody(runtime,
                "public static void Register(Player player, SoulState soul, RedirectParams redirect, float durationSeconds, float now, string skillId, string element = \"\", int ringYear = 0, bool spawnAura = true)");
            int gate = reg.IndexOf("ForgePreviewRules.ShouldTouchLocalBody(", StringComparison.Ordinal);
            int ensureAt = reg.IndexOf("DdDamageRedirectAura.EnsureFor(", StringComparison.Ordinal);
            Assert.True(gate >= 0 && ensureAt > gate, "Register 必须先过试放抑制门，成功后才建视觉");
            Assert.Contains("if (player == Player.m_localPlayer && spawnAura)", reg);
            Assert.Contains("profile.RingYear, profile.SkillId)", reg);
            Assert.Contains("Element = element ?? \"\"", reg);
            Assert.Contains("RingYear = ringYear", reg);
            // 半径：Register 直接存 redirect.RadiusMeters（未乘 mul），视觉消费同一 profile.RadiusMeters。
            Assert.Contains("RadiusMeters = redirect.RadiusMeters > 0f ? redirect.RadiusMeters : DamageRedirectRules.DefaultRadiusMeters", reg);
            Assert.DoesNotContain("RadiusMultiplier", runtime);
        }

        [Fact]
        public void Runtime_AccessorIsReadOnly_AndExpireGateIsCoreRule()
        {
            string runtime = ReadStripped("src", "DamageRedirectRuntime.cs");
            string accessor = ExtractMethodBody(runtime,
                "public static bool TryGetActiveFor(Player player, SoulState soul, out DamageRedirectView view)");
            Assert.Contains("player == null || soul == null", accessor);
            Assert.Contains("if (player != Player.m_localPlayer) return false;", accessor);
            Assert.Contains("s_profiles.TryGetValue(soul, out profile)", accessor);
            Assert.Contains("DamageRedirectAuraRules.IsExpired(Time.time, profile.ExpireAt)", accessor);
            Assert.DoesNotContain("s_profiles.Remove(", accessor);
            Assert.DoesNotContain("s_profiles.Add(", accessor);
            Assert.DoesNotContain("s_profiles.Clear()", accessor);
            Assert.Contains("view = new DamageRedirectView(profile.RadiusMeters, profile.ExpireAt, profile.SkillId, profile.Element, profile.RingYear);", accessor);
        }

        [Fact]
        public void Lifecycle_ClearForAndClearAllNotifyClose_Idempotent()
        {
            string runtime = ReadStripped("src", "DamageRedirectRuntime.cs");
            string clearFor = ExtractMethodBody(runtime, "public static bool ClearFor(SoulState soul, string skillId)");
            Assert.Contains("if (removed) DdDamageRedirectAura.NotifyProfileRemoved(soul);", clearFor);
            string clearAll = ExtractMethodBody(runtime, "public static void ClearAll()");
            Assert.Contains("DdDamageRedirectAura.CloseActive();", clearAll);

            string aura = ReadStripped("src", "DamageRedirectAura.cs");
            string close = ExtractMethodBody(aura, "public void Close()");
            Assert.Contains("if (_closed) return;", close);
            Assert.Contains("_closed = true;", close);
            Assert.Contains("RetireVisuals();", close);
            Assert.Contains("if (gameObject != null) Destroy(gameObject);", close);
            string retire = ExtractMethodBody(aura, "private void RetireVisuals()");
            Assert.Contains("_circle.BeginFade();", retire);
            Assert.Contains("Destroy(_boundary.gameObject);", retire);
            // 幂等：NotifyProfileRemoved 按 soul 匹配才收；Close 有 _closed 闸
            string notify = ExtractMethodBody(aura, "public static void NotifyProfileRemoved(SoulState soul)");
            Assert.Contains("ReferenceEquals(s_active._soul, soul)", notify);
            Assert.Contains("s_active.Close();", notify);
        }

        [Fact]
        public void Aura_UpdatePollsZeroAlloc_AndClosesOnAllDisappearSources()
        {
            string aura = ReadStripped("src", "DamageRedirectAura.cs");
            string update = ExtractMethodBody(aura, "void Update()");
            Assert.DoesNotContain("new ", update);
            Assert.Contains("DamageRedirectAuraRules.ShouldClose(playerMissing, notLocalPlayer, playerDead, soulChanged)", update);
            Assert.Contains("Player.m_localPlayer != _player", update);
            Assert.Contains("_player.IsDead()", update);
            Assert.Contains("SoulState.Local", update);
            Assert.Contains("ReferenceEquals(SoulState.Local, _soul)", update);
            Assert.Contains("transform.position = _player.transform.position;", update);
            Assert.Contains("DamageRedirectRuntime.TryGetActiveFor(_player, _soul, out view)", update);
            Assert.Contains("Close();", update);
            Assert.Contains("DamageRedirectAuraRules.NeedsRebuild(", update);
            Assert.Contains("ApplyProfile(view.RadiusMeters, view.Element, view.RingYear, view.SkillId);", update);

            string apply = ExtractMethodBody(aura, "private void ApplyProfile(float radiusMeters, string element, int ringYear, string skillId)");
            Assert.Contains("DamageRedirectAuraRules.NeedsRebuild(", apply);
            Assert.Contains("RetireVisuals();", apply);
            Assert.Contains("BuildVisuals();", apply);
        }

        [Fact]
        public void Executor_PassesElementSingleSourceAndRingYear_WithoutRadiusMultiply()
        {
            string executor = ReadStripped("src", "SkillPayloadExecutor.cs");
            string body = ExtractMethodBody(executor, "private static int ExecuteDamageRedirect(SkillExecutionContext ctx, PayloadPlan p)");
            Assert.Contains("ForgePreviewRules.ShouldTouchLocalBody(", body);
            Assert.Contains("!string.IsNullOrEmpty(ctx.Element) ? ctx.Element : SoulSkillFx.InferElementFromPlan(ctx.Plan)", body);
            Assert.Contains("SkillSystem.EffectiveRingYear(ctx.Soul, ctx.Skill)", body);
            Assert.Contains("DamageRedirectRuntime.Register(", body);
            Assert.Contains("redirectElement, redirectRingYear", body);
            Assert.DoesNotContain("RadiusMultiplier", body);
            Assert.DoesNotContain("RadiusMeters *", body);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadStripped(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            string raw = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
            return SourceLockKit.StripComments(raw);
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }
    }
}
