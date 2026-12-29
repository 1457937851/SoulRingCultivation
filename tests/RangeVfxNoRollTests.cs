using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// visual3 收尾（复闸 N-1）：**月牙弹道飞行期禁自旋**回归锁。
    ///
    /// 背景：端内实测「巨大竖直白色拱环」的一大元凶是两条弹道路径每帧 `transform.Rotate(0,0,720f·dt)`——
    /// 竖直薄带新月被 720°/s 转成一团白影。尘拍板删除（2026-12-04）。
    ///
    /// 锁两层（先剔注释，禁注释满足锁）：
    ///   ① <b>负向</b>：月牙两条路径的 Update 体内禁出现任何旋转推进调用（Rotate / rotation 赋值 / Euler / AngleAxis /
    ///      LookRotation 等）——精确锚定在**方法体**上，摆位点的 LookRotation 在别的函数里，不误伤。
    ///   ② <b>正向 + 反证</b>：全仓 `720`（滚转角速度）字面量绝迹，且月牙路径确实还在推进位移（
    ///      防「把整个 Update 删空」这种假绿——位移必须还在，转必须没有）。
    /// </summary>
    public sealed class RangeVfxNoRollTests
    {
        [Fact]
        public void SourceLock_CrescentProjectileUpdateAdvancesWithoutRotating()
        {
            string proj = StripComments(ReadRepoText("src", "SkillProjectiles.cs"));
            string update = ExtractMethodBody(proj, "void Update()", ClassStart(proj, "public class DdCrescentProjectile"));

            // 正锁：位移推进仍在（防「删空 Update」的假绿）
            // **随动记录（2026-12-05 月牙定高平飞）**：推进从「沿 transform.forward」改为 Core 单源定高推进
            // CrescentFlightRules.Advance（喂水平方向 + 起手高度 _launchY）——位移仍然在，转仍然没有。
            Assert.Contains("CrescentFlightRules.Advance(", update);
            // 负向：任何旋转推进都禁（Rotate / rotation 赋值 / Euler / AngleAxis / LookRotation / RotateAround）
            AssertNoRotationIn(update, "DdCrescentProjectile.Update");
        }

        [Fact]
        public void SourceLock_PrimitiveCrescentBranchHasNoRoll()
        {
            string comp = StripComments(ReadRepoText("src", "SkillPrimitiveComponents.cs"));
            string update = ExtractMethodBody(comp, "void Update()", ClassStart(comp, "public sealed class DdPrimitiveProjectile"));

            // 正锁：位移推进仍在
            Assert.Contains("Vector3 nextPos = prevPos + moveDir * step;", update);
            // 负向：整个 Update 内禁旋转推进（旧 +720°/s 就在 `if (_isCrescent)` 块里）
            AssertNoRotationIn(update, "DdPrimitiveProjectile.Update");
            // 二次负向：月牙分支判定本身若还在，块内必须是空逻辑（禁把滚转塞回 if 体内）
            int crescentIf = update.IndexOf("if (_isCrescent)", StringComparison.Ordinal);
            if (crescentIf >= 0)
            {
                string block = SourceLockKit.ExtractBracedBlockAfter(update, "if (_isCrescent)", "_isCrescent 分支体");
                AssertNoRotationIn(block, "_isCrescent 分支体");
            }
        }

        [Fact]
        public void SourceLock_NoSevenTwentyRollAnywhere()
        {
            // 720°/s 是本次删除的那颗**滚转**字面量：全仓 src 的 `Rotate(0f, 0f, 720f…` 形状绝迹。
            // 只锚滚转调用形状，不禁裸 720f——UI 层有大量 720f 面板宽度常量（SkillForgePanel 分享弹窗等），
            // 那是像素尺寸、与旋转无关；笼统禁 720f 会误伤且把锁变成噪音。
            foreach (string file in SourceFiles("src"))
            {
                string code = StripComments(File.ReadAllText(file, Encoding.UTF8).Replace("\r\n", "\n"));
                Assert.False(code.Contains("Rotate(0f, 0f, 720f"),
                    "仍有 720°/s 滚转调用：" + RelativeToRepo(file));
                Assert.False(code.Contains("Rotate(0, 0, 720"),
                    "仍有 720°/s 滚转调用（整数写法）：" + RelativeToRepo(file));
            }
        }

        [Fact]
        public void SourceLock_OtherProjectilesUnaffected()
        {
            // 只删月牙的滚转，不许顺手改其它弹道/其它演出件的旋转（范围外改动防线）：
            // DdCrescentProjectile 与 DdPrimitiveProjectile 之外，SpawnCrescent / SpawnSingle 的摆位仍做 LookRotation。
            string proj = StripComments(ReadRepoText("src", "SkillProjectiles.cs"));
            string spawn = ExtractMethodBody(proj,
                "public static void SpawnCrescent(Player player, SoulState soul, LearnedSkill skill, float speed, float radius)");
            // **随动记录（2026-12-05 月牙定高平飞）**：朝向吃水平化 forward（DdHorizontalAim.Flatten），
            // 摆位仍只做 LookRotation、仍禁额外倾角 —— 语义不变，靶面从 player.transform.forward 换成 flatFwd。
            Assert.Contains("Quaternion.LookRotation(flatFwd, Vector3.up)", spawn);

            string comp = StripComments(ReadRepoText("src", "SkillPrimitiveComponents.cs"));
            // **随动记录（2026-12-05 melee-empower-qi S2）**：SpawnSingle 签名多了可选参 `LaunchShot shot = null`
            // 与 void→bool 返回（SpawnLaunched 要靠它累限流计数）。锁钡点改前缀，语义不变：
            // 既有弹道（shot == null）的摆位仍只做 LookRotation(dir, Vector3.up)。
            string single = ExtractMethodBody(comp, "private static bool SpawnSingle(");
            Assert.Contains("Quaternion.LookRotation(dir, Vector3.up)", single);
        }

        // ---------- 辅助 ----------

        /// <summary>断言方法体内不含任何「旋转推进」写法（精确到标识符，不误伤注释外的 LookRotation 摆位）。</summary>
        private static void AssertNoRotationIn(string body, string where)
        {
            Assert.DoesNotContain("Rotate(", body);
            Assert.DoesNotContain("RotateAround(", body);
            Assert.DoesNotContain("localEulerAngles", body);
            Assert.DoesNotContain("eulerAngles", body);
            Assert.DoesNotContain("Quaternion.Euler", body);
            Assert.DoesNotContain("AngleAxis", body);
            Assert.DoesNotContain("LookRotation", body);
            // `transform.rotation = …` 赋值也属旋转推进（用 `transform.rotation` 读取不在此列）
            Assert.DoesNotContain("transform.rotation =", body);
            Assert.DoesNotContain("localRotation =", body);
            Assert.True(body.Length > 0, "方法体为空：" + where);
        }

        /// <summary>返回某类型声明在文件中的起点（同名 Update 多份时用它限定搜索区间）。</summary>
        private static int ClassStart(string text, string classDecl)
        {
            int idx = text.IndexOf(classDecl, StringComparison.Ordinal);
            Assert.True(idx >= 0, "找不到类型声明：" + classDecl);
            return idx;
        }

        private static System.Collections.Generic.IEnumerable<string> SourceFiles(string relativeDir)
        {
            string dir = Path.Combine(RepoRoot(), relativeDir);
            foreach (string file in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string parent = Path.GetDirectoryName(file) ?? "";
                if (parent.IndexOf("obj", StringComparison.OrdinalIgnoreCase) >= 0
                    || parent.IndexOf("bin", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                yield return file;
            }
        }

        private static string RelativeToRepo(string absolutePath)
        {
            string root = RepoRoot();
            string full = Path.GetFullPath(absolutePath);
            string rel = full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? full.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, '/')
                : full;
            return rel.Replace('\\', '/');
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ExtractMethodBody(string text, string signature, int startIndex = 0)
        {
            return SourceLockKit.ExtractMethodBody(text, signature, startIndex);
        }

        private static string ReadRepoText(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
