using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 经验浮字 + 升级飘字 + 升级音效离线源码锁（尘 2026-12-19 拍板；v3 2026-12-23 拍板：整套升级视觉特效取消）：
    ///   ① AddExp 有头顶金色「经验+N」浮字（+2.0m / 16 号 / #FFCE00），走原版 DamageText 本地 AddInworldText
    ///      （无 ShowText 广播 / 无 RPC / 无 ZDO / 无 ZNetView）；
    ///   ② OnLevelUp 不再有任何视觉特效（无 PlayFor、无 MonoBehaviour 驱动），改本地头顶 +3.2m 亮白金「升级！」飘字
    ///      （TextType.Bonus = 1.5× 字号 + 3s 停留，再放大 1.2× 且改色 #FFF6D8），与经验字同一套本地飘字核心；
    ///   ③ 连升多级同帧只放行一次：BeginUpgradeChain() 去重门 ⇒ 音效与「升级！」飘字各只出一次；
    ///   ④ 升级音效 H 版：1.50s 切片到 1.90s（335204 字节）+ 渐入渐出包络 + PlayFile 音量 0.4f；
    ///   ⑤ 负锁：DdLevelUpFx.cs 只剩文字与去重门（无 MonoBehaviour / Texture2D / Mesh / GetGlowMaterial / PlayFor /
    ///      光柱·光环·金屑·余烬等旧视觉残留），全文件仅 1 处 catch。
    /// </summary>
    public sealed class XpFloatFxTests
    {
        // ---------- ① 经验浮字 ----------

        [Fact]
        public void AddExp_ShowsLocalXpFloat_WithTotalAmount()
        {
            string host = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            string addExp = SourceLockKit.ExtractMethodBody(host, "public void AddExp(float amount)");
            Assert.Contains("Exp += amount;", addExp);
            Assert.Contains("CheckLevelUp();", addExp);
            Assert.Contains("DdXpFloatFx.ShowXp(player, amount);", addExp);
            Assert.Equal(1, CountOf(addExp, "DdXpFloatFx.ShowXp("));

            string code = SourceLockKit.StripComments(ReadSource("src", "DdLevelUpFx.cs"));
            string showXp = SourceLockKit.ExtractMethodBody(code, "public static void ShowXp(Player player, float amount)");
            Assert.Contains("if (player == null || player != Player.m_localPlayer) return;", showXp);
            Assert.Contains("if (amount <= 0f) return;", showXp);
            Assert.Contains("\"经验+\" + amount.ToString(\"0\", CultureInfo.InvariantCulture)", showXp);
            // 经验字：+2.0m 偏移、TextType.Normal、金色 NativePalette.Num、字号不放大（1f）。
            Assert.Contains("HeadOffsetMeters = 2f;", code);
            Assert.Contains("ShowLocalWorldText(player, HeadOffsetMeters, text, DamageText.TextType.Normal,", showXp);
            Assert.Contains("DdUiKit.NativePaletteLegacy.Num, 1f, \"[XpFloat]\");", showXp);   // B31：升级特效冻结

            // 共用核心：保留原版当前 alpha（淡出由原版管），反射失败告警（不崩溃、不沉默）。
            string core = SourceLockKit.ExtractMethodBody(code,
                "private static void ShowLocalWorldText(Player player, float offsetMeters, string text,");
            Assert.Contains("Vector3.up * offsetMeters", core);
            Assert.Contains("textField.color = new Color(color.r, color.g, color.b, current.a);", core);
            Assert.Contains("LogWarning(logTag + \" show failed: \" + e.Message)", core);
            Assert.Contains("LogWarning(\"[XpFloat] DamageText reflection resolve failed", code);
        }

        [Fact]
        public void FloatingText_UsesLocalDamageTextPath_NoBroadcastOrRpcOrZdo()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DdLevelUpFx.cs"));
            // 本地路径：反射 private AddInworldText（原版 ShowText 是 RPC 广播入口，禁用）。
            Assert.Contains("\"AddInworldText\"", code);
            Assert.Contains("\"m_worldTexts\"", code);
            Assert.Contains("\"m_textField\"", code);
            Assert.DoesNotContain("ShowText(", code);
            Assert.DoesNotContain("RPC_DamageText", code);
            // 零联机面：无 RPC 注册/调用、无 ZDO/ZNetView。
            Assert.DoesNotContain("InvokeRoutedRPC", code);
            Assert.DoesNotContain("RegisterRpc", code);
            Assert.DoesNotContain("ZRoutedRpc", code);
            Assert.DoesNotContain("ZNetView", code);
            Assert.DoesNotContain("ZDO", code);

            string host = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            string addExp = SourceLockKit.ExtractMethodBody(host, "public void AddExp(float amount)");
            Assert.DoesNotContain("InvokeRoutedRPC", addExp);
            Assert.DoesNotContain("ShowText(", addExp);
        }

        // ---------- ② 升级反馈（v3：无视觉特效，只剩本地飘字 + 音效） ----------

        [Fact]
        public void OnLevelUp_RemovesMessageHud_HasLocalLevelUpText_KeepsVitals()
        {
            string host = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            string onLevelUp = SourceLockKit.ExtractMethodBody(host, "private void OnLevelUp(int newLevel)");
            Assert.DoesNotContain("MessageHud", onLevelUp);
            Assert.DoesNotContain("魂力等级提升", onLevelUp);
            Assert.Contains("Spirit = SpiritMax;", onLevelUp);
            Assert.Contains("SkillSystem.RefreshArchetypeVitals(this, player);", onLevelUp);
            // v3 负锁：不再调旧视觉驱动 PlayFor（整个宿主文件都不得再有该调用）。
            Assert.DoesNotContain("PlayFor", onLevelUp);
            Assert.DoesNotContain("DdLevelUpFx.PlayFor(", host);
            // 改为本地飘字「升级！」（恰 1 次）。
            Assert.Contains("DdXpFloatFx.ShowLevelUp(player);", onLevelUp);
            Assert.Equal(1, CountOf(onLevelUp, "DdXpFloatFx.ShowLevelUp("));
        }

        // ---------- ③ 升级飘字：TextType.Bonus + 3.2m 偏移 + 亮白金 #FFF6D8 + 字号放大 ----------

        [Fact]
        public void LevelUpText_BonusType_Offset3Point2_WarmWhiteBiggerFont()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DdLevelUpFx.cs"));
            // 常量逐值锁：偏移 3.2m（经验字 2.0m）、字号再放大 1.2×、颜色 #FFF6D8。
            Assert.Contains("LevelUpOffsetMeters = 3.2f;", code);
            Assert.Contains("LevelUpFontScale = 1.2f;", code);
            Assert.Contains("s_levelUpColor = new Color(255f / 255f, 246f / 255f, 216f / 255f, 1f);", code);

            string showLevelUp = SourceLockKit.ExtractMethodBody(code, "public static void ShowLevelUp(Player player)");
            // 仅本地玩家；TextType.Bonus（原版 1.5× 字号 + 3s 停留）；文本「升级！」。
            Assert.Contains("if (player == null || player != Player.m_localPlayer) return;", showLevelUp);
            Assert.Contains("ShowLocalWorldText(player, LevelUpOffsetMeters, \"升级！\", DamageText.TextType.Bonus,", showLevelUp);
            Assert.Contains("s_levelUpColor, LevelUpFontScale, \"[LevelUpText]\");", showLevelUp);

            string core = SourceLockKit.ExtractMethodBody(code,
                "private static void ShowLocalWorldText(Player player, float offsetMeters, string text,");
            // 反射签名与原版一致：(TextType, Vector3, float, string, bool)；mySelf 恒 false。
            Assert.Contains("new object[] { type, pos, LargeFontDistance, text, false }", core);
            Assert.Contains("LargeFontDistance = 2f;", code);
            // 颜色保留当前 alpha；字号只在 fontScale > 1 时放大（经验字 1f 不变）。
            Assert.Contains("textField.color = new Color(color.r, color.g, color.b, current.a);", core);
            Assert.Contains("if (fontScale > 1f) textField.fontSize = Mathf.RoundToInt(textField.fontSize * fontScale);", core);

            // 数值锁：升级字比经验字高一档（3.2 > 2.0，差值 ≥ 1.0m）；字号确实放大（> 1）。
            float xpOffset = ParseConst(code, "HeadOffsetMeters = ");
            float levelOffset = ParseConst(code, "LevelUpOffsetMeters = ");
            float fontScale = ParseConst(code, "LevelUpFontScale = ");
            Assert.True(levelOffset > xpOffset, "升级字偏移必须高于经验字：" + levelOffset.ToString(CultureInfo.InvariantCulture));
            Assert.True(levelOffset - xpOffset >= 1.0f, "升级字与经验字至少错开 1m 防叠字");
            Assert.True(fontScale > 1f, "升级字字号必须再放大一档");
        }

        [Fact]
        public void FloatingText_BothEntriesShareOneLocalCore_AndOneCatch()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DdLevelUpFx.cs"));
            // 经验字与升级字共用同一核心：AddInworldText 反射调用点唯一、全文件 catch 唯一（Gate b 不新增）。
            Assert.Equal(1, CountOf(code, "s_addInworldText.Invoke("));
            Assert.Equal(1, CountOf(code, "catch"));
            Assert.Equal(2, CountOf(code, "ShowLocalWorldText(player,"));
            string showXp = SourceLockKit.ExtractMethodBody(code, "public static void ShowXp(Player player, float amount)");
            string showLevelUp = SourceLockKit.ExtractMethodBody(code, "public static void ShowLevelUp(Player player)");
            Assert.DoesNotContain("try", showXp);
            Assert.DoesNotContain("catch", showXp);
            Assert.DoesNotContain("try", showLevelUp);
            Assert.DoesNotContain("catch", showLevelUp);
        }

        // ---------- ④ 负锁：整套视觉特效已删（只剩文字与去重门） ----------

        [Fact]
        public void LevelUpFx_LegacyVisualDriver_Removed_FileOnlyHasTextAndGate()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DdLevelUpFx.cs"));
            // 旧视觉驱动（MonoBehaviour 单例 + 程序化纹理/网格/材质）全部退场。
            Assert.DoesNotContain("MonoBehaviour", code);
            Assert.DoesNotContain("Texture2D", code);
            Assert.DoesNotContain("new Mesh(", code);
            Assert.DoesNotContain("MeshFilter", code);
            Assert.DoesNotContain("MeshRenderer", code);
            Assert.DoesNotContain("GameObject", code);
            Assert.DoesNotContain("GetGlowMaterial", code);
            Assert.DoesNotContain("MaterialPropertyBlock", code);
            Assert.DoesNotContain("OnDestroy", code);
            Assert.DoesNotContain("PlayFor", code);
            Assert.DoesNotContain("PlayFile", code);
            Assert.DoesNotContain("SkillSounds", code);
            // 旧视觉元素字样也不得残留（光柱/光环/金屑/余烬/暖光斑/锥壳/光丝）。
            Assert.DoesNotContain("光柱", code);
            Assert.DoesNotContain("光环", code);
            Assert.DoesNotContain("金屑", code);
            Assert.DoesNotContain("余烬", code);
            Assert.DoesNotContain("暖光斑", code);
            Assert.DoesNotContain("锥壳", code);
            Assert.DoesNotContain("光丝", code);
            // 保留：DdLevelUpFx 去重门（非 MonoBehaviour 的静态类）。
            Assert.Contains("internal static class DdLevelUpFx", code);
            Assert.Contains("public static bool BeginUpgradeChain()", code);
            // DdXpFloatFx 仍是本地飘字静态类。
            Assert.Contains("internal static class DdXpFloatFx", code);
        }

        [Fact]
        public void LevelUpFanfare_OnLevelUp_LocalOnly_AndDedupedPerChain()
        {
            string host = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            string onLevelUp = SourceLockKit.ExtractMethodBody(host, "private void OnLevelUp(int newLevel)");
            const string gateAnchor = "if (player != null && player == Player.m_localPlayer && DdLevelUpFx.BeginUpgradeChain())";
            Assert.Contains(gateAnchor, onLevelUp);
            // H 版（切片 + 包络，不 bake 音量）⇒ 播放音量由 PlayFile 参数给 0.4f。
            Assert.Contains("SkillSounds.PlayFile(player, \"levelup_fanfare.wav\", 0.4f, 1f);", onLevelUp);
            Assert.DoesNotContain("levelup_fanfare.wav\", 0.8f", onLevelUp);
            Assert.Equal(1, CountOf(onLevelUp, "SkillSounds.PlayFile("));
            Assert.Equal(1, CountOf(onLevelUp, "\"levelup_fanfare.wav\""));
            Assert.Equal(1, CountOf(onLevelUp, "DdXpFloatFx.ShowLevelUp("));

            // 音效与「升级！」飘字必须在同一个去重门分支里（仅本地 + 同帧去重 ⇒ 各只一次）。
            string gateBlock = SourceLockKit.ExtractBracedBlockAfter(onLevelUp, gateAnchor, "升级去重门");
            Assert.Contains("SkillSounds.PlayFile(player, \"levelup_fanfare.wav\", 0.4f, 1f);", gateBlock);
            Assert.Contains("DdXpFloatFx.ShowLevelUp(player);", gateBlock);
            Assert.Equal(1, CountOf(gateBlock, "SkillSounds.PlayFile("));
            Assert.Equal(1, CountOf(gateBlock, "DdXpFloatFx.ShowLevelUp("));
            Assert.True(onLevelUp.IndexOf(gateAnchor, StringComparison.Ordinal)
                        < onLevelUp.IndexOf("SkillSounds.PlayFile(", StringComparison.Ordinal));
            Assert.True(onLevelUp.IndexOf("SkillSounds.PlayFile(", StringComparison.Ordinal)
                        < onLevelUp.IndexOf("DdXpFloatFx.ShowLevelUp(", StringComparison.Ordinal));

            string fx = SourceLockKit.StripComments(ReadSource("src", "DdLevelUpFx.cs"));
            Assert.Contains("private static int s_lastFanfareFrame = -1;", fx);
            string gate = SourceLockKit.ExtractMethodBody(fx, "public static bool BeginUpgradeChain()");
            Assert.Contains("if (s_lastFanfareFrame == Time.frameCount) return false;", gate);
            Assert.Contains("s_lastFanfareFrame = Time.frameCount;", gate);
            Assert.Contains("return true;", gate);
            // 音效只由去重门放行的那一次 OnLevelUp 发出；特效文件不碰音频。
            Assert.DoesNotContain("SkillSounds", fx);
            Assert.DoesNotContain("PlayFile", fx);
        }

        [Fact]
        public void EventAudioCatalog_DeclaresLevelupFanfare_ExistsAndIsPcm16()
        {
            Assert.Single(EventAudioCatalog.EventSoundFiles);
            Assert.Contains("levelup_fanfare.wav", EventAudioCatalog.EventSoundFiles);
            Assert.True(EventAudioCatalog.IsEventSoundFile("levelup_fanfare.wav"));
            Assert.True(EventAudioCatalog.IsEventSoundFile("LEVELUP_FANFARE.WAV"));
            Assert.False(EventAudioCatalog.IsEventSoundFile("cast_fire.wav"));

            string path = Path.Combine(RepoRoot(), "data", "Sounds", "levelup_fanfare.wav");
            Assert.True(File.Exists(path), "缺少升级音效文件：" + path);
            byte[] bytes = File.ReadAllBytes(path);
            string reason;
            Assert.True(FourCsvValidator.IsValidPcm16Wav(bytes, out reason), reason);
            Assert.Equal(335204, bytes.Length); // 44.1kHz / 16-bit / 立体声 / 1.90s 成品素材（H 版切片）
        }

        // H 版音效资产锁：1.50s 切到结尾 = 1.90s / 83790 帧 / 335160 数据字节；首尾归零证包络实际生效。
        [Fact]
        public void LevelUpFanfare_H190_AssetHeaderTrimAndEnvelope()
        {
            string path = Path.Combine(RepoRoot(), "data", "Sounds", "levelup_fanfare.wav");
            byte[] bytes = File.ReadAllBytes(path);
            Assert.Equal(335204, bytes.Length);
            Assert.Equal((byte)'R', bytes[0]);
            Assert.Equal((byte)'I', bytes[1]);
            Assert.Equal((byte)'F', bytes[2]);
            Assert.Equal((byte)'F', bytes[3]);
            Assert.Equal((ushort)1, BitConverter.ToUInt16(bytes, 20));        // PCM
            Assert.Equal((ushort)2, BitConverter.ToUInt16(bytes, 22));        // 立体声
            Assert.Equal(44100, BitConverter.ToInt32(bytes, 24));             // 44100 Hz
            Assert.Equal((ushort)16, BitConverter.ToUInt16(bytes, 34));       // 16-bit
            Assert.Equal(335160, BitConverter.ToInt32(bytes, 40));            // data 字节数
            const int frames = 335160 / 4;                                    // 2ch × 2B
            Assert.Equal(83790, frames);
            Assert.Equal(1.90, frames / 44100.0, 3);                          // 3.40s − 1.50s 切片
            // 起头 raised-cosine 渐入 + 0.90s 起缓降到尾 ⇒ 首帧与尾帧必须为 0（不能是硬切/未归零）。
            Assert.Equal((short)0, BitConverter.ToInt16(bytes, 44));
            Assert.Equal((short)0, BitConverter.ToInt16(bytes, 46));
            Assert.Equal((short)0, BitConverter.ToInt16(bytes, bytes.Length - 2));
            Assert.Equal((short)0, BitConverter.ToInt16(bytes, bytes.Length - 4));
        }

        // ---------- 公共 ----------

        // 从源码里取 `锚点` 之后的第一个数值字面量（到 `,` 或 `;` 为止；只用于锁数值大小关系）。
        private static float ParseConst(string text, string anchor)
        {
            int i = text.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(i >= 0, "源码里找不到常量锚点：" + anchor);
            int start = i + anchor.Length;
            int end = text.IndexOf(';', start);
            int comma = text.IndexOf(',', start);
            if (comma >= 0 && (end < 0 || comma < end)) end = comma;
            Assert.True(end > start, "常量锚点后缺分隔符：" + anchor);
            string raw = text.Substring(start, end - start).Trim().TrimEnd('f', 'F');
            return float.Parse(raw, CultureInfo.InvariantCulture);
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
