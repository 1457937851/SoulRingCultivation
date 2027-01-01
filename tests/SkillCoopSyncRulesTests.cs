using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-13b2（工单 13 范围 4）· 远端演出扩展的载荷编解码。
    /// RPC 收发（ZPackage/ZRoutedRpc）离线不可测的部分走源码锁（见本文件末尾）。
    /// </summary>
    public sealed class SkillCastVisualPayloadTests
    {
        [Fact]
        public void Serialize_RoundTripsSkillIdTrueBodyAndSlots()
        {
            string text = SkillCastVisualPayload.Serialize("CUST_A", true, 3, 5);
            Assert.Equal("ddcastvis1\tCUST_A\t1\t3\t5", text);

            string skillId;
            bool trueBody;
            int order;
            int slot;
            string error;
            Assert.True(SkillCastVisualPayload.TryParse(text, out skillId, out trueBody, out order, out slot, out error), error);
            Assert.Equal("CUST_A", skillId);
            Assert.True(trueBody);
            Assert.Equal(3, order);
            Assert.Equal(5, slot);
        }

        [Fact]
        public void Serialize_StripsControlCharsAndTruncatesSkillId()
        {
            // 制表/换行会破坏五段布局（等于把自己的包解析成四个字段）→ 归一化阶段直接剥掉
            string text = SkillCastVisualPayload.Serialize("CU\tST\n_A\r", false, 1, 2);
            string skillId;
            bool trueBody;
            int order;
            int slot;
            string error;
            Assert.True(SkillCastVisualPayload.TryParse(text, out skillId, out trueBody, out order, out slot, out error), error);
            Assert.Equal("CUST_A", skillId);
            Assert.False(trueBody);

            // 超长 id 截断到上限（不让一个 id 撑爆单包）
            string longId = new string('x', SkillCastVisualPayload.MaxSkillIdLength + 40);
            string truncated = SkillCastVisualPayload.NormalizeSkillId(longId);
            Assert.Equal(SkillCastVisualPayload.MaxSkillIdLength, truncated.Length);
        }

        [Fact]
        public void TryParse_RejectsUnknownVersionBadShapeAndEmptySkillId()
        {
            string skillId;
            bool trueBody;
            int order;
            int slot;
            string error;

            // 版本头不认
            Assert.False(SkillCastVisualPayload.TryParse("ddcastvis2\tCUST_A\t0\t1\t1", out skillId, out trueBody, out order, out slot, out error));
            Assert.Contains("版本", error);
            // 段数不对（旧格式/半截包）
            Assert.False(SkillCastVisualPayload.TryParse("ddcastvis1\tCUST_A\t0\t1", out skillId, out trueBody, out order, out slot, out error));
            Assert.Contains("段数", error);
            // 真身标志只收 0/1
            Assert.False(SkillCastVisualPayload.TryParse("ddcastvis1\tCUST_A\t2\t1\t1", out skillId, out trueBody, out order, out slot, out error));
            Assert.Contains("真身", error);
            // 空 skill_id：拒绝（绝不退回「按 order+slot 猜定义」——猜出来的是别的技能）
            Assert.False(SkillCastVisualPayload.TryParse("ddcastvis1\t\t0\t1\t1", out skillId, out trueBody, out order, out slot, out error));
            Assert.Contains("skill_id", error);
            // 数字不合法
            Assert.False(SkillCastVisualPayload.TryParse("ddcastvis1\tCUST_A\t0\tx\t1", out skillId, out trueBody, out order, out slot, out error));
            Assert.Contains("order", error);
            Assert.False(SkillCastVisualPayload.TryParse("", out skillId, out trueBody, out order, out slot, out error));
        }
    }

    /// <summary>
    /// M8-13b2 · 定义 → 远端演出参数解析（含 G41 真身态变体覆盖）。
    /// </summary>
    public sealed class SkillCastVisualRulesTests
    {
        private static SkillDefV3 Def(string id)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = id,
                Name = id,
                VfxPreset = "beam",
                VfxColor = "#20C0FF",
                VfxScale = 1.4f,
                SoundKey = "sfx_sword_swing",
                Volume = 0.8f,
                Pitch = 1.1f,
            };
        }

        [Fact]
        public void Build_ResolvesPresentationFromDefinition()
        {
            RemoteCastVisualSpec spec = SkillCastVisualRules.Build(Def("CUST_A"), false, "CUST_A");

            Assert.False(spec.IsFallback);
            Assert.False(spec.TrueBodyVariantApplied);
            Assert.Equal("CUST_A", spec.SkillId);
            Assert.Equal("beam", spec.VfxPreset);
            Assert.Equal(0x20C0FF, spec.VfxRgb);
            Assert.Equal(1.4f, spec.VfxScale);
            Assert.Equal("prefab", spec.SoundKind);
            Assert.Equal("sfx_sword_swing", spec.SoundName);
            Assert.Equal(0.8f, spec.Volume);
            Assert.Equal(1.1f, spec.Pitch);
            Assert.True(spec.HasAnyCue);
        }

        [Fact]
        public void Build_AppliesTrueBodyVariantPresetOnlyWhenEnabledAndNonEmpty()
        {
            // G41：真身态 + 变体启用 + 变体给了 vfx_preset → 覆盖主预设
            var def = Def("CUST_A");
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true, VfxPreset = "seal" };
            RemoteCastVisualSpec on = SkillCastVisualRules.Build(def, true, "CUST_A");
            Assert.Equal("seal", on.VfxPreset);
            Assert.True(on.TrueBodyVariantApplied);
            Assert.Equal(0x20C0FF, on.VfxRgb);   // 其余字段沿用主定义（变体只覆盖 vfx_preset）

            // 非真身态：不覆盖（旧行为）
            RemoteCastVisualSpec off = SkillCastVisualRules.Build(def, false, "CUST_A");
            Assert.Equal("beam", off.VfxPreset);
            Assert.False(off.TrueBodyVariantApplied);

            // 变体没启用 / 没写 preset：都不覆盖（缺省=旧行为）
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = false, VfxPreset = "seal" };
            Assert.Equal("beam", SkillCastVisualRules.Build(def, true, "CUST_A").VfxPreset);
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true, VfxPreset = "" };
            RemoteCastVisualSpec empty = SkillCastVisualRules.Build(def, true, "CUST_A");
            Assert.Equal("beam", empty.VfxPreset);
            Assert.False(empty.TrueBodyVariantApplied);
        }

        [Fact]
        public void Build_MissingDefinitionFallsBackWithoutThrowing()
        {
            // 远端未知定义（基线技 / 客机还没拉到 / 旧存档引用已删）：IsFallback，且没有任何演出
            RemoteCastVisualSpec spec = SkillCastVisualRules.Build(null, true, "CUST_MISSING");
            Assert.True(spec.IsFallback);
            Assert.Equal("CUST_MISSING", spec.SkillId);
            Assert.False(spec.HasAnyCue);
            Assert.Equal("", spec.VfxPreset);
            Assert.Equal("", spec.SoundKind);
        }

        [Fact]
        public void Build_ClampsOutOfRangeScaleVolumePitch()
        {
            var def = Def("CUST_A");
            def.VfxScale = 99f;
            def.Volume = -3f;
            def.Pitch = 0f;
            RemoteCastVisualSpec spec = SkillCastVisualRules.Build(def, false, "CUST_A");
            Assert.Equal(SkillCastVisualRules.MaxVfxScale, spec.VfxScale);
            Assert.Equal(0f, spec.Volume);
            Assert.Equal(1f, spec.Pitch);
        }

        [Fact]
        public void TryParseVfxColor_AcceptsHexAndRejectsGarbage()
        {
            int rgb;
            Assert.True(SkillCastVisualRules.TryParseVfxColor("#20c0FF", out rgb));
            Assert.Equal(0x20C0FF, rgb);
            Assert.True(SkillCastVisualRules.TryParseVfxColor("20C0FF", out rgb));
            Assert.Equal(0x20C0FF, rgb);
            Assert.False(SkillCastVisualRules.TryParseVfxColor("#20C0F", out rgb));
            Assert.False(SkillCastVisualRules.TryParseVfxColor("#GG0000", out rgb));
            Assert.False(SkillCastVisualRules.TryParseVfxColor("", out rgb));
            Assert.Equal(SkillCastVisualRules.DefaultVfxRgb, rgb);
        }

        [Fact]
        public void TryParseSoundKey_ParsesPrefabFileRandomNone()
        {
            string kind;
            string name;

            Assert.True(SkillCastVisualRules.TryParseSoundKey("sfx_sword_swing", out kind, out name));
            Assert.Equal("prefab", kind);
            Assert.Equal("sfx_sword_swing", name);

            Assert.True(SkillCastVisualRules.TryParseSoundKey("file:cleanse_chime.wav", out kind, out name));
            Assert.Equal("file", kind);
            Assert.Equal("cleanse_chime.wav", name);

            // random 取首个候选（远端一次性氛围音，取首个 = 确定可测）
            Assert.True(SkillCastVisualRules.TryParseSoundKey("random:file:a.wav,sfx_b", out kind, out name));
            Assert.Equal("file", kind);
            Assert.Equal("a.wav", name);

            Assert.True(SkillCastVisualRules.TryParseSoundKey("none", out kind, out name));
            Assert.Equal("none", kind);
            Assert.Equal("", name);

            // 空 / 缺省：没有音效可播（不抛、也不当成 prefab 空名去播）
            Assert.False(SkillCastVisualRules.TryParseSoundKey("", out kind, out name));
            Assert.False(SkillCastVisualRules.TryParseSoundKey(null, out kind, out name));
        }
    }

    /// <summary>
    /// M8-13b2（工单 13 范围 4）· 位移服务器事后审计的纯判定。
    /// </summary>
    public sealed class SkillDashAuditRulesTests
    {
        [Fact]
        public void ResolveLimitAndReject_UseAuthoritativeDistanceWithFloor()
        {
            // 名义 10m：上限 12.5m（物理余量 25%），回拉阈值 30m（mp-client-restrict-relax R4：RejectMultiplier 2→3）
            SkillDashAuditResult named = SkillDashAuditRules.Evaluate(10f, 0f, false, false);
            Assert.Equal(10f, named.AuthorizedMeters, 3);
            Assert.Equal(12.5f, named.LimitMeters, 3);
            Assert.Equal(30f, named.RejectMeters, 3);
            // 名义距离取不到（0/负/NaN）按 0.5m 下限起算，绝不出现「上限 0 米」把所有人都拒掉
            Assert.Equal(0.625f, SkillDashAuditRules.Evaluate(0f, 0f, false, false).LimitMeters, 3);
            Assert.Equal(0.625f, SkillDashAuditRules.Evaluate(-5f, 0f, false, false).LimitMeters, 3);
            Assert.Equal(0.625f, SkillDashAuditRules.Evaluate(float.NaN, 0f, false, false).LimitMeters, 3);
        }

        [Fact]
        public void Evaluate_AllowsWithinToleranceAndFlagsSuspiciousBand()
        {
            SkillDashAuditResult ok = SkillDashAuditRules.Evaluate(10f, 10f, false, false);
            Assert.Equal(SkillDashAuditVerdict.Allowed, ok.Verdict);
            Assert.Equal(10f, ok.AuthorizedMeters, 3);
            Assert.Equal(12.5f, ok.LimitMeters, 3);
            Assert.Equal(30f, ok.RejectMeters, 3);

            // 离散步 + 安全余量导致略超名义值：仍在 25% 余量内 ⇒ 放行
            Assert.Equal(SkillDashAuditVerdict.Allowed, SkillDashAuditRules.Evaluate(10f, 12.4f, false, false).Verdict);
            // 越过 25% 但未到 3 倍 ⇒ 只记日志（防帧长/丢包假阳性误拉）
            SkillDashAuditResult suspicious = SkillDashAuditRules.Evaluate(10f, 15f, false, false);
            Assert.Equal(SkillDashAuditVerdict.Suspicious, suspicious.Verdict);
            Assert.Contains("25%", suspicious.Reason);
        }

        [Fact]
        public void Evaluate_RejectsBeyondTripleBudget_DomainCrossingDowngradedToSuspicious()
        {
            // [规格同步 · mp-client-restrict-relax R4] 按拍板同步（不是放宽）：RejectMultiplier 2→3
            SkillDashAuditResult far = SkillDashAuditRules.Evaluate(10f, 35f, false, false);
            Assert.Equal(SkillDashAuditVerdict.Rejected, far.Verdict);
            Assert.Contains("3 倍", far.Reason);
            // 25m 在 12.5..30 之间 ⇒ 只是可疑（旧口径下是回拉）
            Assert.Equal(SkillDashAuditVerdict.Suspicious, SkillDashAuditRules.Evaluate(10f, 25f, false, false).Verdict);

            // 距离完全正常但跨了地牢/室内域边界 ⇒ 降级为可疑（仅记日志，不再回拉；DomainCrossing 标志保留）
            SkillDashAuditResult crossing = SkillDashAuditRules.Evaluate(30f, 5f, false, true);
            Assert.Equal(SkillDashAuditVerdict.Suspicious, crossing.Verdict);
            Assert.True(crossing.DomainCrossing);
            Assert.Contains("域边界", crossing.Reason);

            // 距离也超 3 倍 + 跨域 ⇒ 距离优先，仍回拉
            SkillDashAuditResult both = SkillDashAuditRules.Evaluate(10f, 35f, false, true);
            Assert.Equal(SkillDashAuditVerdict.Rejected, both.Verdict);
            Assert.True(both.DomainCrossing);

            // 两个布尔一致 ⇒ 没跨域
            Assert.False(SkillDashAuditRules.Evaluate(30f, 5f, true, true).DomainCrossing);
            Assert.False(SkillDashAuditRules.Evaluate(30f, 5f, false, false).DomainCrossing);
        }

        [Fact]
        public void RecallNotice_NonEmpty_DistinctFromPromptZh()
        {
            Assert.False(string.IsNullOrWhiteSpace(SkillDashAuditRules.RecallNoticeZh));
            Assert.Contains("拉回", SkillDashAuditRules.RecallNoticeZh);
            Assert.NotEqual(SkillDashAuditRules.RecallNoticeZh, WorldMutationClientRules.TimeoutPromptZh);
            Assert.NotEqual(SkillDashAuditRules.RecallNoticeZh, WorldMutationClientRules.RejectPromptZh(""));
        }

        [Fact]
        public void HorizontalDistance_IgnoresVerticalAndHandlesNaN()
        {
            Assert.Equal(5f, SkillDashAuditRules.HorizontalDistance(3f, 4f), 3);
            Assert.Equal(0f, SkillDashAuditRules.HorizontalDistance(float.NaN, 4f), 3);
            Assert.Equal(0f, SkillDashAuditRules.HorizontalDistance(0f, 0f), 3);
            // 大距离不因单精度平方溢出成 Infinity
            Assert.Equal(40000f, SkillDashAuditRules.HorizontalDistance(0f, 40000f), 1);
        }
    }

    /// <summary>
    /// M8-13b2 · 断环源码锁：演出/位移两条链必须「注册点 + 发送点 + 接收点 + 执行点」四处都在。
    /// </summary>
    public sealed class SkillCoopSyncWiringSourceLockTests
    {
        [Fact]
        public void SourceLock_SkillCastVisualExRegisteredSentAndConsumed()
        {
            string coop = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CoopSyncManager.cs"));

            // RPC 名常量 + 注册一次 + 接收端解析并播放
            Assert.Contains("public const string RpcSkillCastVisualEx = \"DdSkillCastVisualEx\";", coop);
            Assert.Equal(1, CountOf(coop, "Register<ZPackage>(RpcSkillCastVisualEx, RPC_SkillCastVisualEx)"));
            Assert.Contains("SkillDefinitionLookup.Find(skillId)", coop);   // S4：远端演出回查含内置（否则内置技恒 Fallback）
            // S2（表现表修复波 §5.7）：远端演出解析多了「本机表现行」第 4 参（本/远同序）
            Assert.Contains("SkillCastVisualRules.Build(def, trueBody, skillId, presRow)", coop);
            Assert.Contains("SoulSkillFx.TryGetPresentation(skillId, out presRow)", coop);
            Assert.Contains("PlayRemoteCastVisual(caster, spec)", coop);
            // 旧 RPC 原样保留（旧端只认这一条 → 魂环浮起零退化）
            Assert.Equal(1, CountOf(coop, "Register<ZDOID, int, int>(\"DdSkillCastVisual\", RPC_SkillCastVisual)"));
            // 发送端：旧包照发 + 新包只在解析到 skill_id 时才发（缺省=旧行为）
            Assert.Contains("ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, \"DdSkillCastVisual\", casterId, order, slot);", coop);
            Assert.Contains("SendSkillCastVisualEx(player, order, slot);", coop);
            Assert.Contains("if (skillId.Length == 0) return;", coop);
        }

        [Fact]
        public void SourceLock_DashAuditRegisteredAndWiredAtDashExecutionPoints()
        {
            string coop = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CoopSyncManager.cs"));
            string components = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillPrimitiveComponents.cs"));

            // 注册两条（上行审计 + 下行回拉）
            Assert.Equal(1, CountOf(coop, "Register<ZPackage>(RpcDashAudit, RPC_DashAudit)"));
            Assert.Equal(1, CountOf(coop, "Register<float, float, float>(RpcDashRecall, RPC_DashRecall)"));
            // 服务器侧用自己的权威定义算上限（不读客户端上报的上限）
            Assert.Contains("SkillPrimitiveRunner.TryGetPlan(skillId, out plan)", coop);
            Assert.Contains("SkillDashAuditRules.Evaluate(", coop);
            Assert.Contains("Character.InInterior(from)", coop);
            Assert.Contains("Character.InInterior(to)", coop);
            // 拒绝有日志 + 回拉
            Assert.Contains("位移审计 ", coop);
            Assert.Contains("InvokeRoutedRPC(sender, RpcDashRecall, from.x, from.y, from.z);", coop);
            // 位移执行口两处都上报（一次性扫掠 + 逐帧 dash 收尾）
            Assert.Equal(2, CountOf(components, "CoopSyncManager.ReportDashAudit("));
            Assert.Contains("ReportDashAudit(ctx.Caster as Player, startPos, cur, ctx.Plan.SkillId)", components);
            Assert.Contains("ReportDashAudit(_ctx.Caster as Player, _startPos, endPos, _ctx.Plan.SkillId)", components);
        }

        [Fact]
        public void SourceLock_DashRecallOnlyAcceptsServerSender()
        {
            // 13b2-r3（Spec P1）：回拉接收端必须校验发送者就是服务器 peer。
            // 不校的后果：任何 peer 都能对任何玩家下发无上限 transform 传送（比原洞「自己瞬移」更宽）。
            string coop = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CoopSyncManager.cs"));
            string recall = SliceMethod(coop, "private static void RPC_DashRecall(");
            Assert.Contains("if (ZNet.instance == null) return;", recall);
            Assert.Contains("ZNetPeer serverPeer = ZNet.instance.GetServerPeer();", recall);
            Assert.Contains("if (serverPeer == null || sender != serverPeer.m_uid) return;", recall);
            // 顺序：鉴权必须在位移之前（先传送再校验等于没校验）
            int authAt = recall.IndexOf("sender != serverPeer.m_uid", StringComparison.Ordinal);
            Assert.True(authAt > 0, "RPC_DashRecall 缺失发送者鉴权（sender != serverPeer.m_uid）");
            int moveAt = recall.IndexOf("SkillDashSweep.MoveCharacterSafely(p, target)", StringComparison.Ordinal);
            Assert.True(moveAt > authAt, "发送者鉴权必须排在 MoveCharacterSafely 之前");
            // mp-client-restrict-relax（R4）：回拉后必须给客机弹一行人话（不再纯静默日志）
            Assert.Contains("DouluoPlugin.ShowMsg(SkillDashAuditRules.RecallNoticeZh);", recall);
        }

        [Fact]
        public void SourceLock_CleanseScopesResolveThroughSingleWire()
        {
            // 13b2（闸门 #3）：两条净化 RPC 必须共用同一个 scope 解析口，不得各写一份 Enum.IsDefined 三元式；
            // 且“越界 → All 全清”的旧写法必须彻底消失（那是越界输入拿到最大权限）
            string coop = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CoopSyncManager.cs"));
            Assert.Equal(2, CountOf(coop, "SkillCleanseScopeWire.TryResolve(scopeRaw, out scope)"));
            Assert.DoesNotContain("Enum.IsDefined(typeof(SkillCleanseScope)", coop);
            // 发送端也走同一个枚举→整数口（不得再用裸 (int)scope 强转）
            Assert.Equal(2, CountOf(coop, "SkillCleanseScopeWire.ToRaw(scope)"));
        }

        [Fact]
        public void SourceLock_ReloadFailureBranchesToWarningNotNegativeCount()
        {
            // B7（D10）：ApplyClientCache 不再写本地库、不再调 SkillForgeLibraryStore.Reload()
            // ⇒ 旧 13b2 O2 的 `if (reloaded < 0)` 分支随本地库写盘一并退场；等价不变量移到只读缓存填充失败收口：
            // 失败 ⇒ 清空缓存（fail-closed）+ 告警；状态串不得出现「负数条生效」这类自相矛盾措词。
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));
            Assert.DoesNotContain("if (reloaded < 0)", runtime);
            Assert.Contains("填充客机只读缓存失败", runtime);
            Assert.Contains("s_clientCache = SkillRegistryClientCache.Empty;", runtime);
            Assert.DoesNotContain("重载后 \" + reloaded", runtime);
        }

        [Fact]
        public void SourceLock_MissingVisualDefLogDedupedByAddBeforeLog()
        {
            // 13b2-r2（闸门 O2）：同一条缺失定义只提一次（远端技播放路径每次施法都会走到这条）。
            // HashSet.Add 返回 true 才打日志；若把 Add 挪到日志之后，就退化成每次施法刷一行。
            string coop = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CoopSyncManager.cs"));
            int addAt = coop.IndexOf("s_auditedMissingVisualDefs.Add(skillId)", StringComparison.Ordinal);
            Assert.True(addAt > 0, "缺失定义去重必须走 s_auditedMissingVisualDefs.Add(skillId)");
            int logAt = coop.IndexOf("的定义不在本机定义库", StringComparison.Ordinal);
            Assert.True(logAt > addAt, "去重 Add 必须先于日志输出");
        }

        [Fact]
        public void SourceLock_DashAuditSoloZeroPacketGuardsAndPeerEarlyReturn()
        {
            // 13b2-r2（闸门 O1/O2）：单机·房主零包四守卫 + 拿不到服务器 peer 的早退都是本片不变量，
            // 只靠人读代码保鲜 ⇒ 后续重构（例如改写成 ZNet.IsServer()）不会有红灯。
            string coop = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CoopSyncManager.cs"));
            string body = SliceMethod(coop, "public static void ReportDashAudit(");
            // 四守卫：非本地玩家 / 网络未就绪 / 单机零连接 / 房主即权威；位移过小也不发
            Assert.Contains("if (caster == null || caster != Player.m_localPlayer) return;", body);
            Assert.Contains("if (ZRoutedRpc.instance == null || ZNet.instance == null) return;", body);
            Assert.Contains("if (ZNet.instance.GetPeerConnections() <= 0) return;", body);
            Assert.Contains("if (ZNet.instance.IsServer()) return;", body);
            Assert.Contains("if (dist < SkillDashAuditRules.MinimumAuthorizedMeters) return;", body);
            // 闸门 O1：peer 为 null ⇒ serverPeerId = 0L，而 ZRoutedRpc.Everybody == 0L 且
            // InvokeRoutedRPC 对 0L 会本地自派发 + 全员广播 ⇒ 单播退化成广播，必须先早退
            int guardAt = body.IndexOf("if (serverPeerId == 0L) return;", StringComparison.Ordinal);
            Assert.True(guardAt > 0, "ReportDashAudit 缺失 serverPeerId == 0L 早退");
            int sendAt = body.IndexOf("InvokeRoutedRPC(serverPeerId, RpcDashAudit, pkg)", StringComparison.Ordinal);
            Assert.True(sendAt > 0, "ReportDashAudit 单播发送点缺失");
            Assert.True(sendAt > guardAt, "serverPeerId == 0L 早退必须排在发送之前");
            Assert.DoesNotContain("InvokeRoutedRPC(0L", body);
        }

        // ============================================================================================
        // 13c（G3 他人传送）源码锁：注册 / 鉴权顺序 / 房主不早退 / 零广播 / 执行端接线 / 复用单源
        // ============================================================================================

        [Fact]
        public void SourceLock_TeleportTargetsRpcsRegisteredAndThinShelled()
        {
            // 写了没人调是三大断环根因之一：常量 + 注册 + 薄壳必须三处齐全
            string coop = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CoopSyncManager.cs"));
            Assert.Contains("public const string RpcTeleportTargetsRequest = \"DdTeleportTargetsRequest\";", coop);
            Assert.Contains("public const string RpcTeleportTargetsDeliver = \"DdTeleportTargetsDeliver\";", coop);
            Assert.Contains("public const string RpcTeleportTargetsResult = \"DdTeleportTargetsResult\";", coop);
            Assert.Equal(1, CountOf(coop, "Register<ZPackage>(RpcTeleportTargetsRequest, RPC_TeleportTargetsRequest)"));
            Assert.Equal(1, CountOf(coop, "Register<ZPackage>(RpcTeleportTargetsDeliver, RPC_TeleportTargetsDeliver)"));
            Assert.Equal(1, CountOf(coop, "Register<ZPackage>(RpcTeleportTargetsResult, RPC_TeleportTargetsResult)"));
            // 薄壳转发（宿主逻辑收口 SkillTeleportRuntime，CoopSyncManager 不再膨胀）
            Assert.Contains("SkillTeleportRuntime.OnRpcRequest(sender, package);", coop);
            Assert.Contains("SkillTeleportRuntime.OnRpcDeliver(sender, package);", coop);
            Assert.Contains("SkillTeleportRuntime.OnRpcResult(sender, package);", coop);
            // 施法者身份还原口公开给服务器侧请求入口（不信载荷自称——载荷根本没有 caster 字段）
            Assert.Contains("public static Player FindPlayerByPeer(long peerId)", coop);
        }

        [Fact]
        public void SourceLock_TeleportDeliverOnlyAcceptsServerSender_BeforeAnyExecution()
        {
            // 安全铁律（R1）：目标端收包只认服务器 peer，且鉴权必须早于任何执行调用——漏掉 = 整片白做
            string rt = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillTeleportRuntime.cs"));
            string deliver = SliceMethod(rt, "public static void OnRpcDeliver(");
            Assert.Contains("ZNetPeer serverPeer = ZNet.instance.GetServerPeer();", deliver);
            Assert.Contains("if (serverPeer == null || sender != serverPeer.m_uid) return;", deliver);
            int authAt = deliver.IndexOf("sender != serverPeer.m_uid", StringComparison.Ordinal);
            Assert.True(authAt > 0, "OnRpcDeliver 缺失发送者鉴权（sender != serverPeer.m_uid）");
            int playerExecAt = deliver.IndexOf("ApplyTeleportToLocalPlayer", StringComparison.Ordinal);
            int creatureExecAt = deliver.IndexOf("ApplyTeleportToLocalCreature", StringComparison.Ordinal);
            Assert.True(playerExecAt > authAt, "发送者鉴权必须排在玩家执行之前");
            Assert.True(creatureExecAt > authAt, "发送者鉴权必须排在生物执行之前");
            // 回执同样只认服务器（伪造回执只会刷屏误导）
            string result = SliceMethod(rt, "public static void OnRpcResult(");
            Assert.Contains("if (serverPeer == null || sender != serverPeer.m_uid) return;", result);
        }

        [Fact]
        public void SourceLock_TeleportHostBranchNeverEarlyReturns_AndSoloIsZeroPacket()
        {
            // R2 反向断言：房主 = 施法者时不得照抄 RPC_DashAudit 的 !IsServer() 早退（房主拉队友必须生效）；
            // 单机零包守卫（GetPeerConnections <= 0 走本地权威）必须存在
            string rt = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillTeleportRuntime.cs"));
            string execute = SliceMethod(rt, "public static int ExecuteTeleportTargets(");
            Assert.DoesNotContain("if (ZNet.instance.IsServer()) return;", execute);
            string authority = SliceMethod(rt, "private static bool IsLocalAuthority()");
            Assert.Contains("if (ZNet.instance.GetPeerConnections() <= 0) return true;", authority);
            // 上行单播：serverPeerId == 0 早退必须先于发送（0L = Everybody 会本地自派发 + 全员广播）
            string sendReq = SliceMethod(rt, "private static bool SendRequest(");
            Assert.Contains("if (serverPeerId == 0L) return false;", sendReq);
            int guardAt = sendReq.IndexOf("serverPeerId == 0L", StringComparison.Ordinal);
            int sendAt = sendReq.IndexOf("InvokeRoutedRPC(serverPeerId, CoopSyncManager.RpcTeleportTargetsRequest, pkg)", StringComparison.Ordinal);
            Assert.True(sendAt > guardAt, "serverPeerId == 0L 早退必须排在发送之前");
            // 全文件零广播退化（单播只有 serverPeerId / peer / owner 三种 0L 早退收口）
            Assert.DoesNotContain("InvokeRoutedRPC(0L", rt);
            string coop = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CoopSyncManager.cs"));
            Assert.DoesNotContain("InvokeRoutedRPC(0L", coop);
        }

        [Fact]
        public void SourceLock_TeleportServerEvaluatesByAuthoritativePlan_AndRoutesByOwner()
        {
            string rt = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillTeleportRuntime.cs"));
            // 服务器校验：权威定义 + 纯判定（上限只由服务器定义算）；
            // M8-14 升级：四硬判定后追加敌/友分档距离（EvaluateGoverned 内仍调 Evaluate 单源）
            Assert.Contains("SkillPrimitiveRunner.TryGetPlan(skillId, out plan)", rt);
            Assert.Contains("SkillTeleportRules.EvaluateGoverned(", rt);
            Assert.Contains("Character.InInterior(casterServerPos)", rt);
            Assert.Contains("Character.InInterior(dest)", rt);
            // P2-1（flash 闸门）：距离/跨域判定必须用服务器真值（caster.transform.position），
            // 不得用载荷自报 from——reported 表达式里出现 from. 就是「自报可伪造」的旧实现
            string serverFanout = SliceMethod(rt, "private static SkillTeleportResult ServerEvaluateAndFanout(");
            Assert.Contains("Vector3 casterServerPos = caster.transform.position;", serverFanout);
            Assert.Contains("dest.x - casterServerPos.x", serverFanout);
            Assert.DoesNotContain("dest.x - from.x", serverFanout);
            Assert.DoesNotContain("InInterior(from)", serverFanout);
            // 玩家目标：原版 TeleportTo(distant:true)（跨区加载/落地吸附全走原版）
            Assert.Contains("p.TeleportTo(dest, p.transform.rotation, true)", rt);
            // 生物目标：ZDO owner 路由（RouteEnemyTaunt 同款）；本机持有 ⇒ 本地执行，不发包
            Assert.Contains("nv.GetZDO().GetOwner()", rt);
            // 拒绝有日志 + 回执人话
            Assert.Contains("传送请求被服务器拒绝", rt);
            Assert.Contains("SkillCastFailure.ServerRejected", rt);
        }

        [Fact]
        public void SourceLock_TeleportReusesExistingDisplacementSingleSources()
        {
            string rt = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillTeleportRuntime.cs"));
            string trav = File.ReadAllText(Path.Combine(RepoRoot(), "src", "TraversalRuntime.cs"));
            // flash 闸门 P1-1：施法侧落点走 Core 纯函数 ResolveCastSidePlan（不再走 08 自身位移路径），
            // 探索 / 扫掠仍复用 08 单源，不写第二份
            Assert.Contains("SkillTeleportRules.ResolveCastSidePlan(", rt);
            Assert.Contains("static Vector3 ResolveTeleportDestination(", trav);
            Assert.Contains("TraversalRuntime.TryIsAreaExplored(dest", rt);
            Assert.Contains("SkillDisplacementRules.ShouldRejectUnexplored(true, known, explored)", rt);
            Assert.Contains("TraversalRuntime.ResolveSafeGroundedDestination(", rt);
            // D8 探索不进载荷：载荷文件里不允许出现 explored 自述字段（锁 PascalCase 字段名，注释文案不算）
            string payload = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillTeleportTargetsPayload.cs"));
            Assert.DoesNotContain("Explored", payload);
            // skillId 归一化复用同一口（不写第二份）
            Assert.Contains("SkillCastVisualPayload.NormalizeSkillId(skillId)", payload);
            // 目标端定义缺失去重：Add 必须先于日志（仿 RPC_SkillCastVisualEx）
            int addAt = rt.IndexOf("s_missingTeleportDefs.Add(data.SkillId)", StringComparison.Ordinal);
            Assert.True(addAt > 0, "目标端定义缺失必须走 s_missingTeleportDefs.Add 去重");
            int logAt = rt.IndexOf("定义不在本机", StringComparison.Ordinal);
            Assert.True(logAt > addAt, "去重 Add 必须先于日志输出");
        }

        [Fact]
        public void SourceLock_TeleportCastSideFixesFromFlashGate()
        {
            // flash 闸门 P1-1/P2-2/P2-3 修复的源码锁（漏检根因 = 宿主几何离线不可测，这里钉住行为）
            string rt = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillTeleportRuntime.cs"));
            string execute = SliceMethod(rt, "public static int ExecuteTeleportTargets(");
            // P1-1：错误的全局「已经在原地」早退已删（不得再弹 AlreadyThere 错人话）；
            // 原地判定改为逐目标（|dest - 目标位置| < 0.3m ⇒ 跳过）；扫掠只在 aim/marked 模式
            Assert.DoesNotContain("SkillCastFailure.AlreadyThere", execute);
            Assert.Contains("toDest < SkillDisplacementRules.MinTravelDistanceMeters", execute);
            Assert.Contains("if (sidePlan.RequireCasterSweep)", execute);
            // P1-1-3：标记点回退不再静默（人话单源 MarkedPointFallbackNotice）
            Assert.Contains("SkillDisplacementRules.MarkedPointFallbackNotice", execute);
            // P2-3：同一次施放去重入口
            Assert.Contains("TryMarkCastTeleported(ctx)", execute);
            // P2-2：目标端复检的「区块未就绪」分支——玩家放行（原版 TeleportTo 自己等），生物仍拒
            string recheck = SliceMethod(rt, "private static bool LocalRecheckPasses(");
            Assert.Contains("!ZNetScene.instance.IsAreaReady(dest)", recheck);
            Assert.Contains("if (target is Player)", recheck);
            // P2-3：在途传送（IsTeleporting）不得兜底直移（否则原版 UpdateTeleport 会弹回上次目标位）
            string applyPlayer = SliceMethod(rt, "private static void ApplyTeleportToLocalPlayer(");
            int teleportingAt = applyPlayer.IndexOf("p.IsTeleporting()", StringComparison.Ordinal);
            Assert.True(teleportingAt > 0, "ApplyTeleportToLocalPlayer 兜底缺失 IsTeleporting 门");
            int fallbackMoveAt = applyPlayer.IndexOf("SkillDashSweep.MoveCharacterSafely(p, dest)", StringComparison.Ordinal);
            Assert.True(fallbackMoveAt > teleportingAt, "IsTeleporting 门必须排在兜底直移之前");
        }

        [Fact]
        public void SourceLock_TeleportExecutorCaseIsWired()
        {
            // 防「schema 有、执行没接」的同类断环：执行器 switch 必须有 TeleportTargets 分支
            string exec = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillPayloadExecutor.cs"));
            Assert.Contains("case SkillPayloadKind.TeleportTargets:", exec);
            Assert.Contains("SkillTeleportRuntime.ExecuteTeleportTargets(ctx, p, eff)", exec);
            // P2 波 · 片 1a：条件过滤后传下去的必然是子列表 eff（本锁同步新形制）；
            // 传原 targets 的旧写法已由 SkillPayloadConditionRulesTests.Lock_ExecuteSignaturesUntouched 反向锁死。
        }

        // ============================================================================================
        // 13e（G43 队友技况状态位）源码锁：注册/发送/接收/落表四处 + 单真源 + 自收守卫 + 接线 + 零 cfg + 3D 标签新口径
        // ============================================================================================

        [Fact]
        public void SourceLock_StateBitRegisteredSentReceivedAndApplied()
        {
            // S1：常量 + 注册一次 + 薄壳一次 + 发包一次 + 落表两入口，四处都在（写了没人调 = 断环根因）
            string coop = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CoopSyncManager.cs"));
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillStateBitRuntime.cs"));
            Assert.Contains("public const string RpcSkillStateBit = \"DdSkillStateBit\";", coop);
            Assert.Equal(1, CountOf(coop, "Register<ZPackage>(RpcSkillStateBit, RPC_SkillStateBit)"));
            Assert.Equal(1, CountOf(coop, "SkillStateBitRuntime.OnRpc(sender, package);"));
            Assert.Equal(1, CountOf(runtime, "InvokeRoutedRPC(ZRoutedRpc.Everybody, CoopSyncManager.RpcSkillStateBit, pkg)"));
            Assert.Equal(1, CountOf(runtime, "public static void OnRpc("));
            Assert.Contains("s_table.ApplyChannel(", runtime);
            Assert.Contains("s_table.ApplyCharge(", runtime);
            Assert.Contains("s_table.RemoveChannel(", runtime);
        }

        [Fact]
        public void SourceLock_StateBitSingleTruthNoRecompute()
        {
            // S2：状态位链路内禁止第二份引导判定 / 层数自算 / 形态判定——发送侧只从真源读，接收侧只落表。
            // 引导只读 SkillProjectiles.TryGetChannelState；充能只读 SkillCastStateRuntime.PeekCharges；
            // 开关态本片不实装（dd_vis_morph ZDO 真源），不出现 ComputeLocalMorphMode。
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillStateBitRuntime.cs"));
            Assert.Contains("SkillProjectiles.TryGetChannelState(", runtime);
            Assert.Contains("SkillCastStateRuntime.PeekCharges(", runtime);
            Assert.DoesNotContain("SkillChannelState.", runtime);
            Assert.DoesNotContain("ComputeLocalMorphMode", runtime);
            Assert.DoesNotContain("State ==", runtime);
            // 自算层数：禁止对 Remaining 做加减一 / 自增自减（层数只能 PeekCharges 读，扣减只在本链路之外的真源）
            Assert.DoesNotContain("Remaining - 1", runtime);
            Assert.DoesNotContain("Remaining + 1", runtime);
            Assert.DoesNotContain("Remaining--", runtime);
            Assert.DoesNotContain("Remaining++", runtime);
        }

        [Fact]
        public void SourceLock_StateBitToggleEmitEnabledAndGuardSingleSource()
        {
            // **G45 / G27-C1 已落地**：t 型开关位从「留位不发」改为真发（ToggleEmitEnabled 翻 true），
            // 通道/DdSkillStateBit 名/ddcaststate1 七段格式全部零变更；接收侧同步从「暂丢弃」改为落表。
            // 闸门 P2-2 仍然有效：守卫必须真消费常量（翻 false 即静默停发，不得硬写 return）；消费点恰 1 处钉死。
            string limits = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillStateBitRules.cs"));
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillStateBitRuntime.cs"));
            Assert.Contains("public const bool ToggleEmitEnabled = true;", limits);
            Assert.Equal(1, CountOf(runtime, "SkillStateBitLimits.ToggleEmitEnabled"));
            Assert.Contains("if (type == SkillStateBitType.Toggle && !SkillStateBitLimits.ToggleEmitEnabled) return false;", runtime);
        }

        [Fact]
        public void SourceLock_StateBitSelfGuardBeforeApply()
        {
            // S3：Everybody 广播会本地自派发——OnRpc 内「caster == Player.m_localPlayer → return」必须先于 Apply，
            // 否则自己的状态位会落进远端表（本地玩家头顶出标签）。
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillStateBitRuntime.cs"));
            string onRpc = SliceMethod(runtime, "public static void OnRpc(");
            int guardAt = onRpc.IndexOf("caster == Player.m_localPlayer", StringComparison.Ordinal);
            Assert.True(guardAt > 0, "OnRpc 缺失自收守卫（caster == Player.m_localPlayer）");
            int applyChannelAt = onRpc.IndexOf("s_table.ApplyChannel(", StringComparison.Ordinal);
            int applyChargeAt = onRpc.IndexOf("s_table.ApplyCharge(", StringComparison.Ordinal);
            Assert.True(applyChannelAt > guardAt, "自收守卫必须排在 ApplyChannel 之前");
            Assert.True(applyChargeAt > guardAt, "自收守卫必须排在 ApplyCharge 之前");
        }

        [Fact]
        public void SourceLock_StateBitTickAndResetWiredInCoopSyncManager()
        {
            // S4：Tick 恰 1 处且位于 0.25s 拍子闸门之后（与 SkillRegistrySyncRuntime.Tick 同拍）；
            // ResetOnExitWorld 恰 1 处（出世界整清远端表/发送态/标签）。
            string coop = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CoopSyncManager.cs"));
            string tickBody = SliceMethod(coop, "public static void TickVisualMirror(");
            Assert.Equal(1, CountOf(tickBody, "SkillStateBitRuntime.Tick("));
            int gateAt = tickBody.IndexOf("s_nextVisualSyncAt = Time.time + 0.25f;", StringComparison.Ordinal);
            int tickAt = tickBody.IndexOf("SkillStateBitRuntime.Tick(", StringComparison.Ordinal);
            Assert.True(gateAt > 0, "TickVisualMirror 缺失 0.25s 拍子闸门");
            Assert.True(tickAt > gateAt, "SkillStateBitRuntime.Tick 必须位于 0.25s 闸门之后");

            int resetStart = coop.IndexOf("public static void ResetOnExitWorld()", StringComparison.Ordinal);
            int ensureStart = coop.IndexOf("public static void EnsureStatusEffects()", StringComparison.Ordinal);
            Assert.True(resetStart > 0 && ensureStart > resetStart, "ResetOnExitWorld/EnsureStatusEffects 方法边界未找到");
            string resetBody = coop.Substring(resetStart, ensureStart - resetStart);
            Assert.Equal(1, CountOf(resetBody, "SkillStateBitRuntime.ResetOnExitWorld();"));
        }

        [Fact]
        public void SourceLock_StateBitZeroNewConfigKeys()
        {
            // S5：本片零新 cfg 键（cfg 键身份变更 = 换包边界，0.99.1 先例；显示面跟随世界可见性，无独立开关）
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillStateBitRuntime.cs"));
            string view = File.ReadAllText(Path.Combine(RepoRoot(), "src", "TeammateStateLabelView.cs"));
            Assert.DoesNotContain("Config.Bind(", runtime);
            Assert.DoesNotContain("Config.Bind(", view);
        }

        [Fact]
        public void SourceLock_StateBitHeadLabelNewDisplayContract()
        {
            // S6（尘 2026-11-30 拍板新口径）：显示面 = 头顶 3D 标签，不是 HUD 小队面板。
            // 友军过滤复用 CoopRules.AreFriendly（禁第二套判定）；标签上限消费 SkillStateBitLimits.MaxRemotePlayersRendered；
            // 复用 DdRingBillboard 面向相机；不建 canvas、不碰 DouluoHud（不做左下角面板）。
            string view = File.ReadAllText(Path.Combine(RepoRoot(), "src", "TeammateStateLabelView.cs"));
            Assert.Contains("CoopRules.AreFriendly(", view);
            Assert.Contains("SkillStateBitLimits.MaxRemotePlayersRendered", view);
            Assert.Contains("DdRingBillboard", view);
            Assert.Contains("IsDead()", view);          // 死亡隐藏
            Assert.Contains("GetInstanceID()", view);   // 玩家键 = instance id
            Assert.Contains("Destroy(", view);          // 退服/换区/TTL 到期 → 销毁标签
            Assert.DoesNotContain("Canvas", view);
            Assert.DoesNotContain("DouluoHud", view);
        }

        [Fact]
        public void SourceLock_StateBitChannelAccessorsArePureReadOnlyAdditions()
        {
            // G43 采集契约：DdChannelBase 只加只读访问器（ChannelSkillId/ChannelOrder/ChannelMaxDuration），
            // SkillProjectiles 只加 TryGetChannelState 薄壳——均不得改动任何施放/引导判定逻辑。
            string sp = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillProjectiles.cs"));
            Assert.Contains("public string ChannelSkillId", sp);
            Assert.Contains("public int ChannelOrder", sp);
            Assert.Contains("public virtual float ChannelMaxDuration", sp);
            Assert.Equal(1, CountOf(sp, "public static bool TryGetChannelState("));
            Assert.Contains("return !string.IsNullOrEmpty(skillId) && maxDuration > 0f && !float.IsNaN(maxDuration);", sp);
        }

        [Fact]
        public void SourceLock_StateBitClearSentinelAppliedBeforeDeathCheck()
        {
            // 闸门 O1：结束哨兵（value=-1）永远允许清表——死亡打断时发送端仍会发结束包，
            // 若死亡硬判排在清表之前，结束包被丢 → 条目最长残留 5s → 死亡后 5s 内复活闪假标签。
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillStateBitRuntime.cs"));
            string onRpc = SliceMethod(runtime, "public static void OnRpc(");
            int clearAt = onRpc.IndexOf("IsClear(value)", StringComparison.Ordinal);
            Assert.True(clearAt > 0, "OnRpc 缺失结束哨兵清表分支");
            int deadAt = onRpc.IndexOf("caster.IsDead()", StringComparison.Ordinal);
            Assert.True(deadAt > clearAt, "结束哨兵清表分支必须排在死亡硬判之前");
        }

        [Fact]
        public void SourceLock_StateBitChargeHeartbeatMergedIntoChangeEdge()
        {
            // 闸门 P2-1：充能发送必须走 ChargeOrdersToSend 合并候选（变化沿 + 心跳合并），
            // 不得保留「变化沿只发 changed / 心跳只在无变化时发」的分叉写法——那会让高频变化技把全局心跳
            // 计时无限推迟，另一条已消耗技在远端 TTL 过期后凭空消失。
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillStateBitRuntime.cs"));
            Assert.Contains("SkillStateBitRules.ChargeOrdersToSend(", runtime);
            string limits = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillStateBitRules.cs"));
            Assert.Contains("public static List<int> ChargeOrdersToSend(", limits);
        }

        /// <summary>
        /// 13b2-r2（闸门 O2）：截取从签名到方法收尾之间的源码，做局部 SourceLock。
        /// 全文 Contains 会撞同名守卫（本文件有多个 GetPeerConnections / IsServer 早退），锁不住具体位置。
        /// </summary>
        private static string SliceMethod(string text, string signature)
        {
            int start = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到方法签名：" + signature);
            int end = text.IndexOf("\n        }", start, StringComparison.Ordinal);
            Assert.True(end > start, "找不到方法收尾：" + signature);
            return text.Substring(start, end - start);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }
    }
}
