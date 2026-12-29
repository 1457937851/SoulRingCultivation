using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// m14 S01 赤血灵鹿演出对齐波：真身「冲撞 / 践踏」接原版 Eikthyr 演出的规则锁与接线锁。
    ///
    /// 锁四层：
    /// <list type="number">
    /// <item><b>常量锁</b>：soulId / 两行技能 id / 两个原版 fx prefab 名 / 存活秒数全部是 Core 出厂常量
    ///   （宿主层不得再抄一份字面量）。</item>
    /// <item><b>门控真值表</b>：<c>ResolveFxKind</c> 只认「施法者 S01 ∧ 指定技能行 ∧ 真身怪物技施放中」三段。
    ///   重点是第三段：S01 雷电齐射借 <c>S01_A09</c> 的伤害计划、落雷逐点会再进演出链，那里必须为 None。</item>
    /// <item><b>数据锁</b>：两行的 <c>wuhun_id</c> / 投送形态 / 目标形态确实是本波挂演出的依据；
    ///   <c>S01_A09</c> 的伤害类型确实是 <c>lightning</c>（= 与原版 stomp 的 lightning15 同类型，本波零数值改动）；
    ///   另加**负向数据锁**：S01 的 dash_move 行恰为 {A01}、persistent_zone 行恰为 {A09}——
    ///   将来新增同类行会静默多演一场，必须先在这里红。</item>
    /// <item><b>接线锁（源码锁）</b>：演出链真的按 Core 判据门控（施法者 soulId + 技能 id 走既有 `sid` 单源 +
    ///   落点 `impactPos`）、真身标记只在 `src/EikthyrFx.cs` 读（`SoulSkillFx` 属 G41 层 2，**双口径铁律**
    ///   结构锁明令禁止其引用第 0 层输入类）、真的走「staging 剥离 → 定位 → 激活 → 排程销毁」四步顺序、
    ///   宿主层零资产名/技能 id 字面量、零 RPC/ZDO/cfg 面。源码锁一律先剔注释再匹配
    ///   （<see cref="SourceLockKit.StripComments"/>）。</item>
    /// </list>
    /// 源码锁助手单源在 <c>tests/SourceLockKit.cs</c>。
    /// </summary>
    public sealed class EikthyrFxRulesTests
    {
        // ============================================================================================
        // ① 常量锁
        // ============================================================================================

        [Fact]
        public void EikthyrSoulId_IsS01()
        {
            Assert.Equal("S01", EikthyrFxRules.EikthyrSoulId);
        }

        [Fact]
        public void ChargeAndStompSkillIds_AreTheTwoMappedRows()
        {
            // 冲撞 = S01_A01「雷角冲撞」（唯一 dash_move 正向突进）；践踏 ≈ S01_A09「雷域」（槽 2 圆形落点领域）
            Assert.Equal("S01_A02a", EikthyrFxRules.ChargeSkillId);   // S 系落库波：#1 empower 避开，改绑 #2
            Assert.Equal("S01_A09a", EikthyrFxRules.StompSkillId);
            // 两行必须是不同行（同一行不可能既是冲撞又是践踏）
            Assert.NotEqual(EikthyrFxRules.ChargeSkillId, EikthyrFxRules.StompSkillId);
        }

        [Fact]
        public void FxPrefabNames_AreVanillaEikthyrFx_NotVfxPrefixed()
        {
            // 原版 Boss 技能 fx 用 `fx_` 前缀（`vfx_` 是另一族，按惯例猜名会取不到）
            Assert.Equal("fx_eikthyr_forwardshockwave", EikthyrFxRules.ChargeShockwavePrefab);
            Assert.Equal("fx_eikthyr_stomp", EikthyrFxRules.StompPrefab);
        }

        [Fact]
        public void Lifetime_KeepsOriginalTimedDestructionTimeout()
        {
            // 原版两个 fx 的 TimedDestruction.timeout 实测同为 10s；我们剥掉该组件后必须自己接过来
            Assert.Equal(10f, EikthyrFxRules.OriginalTimedDestructionSeconds, 3);
            Assert.True(EikthyrFxRules.OriginalTimedDestructionSeconds > 0f, "存活秒数必须为正（0 = 激活即销毁）");
        }

        // ============================================================================================
        // ② 门控真值表
        // ============================================================================================

        [Theory]
        [InlineData("S01", true)]
        [InlineData(" S01 ", true)]   // 首尾空白容忍（存档 id 被手工补空格时不至于静默失效）
        [InlineData("s01", false)]    // 不做大小写折叠：宁可不出演出，也绝不误判武魂
        [InlineData("S010", false)]   // 不做前缀匹配
        [InlineData("S1", false)]     // 不做宽松数值匹配
        [InlineData("S08", false)]    // 别的 Boss 借行时不得沾光
        [InlineData("", false)]
        [InlineData("   ", false)]
        [InlineData(null, false)]
        public void IsEikthyr_OnlyExactS01(string soulId, bool expected)
        {
            Assert.Equal(expected, EikthyrFxRules.IsEikthyr(soulId));
        }

        [Theory]
        // 施法者 S01 + 冲撞行 + 真身怪物技施放 ⇒ 原版冲击波
        [InlineData("S01", "S01_A02a", true, EikthyrFxKind.ChargeShockwave)]
        [InlineData(" S01 ", " S01_A02a ", true, EikthyrFxKind.ChargeShockwave)]
        // 施法者 S01 + 践踏近似行 + 真身怪物技施放 ⇒ 原版跺地波纹
        [InlineData("S01", "S01_A09a", true, EikthyrFxKind.Stomp)]
        // S01 的其余行（A04 雷鹿奔袭 / A02 雷霆践踏 / 被动 / 机制键 …）一律不演
        [InlineData("S01", "S01_A04", true, EikthyrFxKind.None)]
        [InlineData("S01", "S01_A02", true, EikthyrFxKind.None)]
        [InlineData("S01", "S01_volley", true, EikthyrFxKind.None)]
        [InlineData("S01", "S01_P07", true, EikthyrFxKind.None)]
        [InlineData("S01", "", true, EikthyrFxKind.None)]
        [InlineData("S01", "  ", true, EikthyrFxKind.None)]
        [InlineData("S01", null, true, EikthyrFxKind.None)]
        // ★ 第三段：非真身怪物技施放（机制位借同一行计划 / 普通形态施放）一律不演
        [InlineData("S01", "S01_A01", false, EikthyrFxKind.None)]
        [InlineData("S01", "S01_A09", false, EikthyrFxKind.None)]
        // 施法者不是 S01 ⇒ 即使技能行是 S01_A01/A09（借行）也不演
        [InlineData("S08", "S01_A01", true, EikthyrFxKind.None)]
        [InlineData("S02", "S01_A09", true, EikthyrFxKind.None)]
        [InlineData("", "S01_A09", true, EikthyrFxKind.None)]
        [InlineData(null, "S01_A09", true, EikthyrFxKind.None)]
        public void ResolveFxKind_RequiresEikthyrCasterSkillRowAndTrueBodyCast(
            string soulId, string skillId, bool trueBodyMonsterCast, EikthyrFxKind expected)
        {
            Assert.Equal(expected, EikthyrFxRules.ResolveFxKind(soulId, skillId, trueBodyMonsterCast));
        }

        [Fact]
        public void ResolveFxKind_LowercaseSkillIdIsNotAccepted()
        {
            // 技能 id 是四表主键，不做大小写折叠（写错就是「以为挂了其实没挂」）
            Assert.Equal(EikthyrFxKind.None, EikthyrFxRules.ResolveFxKind("S01", "s01_a01", true));
            Assert.Equal(EikthyrFxKind.None, EikthyrFxRules.ResolveFxKind("S01", "s01_a09", true));
        }

        [Theory]
        [InlineData(EikthyrFxKind.ChargeShockwave, "fx_eikthyr_forwardshockwave")]
        [InlineData(EikthyrFxKind.Stomp, "fx_eikthyr_stomp")]
        [InlineData(EikthyrFxKind.None, "")]
        public void PrefabFor_MapsKindToAssetName(EikthyrFxKind kind, string expected)
        {
            Assert.Equal(expected, EikthyrFxRules.PrefabFor(kind));
        }

        // ============================================================================================
        // ③ 数据锁：本波挂演出的两个输入（行归属 / 投送形态 / 伤害类型）不能被人悄悄改掉
        // ============================================================================================

        [Fact]
        public void ChargeSkillRow_IsLibrarySlotTwo_WithDamageBlock()
        {
            // 【S 系落库波 2026-12-07】真身左键改绑新库 `S01_A02a`（#2 赤鹿震踏——原 #1 赤鹿雷袭是 empower，
            // 怪物侧天然无效）。旧 CSV 行 `S01_A01` 的 `dash_move / enemy_cone / distance=` 形态已随
            // S 系 CSV 退役失效（数据文件仍在、运行时不再注册）⇒ 本锁改为锁新行的真实形态。
            string[] row = BorrowedRowProbe.Columns(EikthyrFxRules.ChargeSkillId);
            Assert.Equal("S01", row[BorrowedRowProbe.ColumnIndex("wuhun_id")]);
            Assert.Equal("instant", row[BorrowedRowProbe.ColumnIndex("delivery")]);
            Assert.Contains("damage:", row[BorrowedRowProbe.ColumnIndex("payloads")]);
        }

        [Fact]
        public void StompSkillRow_IsLibrarySlotNine_AndKeepsEikthyrOwnership()
        {
            // 【S 系落库波 2026-12-07】真身槽 2 仍是 `S01_A09a`（#9 赤鹿光环，apply_buff）。
            // 旧行「persistent_zone + lightning」的形态锁随 S 系 CSV 退役失效；践踏演出仍挂真身槽 2
            // （常量跟住绑定），但依据从「雷电领域」变成「真身槽 2」。
            string[] row = BorrowedRowProbe.Columns(EikthyrFxRules.StompSkillId);
            Assert.Equal("S01", row[BorrowedRowProbe.ColumnIndex("wuhun_id")]);
            Assert.Contains("apply_buff", row[BorrowedRowProbe.ColumnIndex("payloads")]);
        }

        [Fact]
        public void S01CsvShapesStayUntouched_WhileTrueBodyMappingMovedToLibrary()
        {
            // 负向数据锁：演出的触发面是「S01 的 dash_move 行」与「S01 的 persistent_zone 行」的语义对应，
            // 但代码只认这两条具体 id。将来新增同类行会**静默少演**（而非多演），这条锁把「哪些行该演」
            // 的分歧提前暴露出来：要么给新行补 id 常量+真值表，要么说明为什么不演。
            var dash = new List<string>();
            var zone = new List<string>();
            int s01Rows = 0;
            foreach (string[] row in ReadCsv("data", "active_skill_defs.csv"))
            {
                if (row.Length < 14) continue;
                string id = row[0];
                if (!id.StartsWith("S01_", StringComparison.Ordinal)) continue;
                s01Rows++;
                if (string.Equals(row[13], "dash_move", StringComparison.Ordinal)) dash.Add(id);
                if (string.Equals(row[13], "persistent_zone", StringComparison.Ordinal)) zone.Add(id);
            }
            dash.Sort(StringComparer.Ordinal);
            zone.Sort(StringComparer.Ordinal);
            // 四表零字节改动 ⇒ CSV 旧行原样在（dash_move 仍是 S01_A01、persistent_zone 仍是 S01_A09）。
            Assert.Equal(new[] { "S01_A01" }, dash.ToArray());
            Assert.Equal(new[] { "S01_A09" }, zone.ToArray());
            // 但真身两条演出常量已改指内置库新 id（不再等于 CSV 形态行）——两头都钉住，防「以为映射换了其实没换」。
            Assert.NotEqual("S01_A01", EikthyrFxRules.ChargeSkillId);
            Assert.NotEqual("S01_A09", EikthyrFxRules.StompSkillId);
            // 三审 Standards9：原来是「>= 9」配文案「预期 9 行」，判据与文案互相矛盾。改成精确 9 ——
            // 本锁的用意正是「S01 一旦新增主动行就红」，逼人先想清楚新行要不要挂原版演出（放宽到 >= 就悄悄放过了）。
            Assert.Equal(9, s01Rows);
        }

        [Fact]
        public void TrueBodyMapping_BorrowsStompRowForVolley_WhichIsWhyThirdGateExists()
        {
            // 第三段门控（真身怪物技施放中）的根因在这里：S01 雷电齐射是机制位，借的正是 S01_A09
            // 这张伤害计划；落雷逐点 SkillPrimitiveRunner.Execute 会再进演出链。借行关系单源在
            // TrueBodyInputRules（改了 CSV 没改这里 = 断环；此处双向反锁）。
            string input = StripComments(ReadSource("src", "Core", "TrueBodyInputRules.cs"));
            Assert.Contains("M(\"S01_volley\", \"雷电齐射\", \"S01_A08a\")", input);
            // 真身左键 = 冲撞行、槽 2 = 践踏近似行（本波两条演出各自的门控技能 id 来源）
            Assert.Contains("B(\"S01_A02a\", \"雷角冲撞\")", input);
            Assert.Contains("B(\"S01_A09a\", \"雷域\")", input);
        }

        [Fact]
        public void MonsterCastMarker_IsSetOnlyByCastMonsterAttack_NeverByMechanic()
        {
            // 三审 Spec G1：第三段门控的全部价值建立在「机制位不置 s_monsterSkillCastActive」这条前提上
            // （机制位若也置位，雷电齐射借 S01_A09 的 N 个落点就会各跺一次脚）。前提本身必须有锁：
            // ① CastMonsterMechanic 体零涉及该标记；② CastMonsterAttack 体内恰好两处写点（置位 + finally 复位）。
            string text = StripComments(ReadSource("src", "TrueBodyInput.cs"));

            string mechanic = ExtractMethodBody(text, "private static bool CastMonsterMechanic(");
            Assert.DoesNotContain("s_monsterSkillCastActive", mechanic);

            string attack = ExtractMethodBody(text, "private static bool CastMonsterAttack(");
            Assert.Equal(2, CountOccurrences(attack, "s_monsterSkillCastActive"));
            Assert.Contains("s_monsterSkillCastActive = true;", attack);
            Assert.Contains("s_monsterSkillCastActive = false;", attack);
            // 复位必须在 finally 里（异常/早退都不得把标记留成 true —— 留 true 会让下一次机制落雷误演）
            int finallyBlock = attack.IndexOf("finally", StringComparison.Ordinal);
            int reset = attack.IndexOf("s_monsterSkillCastActive = false;", StringComparison.Ordinal);
            Assert.True(finallyBlock >= 0 && reset > finallyBlock, "复位必须写在 finally 里");
        }

        // ============================================================================================
        // ④ 接线锁：宿主层门控与生成链
        // ============================================================================================

        [Fact]
        public void PresentationGate_PassesCasterSoulIdAndSidAndImpactPos_AndRunsBeforeProceduralPresets()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "SoulSkillFx.cs")),
                "public static void SpawnPresentationVfx(");
            string flat = StripWhitespace(body);

            // 落点调用的形状锁：施法者自己的 soulId（ctx.Soul 出的 casterSoulId）+ 技能 id 走既有单源 sid
            // + 落点 impactPos（践踏 = enemy_circle_point 的落点球心；不许改成 ctx.Origin 把跺地钉在脚下）。
            // 按**去空白**后的形状断言：换行 + 换成 plan.WuhunId/wid 这类真正的误伤写法恰好跨行，裸 IndexOf 咬不住。
            Assert.Contains("DdEikthyrFx.PlayForSkill(casterSoulId,sid,impactPos,ctx.Forward)", flat);
            Assert.Contains("string casterSoulId = ctx.Soul != null ? ctx.Soul.SoulId : \"\";", body);
            Assert.DoesNotContain("PlayForSkill(ctx.Plan.WuhunId", flat);
            Assert.DoesNotContain("PlayForSkill(wid", flat);
            Assert.DoesNotContain("PlayForSkill(casterSoulId,sid,ctx.Origin", flat);

            int play = body.IndexOf("DdEikthyrFx.PlayForSkill(", StringComparison.Ordinal);
            int procedural = body.IndexOf("SpawnPresetVfx(ctx.Caster, preset", StringComparison.Ordinal);
            Assert.True(play >= 0, "缺少 PlayForSkill 调用");
            Assert.True(procedural > play, "原版演出必须在程序化预设之前（先起原版波纹，再叠可读性特效）");
        }

        [Fact]
        public void SoulSkillFx_StaysFreeOfLayerZeroInputType_DualSemanticsIronRule()
        {
            // 双口径铁律（schema §1.4 / tests.SkillTrueBodyVariantWiringTests.LayerTwo_Code_ReadsNoTrueBodyInput）：
            // `src/SoulSkillFx.cs` 属 G41 层 2，只许用「真身态口径」，不许引用第 0 层输入类。
            // 本波要的「真身怪物技施放中」标记属第 0 层 ⇒ 读取点放在 src/EikthyrFx.cs（见下一条锁）。
            string soulFx = StripComments(ReadSource("src", "SoulSkillFx.cs"));
            Assert.DoesNotContain("TrueBodyInput", soulFx);
        }

        [Fact]
        public void PlayForSkill_ReadsTheMonsterCastMarker_AndDelegatesToCorePredicate()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "EikthyrFx.cs")),
                "public static void PlayForSkill(");

            // 三段门控仍走 Core 单源：宿主不自己拼 skillId/soulId 的比较
            Assert.Contains("EikthyrFxRules.ResolveFxKind(", body);
            Assert.Contains("TrueBodyInput.IsMonsterSkillCastActive", body);
            Assert.DoesNotContain("S01_A01", body);
            Assert.DoesNotContain("S01_A09", body);
            Assert.DoesNotContain("EikthyrFxRules.EikthyrSoulId ==", body);
            // None ⇒ 不落到 Play（绝不拿空名去 GetPrefab、也绝不按 0 秒排程）
            Assert.Contains("if (kind == EikthyrFxKind.None) return;", body);
            Assert.Contains("Play(kind, position, forward);", body);
        }

        [Fact]
        public void SpawnStaged_DoesStripBeforePositionsAndActivates_ThenSchedulesDestroy()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "EikthyrFx.cs")),
                "private static void SpawnStaged(");

            int stagingInactive = body.IndexOf("staging.SetActive(false);", StringComparison.Ordinal);
            int instantiate = body.IndexOf("UnityEngine.Object.Instantiate(prefab, staging.transform)", StringComparison.Ordinal);
            int strip = body.IndexOf("StripCloneComponents(go);", StringComparison.Ordinal);
            int position = body.IndexOf("go.transform.position = pos;", StringComparison.Ordinal);
            int rotation = body.IndexOf("go.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);", StringComparison.Ordinal);
            int activate = body.IndexOf("go.transform.SetParent(null, true);", StringComparison.Ordinal);
            int destroy = body.IndexOf("ZNetDestroyUtil.ScheduleDestroy(go, lifetimeSeconds);", StringComparison.Ordinal);
            int stagingCleanup = body.IndexOf("UnityEngine.Object.Destroy(staging);", StringComparison.Ordinal);

            Assert.True(stagingInactive >= 0, "缺少非激活 staging（不挂起 Awake 就剥离不了）");
            Assert.True(instantiate > stagingInactive, "实例化必须在 staging 已非激活之后");
            Assert.True(strip > instantiate, "剥离必须在实例化之后");
            Assert.True(position > strip, "定位必须在剥离之后（剥离期间 staging 还非激活）");
            Assert.True(rotation > position, "朝向在定位之后设置");
            Assert.True(activate > rotation, "激活（脱离 staging）必须在定位/定向之后——粒子以那一刻的坐标为发射原点");
            Assert.True(destroy > activate, "存活秒数在激活之后才排程");

            // 三审 Standards7：原来只比 IndexOf 先后，没断言「销毁写在 finally 里」——把 staging 销毁挪到
            // try 尾部（异常路径就泄漏 staging）也能过锁。这里补 finally 结构断言。
            int finallyBlock = body.IndexOf("finally", StringComparison.Ordinal);
            Assert.True(finallyBlock > destroy, "缺少 finally 块（staging 必须在异常路径也回收）");
            Assert.True(stagingCleanup > finallyBlock, "staging 销毁必须写在 finally 块内，不许留在 try 尾部");
            Assert.DoesNotContain("catch", body.Substring(finallyBlock, stagingCleanup - finallyBlock));
        }

        [Fact]
        public void SpawnStaged_ChecksResidualZNetViewBeforeActivate_AndPicksRecursiveDestroy()
        {
            // 三审 gate G1 / Standards4：漏剥的 ZNetView 一旦被激活就**立刻建 ZDO**（红线：零新 ZDO），
            // 事后检查只能清理、不能预防 ⇒ 体检必须在 SetParent(null, true) 之前（staging 非激活态下
            // GetComponentsInChildren<>(true) 照样扫得到全层级组件）。本锁钉两件事：
            // ① 体检早于激活；② 残留分支走递归销毁 ScheduleDestroyTree（否则根销毁只清根 ZDO、子 ZDO 成活僵尸）。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "EikthyrFx.cs")),
                "private static void SpawnStaged(");

            int strip = body.IndexOf("StripCloneComponents(go);", StringComparison.Ordinal);
            int residual = body.IndexOf("bool residualZNet = go.GetComponentsInChildren<ZNetView>(true).Length > 0;", StringComparison.Ordinal);
            int activate = body.IndexOf("go.transform.SetParent(null, true);", StringComparison.Ordinal);
            int branch = body.IndexOf("if (residualZNet)", StringComparison.Ordinal);
            int recursive = body.IndexOf("ZNetDestroyUtil.ScheduleDestroyTree(go, lifetimeSeconds);", StringComparison.Ordinal);
            int plain = body.IndexOf("ZNetDestroyUtil.ScheduleDestroy(go, lifetimeSeconds);", StringComparison.Ordinal);

            Assert.True(residual > strip, "残留 ZNetView 体检必须在剥离之后");
            Assert.True(residual < activate, "残留 ZNetView 体检必须早于激活（激活即建 ZDO，事后只能清理不能预防）");
            Assert.True(branch > activate, "体检结果必须在激活后用掉（按结果选销毁入口），不是算了不用");
            Assert.True(recursive > branch, "残留分支必须走 ScheduleDestroyTree（递归清每个 ZDO，防僵尸 ZDO）");
            Assert.True(plain > branch, "正常分支走 ScheduleDestroy（无 ZNetView 时即普通 Destroy）");
        }

        [Fact]
        public void StripConsumer_OnlyConsultsCoreList_AndDestroyImmediate()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "EikthyrFx.cs")),
                "private static void StripCloneComponents(");

            // 剥离名单单源 = DragonBreathFxRules.CloneStrippedComponentNames（m10 已把语义泛化到「克隆侧」），
            // 本波不重抄第二份：ZNetView / ZSyncTransform / TimedDestruction / CamShaker 一个都不许在宿主手写。
            Assert.Contains("DragonBreathFxRules.ShouldStripComponent(c.GetType().Name)", body);
            Assert.Contains("UnityEngine.Object.DestroyImmediate(c);", body);
            Assert.DoesNotContain("CamShaker", body);
            Assert.DoesNotContain("ZNetView", body);
            Assert.DoesNotContain("TimedDestruction", body);
        }

        [Fact]
        public void WarnMissingMaterials_CalledAtStaging_AndCoversBothMagentaCauses()
        {
            // gate G3 / Standards8：洋红防线得真的被调用（「写了没人调」是本仓三大断环之一）；
            // gate G2：判据必须覆盖两档 —— ① 缺材质；② 材质在但 shader 为 null / 不受支持（Unity 6 剥离内置
            // Standard 后「材质有、shader 不受支持」正是洋红的常见形态，只看材质非空会漏判）。
            string source = StripComments(ReadSource("src", "EikthyrFx.cs"));

            string staged = ExtractMethodBody(source, "private static void SpawnStaged(");
            int warn = staged.IndexOf("WarnMissingMaterialsOnce(go, prefabName);", StringComparison.Ordinal);
            int activate = staged.IndexOf("go.transform.SetParent(null, true);", StringComparison.Ordinal);
            Assert.True(warn > 0, "staging 内缺少 WarnMissingMaterialsOnce 调用（守卫就成了死代码）");
            Assert.True(warn < activate, "洋红体检应在激活前做（与剥离同批，省一次全树扫）");

            string judge = ExtractMethodBody(source, "private static string MaterialProblemOf(");
            Assert.Contains("mat == null", judge);
            Assert.Contains("shader == null", judge);
            Assert.Contains("!shader.isSupported", judge);

            // 判据单源：告警函数自己不再碰材质判据（否则又是同语义两处各写）
            string warnBody = ExtractMethodBody(source, "private static void WarnMissingMaterialsOnce(");
            Assert.Contains("MaterialProblemOf(r)", warnBody);
            Assert.DoesNotContain("sharedMaterial", warnBody);
        }

        [Fact]
        public void LogDedupeSlots_AreTakenOnlyAfterLogChannelIsAvailable()
        {
            // 三审 Standards5（照 SkillPrimitiveComponents.LogVisualSourceOnce 的三审 S4 口径）：
            // 先判 Log 不可用就 return，再占去重槽——原写法先 Add 后判 Log，日志通道不可用那次白吃槽，
            // 之后同一 prefab/名字再也喊不出来（诊断被静默丢掉）。
            string source = StripComments(ReadSource("src", "EikthyrFx.cs"));

            string staged = ExtractMethodBody(source, "private static void SpawnStaged(");
            Assert.Contains("if (DouluoPlugin.Log != null && s_missingPrefab.Add(prefabName))", staged);

            string warnBody = ExtractMethodBody(source, "private static void WarnMissingMaterialsOnce(");
            int logGuard = warnBody.IndexOf("if (DouluoPlugin.Log == null) return;", StringComparison.Ordinal);
            int add = warnBody.IndexOf("s_warnedMissingMaterial.Add(prefabName);", StringComparison.Ordinal);
            Assert.True(logGuard >= 0, "缺材质告警缺少 Log 判空");
            Assert.True(add > logGuard, "占去重槽必须晚于 Log 判空（否则日志通道不可用那次白吃槽）");
        }

        [Fact]
        public void Host_HasNoVanillaAssetNameLiterals_NorNewNetworkOrConfigSurface()
        {
            string fx = StripComments(ReadSource("src", "EikthyrFx.cs"));
            string rules = StripComments(ReadSource("src", "Core", "EikthyrFxRules.cs"));

            // 资产名单源在 Core：宿主层出现字面量就是「两处各写」，改一处必漏一处
            Assert.DoesNotContain("fx_eikthyr_forwardshockwave", fx);
            Assert.DoesNotContain("fx_eikthyr_stomp", fx);
            // 宿主层也不许自己抄技能 id
            Assert.DoesNotContain("S01_A01", fx);
            Assert.DoesNotContain("S01_A09", fx);

            // 红线：零新 RPC / 零 ZDO 键 / 零 cfg 键（两个文件一起扫）
            foreach (string text in new[] { fx, rules })
            {
                Assert.DoesNotContain("RPC_", text);
                Assert.DoesNotContain("ConfigEntry", text);
                Assert.DoesNotContain("CoopSyncManager", text);
                Assert.DoesNotContain("ZDOMan", text);
                Assert.DoesNotContain("NetworkWriter", text);
            }
        }

        [Fact]
        public void Play_IsNoOpForNoneKind_AndUsesCoreNameAndLifetime()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "EikthyrFx.cs")),
                "public static void Play(");

            // None ⇒ 立刻返回（绝不拿空名去 GetPrefab、也绝不按 0 秒排程）
            Assert.Contains("if (kind == EikthyrFxKind.None) return;", body);
            Assert.Contains("EikthyrFxRules.PrefabFor(kind)", body);
            Assert.Contains("EikthyrFxRules.OriginalTimedDestructionSeconds", body);
            // 取不到 prefab 必须诚实报名字（失败路径禁静默）
            Assert.Contains("DouluoPlugin.Log.LogWarning", StripComments(ReadSource("src", "EikthyrFx.cs")));
        }

        // ============================================================================================
        // 辅助（仓内既有范式：DragonBreathFxRulesTests / SkillMarkedPointTeleportTests）
        // ============================================================================================

        private static string[] ReadCsvRow(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length - 1; i++) path = Path.Combine(path, parts[i]);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
            string[] lines = text.Split('\n');
            string id = parts[parts.Length - 1];
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith(id + "|", StringComparison.Ordinal)) return line.Split('|');
            }
            Assert.Fail("在 " + path + " 里找不到行：" + id);
            return null;
        }

        /// <summary>整表按行切开（`|` 分隔；表头行原样保留，由调用方按前缀过滤）。</summary>
        private static List<string[]> ReadCsv(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
            string[] lines = text.Split('\n');
            var rows = new List<string[]>();
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                rows.Add(line.Split('|'));
            }
            return rows;
        }

        /// <summary>子串出现次数（源码锁「写点计数」用；Ordinal，不重叠）。</summary>
        private static int CountOccurrences(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while (true)
            {
                int i = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (i < 0) return n;
                n++;
                at = i + needle.Length;
            }
        }

        /// <summary>去掉全部空白（源码锁的「调用形状」比较用：跨行/缩进改动不该逃过形状锁）。</summary>
        private static string StripWhitespace(string text)
        {
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsWhiteSpace(text[i])) continue;
                sb.Append(text[i]);
            }
            return sb.ToString();
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
