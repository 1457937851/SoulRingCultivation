using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 同族探针回显缺陷（dd_bonewalls / dd_bonewallprobe 在 ZDO 失效时回退陈旧初始 m_health）的
    /// 规则锁 + 宿主接线锁 + 反例锁。
    ///
    /// <para><b>与 [377] dd_bonewallhit 的语义差异（不可直接套 ResolveHitProbe）</b>：
    /// dd_bonewallhit 是「对单个目标施加伤害后判是否击破」；本族两个命令是「列举/挑选当前仍存在的墙」。
    /// 骨墙以 ZNetView/ZDO 为网络实体身份 —— ZDO 失效（ResetZDO 在 ZNetScene.Destroy 里立即置空，
    /// GameObject 销毁延迟到帧尾）或 ZDO health &lt;= 0 ⇒ 墙已销毁/待销毁，必须从存活统计与候选中排除
    /// 并记 gone，绝不能回退陈旧 m_health 报「存在且血量正常」（假绿）；反过来 ZDO 有效且 health &gt; 0
    /// 必须判存活（不得误报为已销毁）。</para>
    ///
    /// <para><b>锁不住的边</b>：Unity/网络侧真实销毁时序只能靠源码锁＋端内回归兜底；规则层
    /// （BoneWallProbeRules.ResolveWallPresence）是可离线真跑的真值表。</para>
    /// </summary>
    public sealed class BoneWallPresenceProbeTests
    {
        // ============================================================================================
        // 一、Core 规则真值表（可离线真跑）
        // ============================================================================================

        [Fact]
        public void ZdoInvalid_IsGone_AndIgnoresStaleHealth()
        {
            // 关键反假绿：ZDO 失效时无论传入多「正常」的陈旧血量（如旧代码回退的 m_health=240），
            // 都不得判存活，hp 必须明确给 0。
            BoneWallPresence r = BoneWallProbeRules.ResolveWallPresence(false, 240f);
            Assert.False(r.Alive);
            Assert.True(r.Gone);
            Assert.Equal(0f, r.Hp);

            BoneWallPresence r2 = BoneWallProbeRules.ResolveWallPresence(false, 0f);
            Assert.False(r2.Alive);
            Assert.True(r2.Gone);
            Assert.Equal(0f, r2.Hp);
        }

        [Fact]
        public void ZdoValidPositiveHealth_IsAlive_ReportsZdoHealth()
        {
            BoneWallPresence r = BoneWallProbeRules.ResolveWallPresence(true, 140f);
            Assert.True(r.Alive);
            Assert.False(r.Gone);
            Assert.Equal(140f, r.Hp);
        }

        [Fact]
        public void ZdoValidNonPositiveHealth_IsGone()
        {
            // ZDO 有效但血量已非正（伤害窗口内 / 离群值）⇒ 不再计入存活，且不回显负血
            BoneWallPresence zero = BoneWallProbeRules.ResolveWallPresence(true, 0f);
            Assert.False(zero.Alive);
            Assert.True(zero.Gone);
            Assert.Equal(0f, zero.Hp);

            BoneWallPresence neg = BoneWallProbeRules.ResolveWallPresence(true, -99759f);
            Assert.False(neg.Alive);
            Assert.True(neg.Gone);
            Assert.Equal(0f, neg.Hp);
        }

        [Fact]
        public void ZdoValidNanHealth_IsGone_FailClosed()
        {
            // NaN 既不是 <=0 也不是 >0：规则必须 fail-closed（判 gone），不得混进存活统计带 NaN 血
            BoneWallPresence nan = BoneWallProbeRules.ResolveWallPresence(true, float.NaN);
            Assert.False(nan.Alive);
            Assert.True(nan.Gone);
            Assert.Equal(0f, nan.Hp);
        }

        // ============================================================================================
        // 二、宿主接线源码锁 + 反例锁（把旧回退实现改回去必须红）
        // ============================================================================================

        [Fact]
        public void Host_DdBoneWalls_UsesCorePresenceRule()
        {
            string body = HostBoneWallsBody();
            Assert.True(BoneWallsHostInvariant(body),
                "DdBoneWalls 必须走 Core 判据 ResolveWallPresence：ZDO 失效/血量<=0 排除出存活并记 gone，" +
                "不得把陈旧 m_health 计入 count/hp");
        }

        [Fact]
        public void Host_DdBoneWallProbe_UsesCorePresenceRule()
        {
            string body = HostBoneWallProbeBody();
            Assert.True(BoneWallProbeHostInvariant(body),
                "DdBoneWallProbe 候选筛选必须走 Core 判据 ResolveWallPresence（ZDO 失效不是候选），" +
                "hp 回显必须用 ZDO health 真值、不得读 m_health");
        }

        [Fact]
        public void Host_Mutation_BoneWalls_RevertToStaleFallback_IsCaught()
        {
            // 反例锁：把旧的「ZDO 失效回退陈旧 m_health 并计入 count」实现整段换回来必须红
            string body = HostBoneWallsBody();
            string old = OldBuggyBoneWallsBody();
            Assert.NotEqual(body, old);
            Assert.False(BoneWallsHostInvariant(old), "旧回退实现（ZDO 失效回退陈旧 m_health）必须被锁判红");
        }

        [Fact]
        public void Host_Mutation_BoneWalls_TreatInvalidZdoAsValid_IsCaught()
        {
            // 变异：把「ZDO 有效性」事实写死为 true（失效墙的陈旧 hp 直接喂给判据）⇒ 必须红
            string body = HostBoneWallsBody();
            const string call = "ResolveWallPresence(zdoValid, zdoValid ? hp : 0f)";
            Assert.Contains(call, body);   // 自证变异前存在
            string mutated = body.Replace(call, "ResolveWallPresence(true, hp)");
            Assert.NotEqual(body, mutated);
            Assert.False(BoneWallsHostInvariant(mutated), "ZDO 失效时不得把陈旧 hp 喂给存活判据");
        }

        [Fact]
        public void Host_Mutation_BoneWalls_DropAliveGate_IsCaught()
        {
            // 变异：删掉存活门（已销毁墙继续走到 count++/统计）⇒ 必须红
            string body = HostBoneWallsBody();
            const string gate = "if (!entry.Alive) { if (entry.Gone) gone++; continue; }";
            Assert.Contains(gate, body);
            string mutated = body.Replace(gate, "");
            Assert.NotEqual(body, mutated);
            Assert.False(BoneWallsHostInvariant(mutated), "存活门在 count++ 之前不可缺");
        }

        [Fact]
        public void Host_Mutation_BoneWalls_DropGoneRecording_IsCaught()
        {
            // 变异：不再统计 gone（「已销毁待清理」静默消失，count=0 无法区分「不存在」与「已销毁」）⇒ 必须红
            string body = HostBoneWallsBody();
            const string rec = "if (entry.Gone) gone++;";
            Assert.Contains(rec, body);
            string mutated = body.Replace(rec, "if (false) gone++;");
            Assert.NotEqual(body, mutated);
            Assert.False(BoneWallsHostInvariant(mutated), "gone 必须被统计并回显");
        }

        [Fact]
        public void Host_Mutation_BoneWallProbe_RevertToOldBody_IsCaught()
        {
            string body = HostBoneWallProbeBody();
            string old = OldBuggyBoneWallProbeBody();
            Assert.NotEqual(body, old);
            Assert.False(BoneWallProbeHostInvariant(old), "旧探针候选（m_health<=0 永不成立 + m_health 回显）必须被锁判红");
        }

        [Fact]
        public void Host_Mutation_BoneWallProbe_DropAliveGate_IsCaught()
        {
            // 变异：候选门失效（ZDO 失效的已销毁墙仍可能被选为 best）⇒ 必须红
            string body = HostBoneWallProbeBody();
            const string gate = "if (!presence.Alive) { if (presence.Gone) gone++; continue; }";
            Assert.Contains(gate, body);
            string mutated = body.Replace(gate, "if (false) { if (presence.Gone) gone++; continue; }");
            Assert.NotEqual(body, mutated);
            Assert.False(BoneWallProbeHostInvariant(mutated), "已销毁墙不得成为候选");
        }

        [Fact]
        public void Host_Mutation_BoneWallProbe_RevertHpToMhealth_IsCaught()
        {
            // 变异：hp 回显改回读 m_health（陈旧初始值，伤害后恒不变）⇒ 必须红
            string body = HostBoneWallProbeBody();
            const string hpLine = "float hp = bestHp;";
            Assert.Contains(hpLine, body);
            string mutated = body.Replace(hpLine, "float hp = best.GetComponent<Destructible>().m_health;");
            Assert.NotEqual(body, mutated);
            Assert.False(BoneWallProbeHostInvariant(mutated), "hp 回显必须来自 Core 判据的 ZDO health 真值");
        }

        [Fact]
        public void Host_Mutation_BoneWallProbe_DropGoneRecording_IsCaught()
        {
            string body = HostBoneWallProbeBody();
            const string rec = "if (presence.Gone) gone++;";
            Assert.Contains(rec, body);
            string mutated = body.Replace(rec, "if (false) gone++;");
            Assert.NotEqual(body, mutated);
            Assert.False(BoneWallProbeHostInvariant(mutated), "probe 的 gone 必须被统计并回显");
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static bool BoneWallsHostInvariant(string body)
        {
            if (string.IsNullOrEmpty(body)) return false;
            // ① 走 Core 单源判据；ZDO 有效性事实在场；ZDO 无效时传 0（fail-closed，不传陈旧 hp）
            if (body.IndexOf("BoneWallProbeRules.ResolveWallPresence(", StringComparison.Ordinal) < 0) return false;
            if (!body.Contains("bool zdoValid = nv != null && nv.IsValid() && nv.GetZDO() != null;")) return false;
            if (!body.Contains("ResolveWallPresence(zdoValid, zdoValid ? hp : 0f)")) return false;
            // ② 存活门在 count++ 之前；gone 有统计；hp 取判据结果
            int gateAt = body.IndexOf("if (!entry.Alive)", StringComparison.Ordinal);
            int countAt = body.IndexOf("count++;", StringComparison.Ordinal);
            if (gateAt < 0 || countAt < 0 || gateAt > countAt) return false;
            if (!body.Contains("if (entry.Gone) gone++;")) return false;
            if (!body.Contains("hp = entry.Hp;")) return false;
            // ③ 旧回退护栏：不得再用 hp<=0 作存活门（那只在 ZDO 失效回退 m_health 时「可能」挡住）
            if (body.Contains("if (hp <= 0f) continue;")) return false;
            // ④ 两个出口都回显 gone（count=0 区分「不存在」gone=0 与「已销毁残留」gone>0）
            if (!body.Contains("gone={7}")) return false;
            if (!body.Contains("+ \" gone=\" + gone")) return false;
            return true;
        }

        private static bool BoneWallProbeHostInvariant(string body)
        {
            if (string.IsNullOrEmpty(body)) return false;
            // ① 候选筛选走 Core 单源判据；ZDO 有效性事实在场
            if (body.IndexOf("BoneWallProbeRules.ResolveWallPresence(", StringComparison.Ordinal) < 0) return false;
            if (!body.Contains("bool zdoValid = nvW != null && nvW.IsValid() && nvW.GetZDO() != null;")) return false;
            if (!body.Contains("ResolveWallPresence(zdoValid, zdoHp)")) return false;
            // ② 存活门在选最近候选之前；gone 有统计
            int gateAt = body.IndexOf("if (!presence.Alive)", StringComparison.Ordinal);
            int pickAt = body.IndexOf("if (d < bestD)", StringComparison.Ordinal);
            if (gateAt < 0 || pickAt < 0 || gateAt > pickAt) return false;
            if (!body.Contains("if (presence.Gone) gone++;")) return false;
            // ③ 旧无用过滤（m_health<=0 永不成立）与陈旧回显（dest2.m_health）不得回来
            if (body.Contains("m_health <= 0f")) return false;
            if (body.Contains("dest2.m_health")) return false;
            // ④ 选中后 hp 来自 Core 判据结果（ZDO health），不是 m_health
            if (!body.Contains("bestHp = presence.Hp;")) return false;
            if (!body.Contains("float hp = bestHp;")) return false;
            // ⑤ 两个出口都回显 gone
            if (!body.Contains("count=0 gone=\" + gone")) return false;
            if (!body.Contains("gone={12}")) return false;
            return true;
        }

        private static string HostBoneWallsBody()
        {
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "src", "ConsoleCommands.cs"));
            string src = SourceLockKit.StripComments(raw);
            return SourceLockKit.ExtractMethodBody(src, "private static void DdBoneWalls(Terminal.ConsoleEventArgs args)");
        }

        private static string HostBoneWallProbeBody()
        {
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "src", "ConsoleCommands.cs"));
            string src = SourceLockKit.StripComments(raw);
            return SourceLockKit.ExtractMethodBody(src, "private static void DdBoneWallProbe(Terminal.ConsoleEventArgs args)");
        }

        /// <summary>main 996a3e88 的旧 DdBoneWalls（ZDO 失效回退 m_health 并计入 count）：反例锁的「坏样本」。</summary>
        private static string OldBuggyBoneWallsBody()
        {
            return @"{
                var t = args.Context;
                var p = Player.m_localPlayer;
                if (p == null) { t.AddString(""dd: no player""); return; }
                var walls = UnityEngine.Object.FindObjectsByType<DdBoneWallBehaviour>(FindObjectsSortMode.None);
                int count = 0;
                float minDist = float.MaxValue;
                float maxDist = float.MinValue;
                float minHp = float.MaxValue;
                float minTtl = float.MaxValue;
                Vector3 pPos = p.transform.position;
                for (int i = 0; i < walls.Length; i++)
                {
                    var w = walls[i];
                    if (w == null || w.gameObject == null || !w.gameObject.activeInHierarchy) continue;
                    var dest = w.GetComponent<Destructible>();
                    float hp = dest != null ? dest.m_health : 0f;
                    float ttl = -1f;
                    var nv = w.GetComponent<ZNetView>();
                    if (nv != null && nv.IsValid())
                    {
                        var zdoHp = nv.GetZDO();
                        if (zdoHp != null) hp = zdoHp.GetFloat(""health"", hp);
                    }
                    if (hp <= 0f) continue;
                    count++;
                    Vector3 wp = w.transform.position;
                    float dx = wp.x - pPos.x;
                    float dz = wp.z - pPos.z;
                    float dist = Mathf.Sqrt(dx * dx + dz * dz);
                    if (dist < minDist) minDist = dist;
                    if (dist > maxDist) maxDist = dist;
                    if (hp < minHp) minHp = hp;
                    if (nv != null && nv.IsValid())
                    {
                        var zdo = nv.GetZDO();
                        if (zdo != null)
                        {
                            float expire = zdo.GetFloat(BoneWallRuntime.ZdoExpireNetKey, 0f);
                            if (expire > 0f) ttl = expire - SoulRing.NetNow();
                        }
                    }
                    if (ttl >= 0f && ttl < minTtl) minTtl = ttl;
                }
                if (count == 0)
                {
                    t.AddString(""dd: bonewalls count=0 minDist=0.00 maxDist=0.00 minHp=0 minTtl=0.0 lastPushedOut="" + BoneWallRuntime.LastPushedOut + "" lastClamped="" + BoneWallRuntime.LastClamped);
                    return;
                }
                t.AddString(string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    ""dd: bonewalls count={0} minDist={1:0.00} maxDist={2:0.00} minHp={3:0} minTtl={4:0.0} lastPushedOut={5} lastClamped={6}"",
                    count, minDist, maxDist, minHp, minTtl, BoneWallRuntime.LastPushedOut, BoneWallRuntime.LastClamped));
            }";
        }

        /// <summary>main 996a3e88 的旧 DdBoneWallProbe 候选筛选/血量段（m_health 过滤永不成立 + m_health 回显）。</summary>
        private static string OldBuggyBoneWallProbeBody()
        {
            return @"{
                var t = args.Context;
                var p = Player.m_localPlayer;
                if (p == null) { t.AddString(""dd: no player""); return; }
                var walls = UnityEngine.Object.FindObjectsByType<DdBoneWallBehaviour>(FindObjectsSortMode.None);
                DdBoneWallBehaviour best = null;
                float bestD = float.MaxValue;
                Vector3 pPos = p.transform.position;
                for (int i = 0; i < walls.Length; i++)
                {
                    var w = walls[i];
                    if (w == null || w.gameObject == null || !w.gameObject.activeInHierarchy) continue;
                    var dest = w.GetComponent<Destructible>();
                    if (dest != null && dest.m_health <= 0f) continue;
                    float d = Vector3.Distance(w.transform.position, pPos);
                    if (d < bestD) { bestD = d; best = w; }
                }
                if (best == null) { t.AddString(""dd: bonewallprobe count=0""); return; }
                var dest2 = best.GetComponent<Destructible>();
                float hp = dest2 != null ? dest2.m_health : 0f;
            }";
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
