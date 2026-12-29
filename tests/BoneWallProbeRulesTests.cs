using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// [377] 探针回显缺陷（dd_bonewallhit 致死一击后误报 destroyed=False）的规则锁 + 宿主接线锁 + 反例锁。
    ///
    /// <para><b>真因</b>：致死一击走同步 RPC（单机墙 owner==本机 ⇒ ZRoutedRpc 同步本地派发）⇒ RPC_Damage 写 ZDO
    /// 并 Destroy ⇒ ZNetScene.Destroy 立刻 ResetZDO（ZDO 置空）；探针击后读 ZDO health 时 IsValid()=false 会回退到
    /// 陈旧初始 m_health（RPC_Damage 只写 ZDO，从不更新 m_health）⇒ 误报 destroyed=False。</para>
    ///
    /// <para><b>两种必须区分的情形</b>：击前就没找到墙（found=False，不得报 destroyed=True——否则把「没生成」
    /// 误报成「击破」＝假绿）；击前有目标且本次真打了、击后目标消失或 ZDO 被置空 ⇒ 本次击破、hpAfter 明确给 0。</para>
    ///
    /// <para><b>锁不住的边</b>：Unity 侧真实销毁时序（同步 RPC、帧尾 Destroy）只能靠源码锁＋端内回归兜底；
    /// 规则层（BoneWallProbeRules）是可离线真跑的真值表。</para>
    /// </summary>
    public sealed class BoneWallProbeRulesTests
    {
        // ============================================================================================
        // 一、Core 规则真值表（可离线真跑）
        // ============================================================================================

        [Fact]
        public void NotFound_NeverReportsDestroyed_AndIgnoresStaleHp()
        {
            // 击前就没找到目标：不管 damaged/gone 传什么，都不得报 destroyed=True；
            // 调用方传进来的陈旧血量（例如旧 m_health=240）必须被忽略、hpAfter 明确给 0。
            BoneWallHitProbeResult r = BoneWallProbeRules.ResolveHitProbe(false, false, false, false, false, 240f);
            Assert.False(r.Found);
            Assert.False(r.Destroyed);
            Assert.Equal(0f, r.HpAfter);

            BoneWallHitProbeResult r2 = BoneWallProbeRules.ResolveHitProbe(false, true, false, false, true, 240f);
            Assert.False(r2.Found);
            Assert.False(r2.Destroyed);
            Assert.Equal(0f, r2.HpAfter);
        }

        [Fact]
        public void Found_ThenZdoClearedByDamage_IsDestroyed_WithZeroHp()
        {
            // [377] 现场：击前找到墙且 ZDO 有效（hp=240）；致死一击同步 RPC ⇒ ResetZDO 置空 ZDO；
            // GameObject 的 Destroy 延迟到帧尾 ⇒ gone=false、zdoValidAfter=false、旧读数会回退 m_health=240。
            BoneWallHitProbeResult r = BoneWallProbeRules.ResolveHitProbe(true, true, true, false, false, 240f);
            Assert.True(r.Found);
            Assert.True(r.Destroyed);
            Assert.Equal(0f, r.HpAfter);   // 绝不回退陈旧初始值 240

            // GameObject 已销毁（gone=true）同样判本次击破
            BoneWallHitProbeResult gone = BoneWallProbeRules.ResolveHitProbe(true, true, true, false, true, 0f);
            Assert.True(gone.Found);
            Assert.True(gone.Destroyed);
            Assert.Equal(0f, gone.HpAfter);
        }

        [Fact]
        public void Found_AliveAfterDamage_ReportsLiveHp_AndNotDestroyed()
        {
            BoneWallHitProbeResult alive = BoneWallProbeRules.ResolveHitProbe(true, true, true, true, false, 140f);
            Assert.True(alive.Found);
            Assert.False(alive.Destroyed);
            Assert.Equal(140f, alive.HpAfter);

            // 真打了且读数 <=0（ZDO 尚未销毁的窄窗口）也照实判击破
            BoneWallHitProbeResult zero = BoneWallProbeRules.ResolveHitProbe(true, true, true, true, false, 0f);
            Assert.True(zero.Destroyed);
            Assert.Equal(0f, zero.HpAfter);
        }

        [Fact]
        public void Found_ZdoWasNeverValid_IsNotTreatedAsDestroyed()
        {
            // 反假绿：击前 ZDO 本就无效（异常墙）⇒ 击后仍无效不是「被置空」，不算击破。
            BoneWallHitProbeResult r = BoneWallProbeRules.ResolveHitProbe(true, true, false, false, false, 240f);
            Assert.True(r.Found);
            Assert.False(r.Destroyed);
            Assert.Equal(240f, r.HpAfter);
        }

        [Fact]
        public void Found_NotDamaged_IsNotDestroyed_EvenIfZdoGoesInvalid()
        {
            // 没真走伤害（无 Destructible 组件）：即便 ZDO 之后失效（别的路径销毁）也不算「本次击破」
            BoneWallHitProbeResult r = BoneWallProbeRules.ResolveHitProbe(true, false, true, false, false, 0f);
            Assert.True(r.Found);
            Assert.False(r.Destroyed);
        }

        // ============================================================================================
        // 二、宿主接线源码锁 + 反例锁（把回退分支改回去必须红）
        // ============================================================================================

        [Fact]
        public void Host_DdBoneWallHit_UsesCoreRule_AndNotStaleFallback()
        {
            string body = HostHitBody();
            Assert.True(HitProbeHostInvariant(body),
                "DdBoneWallHit 必须走 Core 判据 BoneWallProbeRules.ResolveHitProbe、区分 found=False 与本次击破、" +
                "且不得再用 hpAfter <= 0f 直接把回退血量当 destroyed");
        }

        [Fact]
        public void Host_Mutation_RevertToStaleHpFallback_IsCaught()
        {
            // 反例锁：把 [377] 之前的旧实现（读 ZDO health + 回退 m_health + hpAfter <= 0f 判 destroyed）换回来必须红
            string body = HostHitBody();
            string old = OldBuggyHitBody();
            Assert.NotEqual(body, old);
            Assert.False(HitProbeHostInvariant(old), "旧回退实现（ZDO 失效回退陈旧 m_health 误报 destroyed=False）必须被锁判红");
        }

        [Fact]
        public void Host_Mutation_NotFoundBranchReportsDestroyed_IsCaught()
        {
            // 变异：没找到墙时也报 destroyed=True（把「没生成」误报成「击破」＝假绿）⇒ 必须红
            string body = HostHitBody();
            Assert.Contains("noneProbe.Destroyed", body);   // 自证变异前存在
            string mutated = body.Replace("noneProbe.Destroyed", "true");
            Assert.NotEqual(body, mutated);
            Assert.False(HitProbeHostInvariant(mutated), "found=False 分支不得报 destroyed=True");
        }

        [Fact]
        public void Host_Mutation_DropZdoInvalidEvidence_IsCaught()
        {
            // 变异：把「击后 ZDO 是否有效」那项事实删掉（不再喂给规则）⇒ 必须红
            string body = HostHitBody();
            Assert.Contains("bool zdoValidAfter = nv2 != null && nv2.IsValid() && nv2.GetZDO() != null;", body);   // 自证变异前存在
            string mutated = body.Replace("bool zdoValidAfter = nv2 != null && nv2.IsValid() && nv2.GetZDO() != null;", "bool zdoValidAfter = true;");
            Assert.NotEqual(body, mutated);
            Assert.False(HitProbeHostInvariant(mutated), "击后必须采集 ZDO 是否仍有效并喂给判据");
        }

        [Fact]
        public void Host_Mutation_RevertOutputToRawHp_IsCaught()
        {
            // 变异：输出改回直接用回退血量 liveHpAfter 回显（已销毁时应明确给 0，不得回退陈旧值）⇒ 必须红
            string body = HostHitBody();
            Assert.Contains("hitProbe.HpAfter", body);   // 自证变异前存在
            string mutated = body.Replace("hitProbe.HpAfter", "liveHpAfter");
            Assert.NotEqual(body, mutated);
            Assert.False(HitProbeHostInvariant(mutated), "hpAfter 回显必须走 Core 判据结果，不得直接回显回退血量");
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>
        /// 宿主接线不变量（去注释后的 DdBoneWallHit 方法体文本）。返回 false = 掉回「读 ZDO 回退陈旧值直接判」或
        /// 把「找不到目标」当「击破」的任一侧。
        /// </summary>
        private static bool HitProbeHostInvariant(string body)
        {
            if (string.IsNullOrEmpty(body)) return false;
            // ① 两处调用都走 Core 单源判据：found=false（击前没找到）与 found=true（击前有目标）
            if (body.IndexOf("BoneWallProbeRules.ResolveHitProbe(false,", StringComparison.Ordinal) < 0) return false;
            if (body.IndexOf("BoneWallProbeRules.ResolveHitProbe(true,", StringComparison.Ordinal) < 0) return false;
            // ② 输出用判据结果的 Found/Destroyed/HpAfter（不得直接回显回退血量 / 直接把 hpAfter<=0 当 destroyed）
            if (!body.Contains("noneProbe.Destroyed") || !body.Contains("noneProbe.HpAfter")) return false;
            if (!body.Contains("hitProbe.Destroyed") || !body.Contains("hitProbe.HpAfter")) return false;
            if (body.Contains("hpAfter <= 0f")) return false;
            // ③ 先确认目标存在（best == null 分支早于伤害调用、且该分支找到早退 return），找不到不报击破
            int notFoundAt = body.IndexOf("if (best == null)", StringComparison.Ordinal);
            int damageAt = body.IndexOf("dest2.Damage(hit)", StringComparison.Ordinal);
            if (notFoundAt < 0 || damageAt < 0 || notFoundAt > damageAt) return false;
            int returnAt = body.IndexOf("return;", notFoundAt, StringComparison.Ordinal);
            if (returnAt < 0 || returnAt > damageAt) return false;
            string notFoundBranch = body.Substring(notFoundAt, returnAt - notFoundAt);
            if (!notFoundBranch.Contains("found={1}")) return false;
            if (!notFoundBranch.Contains("ResolveHitProbe(false,")) return false;
            // ④ 击后必须采集两项事实喂给判据：ZDO 是否仍有效 + GameObject 是否已消失
            if (!body.Contains("bool zdoValidAfter = nv2 != null && nv2.IsValid() && nv2.GetZDO() != null;")) return false;
            if (!body.Contains("bool gone = best == null;")) return false;
            return true;
        }

        private static string HostHitBody()
        {
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "src", "ConsoleCommands.cs"));
            string src = SourceLockKit.StripComments(raw);
            return SourceLockKit.ExtractMethodBody(src, "private static void DdBoneWallHit(Terminal.ConsoleEventArgs args)");
        }

        /// <summary>[377] 之前的旧实现（git 759dd0bb 的 DdBoneWallHit 关键段）：反例锁的「坏样本」。</summary>
        private static string OldBuggyHitBody()
        {
            return @"{
                if (best == null)
                {
                    t.AddString(""dd: bonewallhit dmg="" + dmg.ToString(""0"", System.Globalization.CultureInfo.InvariantCulture) + "" count=0"");
                    return;
                }
                var dest2 = best.GetComponent<Destructible>();
                float hpBefore = BoneWallZdoHealth(best, dest2 != null ? dest2.m_health : 0f);
                if (dest2 != null)
                {
                    dest2.Damage(hit);
                }
                float hpAfter = BoneWallZdoHealth(best, dest2 != null ? dest2.m_health : 0f);
                t.AddString(string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    ""dd: bonewallhit dmg={0:0} hpBefore={1:0} hpAfter={2:0} destroyed={3}"",
                    dmg, hpBefore, hpAfter, hpAfter <= 0f));
            }";
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
