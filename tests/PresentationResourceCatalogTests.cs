using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M8-03a 资源选择器内核：动画白名单过滤 / 分类 / VFX 预设 / 位移标注。
    public sealed class PresentationResourceCatalogTests
    {
        // ---------------- 动画人形骨架白名单 ----------------

        [Fact]
        public void CastTriggerNames_Are110Unique()
        {
            Assert.Equal(110, PresentationResourceCatalog.CastTriggerNames.Count);
            Assert.Equal(110, PresentationResourceCatalog.CastTriggerNames.Distinct().Count());
        }

        [Fact]
        public void CastTriggerNames_MatchBaselineJson()
        {
            string path = Path.Combine(RepoRoot(), "dev", "baselines", "anim_triggers_baseline.json");
            Assert.True(File.Exists(path), "找不到基线文件：" + path);

            using (var doc = JsonDocument.Parse(File.ReadAllText(path)))
            {
                var triggers = new HashSet<string>(StringComparer.Ordinal);
                foreach (var el in doc.RootElement.GetProperty("Parameters").EnumerateArray())
                {
                    if (el.GetProperty("Type").GetString() == "Trigger")
                        triggers.Add(el.GetProperty("Name").GetString());
                }

                Assert.Equal(110, triggers.Count);
                var cast = new HashSet<string>(PresentationResourceCatalog.CastTriggerNames, StringComparer.Ordinal);
                Assert.Equal(110, cast.Count);
                Assert.True(triggers.SetEquals(cast), "CastTriggerNames 与 anim_triggers_baseline.json 的 Trigger 集漂移");
            }
        }

        [Theory]
        [InlineData("swing_longsword0")]
        [InlineData("emote_wave")]
        [InlineData("dodge")]
        [InlineData("staff_fireball0")]
        public void IsKnownCastTrigger_KnownNames_True(string name)
        {
            Assert.True(PresentationResourceCatalog.IsKnownCastTrigger(name));
        }

        [Theory]
        [InlineData("troll_attack")]     // 生物动画不可 retarget，白名单里没有
        [InlineData("wolf_howl")]
        [InlineData("forward_speed")]    // 状态参数（Float）不是施法动作
        [InlineData("onGround")]
        [InlineData("")]
        [InlineData(null)]
        public void IsKnownCastTrigger_UnknownOrState_False(string name)
        {
            Assert.False(PresentationResourceCatalog.IsKnownCastTrigger(name));
        }

        [Fact]
        public void FilterCastTriggers_DropsCreatureAndStateParams()
        {
            var input = new[] { "swing_longsword0", "troll_attack", "forward_speed", "emote_wave", "onGround" };
            var result = PresentationResourceCatalog.FilterCastTriggers(input);
            Assert.Equal(new[] { "swing_longsword0", "emote_wave" }, result);
        }

        [Fact]
        public void FirstUnknownCastTrigger_ValidSpec_Null()
        {
            Assert.Null(PresentationResourceCatalog.FirstUnknownCastTrigger("swing_longsword0+swing_longsword2; dash:1.2"));
            Assert.Null(PresentationResourceCatalog.FirstUnknownCastTrigger("none"));
            Assert.Null(PresentationResourceCatalog.FirstUnknownCastTrigger(""));
        }

        [Fact]
        public void FirstUnknownCastTrigger_UnknownToken_ReturnsIt()
        {
            Assert.Equal("troll_attack", PresentationResourceCatalog.FirstUnknownCastTrigger("swing_longsword0; troll_attack"));
        }

        // ---------------- 动画分类 ----------------

        [Theory]
        [InlineData("swing_longsword0", 1)]
        [InlineData("swing_axe0", 2)]
        [InlineData("atgeir_attack0", 4)]
        [InlineData("knife_stab", 5)]
        [InlineData("staff_fireball0", 7)]
        [InlineData("emote_wave", 11)]
        [InlineData("death0", 12)]
        [InlineData("gpower", 10)] // 通用
        public void CategorizeAnim_MapsToCategory(string name, int cat)
        {
            Assert.Equal(cat, PresentationResourceCatalog.CategorizeAnim(name));
        }

        // ---------------- 音效分类 ----------------

        [Theory]
        [InlineData("sfx_sword_hit", 1)]
        [InlineData("sfx_axe_hit", 2)]
        [InlineData("sfx_troll_roar", 9)]
        [InlineData("sfx_wood_destroy", 10)]
        [InlineData("sfx_player_death", 11)]
        [InlineData("unknown_thing", 12)]
        public void CategorizeSound_MapsToCategory(string name, int cat)
        {
            Assert.Equal(cat, PresentationResourceCatalog.CategorizeSound(name));
        }

        // ---------------- VFX 预设 ----------------

        [Fact]
        public void VfxPresetNames_Are24Unique()
        {
            // 批 B · 件 4：23 → 24（support 尾插；S3 挂账销账）
            Assert.Equal(24, PresentationResourceCatalog.VfxPresetNames.Count);
            Assert.Equal(24, PresentationResourceCatalog.VfxPresetNames.Distinct().Count());
        }

        [Fact]
        public void VfxPresetNames_ExactSet_MatchesSpawnSwitch()
        {
            // 与 SoulSkillFx.SpawnPresetVfx 的 switch 分支镜像（xUnit 只引 Core、SoulSkillFx 在插件层不可达）；
            // 末 4 项是 P2-7 天降族（rain/meteor/bolt/arrow_rain），第 24 项是批 B 尾插的 support（与 default 共用分支体）。
            // 追加名只能尾插不得重排前 19 项（编辑器选择器锁）。
            Assert.Equal(new[]
            {
                "seal", "beam", "wall", "cone", "nova", "burst", "zone", "trap", "slash", "orbit",
                "summon_phantom", "food", "shield", "line", "pierce", "blunt", "dash", "chain", "heal",
                "rain", "meteor", "bolt", "arrow_rain", "support"
            }, PresentationResourceCatalog.VfxPresetNames);
        }

        [Theory]
        [InlineData("nova")]
        [InlineData("beam")]
        [InlineData("summon_phantom")]
        public void IsKnownVfxPreset_Known_True(string preset)
        {
            Assert.True(PresentationResourceCatalog.IsKnownVfxPreset(preset));
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public void IsKnownVfxPreset_Empty_True(string preset)
        {
            Assert.True(PresentationResourceCatalog.IsKnownVfxPreset(preset));
        }

        [Theory]
        [InlineData("NOVA")]
        public void IsKnownVfxPreset_CaseInsensitive_True(string preset)
        {
            Assert.True(PresentationResourceCatalog.IsKnownVfxPreset(preset));
        }

        [Theory]
        [InlineData("support")] // 批 B 起 support 是正式值域（候选表第 24 项），不再是兜底暗名
        [InlineData("SUPPORT")] // 值域判定大小写不敏感（与 s_vfxPresets 同口径）
        public void IsKnownVfxPreset_SupportKnown_True(string preset)
        {
            Assert.True(PresentationResourceCatalog.IsKnownVfxPreset(preset));
        }

        [Theory]
        [InlineData("explosion")]
        [InlineData("dd_s3_bogus_preset")]
        public void IsKnownVfxPreset_Unknown_False(string preset)
        {
            Assert.False(PresentationResourceCatalog.IsKnownVfxPreset(preset));
        }

        // ---------------- 位移标注 ----------------

        [Theory]
        [InlineData("swing_longsword0; dash:1.2")]
        [InlineData("back:3")]
        [InlineData("dash:0.5+swing_longsword0")]
        public void HasDisplacement_True(string spec)
        {
            Assert.True(PresentationResourceCatalog.HasDisplacement(spec));
        }

        [Theory]
        [InlineData("swing_longsword0")]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("none")]
        public void HasDisplacement_False(string spec)
        {
            Assert.False(PresentationResourceCatalog.HasDisplacement(spec));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
