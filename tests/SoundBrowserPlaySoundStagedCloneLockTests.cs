using System;
using System.IO;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 第 4 项锁：`SoundBrowser.PlaySound` 不再裸 Instantiate，走既有 staged 克隆单源
    /// `DdVanillaFxClone.SpawnAt`（按 `DragonBreathFxRules.ShouldStripComponent` 剥 ZNetView 等）＋失败诚实。
    /// tests 不引插件程序集 ⇒ 宿主侧只能源码形状锁 + 内存变异（同既有约定）。
    /// </summary>
    public sealed class SoundBrowserPlaySoundStagedCloneLockTests
    {
        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path, new UTF8Encoding(false)).Replace("\r\n", "\n");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string SoundBrowser()
        {
            return ReadSource("src", "SoundBrowser.cs");
        }

        private static string PlaySoundBody()
        {
            return SourceLockKit.ExtractMethodBody(SoundBrowser(), "public static bool PlaySound(string prefabName)");
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0) { n++; at += needle.Length; }
            return n;
        }

        private static string MutateOnce(string text, string from, string to)
        {
            Assert.Equal(1, CountOf(text, from));
            return text.Replace(from, to);
        }

        private static void AssertBalanced(string snippet)
        {
            int paren = 0, brace = 0;
            for (int i = 0; i < snippet.Length; i++)
            {
                char c = snippet[i];
                if (c == '{') brace++;
                else if (c == '}') brace--;
                else if (c == '(') paren++;
                else if (c == ')') paren--;
            }
            Assert.Equal(0, brace);
            Assert.Equal(0, paren);
        }

        /// <summary>PlaySound 走 staged 克隆单源、无裸 Instantiate/无自写销毁/无第二份剥离名单、先 Resolve 判空再 Spawn。</summary>
        private static bool StagedInvariant(string body)
        {
            string code = SourceLockKit.StripComments(body);
            if (code.Contains("Instantiate(")) return false;
            if (code.Contains("ScheduleDestroy")) return false;
            string[] stripNames = { "ZNetView", "ZSyncTransform", "TimedDestruction", "CamShaker" };
            for (int i = 0; i < stripNames.Length; i++)
            {
                if (code.Contains(stripNames[i])) return false;   // 禁第二份剥离名单字面量
            }
            if (!code.Contains("if (VanillaAssetLookup.Resolve(prefabName) == null) return false;")) return false;
            if (!code.Contains("DdVanillaFxClone.SpawnAt(prefabName, p.transform.position + Vector3.up * 1.2f, Quaternion.identity, 4f);"))
                return false;
            int resolve = code.IndexOf("VanillaAssetLookup.Resolve(prefabName)", StringComparison.Ordinal);
            int spawn = code.IndexOf("DdVanillaFxClone.SpawnAt(prefabName", StringComparison.Ordinal);
            int ok = code.IndexOf("return true;", StringComparison.Ordinal);
            return resolve > 0 && spawn > resolve && ok > spawn;
        }

        [Fact]
        public void PlaySound_UsesStagedClone_NoBareInstantiate()
        {
            string file = SoundBrowser();
            string body = PlaySoundBody();
            Assert.True(StagedInvariant(body), "PlaySound 未走 staged 克隆单源，或仍含裸 Instantiate / 第二份剥离名单");

            // 整个 SoundBrowser.cs 禁出现剥离名单字面量（单源只在 DragonBreathFxRules/克隆封装内）。
            string codeAll = SourceLockKit.StripComments(file);
            Assert.DoesNotContain("\"ZNetView\"", codeAll);
            Assert.DoesNotContain("UnityEngine.Object.Instantiate", codeAll);

            // 单源仍由既有封装消费（SoundBrowser 不自写 Strip 逻辑）。
            string clone = SourceLockKit.StripComments(ReadSource("src", "VanillaFxClone.cs"));
            Assert.Contains("DragonBreathFxRules.ShouldStripComponent", clone);

            // 过期注释已订正：PresentationResourcePicker 头注改指 SoundBrowser.PlaySound。
            string picker = ReadSource("src", "PresentationResourcePicker.cs");
            Assert.Contains("SoundBrowser.PlaySound", picker);
        }

        [Fact]
        public void PlaySound_MutationsAreCaught()
        {
            string body = PlaySoundBody();

            // 变异 1：改回裸 Instantiate。
            string m1 = MutateOnce(body, "DdVanillaFxClone.SpawnAt(prefabName,",
                "UnityEngine.Object.Instantiate(prefabName,");
            Assert.NotEqual(body, m1);
            AssertBalanced(m1);
            Assert.False(StagedInvariant(m1), "M1 存活：改回裸 Instantiate 没抓住");

            // 变异 2：删掉 Resolve 判空（SpawnAt 吞异常 ⇒ 会虚报成功，失败不诚实）。
            string m2 = MutateOnce(body, "if (VanillaAssetLookup.Resolve(prefabName) == null) return false;", "");
            Assert.NotEqual(body, m2);
            AssertBalanced(m2);
            Assert.False(StagedInvariant(m2), "M2 存活：删掉 Resolve 判空没抓住");

            // 变异 3：在方法内塞第二份剥离名单字面量。
            string m3 = MutateOnce(body, "var p = Player.m_localPlayer;", "string strip = \"ZNetView\";\n                var p = Player.m_localPlayer;");
            Assert.NotEqual(body, m3);
            AssertBalanced(m3);
            Assert.False(StagedInvariant(m3), "M3 存活：第二份剥离名单字面量没抓住");
        }
    }
}
