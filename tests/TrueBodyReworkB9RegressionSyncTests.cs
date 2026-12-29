using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 兽武魂真身重做 B9 · **`dev/regression.ps1` 脚本断言同步**（L-30/L-31 兽 ＋ issue 06 f33 重写）。
    /// 规格真源：`spec-truebody-rework-v2.md` §2.12；口径卡 §36 B9；issue 06。
    ///
    /// <para>禁改面（P4 / L-33）：Boss S08 六槽断言与退役命令禁令表 15 条一个字不动 —— 本文件同时正向钉住它们。</para>
    /// </summary>
    public sealed class TrueBodyReworkB9RegressionSyncTests
    {
        private static readonly string[] F30OldBeastLines =
        {
            "Assert 'f30 trueinput left 撕咬' $f30Input '撕咬'",
            "Assert 'f30 trueinput right 旋风爪' $f30Input '旋风爪'",
            "Assert 'f30 trueinput slot1 嚎叫' $f30Input '嚎叫'",
            "Assert 'f30 trueinput slot2 疾风突袭' $f30Input '疾风突袭'",
            "Assert 'f30 trueinput slot3 群狼幻扑' $f30Input '群狼幻扑'",
            "Assert 'f30 trueinput B01 no gap' $f30Input '缺口=无'"
        };

        private static readonly string[] F30NewBeastLines =
        {
            "Assert 'f30 trueinput B01 beast key label' $f30Input '普攻键（鼠标左键，轮播整池）'",
            "Assert 'f30 trueinput B01 cursor 1/3' $f30Input '游标=1/3'",
            "Assert 'f30 trueinput B01 carousel 1' $f30Input '轮播[0]=Wolf_Attack1(攻击一)'",
            "Assert 'f30 trueinput B01 carousel 2' $f30Input '轮播[1]=Wolf_Attack2(攻击二)'",
            "Assert 'f30 trueinput B01 carousel 3' $f30Input '轮播[2]=Wolf_Attack3(攻击三)'",
            "Assert 'f30 trueinput B01 left cd 0.0' $f30Input 'cd 普攻键（鼠标左键，轮播整池）=0.0'"
        };

        [Fact]
        public void RegressionScript_F30_BeastCarouselAssertions_Synced_BossUntouched()
        {
            string s = ReadSource("dev", "regression.ps1");
            Assert.True(F30BeastSyncedInvariant(s), "B9：f30 兽侧六行必须同步成轮播回显，旧左/右/槽/缺口六行必须退场");
            Assert.Contains("Assert 'f30 truebody atkpool carousel' $f30Tb '轮播[0]=Wolf_Attack1(攻击一)'", s, StringComparison.Ordinal);

            // 变异反例：把旧「右=旋风爪」断言行加回来 ⇒ 新口径不变量判红
            string mut = s.Replace(
                "Assert 'f30 trueinput B01 carousel 2' $f30Input '轮播[1]=Wolf_Attack2(攻击二)'",
                "Assert 'f30 trueinput right 旋风爪' $f30Input '旋风爪'");
            Assert.False(F30BeastSyncedInvariant(mut), "变异：旧左右键断言回潮 ⇒ 必须抓出");

            // B3/K9 的 gate 断言原样保留（N-08 / L-28c）
            Assert.Contains("Assert 'f30 truebody gate block (K9)' $f30Input 'gate=block'", s, StringComparison.Ordinal);
            Assert.Contains("Assert 'f30 trueinput bare-hand' $f30Input 'bare=1'", s, StringComparison.Ordinal);

            // Boss 侧（S08）断言已由 BA8（spec-boss-truebody-v1.1 §2.4.4）重写为新口径（B9 时的旧六槽口径已退场）
            Assert.Contains("Assert 'f30 trueinput S08 retained slot3 summon' $f30S8 '保留槽 槽3=S08_summon:召触手'", s, StringComparison.Ordinal);
            Assert.Contains("Assert 'f30 trueinput S08 retired count' $f30S8 '退役键=6'", s, StringComparison.Ordinal);
            Assert.Contains("Assert 'f30 trueinput S08 retired slot1 whirl' $f30S8 '槽1=S08_whirl:锁链旋风(no-op)'", s, StringComparison.Ordinal);
            Assert.DoesNotContain("Assert 'f30 trueinput S08 no gap' $f30S8 '缺口=无'", s, StringComparison.Ordinal);
            Assert.Contains("Assert 'f32 S08 slot2 spikerain retired mark' $f32S08 'S08_spikerain=已退役'", s, StringComparison.Ordinal);

            // 退役命令禁令表 15 条禁改（L-33）
            Assert.Contains("foreach ($deadCmd in @('dd_verify', 'dd_eat3', 'dd_animhold', 'dd_animseg', 'dd_hudrects', 'dd_archetypes', 'dd_archetype', 'dd_bonepanel', 'dd_cleanup', 'dd_animholdat', 'dd_archetypereload', 'dd_archexport', 'dd_attackfact', 'dd_castqueue', 'dd_swinglaunch')) {", s, StringComparison.Ordinal);
        }

        private static bool F30BeastSyncedInvariant(string text)
        {
            for (int i = 0; i < F30NewBeastLines.Length; i++)
                if (!text.Contains(F30NewBeastLines[i], StringComparison.Ordinal)) return false;
            for (int i = 0; i < F30OldBeastLines.Length; i++)
                if (text.Contains(F30OldBeastLines[i], StringComparison.Ordinal)) return false;
            return true;
        }

        [Fact]
        public void RegressionScript_F33_RewrittenPerB8_OldBeastMechanicChecksGone()
        {
            string s = ReadSource("dev", "regression.ps1");
            // 旧四条机制位端内断言随 B8（P8 甲）废除而结构性失效（issue 06）⇒ 必须退场
            string[] dead =
            {
                "Assert 'f33 B15 cast slot2 split' (RunCmd 'dd_cast 2') 'ok=True'",
                "AssertRegex 'f33 B15 split phantom alive' $f33B15Live 'phantom=[1-9]\\d*'",
                "Assert 'f33 B20 cast slot1 tick' (RunCmd 'dd_cast 1') 'ok=True'",
                "AssertRegex 'f33 B20 tick phantom alive' $f33B20Live 'phantom=[1-9]\\d*'",
                "Assert 'f33 B27 cast slot1 root' (RunCmd 'dd_cast 1') 'ok=True'",
                "AssertRegex 'f33 B27 root obstacle alive' $f33B27Live 'obstacle=[1-9]\\d*'",
                "Assert 'f33 B04 cast slot2 launch' (RunCmd 'dd_cast 2') 'ok=True'",
                "AssertRegex 'f33 B04 launch volley points' $f33B04Live 'volley=[1-9]\\d*'"
            };
            for (int i = 0; i < dead.Length; i++)
                Assert.DoesNotContain(dead[i], s, StringComparison.Ordinal);

            // 新口径：①机制位不复存在 ②槽键静默 no-op ③轮播整池覆盖（含 B20 震击＝旧机制位挡住的池下标）
            Assert.Contains("Assert 'f33 B15 mechanic kinds none' $f33B15Bm 'kinds=(无)'", s, StringComparison.Ordinal);
            Assert.Contains("Assert 'f33 B15 old slot2 gap' $f33B15Bm '槽2=缺口'", s, StringComparison.Ordinal);
            Assert.Contains("Assert 'f33 B15 cast slot2 retired' (RunCmd 'dd_cast 2') 'ok=False'", s, StringComparison.Ordinal);
            Assert.Contains("Assert 'f33 B20 carousel shake (旧槽1挡住的池下标)' $f33B20In 'gjall_attack_shake(震击)'", s, StringComparison.Ordinal);
            Assert.Contains("Assert 'f33 B27 cursor 1/5' $f33B27In '游标=1/5'", s, StringComparison.Ordinal);
            Assert.Contains("Assert 'f33 B04 empty pool falls back to old echo' $f33B04In 'dd: trueinput 左='", s, StringComparison.Ordinal);
            Assert.Contains("AssertNot 'f33 B04 no carousel on empty pool' $f33B04In '轮播['", s, StringComparison.Ordinal);
            // 段注册保留（11.5 functional=33 计数锁不破）＋ 口径留痕
            Assert.Equal(1, CountOf(s, "Register-Item 'Functional' 'F33'"));
            Assert.Contains("issue 06", s, StringComparison.Ordinal);

            // 变异反例：把旧 B15 phantom 断言加回来 ⇒ 重写不变量判红
            string mut = s + "\n" + dead[1] + "\n";
            Assert.False(F33RewrittenInvariant(mut), "变异：旧机制断言回潮 ⇒ 必须抓出");
            Assert.True(F33RewrittenInvariant(s));
        }

        private static bool F33RewrittenInvariant(string text)
        {
            return text.Contains("Assert 'f33 B20 carousel shake (旧槽1挡住的池下标)' $f33B20In 'gjall_attack_shake(震击)'", StringComparison.Ordinal)
                && text.Contains("Assert 'f33 B15 cast slot2 retired' (RunCmd 'dd_cast 2') 'ok=False'", StringComparison.Ordinal)
                && !text.Contains("f33 B15 split phantom alive", StringComparison.Ordinal)
                && !text.Contains("f33 B20 tick phantom alive", StringComparison.Ordinal);
        }

        // ---------- 辅助 ----------

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
