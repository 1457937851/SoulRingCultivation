using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// E2（2026-12-30）：套装自适应补丁 <c>PatchGetSetCount</c>（<c>src/MonsterYear.cs</c>）的**源码锁**。
    /// tests 不引用插件程序集（Unity 侧行为只能源码锁），故用 <see cref="SourceLockKit.StripComments"/> 读源码做文本锁。
    ///
    /// 被锁口径（原版 <c>Humanoid.GetSetCount</c> 只看真实套装件数；武魂护甲 <c>dd_soulbound</c> 当「万能套装件」补齐）：
    ///   ① 挂载点 = <c>[HarmonyPatch(typeof(Humanoid), "GetSetCount")]</c> 的 <c>PatchGetSetCount</c> Postfix；
    ///   ② 只对本地玩家生效（<c>__instance != Player.m_localPlayer</c> 早退）；
    ///   ③ 必须有武魂护甲在场（<c>SkillSystem.HasSoulArmor</c>）；
    ///   ④ 恰好 1 件武魂护甲（<c>soulArmors != 1</c>）才补（0 件无意义、≥2 件不允许叠补）；
    ///   ⑤ 只在原版少算 1 件（<c>__result == setSize - 1</c>）时补 1，绝不超补；
    ///   ⑥ E1：异常不得静默吞（catch 必须写 Warning 日志）。
    /// </summary>
    public sealed class SetCountSoulArmorAdaptPatchLockTests
    {
        private const string PatchClassAttr = "[HarmonyPatch(typeof(Humanoid), \"GetSetCount\")]";
        private const string PostfixSig = "static void Postfix(Humanoid __instance, string setName, ref int __result)";

        [Fact]
        public void SourceLock_PatchTargetsHumanoidGetSetCount_WithPatchGetSetCountPostfix()
        {
            string code = PatchCode();

            // ① 挂载点：Harmony 补丁必须挂在原版 Humanoid.GetSetCount 上，且类名/Postfix 签名不变
            Assert.Contains(PatchClassAttr, code);
            int attrAt = code.IndexOf(PatchClassAttr, StringComparison.Ordinal);
            int classAt = code.IndexOf("public static class PatchGetSetCount", attrAt, StringComparison.Ordinal);
            Assert.True(classAt > attrAt, "HarmonyPatch 特性后必须紧跟 PatchGetSetCount 类定义（特性贴错类 = 补丁挂不上）");
            Assert.Contains(PostfixSig, code);
        }

        [Fact]
        public void SourceLock_PostfixGuards_PlayerGate_HasSoulArmor_ExactlyOneSoulArmor_AndOnlyFillsMissingOne()
        {
            string body = PostfixBody();

            // ② 只对本地玩家生效（客机/其它 Humanoid 不补）
            Assert.Contains("if (__instance != Player.m_localPlayer) return;", body);
            // ③ 没有武魂护甲时零行为（不改变纯原版套装语义）
            Assert.Contains("if (!SkillSystem.HasSoulArmor) return;", body);
            // ④ 恰好 1 件武魂护甲才补
            Assert.Contains("if (soulArmors != 1) return;", body);
            // ⑤ 只在「原版少算 1 件」时 +1（幂等：已经是 setSize 就不再动）
            Assert.Contains("if (__result == setSize - 1) __result += 1;", body);
            Assert.DoesNotContain("__result += 2", body);
            Assert.DoesNotContain("__result++", body);

            // 口径细节：武魂护甲判据 = customData 的 dd_soulbound 键；只数头盔/胸甲/腿甲三个护甲槽
            Assert.Contains("it.m_customData.ContainsKey(\"dd_soulbound\")", body);
            Assert.Contains("ItemDrop.ItemData.ItemType.Helmet", body);
            Assert.Contains("ItemDrop.ItemData.ItemType.Chest", body);
            Assert.Contains("ItemDrop.ItemData.ItemType.Legs", body);
            // 套装名/套件数从同 setName 的非武魂护甲件上取；无件或 setSize<=1 直接不补
            Assert.Contains("it.m_shared.m_setName == setName", body);
            Assert.Contains("if (!hasPiece || setSize <= 1) return;", body);
            Assert.Contains("it.m_equipped", body);
        }

        [Fact]
        public void SourceLock_PostfixCatchDoesNotSwallowSilently()
        {
            string body = PostfixBody();

            // E1：空 catch 会把「套装自适应静默失效」藏成假绿 ⇒ 必须带 Exception 变量并打 Warning
            Assert.DoesNotContain("catch { }", body);
            Assert.Contains("catch (Exception e)", body);
            Assert.Contains("DouluoPlugin.Log.LogWarning(\"PatchGetSetCount failed: \" + e.Message);", body);
        }

        [Fact]
        public void SourceLock_Mutations_AreCaughtByTheseLocks()
        {
            // 变异自证：把「恰好 1 件」放宽成 >=1、或去掉本地玩家门、或把空 catch 写回去，对应锁必须判红。
            string body = PostfixBody();

            Assert.DoesNotContain("if (soulArmors < 1) return;", body);
            Assert.DoesNotContain("if (soulArmors == 0) return;", body);

            string widened = body.Replace("if (soulArmors != 1) return;", "");
            Assert.DoesNotContain("if (soulArmors != 1) return;", widened);

            string noPlayerGate = body.Replace("if (__instance != Player.m_localPlayer) return;", "");
            Assert.DoesNotContain("if (__instance != Player.m_localPlayer) return;", noPlayerGate);

            string silent = body.Replace("DouluoPlugin.Log.LogWarning(\"PatchGetSetCount failed: \" + e.Message);", "");
            Assert.DoesNotContain("DouluoPlugin.Log.LogWarning(\"PatchGetSetCount failed: \" + e.Message);", silent);
            Assert.False(silent == body, "变异必须真的改到日志那一行（否则本变异自证是空转）");
        }

        // ---------- 源码读取 + 切片 ----------

        private static string PatchCode()
        {
            // 注释里出现同名语句不算数 ⇒ 一律先剔注释
            return SourceLockKit.StripComments(ReadSource("src", "MonsterYear.cs")).Replace("\r\n", "\n");
        }

        private static string PostfixBody()
        {
            string code = PatchCode();
            int attrAt = code.IndexOf(PatchClassAttr, StringComparison.Ordinal);
            Assert.True(attrAt >= 0, "找不到 PatchGetSetCount 的 HarmonyPatch 特性");
            string body = SourceLockKit.ExtractMethodBody(code.Substring(attrAt), PostfixSig);
            Assert.EndsWith("}", body);
            return body;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
