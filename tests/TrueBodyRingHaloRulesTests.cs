using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 波 truebody-halo（武魂真身贴背魂环）锁定测试：
    /// ① 纯规则：第 7 环索引、竖立贴背姿态常量区间、转速倍率/剩余比例/过渡权重的端点与钳位、档位过滤；
    /// ② 源码锁 · 姿态挂点唯一：真身光环分支长在 DdSoulRingOrbitController.SyncOrbitState 内（环 transform 的唯一所有者），
    ///    且排序必须是「先算光环权重 → 再判 wantGround → 最后写位姿」，禁另起 MonoBehaviour / 禁 Animator / 禁 _Cull；
    /// ③ 源码锁 · 喂入链：CoopSyncManager 每拍喂第 7 环、本地取精确 TrueBodyUntil、远端上升沿锚定一次（不每拍顶回满）、
    ///    条件不满足一律喂 false、退出/无环/离场三处清理、零新增 ZDO 键/RPC/cfg 键。
    /// 断言前统一先剔注释（仓库既有教训：注释里写着同样字样会误命中）；ExtractMethodBody 失败时内部 Assert 显式失败，
    /// 绝不静默通过（规避花括号截断债造成的假绿）。
    /// </summary>
    public sealed class TrueBodyRingHaloRulesTests
    {
        // ============================================================================================
        // ① 纯规则：常量与出厂口径
        // ============================================================================================

        [Fact]
        public void Constants_PinSeventhRingAndSanePoseRanges()
        {
            Assert.Equal(6, TrueBodyRingHaloRules.RingIndex);      // 第 7 环 = 索引 6（SkillSlotRules.TrueBodySlot=7）
            Assert.Equal(7, TrueBodyRingHaloRules.RequiredRingCount);
            // G7：出厂值精确锁（不用 InRange 放水）——端内实调后必须同步改本处与常量，两处一起动
            Assert.Equal(0.35f, TrueBodyRingHaloRules.BackOffsetMeters);
            Assert.Equal(1.15f, TrueBodyRingHaloRules.CenterHeightMeters);
            Assert.Equal(0.55f, TrueBodyRingHaloRules.RadiusMeters);
            Assert.Equal(0.45f, TrueBodyRingHaloRules.TransitionSec);
            Assert.Equal(32f, TrueBodyRingHaloRules.BaseSpinDegPerSec);
            Assert.Equal(8f, TrueBodyRingHaloRules.EndSpinMultiplier);
            // 端内拍板口径的绝对端点（防只改常量不改语义）：末期 = 8×32 = 256°/s
            Assert.Equal(256f, TrueBodyRingHaloRules.BaseSpinDegPerSec * TrueBodyRingHaloRules.EndSpinMultiplier, 3);
            // 竖立单环必须明显小于贴地同心环最外圈（PersistentRadiusBase + 8*step = 1.25m），否则读成"罩子"
            Assert.True(TrueBodyRingHaloRules.RadiusMeters < SoulRingOrbitTimeline.PersistentRadiusBaseMeters
                + 8f * SoulRingOrbitTimeline.PersistentRadiusStepMeters);
            // 竖立倾角 −90：网格 +Y 法线转到 −Z（朝向第三人称镜头一侧）；改这个常量即换可见面，禁在 Unity 层写字面量
            Assert.Equal(-90f, TrueBodyRingHaloRules.TiltDegrees);
            // G7 反向锁：姿态结构不得再带「权重」字段（生产零消费 = 写了没人读的断环）
            Assert.DoesNotContain("public float Weight { get; }", StripComments(ReadSource("src", "Core", "TrueBodyRingHaloRules.cs")));
        }

        // ============================================================================================
        // ② 纯规则：转速倍率（越接近结束越快）
        // ============================================================================================

        [Theory]
        [InlineData(1f, 1f)]        // 真身刚开始：基准转速
        [InlineData(0.5f, 4.5f)]    // 线性中点：1 + (8-1)*0.5
        [InlineData(0.25f, 6.25f)]  // 3/4 处：1 + 7*0.75
        [InlineData(0f, 8f)]        // 末期：EndSpinMultiplier 倍
        [InlineData(-1f, 8f)]       // 越界钳到 0
        [InlineData(2f, 1f)]        // 越界钳到 1
        public void SpinMultiplier_LinearFromBaseToEndMultiplier(float remainingFrac, float expected)
        {
            Assert.Equal(expected, TrueBodyRingHaloRules.SpinMultiplier(remainingFrac), 4);
        }

        [Fact]
        public void SpinMultiplier_IsMonotonicAndNeverFasterAfterClamp()
        {
            float previous = float.MaxValue;
            for (int i = 0; i <= 20; i++)
            {
                float frac = i / 20f;
                float m = TrueBodyRingHaloRules.SpinMultiplier(frac);
                Assert.True(m <= previous + 1e-4f, "剩余比例越大倍率必须越小（越接近结束越快）");
                Assert.InRange(m, 1f, TrueBodyRingHaloRules.EndSpinMultiplier);
                previous = m;
            }
            // NaN 输入钳 0（=末期最快档），绝不把 NaN 传进转速
            Assert.Equal(TrueBodyRingHaloRules.EndSpinMultiplier, TrueBodyRingHaloRules.SpinMultiplier(float.NaN), 4);
        }

        [Fact]
        public void SpinMultiplier_EndMultiplierBelowOneIsClampedToBase()
        {
            // 端内把 EndSpinMultiplier 调 <1 时不得出现"越到结束越慢"的反直觉；
            // 出厂值 8 保证过渡口径（32°/s → 256°/s，2026-12-01 尘端内拍板由 3 上调）
            Assert.Equal(TrueBodyRingHaloRules.BaseSpinDegPerSec, TrueBodyRingHaloRules.BaseSpinDegPerSec * TrueBodyRingHaloRules.SpinMultiplier(1f), 4);
            Assert.Equal(TrueBodyRingHaloRules.BaseSpinDegPerSec * TrueBodyRingHaloRules.EndSpinMultiplier,
                TrueBodyRingHaloRules.BaseSpinDegPerSec * TrueBodyRingHaloRules.SpinMultiplier(0f), 4);
            Assert.Equal(256f, TrueBodyRingHaloRules.BaseSpinDegPerSec * TrueBodyRingHaloRules.SpinMultiplier(0f), 3);
        }

        // ============================================================================================
        // ③ 纯规则：剩余比例（端点 + 越界 + 坏输入不产 NaN）
        // ============================================================================================

        [Theory]
        [InlineData(0f, 25f, 25f, 1f)]      // 刚开始
        [InlineData(12.5f, 25f, 25f, 0.5f)] // 一半
        [InlineData(25f, 25f, 25f, 0f)]     // 正好结束
        [InlineData(30f, 25f, 25f, 0f)]     // 已过期
        [InlineData(-5f, 25f, 25f, 1f)]     // 负时间钳到 1
        public void RemainingFrac_ClampsIntoUnitRange(float now, float endTime, float duration, float expected)
        {
            Assert.Equal(expected, TrueBodyRingHaloRules.RemainingFrac(now, endTime, duration), 5);
        }

        [Theory]
        [InlineData(0f, 25f, 0f, 1f)]               // 零时长：量不出比例 ⇒ 保守按刚开始（基准转速，不得全程狂转）
        [InlineData(0f, 25f, -1f, 1f)]              // 负时长同上
        [InlineData(0f, 25f, float.NaN, 1f)]        // 坏 cfg 同上，且绝不产 NaN
        [InlineData(0f, 25f, float.PositiveInfinity, 1f)] // 无限时长 = 永远不会结束
        [InlineData(float.NaN, 25f, 25f, 0f)]       // NaN 时刻：按即将结束
        [InlineData(0f, float.NaN, 25f, 0f)]        // NaN 截止：按即将结束
        public void RemainingFrac_DegenerateInputsStayInRange(float now, float endTime, float duration, float expected)
        {
            Assert.Equal(expected, TrueBodyRingHaloRules.RemainingFrac(now, endTime, duration), 5);
        }

        // ============================================================================================
        // ④ 纯规则：进/出场 SmoothStep 权重
        // ============================================================================================

        [Theory]
        [InlineData(0f, 0.45f, 0f)]
        [InlineData(0.225f, 0.45f, 0.5f)] // SmoothStep(0.5) = 0.5
        [InlineData(0.45f, 0.45f, 1f)]
        [InlineData(9f, 0.45f, 1f)]
        [InlineData(-1f, 0.45f, 0f)]      // 负 elapsed 钳 0
        public void TransitionWeight_SmoothStepEndpoints(float elapsed, float total, float expected)
        {
            Assert.Equal(expected, TrueBodyRingHaloRules.TransitionWeight(elapsed, total), 5);
        }

        [Fact]
        public void TransitionWeight_ZeroOrBadTotalSnapsToTarget()
        {
            Assert.Equal(1f, TrueBodyRingHaloRules.TransitionWeight(0f, 0f), 5);
            Assert.Equal(1f, TrueBodyRingHaloRules.TransitionWeight(0f, -2f), 5);
            Assert.Equal(1f, TrueBodyRingHaloRules.TransitionWeight(0f, float.NaN), 5);
            // 全程单调不减、永不 NaN
            float previous = -1f;
            for (int i = 0; i <= 20; i++)
            {
                float w = TrueBodyRingHaloRules.TransitionWeight(i * 0.05f, TrueBodyRingHaloRules.TransitionSec);
                Assert.False(float.IsNaN(w));
                Assert.True(w >= previous - 1e-5f);
                Assert.InRange(w, 0f, 1f);
                previous = w;
            }
        }

        [Fact]
        public void Clamp01_MapsNaNToZeroInsteadOfPropagating()
        {
            Assert.Equal(0f, TrueBodyRingHaloRules.Clamp01(float.NaN));
            Assert.Equal(0f, TrueBodyRingHaloRules.Clamp01(-0.5f));
            Assert.Equal(1f, TrueBodyRingHaloRules.Clamp01(1.5f));
            Assert.Equal(0.25f, TrueBodyRingHaloRules.Clamp01(0.25f));
        }

        // ============================================================================================
        // ⑤ 纯规则：姿态派生（贴背竖立位姿在合理区间）
        // ============================================================================================

        [Fact]
        public void Evaluate_ReturnsHaloPoseFromSingleSource()
        {
            TrueBodyRingHaloPose pose = TrueBodyRingHaloRules.Evaluate(1f);
            Assert.Equal(TrueBodyRingHaloRules.CenterHeightMeters, pose.HeightMeters, 5);
            Assert.Equal(TrueBodyRingHaloRules.RadiusMeters, pose.RadiusMeters, 5);
            Assert.Equal(TrueBodyRingHaloRules.BackOffsetMeters, pose.BackOffsetMeters, 5);
            Assert.Equal(TrueBodyRingHaloRules.BaseSpinDegPerSec, pose.SpinDegPerSecond, 4);
            Assert.Equal(TrueBodyRingHaloRules.TiltDegrees, pose.TiltDegrees, 5);
        }

        [Fact]
        public void Evaluate_EndOfTrueBodySpinsThreeTimesFaster()
        {
            TrueBodyRingHaloPose start = TrueBodyRingHaloRules.Evaluate(1f);
            TrueBodyRingHaloPose end = TrueBodyRingHaloRules.Evaluate(0f);
            Assert.True(end.SpinDegPerSecond > start.SpinDegPerSecond);
            Assert.Equal(start.SpinDegPerSecond * TrueBodyRingHaloRules.EndSpinMultiplier, end.SpinDegPerSecond, 4);
            // 位置/半径/倾角不随剩余时间变化（只有转速变）
            Assert.Equal(start.HeightMeters, end.HeightMeters, 5);
            Assert.Equal(start.RadiusMeters, end.RadiusMeters, 5);
            Assert.Equal(start.TiltDegrees, end.TiltDegrees, 5);
        }

        // ============================================================================================
        // ⑥-b 纯规则：生长/消散编排（简报 §2.6：进场从 0 长大，退场 alpha 渐隐 + 轻微缩小）
        // ============================================================================================

        [Fact]
        public void ScaleFraction_GrowingStartsFromZeroAndReachesFull()
        {
            // 进场：“从小变大生长出现”——权重 0 时缩放占比必须恰为 0（贴地环「瞬间消失」的数值根据），
            // 而不是从 1 缩放到 0（否则就会看到“已有大小滑过来”）。
            Assert.Equal(0f, TrueBodyRingHaloRules.ScaleFraction(0f, true), 5);
            Assert.Equal(1f, TrueBodyRingHaloRules.ScaleFraction(1f, true), 5);
            Assert.Equal(0.5f, TrueBodyRingHaloRules.ScaleFraction(0.5f, true), 5);
            // 单调递增（不抖）
            float previous = -1f;
            for (int i = 0; i <= 20; i++)
            {
                float s = TrueBodyRingHaloRules.ScaleFraction(i / 20f, true);
                Assert.True(s >= previous - 1e-5f);
                previous = s;
            }
        }

        [Fact]
        public void ScaleFraction_FadingKeepsFadeShrinkFloor()
        {
            // 退场：“渐变消散（alpha 渐隐，可伴随轻微缩小）”——权重 0 时不得缩到 0（否则读成“喏一下消失”），
            // 而是停在 FadeShrinkFloor（0.75）。
            Assert.Equal(1f, TrueBodyRingHaloRules.ScaleFraction(1f, false), 5);
            Assert.Equal(TrueBodyRingHaloRules.FadeShrinkFloor, TrueBodyRingHaloRules.ScaleFraction(0f, false), 5);
            Assert.Equal(0.75f, TrueBodyRingHaloRules.FadeShrinkFloor);
            // 退场段全程 ∈ [floor, 1]；权重递减（消散推进）时缩放单调不增
            float previous = float.MaxValue;
            for (int i = 20; i >= 0; i--)
            {
                float s = TrueBodyRingHaloRules.ScaleFraction(i / 20f, false);
                Assert.InRange(s, TrueBodyRingHaloRules.FadeShrinkFloor, 1f);
                Assert.True(s <= previous + 1e-5f);
                previous = s;
            }
        }

        [Fact]
        public void ScaleFraction_EntryAndExitShareEndpointsAtWeightOne()
        {
            // 端点连续：权重=1 时进场/退场幂一模一样（否则“进场末帧→退场首帧”会瞬跳）
            Assert.Equal(TrueBodyRingHaloRules.ScaleFraction(1f, true), TrueBodyRingHaloRules.ScaleFraction(1f, false), 5);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(-3f)]
        [InlineData(3f)]
        [InlineData(float.PositiveInfinity)]
        public void ScaleFraction_BadWeightStaysFiniteAndInRange(float weight)
        {
            foreach (bool growing in new[] { true, false })
            {
                float s = TrueBodyRingHaloRules.ScaleFraction(weight, growing);
                Assert.False(float.IsNaN(s));
                Assert.InRange(s, 0f, 1f);
            }
            // 越界钳位：与 Clamp01 同口径
            Assert.Equal(0f, TrueBodyRingHaloRules.ScaleFraction(-3f, true), 5);
            Assert.Equal(1f, TrueBodyRingHaloRules.ScaleFraction(3f, true), 5);
        }

        [Fact]
        public void Evaluate_NeverReturnsNonFiniteSpinOnBadRemainingFrac()
        {
            // 权重已从姿态结构移除（G7）；这里改为钉住「坏输入不进 Transform」：NaN 剩余比例也要给有限转速
            foreach (float frac in new[] { float.NaN, -5f, 5f, float.PositiveInfinity, float.NegativeInfinity })
            {
                TrueBodyRingHaloPose pose = TrueBodyRingHaloRules.Evaluate(frac);
                Assert.False(float.IsNaN(pose.SpinDegPerSecond));
                Assert.False(float.IsInfinity(pose.SpinDegPerSecond));
                Assert.InRange(pose.SpinDegPerSecond,
                    TrueBodyRingHaloRules.BaseSpinDegPerSec,
                    TrueBodyRingHaloRules.BaseSpinDegPerSec * TrueBodyRingHaloRules.EndSpinMultiplier);
            }
        }

        // ============================================================================================
        // ⑥ 纯规则：只覆盖器/辅助档（兽 / Boss 不覆盖）
        // ============================================================================================

        [Theory]
        [InlineData("W01")] // 单手近战
        [InlineData("W07")] // 弓
        [InlineData("W08")] // 弩
        [InlineData("W10")] // 法杖
        [InlineData("W11")] // 护甲
        [InlineData("W18")] // 盾
        [InlineData("W19")] // 双手
        [InlineData("W15")] // 辅助工具
        [InlineData("W16")] // 工匠锤
        [InlineData("W22")] // 辅助食物
        public void IsEligible_VesselAndSupportSoulsGetHalo(string soulId)
        {
            Assert.True(TrueBodyRingHaloRules.IsEligible(soulId, null), soulId + " 属器/辅助档，应覆盖贴背光环");
        }

        [Theory]
        [InlineData("B01", "beast")]
        [InlineData("B08", "beast")]
        [InlineData("B27", null)]   // 远端路径没有 category：靠 Classify 的 "B" 前缀兜底
        [InlineData("S01", "boss")]
        [InlineData("S08", null)]   // 远端路径同上
        public void IsEligible_BeastAndBossSoulsAreExcluded(string soulId, string category)
        {
            Assert.False(TrueBodyRingHaloRules.IsEligible(soulId, category), soulId + " 属兽/Boss 档，真身已有大型变身，不竖环");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void IsEligible_EmptySoulIdIsNotEligible(string soulId)
        {
            // 空 id 不得落到 Classify 的「未知按单手近战」宽松分支（无武魂 = 无真身可言）
            Assert.False(TrueBodyRingHaloRules.IsEligible(soulId, null));
        }

        [Fact]
        public void IsEligible_UnknownWeaponPrefixFallsBackToVesselLikeRepoConvention()
        {
            // 与 BeastScaleRules.IsVesselArchetype 同口径：未收录的 W 开头回落单手近战 ⇒ 覆盖
            Assert.True(TrueBodyRingHaloRules.IsEligible("W23", null));
            Assert.True(BeastScaleRules.IsVesselArchetype("W23", null));
            Assert.False(TrueBodyRingHaloRules.IsEligible("B29", null));
            Assert.False(BeastScaleRules.IsVesselArchetype("B29", null));
        }

        [Fact]
        public void IsEligible_MatchesArchetypeSingleSource()
        {
            // G6 源码锁：IsEligible 必须**转调**仓库器档唯一判定真源 ArchetypeRules.IsVessel
            // （ArchetypeRules.cs 注释明令禁在其它文件再写一份 switch），不得自己比枚举。
            string rules = StripComments(ReadSource("src", "Core", "TrueBodyRingHaloRules.cs"));
            string body = ExtractMethodBody(rules, "public static bool IsEligible(string soulId, string category)");
            Assert.NotEmpty(body);
            Assert.Contains("return ArchetypeRules.IsVessel(ArchetypeRules.Classify(soulId, category));", body);
            // 反向锁：不得再自写流派枚举比较（旧实现 archetype != Beast && archetype != Boss）
            Assert.DoesNotContain("WuhunArchetype.Beast", body);
            Assert.DoesNotContain("WuhunArchetype.Boss", body);
            // 空 id 守卫保留（Classify 对未知/空 id 回落单手近战，不挡就会被当成器档）
            Assert.Contains("if (string.IsNullOrEmpty(soulId)) return false;", body);

            // 行为等价（非源码）：IsEligible ≡ IsVessel∘Classify，逐 id 对账（含 9 个器档与兽/Boss）
            foreach (string id in new[] { "W01", "W07", "W08", "W10", "W11", "W15", "W16", "W18", "W19", "W22", "B01", "B08", "S01", "S08", "W23", "B29" })
            {
                Assert.Equal(ArchetypeRules.IsVessel(ArchetypeRules.Classify(id, null)),
                    TrueBodyRingHaloRules.IsEligible(id, null));
            }
            // 拍板 A 后 IsVessel 含辅助两档（9 档）——本条锁住「覆盖 = 器/辅助，不是只器」
            Assert.True(ArchetypeRules.IsVessel(WuhunArchetype.SupportTool));
            Assert.True(ArchetypeRules.IsVessel(WuhunArchetype.SupportFood));
            Assert.False(ArchetypeRules.IsVessel(WuhunArchetype.Beast));
            Assert.False(ArchetypeRules.IsVessel(WuhunArchetype.Boss));
            Assert.Equal(WuhunArchetype.SupportTool, ArchetypeRules.Classify("W15", null));
            Assert.Equal(WuhunArchetype.SupportFood, ArchetypeRules.Classify("W22", null));
        }

        // ============================================================================================
        // ⑦ 源码锁 · SoulRingVisual：光环分支挂在唯一所有者 SyncOrbitState 内
        // ============================================================================================

        [Fact]
        public void SourceLock_HaloBranchLivesInsideOrbitSyncInRequiredOrder()
        {
            string visual = StripComments(ReadSource("src", "SoulRingVisual.cs"));
            string sync = ExtractMethodBody(visual, "private void SyncOrbitState(");

            // ① 光环权重必须在 wantGround 判定之前算（否则光环态仍会切地面窄槽贴图/带心）
            int weightAt = sync.IndexOf("float haloWeight = UpdateTrueBodyHaloWeight();", StringComparison.Ordinal);
            int groundAt = sync.IndexOf("bool wantGround = !haloOn && pose.CollapseWeight >= GroundSwitchCollapseThreshold;", StringComparison.Ordinal);
            int poseAt = sync.IndexOf("transform.localRotation = localRot;", StringComparison.Ordinal);
            Assert.True(weightAt > 0, "SyncOrbitState 缺光环权重推进调用");
            Assert.True(groundAt > weightAt, "光环权重必须先于 wantGround 判定（权重→双态）");
            Assert.True(poseAt > groundAt, "位姿写入必须排在双态判定之后");

            // ② 姿态数值全部来自 Core（禁在 Unity 层另写一份高度/半径/偏移/转速/倾角）
            Assert.Contains("haloPose.HeightMeters", sync);
            Assert.Contains("haloPose.RadiusMeters", sync);
            Assert.Contains("haloPose.BackOffsetMeters", sync);
            Assert.Contains("haloPose.SpinDegPerSecond", sync);
            Assert.Contains("haloPose.TiltDegrees", sync);
            // ③ 剩余比例经 Core 纯函数（不做本地位运算/不硬编码末期转速）
            Assert.Contains("TrueBodyRingHaloRules.RemainingFrac(Time.time, _tbEndTime, _tbDuration)", sync);
            Assert.DoesNotContain("96f", sync);
            Assert.DoesNotContain("256f", sync);
            Assert.DoesNotContain("EndSpinMultiplier", sync);
            // ④ 竖立 = 绕局部 X 的 Core 倾角 × 绕自身法线自转（禁绕世界 Y 倾角）
            Assert.Equal(1, CountOf(sync, "Quaternion.Euler(haloPose.TiltDegrees, 0f, 0f) * Quaternion.Euler(0f, _tbYaw, 0f)"));
            // ⑤ 背后偏移逐轴反除（照 SpiritPhantom 先例），不能直接写 localPosition.z 的米值
            Assert.Contains("Mathf.Max(SoulRingOrbitTimeline.ParentScaleClampMin, Mathf.Abs(parentScale.z))", sync);
            // ⑥ 编排（简报 §2.6，尘端内目检追加裁决）：位置恒定 + 生长/消散，**绝不位移插值**
            //   正锁：位置直接赋值背心位；缩放乘 Core 的 ScaleFraction；透明度直接用权重
            Assert.Contains("localPos = new Vector3(0f, haloY, -backLocal);", sync);
            Assert.Contains("lsx = haloSx * haloScaleFraction;", sync);
            Assert.Contains("lsy = haloSy * haloScaleFraction;", sync);
            Assert.Contains("lsz = haloSz * haloScaleFraction;", sync);
            Assert.Contains("TrueBodyRingHaloRules.ScaleFraction(haloWeight, _tbActive)", sync);
            Assert.Contains("ApplyAlpha(haloWeight);", sync);
            //    反锁：任何「从贴地槽位滑到背心」的插值都会被回来（位置/缩放/朝向都不许与时间轴姿态混）
            Assert.DoesNotContain("Mathf.Lerp(localY, haloY", sync);
            Assert.DoesNotContain("-backLocal * haloWeight", sync);
            Assert.DoesNotContain("Mathf.Lerp(lsx, haloSx", sync);
            Assert.DoesNotContain("Quaternion.Slerp(localRot, haloRot", sync);
            Assert.DoesNotContain("Mathf.Lerp(pose.Alpha * _groundDimFactor, 1f, haloWeight)", sync);
            // ⑦ 探针回显：贴背期 YawDegrees 必须给盘面自转角（否则端内没有转速可读证据）
            Assert.Contains("public float YawDegrees { get { return _tbWeight > 0f ? _tbYaw : _yaw; } }", visual);
        }

        [Fact]
        public void SourceLock_HaloSuppressesConeRetargetSelfCheckAndOwnsAppliedPose()
        {
            // 裁决锁（rebase 9d19ecd→c23adb7 冲突点：真身光环 × 低环数腰位锥顶接力）
            string visual = StripComments(ReadSource("src", "SoulRingVisual.cs"));
            string sync = ExtractMethodBody(visual, "private void SyncOrbitState(");
            Assert.NotEmpty(sync);

            // ① 自检式点火在光环期必须跳过：否则光环结束后会残留一段把环从光环位拽回时间轴位的幽灵过渡，
            //    与「消散毕直接恢复贴地」的编排（简报 §2.6）相矛盾。
            Assert.Contains("else if (!haloOn && _hasConeTarget && _hasAppliedPose && pose.CollapseWeight <= 0f", sync);
            // 反锁：不带光环门的老写法回潮即红
            Assert.DoesNotContain("else if (_hasConeTarget && _hasAppliedPose && pose.CollapseWeight <= 0f", sync);
            // ② 注入式接力必须保留（宿主显式喂的旧环集位，丢了会让环数重建首帧跳变）
            Assert.Contains("if (_retargetPending)", sync);
            Assert.Contains("public void SeedConeRetarget(float fromHeightMeters, float fromRadiusMeters)", visual);
            Assert.Contains("public bool TryGetAppliedPose(out float heightMeters, out float radiusMeters)", visual);
            // ③ 光环期 applied* = 光环实际位（与探针真值同口径）
            Assert.Contains("appliedHeight = haloPose.HeightMeters;", sync);
            Assert.Contains("appliedRadius = haloPose.RadiusMeters * haloScaleFraction;", sync);
            int overrideAt = sync.IndexOf("appliedHeight = haloPose.HeightMeters;", StringComparison.Ordinal);
            int appliedWriteAt = sync.IndexOf("_appliedWorldHeight = appliedHeight;", StringComparison.Ordinal);
            Assert.True(overrideAt > 0, "光环期 applied 覆写缺失（重建取旧位会拿到时间轴位）");
            Assert.True(appliedWriteAt > overrideAt, "光环位必须在写回 _appliedWorld* 之前覆写");
            // ④ 探针分层：纯时轴赋值保留（他窗 SoulRingLowRingWaistTests 的不变式），光环分支内再改写为光环真值
            Assert.Contains("_lastWorldHeight = pose.HeightMeters;", sync);
            Assert.Contains("_lastWorldHeight = haloPose.HeightMeters;", sync);
            // ⑤ 光环分支仍独占渲染（不因接力而滑移）
            Assert.Contains("localPos = new Vector3(0f, haloY, -backLocal);", sync);
        }

        [Fact]
        public void SourceLock_HaloStateMachineKeepsEdgeOnlyTransitionAndSelfExpiry()
        {
            string visual = StripComments(ReadSource("src", "SoulRingVisual.cs"));

            string setter = ExtractMethodBody(visual, "public void SetTrueBodyHalo(bool active, float endTime, float duration)");
            Assert.NotEmpty(setter);
            // 只有第 7 环接受竖立姿态（非 7 环即使被误喂也无效）
            Assert.Contains("if (RingIndex != TrueBodyRingHaloRules.RingIndex) return;", setter);
            // 带过期 endTime 的 active 按关闭处理（防喂入滞后与帧内自清互推成振荡）
            Assert.Contains("if (active && endTime > Time.time)", setter);
            // G1 正向锁：过渡起点恰 2 处（active 边沿 + deactivate 边沿），两条边沿各自只发生一次
            Assert.Equal(2, CountOf(setter, "_tbTransitionStart = Time.time;"));
            int entryGuardAt = setter.IndexOf("if (!_tbActive)", StringComparison.Ordinal);
            int entryRestartAt = setter.IndexOf("_tbTransitionStart = Time.time;", StringComparison.Ordinal);
            Assert.True(entryGuardAt > 0, "进场过渡必须带「未在光环中」边沿守卫");
            Assert.True(entryRestartAt > entryGuardAt, "进场过渡起点必须在边沿守卫内（否则每拍喂入把过渡重置）");
            // G1 反向锁：deactivate 边沿必须被「已 active」守卫挡住——
            // 旧缺陷 `if (!_tbActive && _tbEndTime < 0f) return;` 会在回落期（_tbActive=false、_tbEndTime>=0）
            // 每拍重置过渡，把 0.45s 回落拖成几十秒。此断言防再引入。
            int deactivateGuardAt = setter.IndexOf("if (!_tbActive) return;", StringComparison.Ordinal);
            int deactivateRestartAt = setter.LastIndexOf("_tbTransitionStart = Time.time;", StringComparison.Ordinal);
            Assert.True(deactivateGuardAt > 0, "deactivate 边沿缺「已 active」守卫（回落会被每拍重置）");
            Assert.True(deactivateRestartAt > deactivateGuardAt, "deactivate 的过渡起点必须落在「已 active」守卫之后");
            Assert.DoesNotContain("_tbEndTime < 0f", setter);
            // 回落起点从实际权重快照（不弹跳）
            Assert.Contains("_tbOutFrom = _tbWeight;", setter);

            string tick = ExtractMethodBody(visual, "private float UpdateTrueBodyHaloWeight()");
            Assert.NotEmpty(tick);
            Assert.Contains("if (RingIndex != TrueBodyRingHaloRules.RingIndex || _tbEndTime < 0f) return 0f;", tick);
            // 到期自清：真身窗口过了（喂入迟到/停摆）不得把环钉死在竖立姿态
            Assert.Contains("if (_tbActive && Time.time >= _tbEndTime)", tick);
            // 回落走完才复位 -1（否则永远归不了零）
            Assert.Contains("if (weight <= 0f)", tick);
            Assert.Contains("_tbEndTime = -1f;", tick);
            // 过渡权重与倍率都走 Core 纯函数
            Assert.Contains("TrueBodyRingHaloRules.TransitionWeight(Time.time - _tbTransitionStart, TrueBodyRingHaloRules.TransitionSec)", tick);
            // 回落从「实际已显示权重」起算：浮起期间根本没显示过（权重 0）就不得在浮起落幕时弹跳
            Assert.Contains("_tbOutFrom = _tbWeight;", tick);
            Assert.Contains("weight = _tbOutFrom * (1f - t);", tick);
            // 浮起优先：浮起期间把进场过渡起点逐帧顺延（不在浮起期白消耗过渡时间）
            Assert.Contains("if (_tbActive) _tbTransitionStart = Time.time;", visual);
            // G2 位置锚点锁：权重归零必须发生在**浮起早退分支内**（屏幕上此刻是浮起姿态，光环实际权重=0），
            // 否则「真身在浮起中结束」会把冻结旧权重当回落起点，落幕弹跳。
            string floatBranch = ExtractBlockAfter(visual, "if (_floatStartTime >= 0f)");
            Assert.Contains("_tbWeight = 0f;", floatBranch);
            Assert.Contains("if (_tbActive) _tbTransitionStart = Time.time;", floatBranch);
            Assert.Contains("SyncFloatUpState();", floatBranch);
            // 归零处必须排在早退 return 之前（真写进 SyncFloatUpState 之后等于根本执行不到）
            int zeroAt = floatBranch.IndexOf("_tbWeight = 0f;", StringComparison.Ordinal);
            int returnAt = floatBranch.LastIndexOf("return;", StringComparison.Ordinal);
            Assert.True(zeroAt > 0 && zeroAt < returnAt, "_tbWeight = 0f 必须在浮起早退 return 之前");

            // 环 transform 的唯一所有者纪律：本波不新增 MonoBehaviour、不写 Animator、不写 _Cull
            Assert.Equal(1, CountOf(visual, "public void SetTrueBodyHalo("));
            Assert.DoesNotContain("Animator", visual);
            Assert.DoesNotContain("_Cull", visual);
            Assert.DoesNotContain("class DdTrueBodyHalo", visual);
        }

        // ============================================================================================
        // ⑦-b 源码锁 · 浮起通道必须显式复位水平朝向（H-1：竖立倾角不得泄漏进浮起通道）
        // ============================================================================================

        [Fact]
        public void SourceLock_FloatUpResetsHorizontalOrientationAndTiltStaysInHaloBranch()
        {
            // 缺陷 H-1（对抗找茬 P2）：SyncFloatUpState 从未写 localRotation，隐含前提「既有朝向=水平」；
            // 本波把第 7 环改成竖立后，光环在位时浮起该环（Order=7 ⇒ RingIndexForSkill=6）会“竖着飞”全程 4~5s。
            string visual = StripComments(ReadSource("src", "SoulRingVisual.cs"));
            string floatUp = ExtractMethodBody(visual, "private void SyncFloatUpState()");
            Assert.NotEmpty(floatUp);
            string sync = ExtractMethodBody(visual, "private void SyncOrbitState(");
            Assert.NotEmpty(sync);

            // ① 正向锁：浮起通道自己写回水平朝向（不再依赖“既有的就是水平”的隐含前提）
            Assert.Contains("transform.localRotation = Quaternion.Euler(0f, _yaw, 0f);", floatUp);
            // 复位必须与 localPosition 写在同一段（不靠早退分支里的其它写入兑现）
            int posAt = floatUp.IndexOf("transform.localPosition = new Vector3(0f, localY, 0f);", StringComparison.Ordinal);
            int rotAt = floatUp.IndexOf("transform.localRotation = Quaternion.Euler(0f, _yaw, 0f);", StringComparison.Ordinal);
            Assert.True(posAt > 0 && rotAt > posAt, "朝向复位必须紧跟在 localPosition 写之后（同一帧同一段）");
            // ② 反向锁：复位行之后不得再出现光环倾角（防倾角再次泄漏进浮起通道）
            string afterReset = floatUp.Substring(rotAt);
            Assert.DoesNotContain("haloPose.TiltDegrees", afterReset);
            Assert.DoesNotContain("TiltDegrees", floatUp);
            // ③ 点位锁：TiltDegrees 在整文件内只允许出现在光环分支（剔注释后计数恰 1，且位于 SyncOrbitState 内）
            Assert.Equal(1, CountOf(visual, "TiltDegrees"));
            Assert.Contains("haloPose.TiltDegrees", sync);
            Assert.DoesNotContain("TiltDegrees", floatUp);
            // 反向锁：别的通道不得再抄一份倾角写法
            Assert.DoesNotContain("Quaternion.Euler(SoulRingVisual", visual);
            Assert.DoesNotContain("SoulRingVisual.TiltDegrees", visual);
            // ④ 补丁落点锁（9819c7f 施工事故：旋转复位块把原调用行复制成两份，幂等直写故功能无害但属死重复）：
            //    浮起通道内缩放调用恰 1 次；全文件该符号恰 3 处（时间轴通道 / 浮起通道 / 方法定义）。
            //    任一处多带一行就会让本锁变红。
            Assert.Equal(1, CountOf(floatUp, "ApplyOwnDiscScale("));
            Assert.Equal(1, CountOf(floatUp, "ApplyOwnDiscScale(lsx, lsy, lsz, _activeBandCenterNorm);"));
            Assert.Equal(3, CountOf(visual, "ApplyOwnDiscScale("));
            // 反锁：缩放调用不得逐字连着写两遍（防以后用“复制一行再改”的方式回潮）
            Assert.DoesNotContain("ApplyOwnDiscScale(lsx, lsy, lsz, _activeBandCenterNorm);\n            ApplyOwnDiscScale", floatUp);
        }

        // ============================================================================================
        // ⑧ 源码锁 · CoopSyncManager：每拍喂入 + 本地精确 / 远端上升沿锚定一次
        // ============================================================================================

        [Fact]
        public void SourceLock_CoopFeedsSeventhRingEveryTickBeforeEarlyReturn()
        {
            string coop = StripComments(ReadSource("src", "CoopSyncManager.cs"));
            string sync = ExtractMethodBody(coop, "private static void SyncOrbitRingsForPlayer(Player p, PlayerVisualState state, SoulState localSoul)");
            Assert.NotEmpty(sync);

            // G3 调用点实参锁：两个喂入点必须逐字写明「本地玩家才传真 soul，其余传 null」——
            // 一旦有人把 TickVisualMirror 那处改成无条件 localSoul，远端玩家就会拿本地 soul.TrueBodyUntil
            // 当真身截止时刻（双端错位，远端环永不落回）。
            Assert.Contains("SyncOrbitRingsForPlayer(p, state, p == localPlayer ? localSoul : null);", coop);
            Assert.Contains("SyncOrbitRingsForPlayer(localPlayer, state, localSoul);", coop);
            // 反向锁：不得出现「不看玩家身份一律传 localSoul」的写法
            Assert.DoesNotContain("SyncOrbitRingsForPlayer(p, state, localSoul);", coop);
            // 每条调用点都传三参（防新增两参旧签名调用被默认值遮住）
            Assert.Equal(0, CountOf(coop, "SyncOrbitRingsForPlayer(p, state);"));

            // 环数未变的早退分支也必须喂一次（否则真身开启/结束时光环不响应）
            string validBlock = ExtractBlockAfter(sync, "if (allValid)");
            int feedExistingAt = validBlock.IndexOf("SyncTrueBodyRingHalo(p, state, existing, localSoul);", StringComparison.Ordinal);
            int earlyReturnAt = validBlock.IndexOf("return;", StringComparison.Ordinal);
            Assert.True(feedExistingAt > 0, "环数未变分支缺光环喂入");
            Assert.True(earlyReturnAt > feedExistingAt, "光环喂入必须排在早退之前");
            // 新建分支同样要喂（首帧即生效，不等下一拍）
            Assert.Contains("SyncTrueBodyRingHalo(p, state, created, localSoul);", sync);

            string feed = ExtractMethodBody(coop, "private static void SyncTrueBodyRingHalo(Player p, PlayerVisualState state, List<GameObject> rings, SoulState localSoul)");
            Assert.NotEmpty(feed);
            // 只竖第 7 环：索引来自 Core 常量，不自写 6
            Assert.Contains("rings[TrueBodyRingHaloRules.RingIndex]", feed);
            Assert.Contains("rings.Count >= TrueBodyRingHaloRules.RequiredRingCount", feed);
            Assert.Contains("ctl.SetTrueBodyHalo(active, endAt, duration);", feed);
            Assert.Equal(1, CountOf(coop, "ctl.SetTrueBodyHalo("));
            // 档位过滤 + 时长单真源
            Assert.Contains("TrueBodyRingHaloRules.IsEligible(state.SoulId, null)", feed);
            Assert.Contains("BalanceClampRules.TrueBodyDurationSeconds(DouluoPlugin.CfgTrueBodySeconds?.Value)", feed);
        }

        [Fact]
        public void SourceLock_RemoteEstimateAnchorsOnceAndSurvivesExpiry()
        {
            string coop = StripComments(ReadSource("src", "CoopSyncManager.cs"));
            string feed = ExtractMethodBody(coop, "private static void SyncTrueBodyRingHalo(Player p, PlayerVisualState state, List<GameObject> rings, SoulState localSoul)");

            // 本地：精确值（不估算）
            Assert.Contains("endAt = localSoul.TrueBodyUntil;", feed);
            Assert.Contains("active = Time.time < endAt;", feed);
            // 远端：只在 morph 0/1→2 上升沿锚定一次，之后沿用已锚定值（防每拍刷新把剩余顶回满）
            // G7：一律 >= 2 口径（与 BeastFormRules.PlanRemoteVisual / BeastMorph 同口径）
            Assert.Contains("if (seenMorph < 2 || !s_trueBodyHaloEndAt.TryGetValue(pid, out estEnd))", feed);
            Assert.Contains("bool eligible = state.MorphMode >= 2", feed);
            // 反向锁：不得再用 == 2 / != 2 的字面量口径
            Assert.DoesNotContain("MorphMode == 2", feed);
            Assert.DoesNotContain("seenMorph != 2", feed);
            Assert.Contains("estEnd = Time.time + duration;", feed);
            // 锚点只在「不再满足竖环条件」时丢：到期而 morph 仍为 2 时必须保留过期锚点，
            // 否则下一拍重新锚成 now+duration（环次次活过一个整真身）——简报点名的「顶回满」缺陷
            Assert.Contains("if (!eligible) s_trueBodyHaloEndAt.Remove(pid);", feed);
            Assert.DoesNotContain("if (!active) s_trueBodyHaloEndAt.Remove(pid);", feed);
        }

        [Fact]
        public void SourceLock_HaloStateIsPurgedOnEveryExitPath()
        {
            string coop = StripComments(ReadSource("src", "CoopSyncManager.cs"));
            // 离场（stale 清扫）、关魂/阵亡/无环（!want 分支）、出世界（ClearAllOrbitRings）三处都要清
            Assert.Contains("s_trueBodyHaloEndAt.Remove(stale[i]);", coop);
            Assert.Contains("s_trueBodyHaloMorphSeen.Remove(stale[i]);", coop);
            Assert.Contains("s_trueBodyHaloEndAt.Remove(pid);", coop);
            Assert.Contains("s_trueBodyHaloMorphSeen.Remove(pid);", coop);
            string clearAll = ExtractMethodBody(coop, "private static void ClearAllOrbitRings()");
            Assert.Contains("s_trueBodyHaloEndAt.Clear();", clearAll);
            Assert.Contains("s_trueBodyHaloMorphSeen.Clear();", clearAll);
        }

        [Fact]
        public void SourceLock_ZeroNewZdoKeysRpcsOrConfigKeys()
        {
            string coop = StripComments(ReadSource("src", "CoopSyncManager.cs"));
            string rules = StripComments(ReadSource("src", "Core", "TrueBodyRingHaloRules.cs"));
            string visual = StripComments(ReadSource("src", "SoulRingVisual.cs"));

            // 零新增 ZDO 键 / RPC：本波不出现任何新键名，也不注册新 RPC
            Assert.DoesNotContain("DdTrueBodyHalo", coop);
            Assert.DoesNotContain("KeyTrueBodyHalo", coop);
            Assert.DoesNotContain("KeyTrueBodyHalo", visual);
            // 零新增 cfg 键：规则文件不摸 cfg（时长只经既有 CfgTrueBodySeconds 单真源读取）
            Assert.DoesNotContain("Cfg", rules);
            Assert.DoesNotContain("Bind", rules);
            Assert.DoesNotContain("using UnityEngine", rules);
            // 三风格键语义不动：光环不复用/不改 SoulRingVisualStyleRules 三档
            Assert.DoesNotContain("SoulRingVisualStyleRules.Style.Plain", rules);
        }

        // ============================================================================================
        // ⑨ 测试基建自证（Standards 硬项 / GAP-2 族）：花括号配平必须掩码字面量
        // ============================================================================================

        [Fact]
        public void Helper_ExtractorsIgnoreBracesInsideLiterals()
        {
            // 合成片段：方法体里的诊断串含 `}` 与 `{`（旧提取器会在第一个 `}` 处提前截断 → 假绿）
            string synthetic =
                "class X\n" +
                "{\n" +
                "    void M()\n" +
                "    {\n" +
                "        string s = \"} 提前截断的诱饵 {\";\n" +
                "        char c = '}';\n" +
                "        string v = @\"verbatim }\";\n" +
                "        Tail();\n" +
                "    }\n" +
                "}\n";

            string body = ExtractMethodBody(synthetic, "void M()");
            Assert.Contains("提前截断的诱饵", body);
            Assert.Contains("char c = '}';", body);
            Assert.Contains("verbatim }", body);
            Assert.Contains("Tail();", body);
            Assert.EndsWith("}", body);

            // 字面量内的花括号一律掩成 x，代码真花括号保持不动；等长（索引映射不变）
            string rules = StripComments(ReadSource("src", "Core", "TrueBodyRingHaloRules.cs"));
            string masked = MaskBraceLiterals(rules);
            Assert.Equal(rules.Length, masked.Length);
            int maskedBraces = 0;
            for (int i = 0; i < masked.Length; i++) if (masked[i] == '{' || masked[i] == '}') maskedBraces++;
            int rawBraces = 0;
            for (int i = 0; i < rules.Length; i++) if (rules[i] == '{' || rules[i] == '}') rawBraces++;
            Assert.True(maskedBraces <= rawBraces);
            // 实文件提取必须能完整取到尾部锚点（不被诊断串里的花括号提前截断）
            string realBody = ExtractMethodBody(rules, "public static float RemainingFrac(float now, float endTime, float duration)");
            Assert.Contains("return Clamp01((endTime - now) / duration);", realBody);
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

        /// <summary>块切取委托 tests/SourceLockKit.cs 单源：先剥注释（靶面口径不变）再按字面量感知配平，旧「掩码 + 裸计数」两步等价收敛为一步。</summary>
        private static string ExtractBlockAfter(string text, string signature)
        {
            return SourceLockKit.ExtractBracedBlockAfter(StripComments(text), signature, "块签名");
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        /// <summary>按花括号配平切方法体；签名不存在或花括号不闭合时显式失败（不静默返回空串）。</summary>
        private static string ExtractMethodBody(string text, string signature)
        {
            // 本文件的历史前提必须原样保留：靶面先剔注释（注释里写同样字样不得满足锁）。
            // 花括号配对单源在 tests/SourceLockKit.cs（字符串/char 字面量内的花括号不再参与配对）。
            return SourceLockKit.ExtractMethodBody(StripComments(text), signature);
        }

        /// <summary>
        /// 与 StripComments 同一字符串/字符字面量状态机：把字面量内部的 { } 换成 'x'（等长，索引不变）。
        /// 支持普通转义串与 verbatim 串（@"" 的 "" 双引号转义），供花括号配平使用（照抄 TrueBodyGlowTests）。
        /// </summary>
        private static string MaskBraceLiterals(string text)
        {
            var sb = new StringBuilder(text.Length);
            bool inString = false;
            bool inChar = false;
            bool verbatim = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                char next = i + 1 < text.Length ? text[i + 1] : '\0';

                if (inString)
                {
                    if (verbatim)
                    {
                        if (c == '"' && next == '"')
                        {
                            sb.Append('"').Append('"');
                            i++;
                            continue;
                        }
                        if (c == '"')
                        {
                            inString = false;
                            verbatim = false;
                            sb.Append(c);
                            continue;
                        }
                    }
                    else
                    {
                        if (c == '\\' && next != '\0')
                        {
                            sb.Append(c).Append(next);
                            i++;
                            continue;
                        }
                        if (c == '"')
                        {
                            inString = false;
                            sb.Append(c);
                            continue;
                        }
                    }
                    sb.Append(c == '{' || c == '}' ? 'x' : c);
                    continue;
                }

                if (inChar)
                {
                    if (c == '\\' && next != '\0')
                    {
                        sb.Append(c).Append(next);
                        i++;
                        continue;
                    }
                    if (c == '\'')
                    {
                        inChar = false;
                        sb.Append(c);
                        continue;
                    }
                    sb.Append(c == '{' || c == '}' ? 'x' : c);
                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                    verbatim = i > 0 && text[i - 1] == '@';
                    sb.Append(c);
                    continue;
                }
                if (c == '\'')
                {
                    inChar = true;
                    sb.Append(c);
                    continue;
                }
                sb.Append(c);
            }
            return sb.ToString();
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
