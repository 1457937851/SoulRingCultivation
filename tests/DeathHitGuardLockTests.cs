using System;
using System.IO;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// mp-shock-worldstore 任务 1（2026-12-20）：灵魂震荡直接 SetHealth 致死 → Player.OnDeath 空引用导致黑屏卡死。
    /// 修复本身在 <c>src/DeathHitGuardPatch.cs</c>（OnDeath Prefix 兜 m_lastHit 空值）。
    /// tests 不引用插件程序集 ⇒ 宿主面只能用源码锁钉死：漏掉空判、漏掉反射字段名、或有人顺手删掉兜底都会红。
    /// </summary>
    public sealed class DeathHitGuardLockTests
    {
        private const string PatchFile = "DeathHitGuardPatch.cs";

        [Fact]
        public void PatchFile_Exists_AndIsPlayerOnDeathPrefix()
        {
            string raw = ReadSource("src", PatchFile);
            string src = SourceLockKit.StripComments(raw);
            // 必须挂在原版 Player.OnDeath 上（Harmony 由 DouluoDalu.cs 反射扫 [HarmonyPatch] 自动注册）
            Assert.Contains("[HarmonyPatch(typeof(Player), \"OnDeath\")]", src);
            Assert.Contains("static void Prefix(Player __instance)", src);
        }

        [Fact]
        public void Prefix_NullChecksLastHit_AndAssignsNewHitData_ViaCachedReflection()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", PatchFile));
            // 反射取 protected 字段 Character.m_lastHit，AccessTools.Field 单源且缓存进 FieldInfo
            Assert.Contains("AccessTools.Field(typeof(Character), \"m_lastHit\")", src);
            Assert.Contains("FieldInfo", src);

            string body = SourceLockKit.ExtractMethodBody(src, "static void Prefix(Player __instance)");
            // 空判 + 赋 new HitData()（默认 m_hitType = HitType.Undefined，原版 switch 有对应 case）
            Assert.Contains("s_lastHitField.GetValue(__instance) != null", body);
            Assert.Contains("s_lastHitField.SetValue(__instance, new HitData())", body);
            // 字段缺失时也必须早退（不抛 NullReference）
            Assert.Contains("if (s_lastHitField == null)", body);
            // catch 体内必须有日志调用（Gate b 棘轮：禁空 catch / silent catch）
            Assert.Contains("LogWarning(", body);
        }

        [Fact]
        public void PatchFile_Comments_DocumentRootCause_AndFutureRemovalBan()
        {
            // 注释是留档不是装饰：必须写明反编译依据与「将来震荡改走 Damage/RPC_Damage 也不要删此兜底」
            string raw = ReadSource("src", PatchFile);
            Assert.Contains("Character.SetHealth", raw);
            Assert.Contains("Player.OnDeath", raw);
            Assert.Contains(":3335", raw);
            Assert.Contains("Character.cs:2462", raw);
            Assert.Contains("不要删此兜底", raw);
            Assert.Contains("任何直接 SetHealth 致死的路径", raw);
            Assert.Contains("m_lastHit", raw);
        }

        [Fact]
        public void SoulRing_TickShock_StillDirectSetHealth_AndCommentsPointToGuard()
        {
            // 反向锁：震荡真伤仍是直接 SetHealth（不走 ApplyDamage/RPC_Damage，不经护盾二次结算），
            // 并在 SetHealth 旁注明依赖 DeathHitGuardPatch 的 OnDeath 空值兜底（防顺手删注释）。
            string raw = ReadSource("src", "SoulRing.cs");
            Assert.Contains("DeathHitGuardPatch", raw);
            var lines = raw.Split('\n');
            int setHealthLine = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains("if (trueDmg > 0f) p.SetHealth(", StringComparison.Ordinal))
                {
                    setHealthLine = i;
                    break;
                }
            }
            Assert.True(setHealthLine > 0, "SoulRing.cs 必须保留震荡真伤的直接 SetHealth 行");
            // 兜底注释必须在 SetHealth 行前紧邻的 4 行内
            string nearby = string.Join("\n", lines, Math.Max(0, setHealthLine - 4), Math.Min(4, setHealthLine));
            Assert.Contains("DeathHitGuardPatch", nearby);
            Assert.Contains("m_lastHit", nearby);

            string src = SourceLockKit.StripComments(raw);
            string body = SourceLockKit.ExtractMethodBody(src, "public static void TickShock(Player p, SoulState soul)");
            Assert.Contains("p.SetHealth(", body);
            // 震荡结算本身不得改为走 ApplyDamage（否则环年份缩放/护甲口径与护盾吸收语义全变）
            Assert.DoesNotContain("ApplyDamage", body);
        }

        // ---------------- 工具 ----------------

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
