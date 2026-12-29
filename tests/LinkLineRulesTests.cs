using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B 波 · B3：**生命链接绿色连线视觉（DdLinkLine）**的离线回归。
    ///
    /// 本类守四件事：
    ///   ① **口径本身**（<see cref="LinkLineRules"/>，纯 Core、离线真跑）：米宽带、alpha 拍板上限、端点高度、
    ///      条数上限、呼吸曲线、颜色字面量 ↔ 分量常量同源、以及两点几何；
    ///   ② **生命期判据唯一实现**（<see cref="LinkLineRules.ShouldKeepLine"/>）：到期 / 施法者死亡 / 队友死亡 /
    ///      开 PvP / 出半径五条断线条件的真值表，且半径边界双向分歧（禁止实现里写死一个半径）；
    ///   ③ **接线事实**（源码锁）：两处 <c>LinkLineVfx.Link(</c>（施法端循环 / 受术端注册）、退世界
    ///      <c>ClearAll</c> 恰好一处、<c>Tick</c> 挂在总开关早退之前、唯一 GameObject 创建点、零 CreatePrimitive；
    ///   ④ **零网络与单源**（源码锁）：新文件不出现任何 RPC/ZDO/ZNetScene/Physics，也不持有第二份链接状态——
    ///      受术端每帧回查 <c>AllyDamageShareRuntime</c> 既有账本，视觉层不碰分摊数学、不读魂状态。
    ///
    /// **诚实声明**：本工程测试只引 Core（<c>tests/DouluoDalu.Tests.csproj</c> 仅 ProjectReference Core），
    /// Unity 侧的 Transform 摆位 / 材质呼吸 / 实际观感无法离线断言。端内观感（绿线粗细、是否挡视线、跟随是否抖）
    /// 由端内目检 + 尘目检签字兜底；本文件锁的是**口径、结构、单源与接线**。
    /// </summary>
    public sealed class LinkLineRulesTests
    {
        // ============================================================================================
        // ① 口径（纯规则真跑）
        // ============================================================================================

        [Fact]
        public void Width_StaysInThePinnedBand_AndIsNotTheLineStreakWidth()
        {
            Assert.Equal(0.06f, LinkLineRules.WidthMeters, 6);
            Assert.Equal(0.04f, LinkLineRules.WidthMinMeters, 6);
            Assert.Equal(0.12f, LinkLineRules.WidthMaxMeters, 6);

            Assert.True(LinkLineRules.IsWidthInBand(LinkLineRules.WidthMeters));
            Assert.True(LinkLineRules.IsWidthInBand(LinkLineRules.WidthMinMeters));
            Assert.True(LinkLineRules.IsWidthInBand(LinkLineRules.WidthMaxMeters));

            // 强制分歧：一次性线光带的 0.18m 是本片明确不采用的宽度（常驻线会糊成绿幕）⇒ 必须判带外
            Assert.False(LinkLineRules.IsWidthInBand(LineStreakFxRules.WidthMeters));
            Assert.False(LinkLineRules.IsWidthInBand(LinkLineRules.WidthMinMeters - 0.001f));
            Assert.False(LinkLineRules.IsWidthInBand(LinkLineRules.WidthMaxMeters + 0.001f));
            Assert.False(LinkLineRules.IsWidthInBand(float.NaN));
            Assert.False(LinkLineRules.IsWidthInBand(0f));
            Assert.False(LinkLineRules.IsWidthInBand(-0.06f));
        }

        [Fact]
        public void Alpha_ObeysThePinnedCap_AndBreathesWithoutEverExceedingIt()
        {
            // 尘 2026-12-05 口径：alpha ≤ 0.35。起手值 ≤ 峰值，峰值就是上限本身。
            Assert.True(LinkLineRules.AlphaStart <= LinkLineRules.AlphaMax);
            Assert.True(LinkLineRules.AlphaMax <= 0.35f);
            Assert.Equal(0.35f, LinkLineRules.AlphaMax, 6);

            float period = LinkLineRules.PulsePeriodSeconds;
            Assert.Equal(LinkLineRules.AlphaMax, LinkLineRules.AlphaAt(period * 0.25f), 5);
            Assert.Equal(LinkLineRules.AlphaStart, LinkLineRules.AlphaAt(period * 0.75f), 5);

            // 扫一个完整周期的 4 倍（含周期回绕）：任何时刻都必须在带内
            for (int i = 0; i <= 400; i++)
            {
                float elapsed = i * 0.01f;
                float alpha = LinkLineRules.AlphaAt(elapsed);
                Assert.True(LinkLineRules.IsAlphaInBand(alpha), "alpha 越界 @t=" + elapsed + " ⇒ " + alpha);
                Assert.True(alpha >= LinkLineRules.AlphaStart, "alpha 低于起手值 @t=" + elapsed + " ⇒ " + alpha);
            }

            // 非法输入回起手值（绝不把 NaN 写进材质）
            Assert.Equal(LinkLineRules.AlphaStart, LinkLineRules.AlphaAt(float.NaN));
            Assert.Equal(LinkLineRules.AlphaStart, LinkLineRules.AlphaAt(float.PositiveInfinity));
            Assert.Equal(LinkLineRules.AlphaStart, LinkLineRules.AlphaAt(float.NegativeInfinity));
        }

        [Fact]
        public void WidthPulse_IsSinusoidalWithinAmplitude_AndPeriodic()
        {
            float period = LinkLineRules.PulsePeriodSeconds;
            Assert.Equal(1.6f, period, 6);
            Assert.Equal(0.15f, LinkLineRules.PulseWidthAmplitude, 6);

            Assert.Equal(1f, LinkLineRules.WidthScaleAt(0f), 5);
            Assert.Equal(1f + LinkLineRules.PulseWidthAmplitude, LinkLineRules.WidthScaleAt(period * 0.25f), 5);
            Assert.Equal(1f, LinkLineRules.WidthScaleAt(period * 0.5f), 5);
            Assert.Equal(1f, LinkLineRules.WidthScaleAt(period), 5);          // 周期回绕
            Assert.Equal(LinkLineRules.WidthScaleAt(0.3f), LinkLineRules.WidthScaleAt(0.3f + period * 7f), 4);

            for (int i = 0; i <= 400; i++)
            {
                float scale = LinkLineRules.WidthScaleAt(i * 0.01f);
                Assert.InRange(scale, 1f - LinkLineRules.PulseWidthAmplitude - 1e-4f, 1f + LinkLineRules.PulseWidthAmplitude + 1e-4f);
            }

            Assert.Equal(1f, LinkLineRules.WidthScaleAt(float.NaN));
            Assert.Equal(1f, LinkLineRules.WidthScaleAt(float.PositiveInfinity));
        }

        [Fact]
        public void MaxLines_And_EndpointHeight_AreHumanScale()
        {
            Assert.Equal(8, LinkLineRules.MaxLines);
            Assert.True(LinkLineRules.MaxLines > 0);
            Assert.True(LinkLineRules.MaxLines <= 16);   // 再多就不是「看得清」而是「绿幕」

            // 端点高度 = 胸口高度：必须 > 0，且绝不能是世界半径量级（写成 15 就跑到天上去了）
            Assert.True(LinkLineRules.EndpointHeightMeters > 0f);
            Assert.InRange(LinkLineRules.EndpointHeightMeters, 0.5f, 2f);
        }

        [Fact]
        public void MeshScale_DelegatesToTheSingleRibbonFullWidthConstant()
        {
            // 网格横向全宽只有一个单源常量（LineStreakFxRules.RibbonMeshFullWidth = ±0.45 = 0.9）
            float scale = LinkLineRules.MeshScaleFor(LinkLineRules.WidthMeters);
            Assert.Equal(LinkLineRules.WidthMeters, scale * LineStreakFxRules.RibbonMeshFullWidth, 6);
            Assert.Equal(0.9f, LineStreakFxRules.RibbonMeshFullWidth, 6);

            // 强制分歧：宽度加倍 ⇒ localScale 必须加倍（禁止实现里写死一个比例）
            Assert.Equal(scale * 2f, LinkLineRules.MeshScaleFor(LinkLineRules.WidthMeters * 2f), 6);

            Assert.Equal(0f, LinkLineRules.MeshScaleFor(0f));
            Assert.Equal(0f, LinkLineRules.MeshScaleFor(-1f));
            Assert.Equal(0f, LinkLineRules.MeshScaleFor(float.NaN));

            // 源码锁：LinkLineRules 里不许再抄一份网格全宽常量（改网格几何必须连带单源）
            string rules = Code("src", "Core", "LinkLineRules.cs");
            Assert.DoesNotContain("RibbonMeshFullWidth =", rules);
            Assert.Contains("LineStreakFxRules.MeshScaleFor", rules);
        }

        [Fact]
        public void ColorLiteral_AndComponentConstants_AreTheSameSource()
        {
            Assert.Equal("#4DFF8A", LinkLineRules.ColorHex);
            Assert.True(LinkLineRules.TryParseHexColor(LinkLineRules.ColorHex,
                out float r, out float g, out float b));
            Assert.Equal(LinkLineRules.ColorR, r, 6);
            Assert.Equal(LinkLineRules.ColorG, g, 6);
            Assert.Equal(LinkLineRules.ColorB, b, 6);
            Assert.Equal(0x4D / 255f, LinkLineRules.ColorR);
            Assert.Equal(0xFF / 255f, LinkLineRules.ColorG);
            Assert.Equal(0x8A / 255f, LinkLineRules.ColorB);
            // 绿色为主通道（读起来才像「生命」链接，而不是共享的黄色铃铛）
            Assert.True(LinkLineRules.ColorG > LinkLineRules.ColorR);
            Assert.True(LinkLineRules.ColorG > LinkLineRules.ColorB);

            // 省 # 也认；长度不对/非法十六进制一律 false（不抛异常）
            Assert.True(LinkLineRules.TryParseHexColor("4DFF8A", out _, out _, out _));
            Assert.False(LinkLineRules.TryParseHexColor("4DFF8", out _, out _, out _));
            Assert.False(LinkLineRules.TryParseHexColor("#4DFF8AA", out _, out _, out _));
            Assert.False(LinkLineRules.TryParseHexColor("#GGGGGG", out _, out _, out _));
            Assert.False(LinkLineRules.TryParseHexColor(null, out _, out _, out _));
            Assert.False(LinkLineRules.TryParseHexColor("", out _, out _, out _));
            Assert.False(LinkLineRules.TryParseHexColor("   ", out _, out _, out _));
        }

        [Fact]
        public void Segment_ComputesMidPointDirectionAndLength_AndRejectsDegenerateInput()
        {
            DdVec3 a = new DdVec3(0f, 1f, 0f);
            DdVec3 b = new DdVec3(0f, 1f, 10f);

            Assert.True(LinkLineRules.TrySegment(a, b, out DdVec3 mid, out DdVec3 dir, out float length));
            Assert.Equal(10f, length, 4);
            Assert.Equal(5f, mid.Z, 4);
            Assert.Equal(1f, mid.Y, 4);
            Assert.Equal(0f, mid.X, 4);
            Assert.Equal(1f, dir.Z, 4);
            Assert.Equal(0f, dir.X, 5);

            // 反向两端 ⇒ 长度不变、方向取反（LookRotation 靠它，写反了线会拉在身后）
            Assert.True(LinkLineRules.TrySegment(b, a, out _, out DdVec3 back, out float backLength));
            Assert.Equal(10f, backLength, 4);
            Assert.Equal(-1f, back.Z, 4);

            // 两点重合（< 0.05m）：方向无意义 ⇒ 必须 false（宿主据此摘线，不许拿去 LookRotation）
            Assert.False(LinkLineRules.TrySegment(a, new DdVec3(0f, 1f, 0.01f), out _, out _, out _));
            Assert.False(LinkLineRules.TrySegment(a, a, out _, out _, out _));
            // 刚过容差必须放行（边界双向）
            Assert.True(LinkLineRules.TrySegment(a, new DdVec3(0f, 1f, 0.06f), out _, out _, out _));

            Assert.False(LinkLineRules.TrySegment(new DdVec3(float.NaN, 0f, 0f), b, out _, out _, out _));
            Assert.False(LinkLineRules.TrySegment(a, new DdVec3(0f, float.PositiveInfinity, 0f), out _, out _, out _));
        }

        // ============================================================================================
        // ② 生命期判据（到期 / 死亡 / PvP / 出半径 唯一实现）
        // ============================================================================================

        private static bool Keep(
            bool protectorPvp = false,
            bool protectorDead = false,
            bool allyPvp = false,
            bool allyDead = false,
            float distance = 5f,
            float radius = 15f,
            float now = 100f,
            float expireAt = 110f)
        {
            return LinkLineRules.ShouldKeepLine(
                protectorPvp, protectorDead, allyPvp, allyDead, distance, radius, now, expireAt);
        }

        [Fact]
        public void ShouldKeepLine_KeepsOnlyAliveInRangeFriendlyUnexpired()
        {
            Assert.True(Keep());                                   // 基线：活着、非 PvP、5m / 15m、未到期
            Assert.False(Keep(expireAt: 100f));                    // 到期帧（now == expireAt 即断）
            Assert.False(Keep(now: 110.0001f));                    // 过期
            Assert.False(Keep(protectorDead: true));               // 施法者死亡（T3）
            Assert.False(Keep(allyDead: true));                    // 队友死亡（T3）
            Assert.False(Keep(protectorPvp: true));                // 施法者开 PvP（T3）
            Assert.False(Keep(allyPvp: true));                     // 队友开 PvP（T3）
            Assert.False(Keep(distance: 15.01f));                  // 出半径（T3）
        }

        [Fact]
        public void ShouldKeepLine_RadiusBoundaryIsTwoWay_AndUsesThePassedRadius()
        {
            // 边界双向：正好等于半径仍算「在范围内」（与 AllyDamageShareRules.IsEligibleAlly 的 <= 同口径）
            Assert.True(Keep(distance: 15f, radius: 15f));
            Assert.False(Keep(distance: 15.0001f, radius: 15f));

            // 强制分歧：同一距离换半径必须换结论（禁止实现里写死 15m 默认半径）
            Assert.False(Keep(distance: 12f, radius: 10f));
            Assert.True(Keep(distance: 12f, radius: 12f));
            Assert.True(Keep(distance: 12f, radius: 14f));         // 库内 W12_A06 就是 14m

            // 半径非法（NaN / 0 / 负）时 IsEligibleAlly 落默认 15m —— 与分摊结算完全同口径
            Assert.True(Keep(distance: 14f, radius: 0f));
            Assert.False(Keep(distance: 16f, radius: 0f));
            Assert.False(Keep(distance: float.NaN));
        }

        [Fact]
        public void ShouldKeepLine_RejectsNonFiniteTimestamps()
        {
            // 时钟/账本值坏掉时宁可摘线，也绝不画出「永远不消失」的线
            Assert.False(Keep(now: float.NaN));
            Assert.False(Keep(expireAt: float.NaN));
            Assert.False(Keep(now: float.PositiveInfinity));
            Assert.False(Keep(expireAt: float.PositiveInfinity));
        }

        [Fact]
        public void ShouldKeepLine_DelegatesToTheSameEligibilityPredicateAsTheDamageShare()
        {
            // 单源：本判据不得自带第二套「距离/存活/PvP」逻辑 —— 与分摊结算逐格同值
            for (int i = 0; i < 200; i++)
            {
                float distance = i * 0.2f;
                bool expectedAllyEligible = AllyDamageShareRules.IsEligibleAlly(false, false, false, distance, 15f);
                Assert.Equal(expectedAllyEligible, Keep(distance: distance));
            }

            // 源码锁：LinkLineVfx 里只能经 ShouldKeepLine 判活，禁止直接调 IsEligibleAlly 另写一遍
            string vfx = Code("src", "LinkLineVfx.cs");
            Assert.Equal(1, CountOf(vfx, "LinkLineRules.ShouldKeepLine("));
            Assert.Equal(0, CountOf(vfx, "AllyDamageShareRules.IsEligibleAlly("));
            Assert.Equal(0, CountOf(vfx, "AllyDamageShareRules.SplitIncomingDamage("));
            Assert.Equal(0, CountOf(vfx, "ShareRatio"));
        }

        // ============================================================================================
        // ③ 接线事实（源码锁）
        // ============================================================================================

        [Fact]
        public void Wiring_CasterLoopAttachesExactlyOneLinePerRegisteredAlly()
        {
            string runtime = Code("src", "AllyDamageShareRuntime.cs");
            Assert.Equal(2, CountOf(runtime, "LinkLineVfx.Link("));

            string cast = SourceLockKit.ExtractMethodBody(
                runtime, "private static bool ExecuteShareOrDegrade(SkillExecutionContext ctx, float ratio, float radius, float duration)");

            // 链接只在「真的发出了注册 RPC」的那条分支里画：RPC 在前，连线紧随其后
            int send = cast.IndexOf("CoopSyncManager.SendRegisterDamageShare(", StringComparison.Ordinal);
            int link = cast.IndexOf("LinkLineVfx.Link(caster, ally", StringComparison.Ordinal);
            Assert.True(send > 0, "施法端必须仍在循环里发注册 RPC");
            Assert.True(link > send, "连线必须挂在注册 RPC 之后（同一份时长/半径）");

            // 且连线必须在「遍历队友」的那个循环体内（不是循环外画一条）
            string loop = SourceLockKit.ExtractBracedBlockAfter(
                cast, "for (int i = 0; i < eligibleAllies.Count; i++)", "队友遍历循环");
            Assert.Contains("LinkLineVfx.Link(caster, ally", loop);
            Assert.Contains("CoopSyncManager.SendRegisterDamageShare(", loop);

            // 单人降级分支绝不画线（T4：单人只有环 + 盾，与今天一致）
            string selfGuard = SourceLockKit.ExtractBracedBlockAfter(
                cast, "if (plan.Mode == AllyShareMode.SelfGuard)", "单人降级分支");
            Assert.DoesNotContain("LinkLineVfx", selfGuard);
        }

        [Fact]
        public void Wiring_ReceiverRegistersAfterTheLedgerWrite_AndInheritsItsLifetime()
        {
            string runtime = Code("src", "AllyDamageShareRuntime.cs");
            string receive = SourceLockKit.ExtractMethodBody(
                runtime, "public static void ReceiveLinkRegistration(");

            int ledgerWrite = receive.IndexOf("s_activeLinksByProtector[casterPeerId] = new LinkRecord", StringComparison.Ordinal);
            int link = receive.IndexOf("LinkLineVfx.Link(local, casterPeerId, dur, radius);", StringComparison.Ordinal);
            Assert.True(ledgerWrite > 0, "账本写入点必须还在（连线视觉不许替它写账）");
            Assert.True(link > ledgerWrite, "受术端连线必须挂在账本写入之后，且用同一个 dur/radius");

            // 受术端只交 peer id（保护者可能还没进场景）⇒ 由 Tick 惰性解析
            Assert.Contains("AllyDamageShareRuntime.FindPlayerByPeerId(protectorPeerId)", Code("src", "LinkLineVfx.cs"));
        }

        [Fact]
        public void Wiring_RecastRefreshesInsteadOfStackingASecondLine()
        {
            // 账本是「每保护者一条」（Dictionary 按 peer id）⇒ 视觉必须同数：
            // 重复施放只能刷新寿命，不能 Add 第二条（否则重施一次就吃掉 8 条额度，两条重叠线 alpha 还相叠更亮）。
            string vfx = Code("src", "LinkLineVfx.cs");
            string casterLink = SourceLockKit.ExtractMethodBody(
                vfx, "public static void Link(Player protector, Player ally, float seconds, float radiusMeters)");

            Assert.Contains("s_entries[i].Protector == protector && s_entries[i].Ally == ally", casterLink);

            int refresh = casterLink.IndexOf("s_entries[i].Protector == protector", StringComparison.Ordinal);
            int add = casterLink.IndexOf("s_entries.Add(entry);", StringComparison.Ordinal);
            Assert.True(refresh > 0, "施法端缺少同对去重（重施会叠第二条线）");
            Assert.True(add > refresh, "去重刷新必须发生在 Add 之前（先 Add 再 return = 白多一条）");
        }

        [Fact]
        public void Wiring_ExitWorldClearsLines_ExactlyOnce()
        {
            string hooks = Code("src", "SkillSpecialHooks.cs");
            string reset = SourceLockKit.ExtractMethodBody(hooks, "public static void ResetOnExitWorld()");
            Assert.Equal(1, CountOf(reset, "LinkLineVfx.ClearAll();"));
            // 退世界清场链里必须仍在清账本（否则线会被账本牵着留到下一局）
            Assert.Equal(1, CountOf(reset, "AllyDamageShareRuntime.ClearAll();"));
        }

        [Fact]
        public void Wiring_TickRunsBeforeTheCfgEnabledEarlyReturn()
        {
            string plugin = Code("src", "DouluoDalu.cs");
            Assert.Equal(1, CountOf(plugin, "LinkLineVfx.Tick();"));

            int tick = plugin.IndexOf("LinkLineVfx.Tick();", StringComparison.Ordinal);
            int gate = plugin.IndexOf("if (!CfgEnabled.Value) return;", StringComparison.Ordinal);
            Assert.True(gate > 0, "找不到总开关早退闸");
            Assert.True(tick > 0 && tick < gate,
                "Tick 必须在 `if (!CfgEnabled.Value) return;` **之前**（否则总开关中途关掉会留残线）");

            // Tick 自身也要兜住「总开关关」：里层必须真的清表
            string vfx = Code("src", "LinkLineVfx.cs");
            string tickBody = SourceLockKit.ExtractMethodBody(vfx, "public static void Tick()");
            Assert.Contains("DouluoPlugin.CfgEnabled", tickBody);
            Assert.Contains("ClearAll();", tickBody);

            // T6 首行早退：没有登记时第一句就 return，不碰 GameObject / 材质 / Physics
            string firstStatement = tickBody.TrimStart('{', ' ', '\r', '\n', '\t');
            Assert.StartsWith("if (s_entries.Count == 0) return;", firstStatement);
        }

        [Fact]
        public void Wiring_SingleGameObjectCreationPoint_AndNoProceduralPrimitives()
        {
            string vfx = Code("src", "LinkLineVfx.cs");

            // 唯一创建点：Spawn 内一句 new GameObject("dd_link_line")，全文件也只有这一句
            Assert.Equal(1, CountOf(vfx, "new GameObject("));
            Assert.Equal(1, CountOf(vfx, "new GameObject(\"dd_link_line\")"));
            Assert.Contains("new GameObject(\"dd_link_line\")", SourceLockKit.ExtractMethodBody(
                vfx, "public static DdLinkLine Spawn(Transform from, Transform to)"));

            // 禁令区：程序化渲染一律走 ProcAssets，不新建 Primitive（也不带 Collider = 零物理）
            Assert.Equal(0, CountOf(vfx, "CreatePrimitive"));
            Assert.Equal(0, CountOf(vfx, "BoxCollider"));
            Assert.Equal(0, CountOf(vfx, "Physics."));
            Assert.Equal(0, CountOf(vfx, "Raycast"));
            Assert.Contains("ProcAssets.GetOrCreateLineRibbonMesh()", vfx);
            Assert.Contains("ProcAssets.GetRangeWireMaterial(", vfx);
        }

        [Fact]
        public void Wiring_InstanceMaterialIsReleased_AndTheSharedMeshIsNeverDestroyed()
        {
            string vfx = Code("src", "LinkLineVfx.cs");
            string onDestroy = SourceLockKit.ExtractMethodBody(vfx, "void OnDestroy()");

            Assert.Contains("Destroy(_mat)", onDestroy);       // 实例材质（GetRangeWireMaterial 每次 new）自己释放
            Assert.DoesNotContain("GetOrCreateLineRibbonMesh", onDestroy);   // 共享网格不许碰
            Assert.DoesNotContain("sharedMesh", onDestroy);

            // 全文件也只允许一处 Destroy(_mat)
            Assert.Equal(1, CountOf(vfx, "Destroy(_mat)"));
            // 摘线走 Object.Destroy(gameObject)，不允许 SetActive(false) 假释放（会攒对象）
            Assert.Equal(0, CountOf(vfx, "SetActive("));
        }

        // ============================================================================================
        // ④ 零网络 + 单源（本片最硬的纪律）
        // ============================================================================================

        [Fact]
        public void ZeroNetwork_TheVisualLayerTouchesNoRpcOrZdo()
        {
            string vfx = Code("src", "LinkLineVfx.cs");
            foreach (string forbidden in new[]
                     {
                         "ZRoutedRpc", "ZDO", "ZNetScene", "ZNet", "RPC_", "RpcSafe",
                         "CoopSyncManager", "SendRegisterDamageShare", "SendShareDamage", "ZSyncTransform"
                     })
            {
                Assert.DoesNotContain(forbidden, vfx);
            }

            // 既有运行时里的网络调用点数保持不变（B3 零新增 RPC 的硬证据）
            string runtime = Code("src", "AllyDamageShareRuntime.cs");
            Assert.Equal(2, CountOf(runtime, "CoopSyncManager.Send"));
            Assert.Equal(2, CountOf(runtime, "ZRoutedRpc"));
        }

        [Fact]
        public void SingleSource_TheVisualLayerReadsTheExistingLedger_AndKeepsNoSecondLinkState()
        {
            string vfx = Code("src", "LinkLineVfx.cs");

            // 受术端每帧回查既有账本（唯一读取口，1 处）
            Assert.Equal(1, CountOf(vfx, "AllyDamageShareRuntime.TryGetActiveLink("));
            string tickBody = SourceLockKit.ExtractMethodBody(vfx, "public static void Tick()");
            Assert.Contains("AllyDamageShareRuntime.TryGetActiveLink(", tickBody);

            // 账本一断就必须**真摧线**：闸条件逐字锁（`if (false && …)` / `if (… || …)` 这类短路残留立刻红）
            int guardOpen = vfx.IndexOf("{", vfx.IndexOf("if (!AllyDamageShareRuntime.TryGetActiveLink(", StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.True(guardOpen > 0, "找不到账本断线闸");
            Assert.Equal("if (!AllyDamageShareRuntime.TryGetActiveLink(entry.LedgerPeerId, out record))",
                SourceLockKit.BlockHeaderBefore(vfx, guardOpen));
            string ledgerGuard = SourceLockKit.SliceBracedBlock(vfx, guardOpen);
            Assert.Contains("RemoveAt(i);", ledgerGuard);

            // 不持有第二份链接状态：只有一张 List（无 Dictionary），且寿命/半径字段一律从账本覆盖
            Assert.Equal(0, CountOf(vfx, "Dictionary<"));
            Assert.Contains("entry.ExpireAt = record.ExpireAt;", vfx);
            Assert.Contains("entry.RadiusMeters = record.RadiusMeters;", vfx);

            // 同一保护者重复注册 = 刷新寿命，不叠加第二条线（账本本身就是「每保护者一条」）
            Assert.Contains("s_entries[i].LedgerPeerId == protectorPeerId", vfx);
        }

        [Fact]
        public void SingleSource_LifecycleDoesNotDependOnSoulState()
        {
            // 「换魂清理」的诚实口径：链接账本本身不随换魂失效（既有机制），视觉跟随账本 ⇒ 也不该自己清。
            // 因此视觉层不得读任何魂/兽形态状态（读了就一定有人按「换魂」再加一套清理，等于第二套生命周期）。
            string vfx = Code("src", "LinkLineVfx.cs");
            foreach (string forbidden in new[] { "SoulState", "SoulId", "BeastForm", "BeastMorph", "Ledger.Apply" })
            {
                Assert.DoesNotContain(forbidden, vfx);
            }
        }

        [Fact]
        public void LedgerAccessor_IsPureReadAndSharesThePrune()
        {
            string runtime = Code("src", "AllyDamageShareRuntime.cs");
            string accessor = SourceLockKit.ExtractMethodBody(
                runtime, "internal static bool TryGetActiveLink(long protectorPeerId, out LinkRecord record)");

            // 只读：先走同一套到期剪枝，再查表；绝不写账本、绝不发 RPC
            Assert.Contains("PruneExpired(Time.time);", accessor);
            Assert.Contains("s_activeLinksByProtector.TryGetValue(protectorPeerId, out found)", accessor);
            Assert.DoesNotContain("s_activeLinksByProtector[", accessor);
            Assert.DoesNotContain("Add(", accessor);
            Assert.DoesNotContain("Remove(", accessor);
            Assert.DoesNotContain("CoopSyncManager", accessor);

            // peer→Player 解析单源：可见性放宽到 internal，禁止视觉层另写一份遍历
            Assert.Equal(1, CountOf(runtime, "internal static Player FindPlayerByPeerId(long peerId)"));
        }

        [Fact]
        public void Data_NeedsNoChange_BecauseTheRuntimeIsPayloadDriven()
        {
            // B3 的换包边界是零（无 JSON 键/RPC/ZDO/cfg）：连线只读「有没有 ally_damage_share 载荷」，
            // 所以库里每一条链接技自动受益，无需改数据。这里锁住运行时仍按载荷取比例/半径（数据侧零迁移）。
            string runtime = Code("src", "AllyDamageShareRuntime.cs");
            Assert.Contains("payload.Ratio > 0f", runtime);
            Assert.Contains("payload.Radius > 0f", runtime);
            Assert.DoesNotContain("LinkLineRules.WidthMeters", runtime);   // 视觉常量绝不回流进机制层
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string Code(params string[] parts)
        {
            return SourceLockKit.StripComments(ReadSource(parts));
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

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
