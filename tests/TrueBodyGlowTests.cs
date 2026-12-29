using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 波 truebody-glow（器武魂真身取消放大 + 武器光膜）锁定测试：
    /// ① 纯规则：类别感知真身视觉倍率（器 1.0 / 兽·Boss·辅助 1.3）+ Compose 复合口径不变；
    /// ② 远端兜底：CoopSync 写端与 PlanRemoteVisual 降级路径都走同一规则函数（消除双端不一致）；
    /// ③ 源码锁：宿主写入点无裸 1.3f、WeaponGlowFx 克隆材质 + _EMISSION + 还原 Destroy + 零 Shader.Find、
    ///    器档守卫接线、全退出挂点逐一存在。
    /// 断言前统一先剔注释（仓库既有教训：注释里写着同样字样会误命中）；ExtractMethodBody 失败时
    /// 内部 Assert 显式失败，绝不静默通过（规避花括号截断债造成的假绿）。
    /// </summary>
    public sealed class TrueBodyGlowTests
    {
        // ============================================================================================
        // ① 纯规则：类别感知真身倍率
        // ============================================================================================

        [Theory]
        [InlineData("W01")] // 单手近战
        [InlineData("W07")] // 弓
        [InlineData("W08")] // 弩
        [InlineData("W10")] // 法杖
        [InlineData("W11")] // 护甲
        [InlineData("W18")] // 盾
        [InlineData("W21")] // 双手重武
        [InlineData("W15")] // 辅助工具（拍板 A 扩档）
        [InlineData("W22")] // 辅助食物（拍板 A 扩档）
        public void TrueBodyVisualScaleFor_VesselArchetypes_DoNotScale(string soulId)
        {
            Assert.True(BeastScaleRules.IsVesselArchetype(soulId, "weapon"), soulId + " 应判为器档");
            Assert.Equal(BeastScaleRules.VesselTrueBodyVisualScale, BeastScaleRules.TrueBodyVisualScaleFor(soulId, "weapon"));
            Assert.Equal(1f, BeastScaleRules.TrueBodyVisualScaleFor(soulId, "weapon"));
        }

        [Theory]
        [InlineData("B08", "beast")]
        [InlineData("B27", "beast")]
        [InlineData("S01", "boss")]
        [InlineData("S08", "boss")]
        [InlineData("W15", "support")] // 辅助工具：分类别仍是 support，但流派是 SupportTool ⇒ 器档
        [InlineData("W22", "support")] // 辅助食物：SupportFood ⇒ 器档
        public void TrueBodyVisualScaleFor_BeastBossAndSupport_OnlyBeastBossKeepLegacyScale(string soulId, string category)
        {
            bool beastLike = BeastFormRules.IsBeastLike(category);
            Assert.Equal(!beastLike, BeastScaleRules.IsVesselArchetype(soulId, category));
            float expected = beastLike ? 1.3f : 1f;
            Assert.Equal(expected, BeastScaleRules.TrueBodyVisualScaleFor(soulId, category));
            // 与出厂常量单源（禁第二份字面量）
            Assert.Equal(beastLike ? BeastScaleRules.TrueBodyVisualScale : BeastScaleRules.VesselTrueBodyVisualScale,
                BeastScaleRules.TrueBodyVisualScaleFor(soulId, category));
        }

        [Fact]
        public void TrueBodyVisualScaleFor_SupportAuraAndNumbersUnaffectedByVesselWidening()
        {
            // 拍板 A 的「数值机制零改动」核实：团队光环 / 增伤 / 生命走 TrueBodyRules 的 Classify 直判，不经 IsVessel
            Assert.NotNull(TrueBodyRules.SupportAuraFor("W15", "support"));
            Assert.NotNull(TrueBodyRules.SupportAuraFor("W22", "support"));
            Assert.Null(TrueBodyRules.SupportAuraFor("W01", "weapon"));
            Assert.Equal(0f, TrueBodyRules.BaseDamagePctFor("W15", "support"));
            Assert.Equal(0f, TrueBodyRules.BaseDamagePctFor("W22", "support"));
            Assert.Equal(TrueBodyRules.BaseDamagePct, TrueBodyRules.BaseDamagePctFor("W01", "weapon"));
            Assert.Equal(0f, TrueBodyRules.BaseMaxHpPctFor("W15", "support"));
            Assert.Empty(TrueBodyRules.TrueBodyStatsFor("W15", "support"));
            Assert.Empty(TrueBodyRules.TrueBodyStatsFor("W22", "support"));
            // 器档扩宽只改体型倍率/光膜/文案，不改变光环与真身账本键集
            Assert.Equal(1f, BeastScaleRules.TrueBodyVisualScaleFor("W15", "support"));
        }

        [Fact]
        public void TrueBodyVisualScaleFor_UnknownIdFallsBackToVessel()
        {
            // Classify 对未收录 id 回落单手近战基线 ⇒ 与宿主「非 IsBeastLike 即走器武魂路径」口径一致
            Assert.Equal(1f, BeastScaleRules.TrueBodyVisualScaleFor("ZZ9", "weapon"));
            Assert.Equal(1f, BeastScaleRules.TrueBodyVisualScaleFor(null, null));
        }

        [Fact]
        public void IsVesselArchetype_DependsOnIdWhitelistWhenCategoryMissing()
        {
            // 前提锁（Spec A8）：远端路径（PlayerVisualState 无 category）只靠 Classify 的 id 白名单/前缀判定：
            //  - 未收录的 B 开头（如裁撤的 B29）走 StartsWith("B") ⇒ Beast ⇒ 非器（1.3）
            //  - 未收录的 W 开头（如将来新增的 W23）不在白名单 ⇒ 回落 OffenseMelee ⇒ 器（1.0）
            // 两者都是「按 id 前缀猜」而非按真类别，S10+ 若新增未知类别 id 可能误判（已记债 §8.5⑤）。
            Assert.False(BeastScaleRules.IsVesselArchetype("B29", null));
            Assert.True(BeastScaleRules.IsVesselArchetype("W23", null));
            Assert.Equal(1.3f, BeastScaleRules.TrueBodyVisualScaleFor("B29", null));
            Assert.Equal(1f, BeastScaleRules.TrueBodyVisualScaleFor("W23", null));
            // 器档判定已下沉 ArchetypeRules.IsVessel（Core 流派枚举唯一真源，禁第三份 switch）
            Assert.True(ArchetypeRules.IsVessel(WuhunArchetype.DefenseArmor));
            Assert.True(ArchetypeRules.IsVessel(WuhunArchetype.OffenseStaff));
            Assert.True(ArchetypeRules.IsVessel(WuhunArchetype.SupportTool));   // 拍板 A：辅助两档也进器档
            Assert.True(ArchetypeRules.IsVessel(WuhunArchetype.SupportFood));
            Assert.False(ArchetypeRules.IsVessel(WuhunArchetype.Beast));
            Assert.False(ArchetypeRules.IsVessel(WuhunArchetype.Boss));
        }

        [Fact]
        public void Constants_AreSingleSourced()
        {
            Assert.Equal(1f, BeastScaleRules.VesselTrueBodyVisualScale);
            Assert.Equal(1.3f, BeastScaleRules.TrueBodyVisualScale);
            // 光膜强度：0.8f 量级（参照 ProcAssets.GetMaterial 的 color*0.8f），且必须 > 0
            Assert.True(BeastScaleRules.WeaponGlowEmissionIntensity > 0f);
            Assert.Equal(0.8f, BeastScaleRules.WeaponGlowEmissionIntensity, 3);
        }

        [Fact]
        public void ArmorAndSupportRows_AreVesselTrueBodyWithoutScaling()
        {
            // 拍板 B 接线前提：护甲三档（W11-W13，无手持武器可贴膜 ⇒ 光膜主体在防具）与辅助四档
            // （W15/W16/W17/W22，有手持工具）全部判为器档、倍率恒 1.0；武器/防具双路径都走同一 Apply
            foreach (string id in new[] { "W11", "W12", "W13", "W15", "W16", "W17", "W22" })
            {
                Assert.True(BeastScaleRules.IsVesselArchetype(id, "weapon"), id + " 应判为器档（拍板 A/B）");
                Assert.Equal(1f, BeastScaleRules.TrueBodyVisualScaleFor(id, "weapon"));
            }
        }

        [Fact]
        public void IsVessel_IsDefenseOrSupport_CrossRelationIsPinned()
        {
            // 攻击面 advisory 4：IsVessel 是 Core 内「器档」判定，IsDefenseOrSupport 是既有的防御/辅助分类，
            // 两者都是流派枚举派生物，关系一变（如把护甲/盾/辅助从器档移出）就会静默改变真身体型与光膜范围 —— 故锁死关系。
            // 当前口径（拍板 A，9 器档）：IsVessel == IsOffense || IsDefenseOrSupport（两者**在辅助两档重叠**，不再是互斥）；
            // 即「除 Beast/Boss 外的 9 档全为器档」。兽/Boss 两档两边都为 false。
            WuhunArchetype[] all = (WuhunArchetype[])Enum.GetValues(typeof(WuhunArchetype));
            Assert.Equal(11, all.Length); // 扩档必须同步本锁（tripwire：枚举扩位即红）
            int vesselCount = 0;
            foreach (WuhunArchetype a in all)
            {
                bool vessel = ArchetypeRules.IsVessel(a);
                bool defSup = ArchetypeRules.IsDefenseOrSupport(a);
                bool offense = ArchetypeRules.IsOffense(a);
                bool beastOrBoss = a == WuhunArchetype.Beast || a == WuhunArchetype.Boss;
                // 恒等式：器档 = 攻击 5 档 ∪ 防御/辅助 4 档（拍板 A 后与 IsDefenseOrSupport 在 4 档重叠）
                Assert.Equal(offense || defSup, vessel);
                // 兽/Boss 绝不入器档；其余 9 档全入
                Assert.Equal(!beastOrBoss, vessel);
                if (vessel) vesselCount++;
            }
            Assert.Equal(9, vesselCount); // 单手/双手/弓/弩/法杖/护甲/盾 + 辅助工具/食物
        }

        [Fact]
        public void Compose_VesselTrueBody_KeepsFormOnlyAndNoScaling()
        {
            // 器真身：真身倍率 1.0 ⇒ 体型等于原始基准（无附体时恒 1.0）
            Scale3 vessel = BeastScaleRules.Compose(Scale3.One, 1.15f, BeastScaleRules.VesselTrueBodyVisualScale, false);
            Assert.Equal(1f, vessel.Y, 3);

            // 原始基准非 1 时照旧保留基准（绝不缩回 1）
            Scale3 origin = new Scale3(1.1f, 1.1f, 1.1f);
            Scale3 scaled = BeastScaleRules.Compose(origin, 1.15f, BeastScaleRules.VesselTrueBodyVisualScale, false);
            Assert.Equal(1.1f, scaled.Y, 3);
        }

        [Fact]
        public void Compose_BeastTrueBody_LegacyCompositeUnchanged()
        {
            // 兽/Boss 口径零改动：1.42 × 1.3 = 1.846
            Scale3 result = BeastScaleRules.Compose(Scale3.One, BeastFormRules.BossFormScale,
                BeastScaleRules.TrueBodyVisualScale, true);
            Assert.Equal(1.42f * 1.3f, result.Y, 3);
        }

        // ============================================================================================
        // ② 远端兜底：器真身不得被远端凭空放大
        // ============================================================================================

        [Fact]
        public void PlanRemoteVisual_VesselTrueBodyFallback_DoesNotScale()
        {
            // 器真身本地不放大 ⇒ ScaleByte 量化归 0（哨兵）⇒ 远端必然走降级路径，
            // 该路径必须与本地口径一致（1.0），不得吃附体 FormScale 造成 1.15 虚假放大
            var vesselTrueBody = new PlayerVisualState(1f, true, "W01", 2, Array.Empty<int>(), 0, 0);
            RemoteVisualPlan plan = BeastScaleRules.PlanRemoteVisual(vesselTrueBody, false, Scale3.One);
            Assert.False(plan.ClearOnly);
            Assert.Equal(1f, plan.WorldScale, 3);

            // 非 1 的原始基准同样参与合成
            var origin = new Scale3(1.2f, 1.2f, 1.2f);
            Assert.Equal(1.2f, BeastScaleRules.PlanRemoteVisual(vesselTrueBody, false, origin).WorldScale, 3);

            // 拍板 A：辅助四档（W15/W16/W17/W22）远端降级同样归 1.0（扩档天然覆盖 IsVesselArchetype）
            foreach (string supportId in new[] { "W15", "W16", "W17", "W22" })
            {
                var supportTrueBody = new PlayerVisualState(1f, true, supportId, 2, Array.Empty<int>(), 0, 0);
                RemoteVisualPlan sp = BeastScaleRules.PlanRemoteVisual(supportTrueBody, false, Scale3.One);
                Assert.False(sp.ClearOnly);
                Assert.Equal(1f, sp.WorldScale, 3);
                Assert.Equal(1.2f, BeastScaleRules.PlanRemoteVisual(supportTrueBody, false, origin).WorldScale, 3);
            }
            // 对照：Boss 降级仍吃 FormScale（1.42×1.3），未被扩档误伤
            var bossTrueBody = new PlayerVisualState(1f, true, "S01", 2, Array.Empty<int>(), 0, 0);
            Assert.Equal(1.42f * 1.3f, BeastScaleRules.PlanRemoteVisual(bossTrueBody, false, Scale3.One).WorldScale, 3);
        }

        [Fact]
        public void PlanRemoteVisual_BeastTrueBodyFallback_StillComposesForm()
        {
            // 兽/Boss 降级口径不变（既有测试同值，这里再钉一次防本波误伤）
            var s01m2 = new PlayerVisualState(1f, true, "S01", 2, Array.Empty<int>(), 0, 0);
            Assert.Equal(1.42f * 1.3f, BeastScaleRules.PlanRemoteVisual(s01m2, false, Scale3.One).WorldScale, 3);
        }

        [Fact]
        public void SourceLock_CoopSyncFallbackUsesSameRuleFunction()
        {
            string src = StripComments(ReadSource("src", "CoopSyncManager.cs"));
            string body = ExtractMethodBody(src, "private static void ComputeLocalVisualScaleAndTint(");
            Assert.NotEmpty(body);

            // 正向锁：兜底分支调用同一规则函数
            Assert.Contains("BeastScaleRules.TrueBodyVisualScaleFor(soulId, null)", body);
            // 反向锁：不得再直接取常量裸倍率（旧缺陷：写死 1.3f 导致队友看你放大、自己没放大）
            Assert.DoesNotContain("BeastScaleRules.TrueBodyVisualScale :", body);
            // 反向锁 MC：兜底分支不得取裸倍率字面量（正则禁配 1.3f/1.3F/1.30f/1.35f 等全家族）
            Assert.DoesNotMatch(@"1\.3\d*[fF]", body);
            // 尾部锚点：确认方法体取到真实尾部（防花括号截断造成的假绿）
            Assert.Contains("tintPacked = BeastFormRules.TintFor(soulId).ToColor24();", body);
        }

        [Fact]
        public void SourceLock_PlanRemoteVisualFallbackUsesSameRuleFunction()
        {
            string src = StripComments(ReadSource("src", "Core", "BeastFormRules.cs"));
            string body = ExtractMethodBody(src, "public static RemoteVisualPlan PlanRemoteVisual(");
            Assert.NotEmpty(body);

            Assert.Contains("IsVesselArchetype(state.SoulId, null)", body);
            Assert.Contains("TrueBodyVisualScaleFor(state.SoulId, null)", body);
            Assert.DoesNotContain("BeastFormRules.FormScale(state.SoulId), trueBodyScale", body);
            Assert.Contains("string signature = string.Format(CultureInfo.InvariantCulture", body);
        }

        // ============================================================================================
        // ③ 宿主接线 + 光膜实现源码锁
        // ============================================================================================

        [Fact]
        public void SourceLock_HostTrueBodyScaleUsesRuleFunctionWithoutBareLiteral()
        {
            string src = StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = ExtractMethodBody(src, "public static bool TrueBody(SoulState soul, Player player)");
            Assert.NotEmpty(body);

            // 正向锁：写入点调规则函数（类别感知）
            Assert.Contains("BeastForm.TrueBodyScale = BeastScaleRules.TrueBodyVisualScaleFor(soul.SoulId, soul.SoulCategory);", body);
            // 反向锁 MA：全方法体只能有 1 处 TrueBodyScale 写入（防在别处裸常量覆写）；对标 Apply 计数锁写法
            Assert.Equal(1, CountOf(body, "BeastForm.TrueBodyScale ="));
            // 反向锁 MC：写入点不得残留裸倍率字面量（正则禁配 1.3f / 1.3F / 1.30f / 1.35f 等全家族）
            Assert.DoesNotMatch(@"1\.3\d*[fF]", body);
            // 顺序锁：必须在 RefreshScale 之前写入 TrueBodyScale（否则刷新用的是旧倍率）
            int writeAt = body.IndexOf("BeastForm.TrueBodyScale = BeastScaleRules.TrueBodyVisualScaleFor(", StringComparison.Ordinal);
            int refreshAt = body.IndexOf("BeastForm.RefreshScale(player);", StringComparison.Ordinal);
            Assert.True(writeAt >= 0 && refreshAt > writeAt, "必须先写 TrueBodyScale 再 RefreshScale");
            // 尾部锚点：取真正的方法尾特征（方法末尾依次为 TrueBodyGlide.Mount → 文案分支 → return true），
            // 且必须晚于写入点（SpawnVfx 在 :2449 只是方法中段，不能当尾部锚点）
            int glideAt = body.IndexOf("TrueBodyGlide.Mount(player, soul.SoulId);", StringComparison.Ordinal);
            int returnAt = body.LastIndexOf("return true;", StringComparison.Ordinal);
            Assert.True(writeAt >= 0 && glideAt > writeAt && returnAt > glideAt,
                "尾部锚点错位：TrueBodyGlide.Mount / return true 应在写入点之后（防花括号截断假绿）");
        }

        [Fact]
        public void SourceLock_WeaponGlowOnlyWiredForVesselArchetype()
        {
            string src = StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = ExtractMethodBody(src, "public static bool TrueBody(SoulState soul, Player player)");
            Assert.NotEmpty(body);

            // 器档守卫存在，且光膜调用被它包住（兽/Boss/辅助真身视觉零改动）
            Assert.Contains("if (BeastScaleRules.IsVesselArchetype(soul.SoulId, soul.SoulCategory))", body);
            Assert.Contains("WeaponGlowFx.Apply(player, soul.SoulId);", body);
            // 反向锁：全方法只能有 1 处 Apply（防在兽/Boss 路径另插一处）
            Assert.Equal(1, CountOf(body, "WeaponGlowFx.Apply("));
            // 块内锁：Apply 必须落在守卫花括号内，而不是仅在其后（Spec A6：仅锁先后的话，把 Apply 移出守卫仍绿）
            string guardBlock = ExtractGuardedBlock(body, "if (BeastScaleRules.IsVesselArchetype(soul.SoulId, soul.SoulCategory))");
            Assert.NotEmpty(guardBlock);
            Assert.Contains("WeaponGlowFx.Apply(player, soul.SoulId);", guardBlock);
            // 爪/附体 morph 分支与器档守卫互斥：光膜只在 !morph 之后的器档路径
            Assert.Contains("if (!morph) SpawnSpirit(soul, player);", body);
            // 视觉档词表/类别 switch 单源在 Core TrueBodyRules.VisualWordFor（truebody-words-fallcushion，尘拍板）：
            // 宿主只把运行时 morph 事实与武魂类别传给 Core，禁在宿主再写第二份词表/switch 副本。
            Assert.Contains("string visualPart = TrueBodyRules.VisualWordFor(soul.SoulId, soul.SoulCategory, morph);", body);
            Assert.Equal(1, CountOf(body, "TrueBodyRules.VisualWordFor("));
            // ME：算完不得被后续覆写——visualPart 全方法体只能赋值 1 次，且必须被 ShowMsg 消费
            Assert.Equal(1, CountOf(body, "visualPart ="));
            // truebody-open-notice：提示整句改走 Core 单源（TrueBodyRules.BuildOpenNotice），视觉档仍由宿主算好传入、
            // 被 ShowMsg 消费；宿主不再手写「武魂真身！」/ dmgPart / durationText 副本。
            Assert.Contains("DouluoPlugin.ShowMsg(TrueBodyRules.BuildOpenNotice(soul.SoulId, soul.SoulCategory, durationSeconds, visualPart, stowedHandItems));", body);
            Assert.Equal(1, CountOf(body, "DouluoPlugin.ShowMsg(TrueBodyRules.BuildOpenNotice("));
            Assert.DoesNotContain("dmgPart", body);
            Assert.DoesNotContain("DouluoPlugin.ShowMsg(\"武魂真身！\"", body);
            Assert.DoesNotContain("visualPart +=", body);
            // 反向锁（比旧锁更严）：宿主方法体里不得残留任何视觉档词字面量（词表只在 Core）；
            // 旧的三选一表达式形态也一并绝迹（器档绝不能报「体型放大」）。
            Assert.DoesNotContain("\"化为本体\"", body);
            Assert.DoesNotContain("\"体型放大\"", body);
            Assert.DoesNotContain("\"武魂覆刃\"", body);
            Assert.DoesNotContain("\"武魂附弓\"", body);
            Assert.DoesNotContain("\"武魂附弩\"", body);
            Assert.DoesNotContain("\"武魂附杖\"", body);
            Assert.DoesNotContain("\"武魂覆盾\"", body);
            Assert.DoesNotContain("(morph ? \"化为本体\" : \"体型放大\")", body);
        }

        [Fact]
        public void SourceLock_WeaponGlowExitHooksAllConnected()
        {
            string skill = StripComments(ReadSource("src", "SkillSystem.cs"));
            string beast = StripComments(ReadSource("src", "BeastForm.cs"));

            // 收尾统一入口（到期/死亡/洗练/dd_setsoul 共用）——统一无参 Clear()（带参重载已删除）
            string endBody = ExtractMethodBody(skill, "public static void EndTrueBody(SoulState soul, Player player)");
            Assert.Contains("try { WeaponGlowFx.Clear(); }", endBody);

            // 每帧刷新守卫 + 无真身态兜底清场
            string tickBody = ExtractMethodBody(skill, "public static void TickTrueBody(SoulState soul, Player player)");
            Assert.Contains("WeaponGlowFx.Tick(player, soul.SoulId);", tickBody);
            Assert.Contains("if (WeaponGlowFx.Active) WeaponGlowFx.Clear();", tickBody);
            // MB：Tick 调用必须连同类别守卫整块（剔守卫后兽/辅助真身会误贴膜）；
            // 块内锁：IsVesselArchetype 出现在条件里 + Tick 落在该条件的花括号内
            Assert.Contains("&& BeastScaleRules.IsVesselArchetype(soul.SoulId, soul.SoulCategory))", tickBody);
            Assert.Equal(1, CountOf(tickBody, "WeaponGlowFx.Tick("));
            string tickGuardBlock = ExtractGuardedBlock(tickBody, "&& BeastScaleRules.IsVesselArchetype(soul.SoulId, soul.SoulCategory))");
            Assert.NotEmpty(tickGuardBlock);
            Assert.Contains("WeaponGlowFx.Tick(player, soul.SoulId);", tickGuardBlock);
            // 守卫条件必须同时含真身时间窗（防只留类别守卫、到期后仍每帧贴膜）
            Assert.Contains("Time.time < soul.TrueBodyUntil", tickBody);

            // 退世界双挂点（SkillSystem + BeastForm）：两处均 try/catch 包住且 catch 带日志（Gate b 棘轮）
            string skillReset = ExtractMethodBody(skill, "public static void ResetOnExitWorld(Player player)");
            Assert.Contains("try { WeaponGlowFx.Clear(); }", skillReset);
            Assert.Contains("catch (Exception e) { DouluoPlugin.Log.LogWarning(\"ResetOnExitWorld clear weapon glow failed: \" + e.Message); }", skillReset);
            string beastReset = ExtractMethodBody(beast, "public static void ResetOnExitWorld(Player player)");
            Assert.Contains("try { WeaponGlowFx.Clear(); }", beastReset);
            Assert.Contains("catch (Exception e) { DouluoPlugin.Log.LogWarning(\"BeastForm reset clear weapon glow failed: \" + e.Message); }", beastReset);
        }

        [Fact]
        public void SourceLock_WeaponGlowClonesMaterialAndNeverFindsShader()
        {
            string src = StripComments(ReadSource("src", "WeaponGlowFx.cs"));

            // 克隆现成材质（唯一合法路径）
            Assert.Contains("Material m = new Material(src);", src);
            // 自发光三级写法的核心两步
            Assert.Contains("m.HasProperty(\"_EmissionColor\")", src);
            Assert.Contains("m.SetColor(\"_EmissionColor\", glow);", src);
            Assert.Contains("m.EnableKeyword(\"_EMISSION\");", src);
            // 降级通道
            Assert.Contains("m.HasProperty(\"_Color\")", src);
            Assert.Contains("m.HasProperty(\"_SkinColor\")", src);
            // MD：GlowClone 三级写法必须「先判后写 + 分支互斥」——
            // HasProperty("_EmissionColor") 位置先于 SetColor("_EmissionColor")，且 _Color/_SkinColor 降级落在 else 分支
            // （防把降级改成并列 if 或用 || 放宽后盲写无此属性的材质）
            string glowClone = ExtractMethodBody(src, "private static Material GlowClone(Material src, Color glow)");
            Assert.NotEmpty(glowClone);
            Assert.Contains("m.HasProperty(\"_EmissionColor\")", glowClone);
            Assert.Contains("m.SetColor(\"_EmissionColor\", glow);", glowClone);
            Assert.Contains("m.EnableKeyword(\"_EMISSION\");", glowClone);
            Assert.Contains("m.HasProperty(\"_Color\")", glowClone);
            Assert.Contains("m.HasProperty(\"_SkinColor\")", glowClone);
            int emCheckAt = glowClone.IndexOf("m.HasProperty(\"_EmissionColor\")", StringComparison.Ordinal);
            int emSetAt = glowClone.IndexOf("m.SetColor(\"_EmissionColor\", glow);", StringComparison.Ordinal);
            int colorCheckAt = glowClone.IndexOf("m.HasProperty(\"_Color\")", StringComparison.Ordinal);
            Assert.True(emCheckAt >= 0 && emSetAt > emCheckAt, "必须先 HasProperty(_EmissionColor) 再 SetColor(_EmissionColor)");
            // 分支互斥：自发光分支以早返回结束（return m），降级判定必须在它之后 —— 这是本实现里
            // 「if/else 互斥」的等价形式（代码零改动）；若把降级改成并列 if 或放宽为 ||，此锁与下方正则必红
            int emReturnAt = emSetAt >= 0 ? glowClone.IndexOf("return m;", emSetAt, StringComparison.Ordinal) : -1;
            Assert.True(emReturnAt > emSetAt && colorCheckAt > emReturnAt,
                "自发光分支必须先 return m 再进降级判定（防降级与自发光同时生效/盲写）");
            Assert.DoesNotMatch(@"HasProperty\(""_EmissionColor""\)\s*\|\|", glowClone);
            Assert.DoesNotMatch(@"\|\|\s*m\.HasProperty\(""_Color""\)", glowClone);
            // 还原 + 销毁自克隆材质（照 _ownedMaterials 纪律，禁泄漏）：必须落在 Restore 方法体内
            Assert.Contains("entry.Renderer.sharedMaterials = entry.Originals;", src);
            Assert.Contains("UnityEngine.Object.Destroy(m);", src);
            string restore = ExtractMethodBody(src, "private static void Restore(Entry entry)");
            Assert.NotEmpty(restore);
            Assert.Contains("entry.Renderer.sharedMaterials = entry.Originals;", restore);
            Assert.Contains("UnityEngine.Object.Destroy(m);", restore);
            // 顺序锁：先写回原材质再销毁克隆（反了会留下已销毁材质引用 → 洋红/粉块）
            int writeBackAt = restore.IndexOf("entry.Renderer.sharedMaterials = entry.Originals;", StringComparison.Ordinal);
            int destroyAt = restore.IndexOf("UnityEngine.Object.Destroy(m);", StringComparison.Ordinal);
            Assert.True(writeBackAt >= 0 && destroyAt > writeBackAt, "必须先还原原材质再 Destroy 克隆");
            // MD2：销毁循环上界必须是完整的 Applied.Length（防改成 Length-1 → 末槽克隆材质泄漏）
            Assert.Contains("for (int i = 0; i < entry.Applied.Length; i++)", restore);
            Assert.DoesNotContain("entry.Applied.Length -", restore);
            // 强度常量不在宿主再写一份（Core 单源）：反向锁收窄到 GlowColorFor 方法体（全文件反向锁会误伤
            // 将来别的方法里出现的同名量级字面量），并补正向锁证明它真从 Core 常量取
            string glowColorBody = ExtractMethodBody(src, "private static Color GlowColorFor(string soulId)");
            Assert.NotEmpty(glowColorBody);
            Assert.Contains("BeastScaleRules.WeaponGlowEmissionIntensity", glowColorBody);
            Assert.DoesNotContain("0.8f", glowColorBody);
            // 严禁 Shader.Find：Valheim 剥离 Standard 致洋红（剔注释后仍不得出现）
            Assert.DoesNotContain("Shader.Find", src);
        }

        [Fact]
        public void SourceLock_WeaponGlowApplyRestoresBeforeCollect()
        {
            string src = StripComments(ReadSource("src", "WeaponGlowFx.cs"));
            string apply = ExtractMethodBody(src, "public static void Apply(Player player, string soulId)");
            Assert.NotEmpty(apply);

            // 正向锁：首步必须还原上一轮（防双贴膜叠层 / 克隆材质泄漏）
            Assert.Contains("RestoreEntries();", apply);
            // 顺序锁：还原 → 收集 → 贴膜（删掉还原行则本条红，P1 变异回归钉死）
            int restoreAt = apply.IndexOf("RestoreEntries();", StringComparison.Ordinal);
            int collectAt = apply.IndexOf("CollectWeaponRenderers(player, s_scan);", StringComparison.Ordinal);
            int buildAt = apply.IndexOf("BuildEntry(s_scan[i], glow)", StringComparison.Ordinal);
            Assert.True(restoreAt >= 0 && collectAt > restoreAt && buildAt > collectAt,
                "Apply 必须先还原旧光膜，再收集武器渲染器，最后贴膜");
            // 还原不能走 Clear()（Clear 会顺带清日志去重集合，把一次性日志变成重复日志）
            Assert.DoesNotContain("Clear();", apply);
            // 尾部锚点：采样记录是方法最后一步
            Assert.EndsWith("BuildSample(player, s_sampleLast);\n        }", apply.Replace("\r", ""));
        }

        [Fact]
        public void SourceLock_WeaponGlowCollectsArmorUnderVesselGuard()
        {
            string src = StripComments(ReadSource("src", "WeaponGlowFx.cs"));

            // 收集函数存在且在 Apply 内被调用（Apply 本身只在 SkillSystem 的器档守卫下调用 ⇒ 防具也受守卫）
            string apply = ExtractMethodBody(src, "public static void Apply(Player player, string soulId)");
            Assert.NotEmpty(apply);
            Assert.Contains("CollectArmorRenderers(player, s_scan, soulId);", apply);
            Assert.Equal(1, CountOf(src, "CollectArmorRenderers(player, s_scan, soulId);")); // 全文件只允许 Apply 内 1 处调用
            int weaponAt = apply.IndexOf("CollectWeaponRenderers(player, s_scan);", StringComparison.Ordinal);
            int armorAt = apply.IndexOf("CollectArmorRenderers(player, s_scan, soulId);", StringComparison.Ordinal);
            Assert.True(weaponAt >= 0 && armorAt > weaponAt, "必须先收集武器再收集防具（武器计数用于「仅防具」日志）");
            // 护甲档：无武器也要贴（不得因武器集空而早退）——早退条件必须是合并后的 s_scan 为空
            int earlyExitAt = apply.IndexOf("if (s_scan.Count == 0)", StringComparison.Ordinal);
            Assert.True(earlyExitAt > armorAt, "空集早退必须在防具收集之后（否则护甲档永不贴膜）");
        }

        [Fact]
        public void SourceLock_ArmorCollectorExcludesPlayerBodyAndWhitelistsGear()
        {
            string src = StripComments(ReadSource("src", "WeaponGlowFx.cs"));
            string armor = ExtractMethodBody(src, "private static void CollectArmorRenderers(Player player, List<Renderer> into, string soulId)");
            Assert.NotEmpty(armor);

            // 身体黑名单先于防具白名单：IsArmorCandidate 必须先查身体、再查防具（顺序倒过来会误贴 body）
            string candidate = ExtractMethodBody(src, "private static bool IsArmorCandidate(Renderer r)");
            Assert.NotEmpty(candidate);
            Assert.Contains("s_bodyNameHints", candidate);
            Assert.Contains("s_armorNameHints", candidate);
            int bodyAt = candidate.IndexOf("s_bodyNameHints", StringComparison.Ordinal);
            int armorAt = candidate.IndexOf("s_armorNameHints", StringComparison.Ordinal);
            Assert.True(bodyAt >= 0 && armorAt > bodyAt, "必须先剔身体关键词再命中防具白名单");
            // 身体关键词必含 body/skin；防具白名单必含 helmet/chest/legs/cape
            Assert.Contains("\"body\"", src);
            Assert.Contains("\"skin\"", src);
            Assert.Contains("\"helmet\"", src);
            Assert.Contains("\"chest\"", src);
            Assert.Contains("\"cape\"", src);
            // 防具收集走 Visual 子树（而非玩家根，避免扫到武器/挂件）
            Assert.Contains("FindVisualRoot(player)", armor);
            // 必须剔附体挂件与自建物件（防兽真身克隆/挂件被贴膜）
            Assert.Contains("GetComponentInParent<DdMorphPart>()", armor);
            Assert.Contains("IsModOwned(r.gameObject)", armor);
        }

        [Fact]
        public void SourceLock_ArmorChangesAreSampledForRebuild()
        {
            string src = StripComments(ReadSource("src", "WeaponGlowFx.cs"));
            string sample = ExtractMethodBody(src, "private static void BuildSample(Player player, List<int> into)");
            Assert.NotEmpty(sample);
            // 采样必须覆盖防具（Visual 根 + 已登记渲染器激活位），否则穿脱甲/收起不自触发重建
            Assert.Contains("AddMountSample(FindVisualRoot(player), into);", sample);
            Assert.Contains("AddEntriesSample(into);", sample);
            string entriesSample = ExtractMethodBody(src, "private static void AddEntriesSample(List<int> into)");
            Assert.NotEmpty(entriesSample);
            Assert.Contains("activeInHierarchy", entriesSample);
        }

        [Fact]
        public void SourceLock_WeaponGlowKeepsRefreshGuardCheap()
        {
            string src = StripComments(ReadSource("src", "WeaponGlowFx.cs"));
            string tick = ExtractMethodBody(src, "public static void Tick(Player player, string soulId)");
            Assert.NotEmpty(tick);

            // 采样比较先行，失配才重建（禁每帧无脑重建）
            Assert.Contains("if (!WeaponSetUnchanged(player))", tick);
            Assert.Contains("if (s_entries.Count == 0) return;", tick);
            // 顺序锁：采样比较必须在它的重建之前（Apply 内含全量扫描；首个 Apply 属首次进入/换玩家分支）
            int sampleAt = tick.IndexOf("if (!WeaponSetUnchanged(player))", StringComparison.Ordinal);
            int applyAfterSampleAt = sampleAt >= 0 ? tick.IndexOf("Apply(player, soulId);", sampleAt, StringComparison.Ordinal) : -1;
            Assert.True(sampleAt >= 0 && applyAfterSampleAt > sampleAt, "Tick 必须先比采样再重建");
            // 收集侧排除玩家本体蒙皮网格与自建挂件
            Assert.Contains("if (r is SkinnedMeshRenderer) continue;", src);
            Assert.Contains("GetComponentInParent<DdMorphPart>()", src);
        }

        // ============================================================================================
        // ④ 器武魂个性色数据锁（tint_rgb 补色单）
        // ============================================================================================

        [Fact]
        public void WuhunCsv_AllTwentyVesselRowsCarryLegalTintRgb()
        {
            string[] lines = ReadSource("data", "wuhun.csv").Split('\n');
            int nonEmptyLines = 0;
            for (int i = 0; i < lines.Length; i++) if (lines[i].Length > 0) nonEmptyLines++;
            Assert.Equal(57, nonEmptyLines); // 表头 + 56 行（本波只改第 8 列，行数不变）

            string[] header = lines[0].Split('|');
            int tintCol = Array.IndexOf(header, "tint_rgb");
            Assert.True(tintCol > 0, "wuhun.csv 表头缺 tint_rgb 列（列位置漂移，本锁需同步）");
            Assert.Equal(11, header.Length);

            int vesselRows = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0) continue;
                string[] c = line.Split('|');
                Assert.Equal(11, c.Length);
                if (c[1] != "weapon") continue;
                vesselRows++;

                string tint = c[tintCol];
                Assert.False(string.IsNullOrEmpty(tint), c[0] + " 的 tint_rgb 不得为空（防将来再清空；本波补色单锁）");
                Assert.Matches("^#[0-9A-F]{6}$", tint); // 大写 #RRGGBB，必须过 FourCsvValidator.IsHexColor
                // 禁纯白/纯黑/过暗：相对亮度须在 0.5~0.92（×0.8 光膜强度后夜里可见但不刺眼）
                float lum = RelativeLuminance(tint);
                Assert.True(lum >= 0.5f && lum <= 0.92f, c[0] + " 的 tint " + tint + " 亮度 " + lum.ToString("0.000") + " 越界（0.5~0.92）");
                // 只动第 8 列：其余列形状锁（two_handed / base_panel_mult / growth_mult / form_kit）
                bool twoHanded = c[0] == "W19" || c[0] == "W20" || c[0] == "W21";
                Assert.Equal(twoHanded ? "1" : "0", c[4]);
                Assert.Equal(twoHanded ? "1.35" : "1.00", c[5]);
                Assert.Equal(twoHanded ? "1.25" : "1.00", c[6]);
                Assert.Equal("", c[8]); // form_kit 仍必须留空（仅 beast/boss 可填）
            }
            Assert.Equal(20, vesselRows); // W01-W08/W10-W13/W15-W18/W19-W22
        }

        [Fact]
        public void TintFor_VesselSoulsReturnTableColorsNotFallback()
        {
            // 补色后器武魂不再回落默认暖沙色 #F28C73；逐魂等于表内 tint_rgb
            Assert.Equal("#7FD4FF", BeastFormRules.TintFor("W01").ToHexRgb());
            Assert.Equal("#7FA8FF", BeastFormRules.TintFor("W18").ToHexRgb());
            Assert.Equal("#FFB37F", BeastFormRules.TintFor("W22").ToHexRgb());

            WuhunData.EnsureLoaded();
            int vessel = 0;
            foreach (WuhunDef def in WuhunData.Embedded)
            {
                if (def.Category != "weapon") continue;
                vessel++;
                Assert.False(string.IsNullOrEmpty(def.TintRgb), def.Id + " 内嵌表缺 tint_rgb（与 CSV parity 会红）");
                BeastTint parsed;
                Assert.True(BeastTint.TryParseHex(def.TintRgb, out parsed), def.Id + " tint_rgb 不可解析");
                BeastTint viaRule = BeastFormRules.TintFor(def.Id);
                Assert.Equal(parsed.R, viaRule.R, 6);
                Assert.Equal(parsed.G, viaRule.G, 6);
                Assert.Equal(parsed.B, viaRule.B, 6);
                Assert.NotEqual("#F28C73", viaRule.ToHexRgb()); // 不得再落到默认暖沙色
            }
            Assert.Equal(20, vessel);
        }

        private static float RelativeLuminance(string hex)
        {
            string s = hex.TrimStart('#');
            float r = Convert.ToInt32(s.Substring(0, 2), 16) / 255f;
            float g = Convert.ToInt32(s.Substring(2, 2), 16) / 255f;
            float b = Convert.ToInt32(s.Substring(4, 2), 16) / 255f;
            return 0.2126f * r + 0.7152f * g + 0.0722f * b;
        }

        // ---------- helpers ----------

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

        /// <summary>守卫块切取委托 tests/SourceLockKit.cs 单源：先剥注释（靶面口径不变）再按字面量感知配平，旧「掩码 + 裸计数」两步等价收敛为一步。</summary>
        private static string ExtractGuardedBlock(string text, string signature)
        {
            return SourceLockKit.ExtractBracedBlockAfter(StripComments(text), signature, "守卫签名");
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        /// <summary>
        /// 按花括号配平切方法体；签名不存在或花括号不闭合时显式失败（不静默返回空串）。
        /// N-7：配平已收敛到 <see cref="SourceLockKit.ExtractMethodBody"/> 单源（跳过字面量/注释里的花括号），
        /// 方法体里出现含 { } 的诊断串不会提前截断（曾造成假红，已由 MF 变异钉住）。
        /// </summary>
        private static string ExtractMethodBody(string text, string signature)
        {
            // 本文件的历史前提必须原样保留：靶面先剔注释（注释里写同样字样不得满足锁）。
            // 花括号配对单源在 tests/SourceLockKit.cs（字符串/char 字面量内的花括号不再参与配对）。
            return SourceLockKit.ExtractMethodBody(StripComments(text), signature);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
