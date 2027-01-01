using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// F13 伤害数字分色（大反馈批 12 项修复堆叠链 · 第 8 项）离线测试：
    ///   ① 判色纯层：各元素 / 并列 / 全 0 / Rgb 表 / 口径 B 的「原版白」判定（可离线证伪）；
    ///   ② 宿主补丁源码锁（tests 只引用 Core，Unity 侧行为只能源码锁 + 端内验证）：
    ///      Priority.Low 快照只读、AddInworldText 反射取刚加那条、口径 B 先查原色、只改 RGB 保留 alpha、
    ///      开关 off 直通、catch 全部带日志（Gate b）、不新增 RPC。
    /// </summary>
    public sealed class DamageNumberColorRulesTests
    {
        // ---------- 判色纯层 ----------

        [Theory]
        [InlineData(10f, 0f, 0f, 0f, 0f, 0f, DamageNumberTint.Physical)]
        [InlineData(0f, 10f, 0f, 0f, 0f, 0f, DamageNumberTint.Fire)]
        [InlineData(0f, 0f, 10f, 0f, 0f, 0f, DamageNumberTint.Frost)]
        [InlineData(0f, 0f, 0f, 10f, 0f, 0f, DamageNumberTint.Lightning)]
        [InlineData(0f, 0f, 0f, 0f, 10f, 0f, DamageNumberTint.Poison)]
        [InlineData(0f, 0f, 0f, 0f, 0f, 10f, DamageNumberTint.Spirit)]
        [InlineData(0f, 0f, 0f, 0f, 0f, 0f, DamageNumberTint.Physical)]
        public void Resolve_EachElement_MapsToExpectedTint(float physical, float fire, float frost, float lightning, float poison, float spirit, DamageNumberTint expected)
        {
            Assert.Equal(expected, DamageNumberColorRules.Resolve(physical, fire, frost, lightning, poison, spirit));
        }

        [Fact]
        public void Resolve_PhysicalVsEachElement_ElementWinsTie()
        {
            // Q25（2026-12-31 尘拍板甲：全局「元素优先于物理」）：物理 == 元素平手 ⇒ 元素色
            Assert.Equal(DamageNumberTint.Fire, DamageNumberColorRules.Resolve(5f, 5f, 0f, 0f, 0f, 0f));
            Assert.Equal(DamageNumberTint.Frost, DamageNumberColorRules.Resolve(5f, 0f, 5f, 0f, 0f, 0f));
            Assert.Equal(DamageNumberTint.Lightning, DamageNumberColorRules.Resolve(5f, 0f, 0f, 5f, 0f, 0f));
            Assert.Equal(DamageNumberTint.Poison, DamageNumberColorRules.Resolve(5f, 0f, 0f, 0f, 5f, 0f));
            Assert.Equal(DamageNumberTint.Spirit, DamageNumberColorRules.Resolve(5f, 0f, 0f, 0f, 0f, 5f));
        }

        [Fact]
        public void Resolve_ElementTieBreak_FireThenFrostThenPoisonThenLightningThenSpirit()
        {
            // 元素并列按 火 → 冰 → 毒 → 雷 → 精神 取先出现（复用 SoulWeaponRules.MainDamageType 的固定顺序）。
            Assert.Equal(DamageNumberTint.Fire, DamageNumberColorRules.Resolve(0f, 3f, 3f, 3f, 3f, 3f));
            Assert.Equal(DamageNumberTint.Frost, DamageNumberColorRules.Resolve(0f, 0f, 3f, 3f, 3f, 3f));
            Assert.Equal(DamageNumberTint.Poison, DamageNumberColorRules.Resolve(0f, 0f, 0f, 3f, 3f, 3f));
            Assert.Equal(DamageNumberTint.Lightning, DamageNumberColorRules.Resolve(0f, 0f, 0f, 3f, 0f, 3f));
        }

        [Fact]
        public void Resolve_HighestElementWins_NotFirstPositive()
        {
            Assert.Equal(DamageNumberTint.Frost, DamageNumberColorRules.Resolve(0f, 5f, 10f, 0f, 0f, 0f));
            Assert.Equal(DamageNumberTint.Lightning, DamageNumberColorRules.Resolve(0f, 0f, 0f, 20f, 10f, 0f));
            Assert.Equal(DamageNumberTint.Spirit, DamageNumberColorRules.Resolve(1f, 2f, 3f, 4f, 5f, 100f));
            Assert.Equal(DamageNumberTint.Fire, DamageNumberColorRules.Resolve(4f, 8f, 1f, 1f, 1f, 1f));
        }

        [Fact]
        public void Resolve_AllZero_FallsBackToPhysicalWhite()
        {
            // 全 0（含只有 m_nonPlayer 的情形 —— m_nonPlayer 不在六口径里、不参与判定）⇒ 物理白。
            Assert.Equal(DamageNumberTint.Physical, DamageNumberColorRules.Resolve(0f, 0f, 0f, 0f, 0f, 0f));
            Assert.Equal(0xFFFFFF, DamageNumberColorRules.Rgb(DamageNumberColorRules.Resolve(0f, 0f, 0f, 0f, 0f, 0f)));
        }

        [Fact]
        public void RgbPalette_MatchesApprovedValues()
        {
            Assert.Equal(0xFFFFFF, DamageNumberColorRules.Rgb(DamageNumberTint.Physical));
            Assert.Equal(0xFF6138, DamageNumberColorRules.Rgb(DamageNumberTint.Fire));
            Assert.Equal(0x8CD9FF, DamageNumberColorRules.Rgb(DamageNumberTint.Frost));
            Assert.Equal(0xB873FF, DamageNumberColorRules.Rgb(DamageNumberTint.Lightning)); // 电光紫
            Assert.Equal(0x99FF80, DamageNumberColorRules.Rgb(DamageNumberTint.Poison));
            Assert.Equal(0xD1DEF5, DamageNumberColorRules.Rgb(DamageNumberTint.Spirit));
        }

        [Fact]
        public void RgbChannels_ApproximateApprovedFloats()
        {
            // 0xRRGGBB 8-bit 量化后与拍板浮点值的舍入误差 ≤ 0.005。
            AssertColorNear(1.00f, 0.38f, 0.22f, DamageNumberTint.Fire);
            AssertColorNear(0.55f, 0.85f, 1.00f, DamageNumberTint.Frost);
            AssertColorNear(0.72f, 0.45f, 1.00f, DamageNumberTint.Lightning);
            AssertColorNear(0.60f, 1.00f, 0.50f, DamageNumberTint.Poison);
            AssertColorNear(0.82f, 0.87f, 0.96f, DamageNumberTint.Spirit);
            AssertColorNear(1.00f, 1.00f, 1.00f, DamageNumberTint.Physical);
        }

        private static void AssertColorNear(float r, float g, float b, DamageNumberTint tint)
        {
            int rgb = DamageNumberColorRules.Rgb(tint);
            Assert.InRange(Math.Abs(DamageNumberColorRules.Red(rgb) - r), 0f, 0.005f);
            Assert.InRange(Math.Abs(DamageNumberColorRules.Green(rgb) - g), 0f, 0.005f);
            Assert.InRange(Math.Abs(DamageNumberColorRules.Blue(rgb) - b), 0f, 0.005f);
        }

        // ---------- 口径 B（只染原版白，保留红/黄/灰）----------

        [Fact]
        public void IsVanillaWhite_OnlyExactVanillaWhitePasses()
        {
            Assert.True(DamageNumberColorRules.IsVanillaWhite(1f, 1f, 1f));
            Assert.True(DamageNumberColorRules.IsVanillaWhite(0.999f, 1.001f, 1f)); // 容差内
        }

        [Fact]
        public void IsVanillaWhite_PreservesVanillaSemanticColors()
        {
            Assert.False(DamageNumberColorRules.IsVanillaWhite(1f, 0f, 0f));       // 玩家自己受伤 = 红
            Assert.False(DamageNumberColorRules.IsVanillaWhite(1f, 1f, 0f));       // 弱点 = 黄
            Assert.False(DamageNumberColorRules.IsVanillaWhite(0.6f, 0.6f, 0.6f)); // 抗性 / 免疫 = 灰
            Assert.False(DamageNumberColorRules.IsVanillaWhite(0.5f, 0.5f, 0.5f)); // "0" = 灰
            Assert.False(DamageNumberColorRules.IsVanillaWhite(0.8f, 0.7f, 0.7f)); // TooHard
            Assert.False(DamageNumberColorRules.IsVanillaWhite(1f, 0.63f, 0.24f)); // Bonus
        }

        [Fact]
        public void CfgKey_IdentityAndDefault()
        {
            Assert.Equal("战斗界面", DamageNumberColorRules.CfgSection);
            Assert.Equal("伤害数字分色", DamageNumberColorRules.CfgKeyEnabled);
            Assert.True(DamageNumberColorRules.CfgDefaultEnabled);
        }

        // ---------- 宿主补丁源码锁 ----------

        [Fact]
        public void SourceLock_PatchA_CaptureIsPriorityLow_ReadOnlySnapshot()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DamageNumberColorPatches.cs"));
            Assert.Contains("[HarmonyPatch(typeof(Character), \"ApplyDamage\")]", code);
            Assert.Contains("[HarmonyPriority(Priority.Low)]", code);
            // 快照读 m_damage，只读不写（既有 CombatPatches 逻辑零触碰；本文件不得改 hit）。
            Assert.Contains("HitData.DamageTypes d = hit.m_damage;", code);
            Assert.DoesNotContain("hit.m_damage =", code);
            Assert.DoesNotContain("hit.m_damage=", code);
            // 物理合计口径：通用 + 四物理 + 两工具。
            Assert.Contains("d.m_damage + d.m_blunt + d.m_slash + d.m_pierce + d.m_chop + d.m_pickaxe", code);
            // [ThreadStatic] 上下文 + 嵌套计数（照 CombatPatches 模板）。
            Assert.Contains("[ThreadStatic] private static bool s_hasPending;", code);
            Assert.Contains("[ThreadStatic] private static int s_depth;", code);
        }

        [Fact]
        public void SourceLock_PatchB_AddInworldText_ReflectsNewestItem_OnlyRepaintsRgb()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DamageNumberColorPatches.cs"));
            Assert.Contains("[HarmonyPatch(typeof(DamageText), \"AddInworldText\")]", code);
            Assert.Contains("AccessTools.Field(typeof(DamageText), \"m_worldTexts\")", code);
            Assert.Contains("\"m_textField\"", code);
            Assert.Contains("list.Count != __state + 1", code);

            string body = SourceLockKit.ExtractMethodBody(code, "private static void Postfix(DamageText __instance, int __state)");
            // 口径 B：先判原版白，再上元素色（顺序锁）。
            int whiteCheck = body.IndexOf("IsVanillaWhite(", StringComparison.Ordinal);
            int writeColor = body.IndexOf("textField.color = new Color(", StringComparison.Ordinal);
            Assert.True(whiteCheck > 0 && writeColor > whiteCheck, "必须先过 IsVanillaWhite 再改色");
            // 只改 RGB：第 4 参数原样带回当前 alpha（alpha 归原版 UpdateWorldTexts 管）；不得写 alpha 字段。
            Assert.Contains("current.a);", body);
            Assert.DoesNotContain(".a =", body);
            Assert.Equal(1, body.Split(new[] { "new Color(" }, StringSplitOptions.None).Length - 1);
            // 染完必须消费上下文（同一笔伤害只染一条）。
            Assert.Contains("PatchDdDamageColorCapture.Consume();", body);
        }

        [Fact]
        public void SourceLock_Patch_HasContextEarlyExit_AndCfgOffPassThrough()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DamageNumberColorPatches.cs"));
            Assert.Contains("if (!PatchDdDamageColorCapture.HasPending) return;", code);
            Assert.Contains("if (DouluoPlugin.CfgDamageNumberColor != null && !DouluoPlugin.CfgDamageNumberColor.Value) return;", code);
        }

        [Fact]
        public void SourceLock_Patch_EveryCatchLogs_NeverEmptyOrSilent()
        {
            // Gate b catch 基线：新增文件不得有空 catch / 沉默 catch（否则顶破基线且禁 -UpdateBaseline）。
            string code = SourceLockKit.StripComments(ReadSource("src", "DamageNumberColorPatches.cs"));
            int catches = CountOf(code, "catch (Exception");
            int logs = CountOf(code, "DouluoPlugin.Log.LogWarning(");
            Assert.True(catches >= 4, "预期至少 4 处 catch（A Prefix/Postfix + B Prefix/Postfix）");
            Assert.Equal(catches, logs);
        }

        [Fact]
        public void SourceLock_Patch_NoNewRpc_NoProtocolChange()
        {
            // 多人全端同步=登记债（需新 RPC 换包）；本批单机版 victims owner 端分色，不得动协议。
            string code = SourceLockKit.StripComments(ReadSource("src", "DamageNumberColorPatches.cs"));
            Assert.DoesNotContain("InvokeRoutedRPC", code);
            Assert.DoesNotContain("ZRoutedRpc", code);
            Assert.DoesNotContain("Register<", code);
        }

        [Fact]
        public void SourceLock_CfgBinding_UsesCoreDefaultAndLiteralNames()
        {
            string host = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            Assert.Contains("CfgDamageNumberColor = BindLocal(\"战斗界面\", \"伤害数字分色\", DamageNumberColorRules.CfgDefaultEnabled,", host);
            string map = SourceLockKit.StripComments(ReadSource("src", "Core", "ConfigLocalizationRules.cs"));
            Assert.Contains("new ConfigLocalizationMapping(\"HUD\", \"DamageNumberColor\", \"战斗界面\", \"伤害数字分色\")", map);
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
