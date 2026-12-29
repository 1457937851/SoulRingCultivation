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
    /// B 波 · B4：**作物系统 patch**（范围种植 / 自动整地 + 一键对齐 / 密集生长门）的 xUnit 契约。
    ///
    /// <para><b>规格依据</b>：`b-wave-spec.md` §3（R2）+ 拍板 #4（客机边界：自己种的生效、他人种的不生效）
    /// + 拍板 #5（范围种植消耗种子、无选中即失败；两条数据补 handler 必须与代码同批）。</para>
    ///
    /// <para><b>为什么判别全部落在 Core</b>：本片四件事里只有「射线打地面 / 放置 / 扣种子」必须碰 Unity。
    /// 网格数量、步长下限、七态放行表、光环边界、吸附结果、前置拒绝顺序全部是纯算术 ⇒ 变异
    /// （M-B4-1 顺序 / M-B4-2 放行 NoSun / M-B4-3 步长 0.2 / M-B4-4 删 MaxCells）在离线就能打红，
    /// 端内只剩「搬运接通了没有」这一条观感项。</para>
    ///
    /// <para><b>防刷资源是最高危面</b>：原版 <c>Player.PlacePiece</c> 本身不扣资源，顺序一错就变「免费种植」。
    /// 因此本文件既锁判别，也锁**源码顺序**（<c>PlacePiece</c> 必须先于 <c>ConsumeResources</c>），
    /// 并自带一条反证（把两条语句交换后锁必须判红）——源码锁自己也要有执行面。</para>
    /// </summary>
    public sealed class CropPatchRulesTests
    {
        // ============================================================================================
        // 一、网格生成（GWT T1：半径 R 内逐格种下）
        // ============================================================================================

        [Fact]
        public void BuildGrid_MatchesLatticeDefinition_ForSeveralRadiusStepPairs()
        {
            // 「网格数量 = f(radius, step)」：与**独立**的暴力枚举定义（i·step、j·step 落在水平圆内）逐格对比。
            // 不写死数字：写死会让「生成器与定义同时写错」变成静默假绿。
            AssertSameAsDefinition(radius: 8f, step: 1f);
            AssertSameAsDefinition(radius: 8f, step: 2f);
            AssertSameAsDefinition(radius: 10f, step: 3f);
            AssertSameAsDefinition(radius: 12f, step: 0.8f);
            AssertSameAsDefinition(radius: 6f, step: 1.5f);
        }

        [Theory]
        [InlineData(3f, 3f, 5)]    // 圆上四点恰好落在半径上 ⇒ 含边界（否则一次整地会莫名只剩圆心的 1 格）
        [InlineData(2.9f, 3f, 1)]  // 差 0.1m ⇒ 圆上点被排除（边界的另一侧）
        [InlineData(1f, 1f, 5)]
        [InlineData(0.5f, 1f, 1)]  // 半径小于步长 ⇒ 只有圆心格
        public void BuildGrid_IncludesBoundaryCells_ExcludesJustOutside(float radius, float step, int expected)
        {
            List<DdVec3> cells = CropPatchRules.BuildGrid(new DdVec3(0f, 0f, 0f), 0f, radius, step, int.MaxValue);
            Assert.Equal(expected, cells.Count);
        }

        [Fact]
        public void BuildGrid_StartsAtCenter_AndIsSortedByDistance()
        {
            // 最近优先是 MaxCells 截断的契约（见下一条用例）：排序坏了，截断就会保住远处的格子而丢掉脚下一格。
            List<DdVec3> cells = CropPatchRules.BuildGrid(new DdVec3(10f, 20f, 30f), 0f, 8f, 1f, int.MaxValue);
            Assert.True(cells.Count > 0);
            Assert.Equal(10f, cells[0].X, 4);
            Assert.Equal(30f, cells[0].Z, 4);
            Assert.Equal(20f, cells[0].Y, 4);  // Y 取圆心（宿主打完地面才覆盖）

            float previous = 0f;
            for (int i = 0; i < cells.Count; i++)
            {
                float dx = cells[i].X - 10f;
                float dz = cells[i].Z - 30f;
                float dist = (float)Math.Sqrt(dx * dx + dz * dz);
                Assert.True(dist >= previous - 1e-3f, "格点必须按距离非降序排列（i=" + i + "）");
                Assert.True(dist <= 8f + 1e-3f, "格点必须落在半径内（i=" + i + "）");
                previous = dist;
            }
        }

        [Fact]
        public void BuildGrid_YawRotation_KeepsEveryCellInsideRadius_AndIsDeterministic()
        {
            // GWT 用例 6：yaw 旋转后格点仍落在半径内；同一输入两次调用结果逐格相同（端内可复现）。
            const float radius = 7.3f;
            const float step = 2f;
            for (int yaw = 0; yaw < 360; yaw += 17)
            {
                List<DdVec3> cells = CropPatchRules.BuildGrid(new DdVec3(-4f, 3f, 12f), yaw, radius, step, int.MaxValue);
                for (int i = 0; i < cells.Count; i++)
                {
                    float dx = cells[i].X + 4f;
                    float dz = cells[i].Z - 12f;
                    float dist = (float)Math.Sqrt(dx * dx + dz * dz);
                    Assert.True(dist <= radius + 1e-3f, "yaw=" + yaw + " 的第 " + i + " 格跑出半径");
                }
            }

            List<DdVec3> a = CropPatchRules.BuildGrid(new DdVec3(0f, 0f, 0f), 33f, radius, step, CropPatchRules.MaxCells);
            List<DdVec3> b = CropPatchRules.BuildGrid(new DdVec3(0f, 0f, 0f), 33f, radius, step, CropPatchRules.MaxCells);
            Assert.Equal(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++)
            {
                Assert.Equal(a[i].X, b[i].X, 5);
                Assert.Equal(a[i].Z, b[i].Z, 5);
            }
        }

        [Fact]
        public void BuildGrid_RotateYaw_NinetyDegrees_TurnsPlusXIntoMinusZ()
        {
            // Unity 左手系 yaw 顺时针为正：局部 (1,0) 转 90° 应在世界 (0,−1)。
            // 宿主用的是 Quaternion.Euler(0, yaw, 0)，两边必须是同一个公式（否则田看起来是斜的/镜像的）。
            DdVec3 rotated = CropPatchRules.RotateYaw(new DdVec3(1f, 0f, 0f), 90f);
            Assert.Equal(0f, rotated.X, 4);
            Assert.Equal(-1f, rotated.Z, 4);
        }

        [Fact]
        public void BuildGrid_DegenerateInputs_ReturnEmptyInsteadOfThrowing()
        {
            DdVec3 origin = new DdVec3(0f, 0f, 0f);
            Assert.Empty(CropPatchRules.BuildGrid(origin, 0f, 0f, 1f, CropPatchRules.MaxCells));
            Assert.Empty(CropPatchRules.BuildGrid(origin, 0f, -5f, 1f, CropPatchRules.MaxCells));
            Assert.Empty(CropPatchRules.BuildGrid(origin, 0f, float.NaN, 1f, CropPatchRules.MaxCells));
            Assert.Empty(CropPatchRules.BuildGrid(origin, 0f, 8f, 1f, 0));
            // 半径/步长传成天文数字也不能把主线程卡死（half 有 64 上限，且 MaxCells 兜底）
            Assert.True(CropPatchRules.BuildGrid(origin, 0f, 1e9f, 1e-9f, CropPatchRules.MaxCells).Count <= CropPatchRules.MaxCells);
        }

        // ============================================================================================
        // 二、步长单源（变异 M-B4-3 的靶心）
        // ============================================================================================

        [Theory]
        [InlineData(0f, false, 1.0f)]
        [InlineData(0.4f, false, 1.0f)]
        [InlineData(0.5f, false, 1.0f)]   // 2·growRadius = 1.0，恰好贴着下限
        [InlineData(1f, false, 2f)]
        [InlineData(3f, false, 6f)]
        [InlineData(-5f, false, 1.0f)]
        [InlineData(float.NaN, false, 1.0f)]
        [InlineData(0f, true, 0.8f)]
        [InlineData(0.5f, true, 0.8f)]    // 密集档：0.8 < 2·growRadius ⇒ 原版必判 NoSpace ⇒ 只有光环里能长
        [InlineData(1f, true, 1f)]
        [InlineData(3f, true, 3f)]
        [InlineData(float.NaN, true, 0.8f)]
        public void ResolveStep_NonDenseFloorIsOneMeter_DenseFloorIsPointEight(float growRadius, bool dense, float expected)
        {
            // 变异 M-B4-3（下限 1.0 → 0.2）会让前四行全红：0.4m 的步长意味着一次施放在半径 8m 内种下 500+ 株，
            // 且相邻两株的邻居球必然重叠 ⇒ 整片田原版判 NoSpace。
            Assert.Equal(expected, CropPatchRules.ResolveStep(growRadius, dense), 4);
        }

        [Fact]
        public void ResolveStep_DenseAlwaysFinerOrEqual_ThanNonDense()
        {
            // 密集档的存在意义就是「比常规更密」：这条比较锁住两档的相对关系（写反了会变成稀疏档）。
            for (float growRadius = 0f; growRadius <= 4f; growRadius += 0.05f)
            {
                float normal = CropPatchRules.ResolveStep(growRadius, false);
                float dense = CropPatchRules.ResolveStep(growRadius, true);
                Assert.True(dense <= normal + 1e-5f, "growRadius=" + growRadius + " 时密集步长反而更大");
            }
        }

        // ============================================================================================
        // 三、MaxCells 截断（变异 M-B4-4 的靶心）
        // ============================================================================================

        [Fact]
        public void BuildGrid_TruncatesToMaxCells_KeepingTheNearestOnes()
        {
            DdVec3 origin = new DdVec3(0f, 0f, 0f);
            int natural = CropPatchRules.BuildGrid(origin, 0f, 8f, 1f, int.MaxValue).Count;
            Assert.True(natural > CropPatchRules.MaxCells, "用例前提：半径 8m / 步长 1m 的自然格数应超过 MaxCells（实测 " + natural + "）");

            List<DdVec3> capped = CropPatchRules.BuildGrid(origin, 0f, 8f, 1f, CropPatchRules.MaxCells);
            Assert.Equal(CropPatchRules.MaxCells, capped.Count);

            // 截断必须保住最近的：被保住的最后一个格点的距离 ≤ 任何被丢弃格点的距离
            float worstKept = 0f;
            for (int i = 0; i < capped.Count; i++)
            {
                float dist = (float)Math.Sqrt(capped[i].X * capped[i].X + capped[i].Z * capped[i].Z);
                if (dist > worstKept) worstKept = dist;
            }
            List<DdVec3> all = CropPatchRules.BuildGrid(origin, 0f, 8f, 1f, int.MaxValue);
            for (int i = CropPatchRules.MaxCells; i < all.Count; i++)
            {
                float dist = (float)Math.Sqrt(all[i].X * all[i].X + all[i].Z * all[i].Z);
                Assert.True(dist >= worstKept - 1e-3f, "被丢弃的格点比保住的更近：截断选错了");
            }
        }

        // ============================================================================================
        // 四、七态放行表（GWT T5/T6，变异 M-B4-2 的靶心）
        // ============================================================================================

        [Theory]
        [InlineData(CropPlantStatus.WrongBiome)]
        [InlineData(CropPlantStatus.NotCultivated)]
        [InlineData(CropPlantStatus.TooHot)]
        [InlineData(CropPlantStatus.TooCold)]
        [InlineData(CropPlantStatus.NoSpace)]
        public void ShouldForceHealthy_AllowsExactlyFiveStates(CropPlantStatus status)
        {
            Assert.True(CropPatchRules.ShouldForceHealthy(status, true), status + " 在光环内必须放行");
        }

        [Theory]
        [InlineData(CropPlantStatus.NoSun)]           // 屋顶：室内农场 = 免基建产能
        [InlineData(CropPlantStatus.NoAttachPiece)]   // 贴墙藤：B-V 藤蔓墙的独立玩法面
        [InlineData(CropPlantStatus.Healthy)]         // 已经健康 ⇒ 不需要写字段
        public void ShouldForceHealthy_RefusesOtherStates(CropPlantStatus status)
        {
            Assert.False(CropPatchRules.ShouldForceHealthy(status, true), status + " 不得被放行");
        }

        [Theory]
        [InlineData((int)CropPlantStatus.WrongBiome)]
        [InlineData((int)CropPlantStatus.NotCultivated)]
        [InlineData((int)CropPlantStatus.TooHot)]
        [InlineData((int)CropPlantStatus.TooCold)]
        [InlineData((int)CropPlantStatus.NoSpace)]
        [InlineData((int)CropPlantStatus.NoSun)]
        [InlineData((int)CropPlantStatus.NoAttachPiece)]
        [InlineData((int)CropPlantStatus.Healthy)]
        public void NoAura_NeverForcesHealthy(int rawStatus)
        {
            // GWT T6：光环外逐位旧行为。变异「去掉 inAura 判据」在这里必红（8 个值全红）。
            Assert.False(CropPatchRules.ShouldForceHealthy((CropPlantStatus)rawStatus, false));
        }

        [Fact]
        public void UnknownStatusValue_IsNotAllowedByDefault()
        {
            // 「新枚举值默认不放行」：原版将来加第 9 态时，本片不得静默把它当成可放行。
            Assert.False(CropPatchRules.ShouldForceHealthy((CropPlantStatus)8, true));
            Assert.False(CropPatchRules.ShouldForceHealthy((CropPlantStatus)99, true));
            Assert.False(CropPatchRules.ShouldForceHealthy((CropPlantStatus)(-1), true));

            CropPlantStatus parsed;
            Assert.False(CropPatchRules.TryParseStatus(8, out parsed));
            Assert.False(CropPatchRules.TryParseStatus(-1, out parsed));
            Assert.False(CropPatchRules.TryParseStatus(int.MaxValue, out parsed));
        }

        [Theory]
        [InlineData(0, CropPlantStatus.Healthy)]
        [InlineData(1, CropPlantStatus.NoSun)]
        [InlineData(2, CropPlantStatus.NoSpace)]
        [InlineData(3, CropPlantStatus.WrongBiome)]
        [InlineData(4, CropPlantStatus.NotCultivated)]
        [InlineData(5, CropPlantStatus.NoAttachPiece)]
        [InlineData(6, CropPlantStatus.TooHot)]
        [InlineData(7, CropPlantStatus.TooCold)]
        public void StatusWireValues_MatchVanillaPlantStatusOrder(int raw, CropPlantStatus expected)
        {
            // 原版 `Plant.Status` 的数值顺序（反编译实读）：Healthy, NoSun, NoSpace, WrongBiome,
            // NotCultivated, NoAttachPiece, TooHot, TooCold。宿主只做 (int)GetStatus() 的搬运，
            // 这里锁住搬运表本身——顺序错一位 = 屋顶被当成就耕地，全片失效且没人看得出来。
            CropPlantStatus parsed;
            Assert.True(CropPatchRules.TryParseStatus(raw, out parsed));
            Assert.Equal(expected, parsed);
        }

        // ============================================================================================
        // 五、光环几何（GWT T5/T6）
        // ============================================================================================

        [Fact]
        public void AuraCovers_BoundaryAndExpiry()
        {
            DdVec3 center = new DdVec3(0f, 0f, 0f);
            DdVec3 onEdge = new DdVec3(12f, 0f, 0f);
            Assert.True(CropPatchRules.AuraCovers(center, 12f, onEdge, 100d, 130d), "恰在半径上必须算在光环内");
            Assert.False(CropPatchRules.AuraCovers(center, 12f, new DdVec3(12.01f, 0f, 0f), 100d, 130d), "外 1cm 必须判外");
            Assert.True(CropPatchRules.AuraCovers(center, 12f, new DdVec3(0f, 12f, 0f), 100d, 130d), "口径是三维球（与既有加速光环同一份几何）");
            Assert.False(CropPatchRules.AuraCovers(center, 12f, new DdVec3(0f, 12.01f, 0f), 100d, 130d));

            // 过期：now == until 即假（不留 1 帧余量）；从没开过（until ≤ 0）恒假
            Assert.False(CropPatchRules.AuraCovers(center, 12f, center, 130d, 130d));
            Assert.False(CropPatchRules.AuraCovers(center, 12f, center, 131d, 130d));
            Assert.False(CropPatchRules.AuraCovers(center, 12f, center, 100d, 0d));
            Assert.False(CropPatchRules.AuraCovers(center, 12f, center, 100d, -5d));

            // 脏参数不抛异常、不放行
            Assert.False(CropPatchRules.AuraCovers(center, float.NaN, center, 100d, 130d));
            Assert.False(CropPatchRules.AuraCovers(center, 0f, center, 100d, 130d));
            Assert.False(CropPatchRules.AuraCovers(center, 12f, center, double.NaN, 130d));
        }

        // ============================================================================================
        // 六、种子预算 / 前置拒绝 / 单格判定 / 吸附（GWT T1/T2/T3/T4）
        // ============================================================================================

        [Fact]
        public void AffordableCells_StopsAtZero_AndNeverGoesNegative()
        {
            Assert.Equal(5, CropPatchRules.AffordableCells(5, 1));
            Assert.Equal(2, CropPatchRules.AffordableCells(5, 2));
            Assert.Equal(0, CropPatchRules.AffordableCells(1, 2));   // 不够一格 ⇒ 0（不许扣成负数）
            Assert.Equal(0, CropPatchRules.AffordableCells(0, 1));
            Assert.Equal(0, CropPatchRules.AffordableCells(-3, 1));
            Assert.Equal(int.MaxValue, CropPatchRules.AffordableCells(0, 0));  // 不要材料的作物 ⇒ 无限可种

            Assert.True(CropPatchRules.CanPlantMore(1));
            Assert.False(CropPatchRules.CanPlantMore(0));
            Assert.False(CropPatchRules.CanPlantMore(-1));
        }

        [Fact]
        public void ClassifyReject_ShortCircuitsInFixedOrder()
        {
            // GWT T3：没选中 → 选到建材 → 没种子。顺序决定玩家看到的提示对不对。
            Assert.Equal(CropPlantReject.NoSelection, CropPatchRules.ClassifyReject(false, false, false));
            Assert.Equal(CropPlantReject.NoSelection, CropPatchRules.ClassifyReject(false, false, true));
            Assert.Equal(CropPlantReject.NotAPlant, CropPatchRules.ClassifyReject(true, false, true));
            Assert.Equal(CropPlantReject.NotAPlant, CropPatchRules.ClassifyReject(true, false, false));
            Assert.Equal(CropPlantReject.NoSeeds, CropPatchRules.ClassifyReject(true, true, false));
            Assert.Equal(CropPlantReject.None, CropPatchRules.ClassifyReject(true, true, true));
        }

        [Fact]
        public void ClassifyCell_GroundBeforeClearance()
        {
            // GWT T2：没地面时不许看净空（否则跳过原因会张冠李戴）
            Assert.Equal(CropCellVerdict.NoGround, CropPatchRules.ClassifyCell(false, false));
            Assert.Equal(CropCellVerdict.NoGround, CropPatchRules.ClassifyCell(false, true));
            Assert.Equal(CropCellVerdict.Occupied, CropPatchRules.ClassifyCell(true, false));
            Assert.Equal(CropCellVerdict.Plant, CropPatchRules.ClassifyCell(true, true));
        }

        [Fact]
        public void ShouldAlign_RequiresWindowPlantAndExternalPlacement()
        {
            Assert.True(CropPatchRules.ShouldAlign(true, true, false));
            Assert.False(CropPatchRules.ShouldAlign(false, true, false));  // 窗口过期 ⇒ 旧行为
            Assert.False(CropPatchRules.ShouldAlign(true, false, false));  // 非作物 ⇒ 旧行为
            Assert.False(CropPatchRules.ShouldAlign(true, true, true));    // 本模组自己放置 ⇒ 不吸附（否则打乱网格）
        }

        [Fact]
        public void SnapToGrid_SnapsXzOnly_AndIsIdempotent()
        {
            DdVec3 origin = new DdVec3(0f, 0f, 0f);
            DdVec3 snapped = CropPatchRules.SnapToGrid(new DdVec3(0.7f, 5f, 0.8f), origin, 0f, 1.5f);
            Assert.Equal(0f, snapped.X, 4);
            Assert.Equal(1.5f, snapped.Z, 4);
            Assert.Equal(5f, snapped.Y, 4);  // Y 由宿主射线落地，吸附不许改

            DdVec3 again = CropPatchRules.SnapToGrid(snapped, origin, 0f, 1.5f);
            Assert.Equal(snapped.X, again.X, 5);
            Assert.Equal(snapped.Z, again.Z, 5);
        }

        [Fact]
        public void SnapToGrid_IsRotationConsistent()
        {
            // 旋转后的网格吸附结果必须满足「相对原点的局部坐标是 step 的整数倍」。
            DdVec3 origin = new DdVec3(3f, 0f, -2f);
            for (int yaw = 0; yaw < 360; yaw += 30)
            {
                DdVec3 snapped = CropPatchRules.SnapToGrid(new DdVec3(9.3f, 0f, 4.6f), origin, yaw, 1.5f);
                DdVec3 offset = new DdVec3(snapped.X - origin.X, 0f, snapped.Z - origin.Z);
                DdVec3 local = CropPatchRules.RotateYawInverse(offset, yaw);
                Assert.Equal(0f, (float)Math.Round(local.X / 1.5f) * 1.5f - local.X, 3);
                Assert.Equal(0f, (float)Math.Round(local.Z / 1.5f) * 1.5f - local.Z, 3);
            }
        }

        [Fact]
        public void DenseGrid_IsFinerThanNormalGrid_ForSameArea()
        {
            // GWT T5 的「密集」在种植侧的体现：光环内用 dense 步长，同样半径铺出更多、更密的格。
            float growRadius = 0.5f;
            int normal = CropPatchRules.BuildGrid(new DdVec3(0f, 0f, 0f), 0f, 6f,
                CropPatchRules.ResolveStep(growRadius, false), int.MaxValue).Count;
            int dense = CropPatchRules.BuildGrid(new DdVec3(0f, 0f, 0f), 0f, 6f,
                CropPatchRules.ResolveStep(growRadius, true), int.MaxValue).Count;
            Assert.True(dense > normal, "密集档格数应多于常规档（实测 " + dense + " vs " + normal + "）");
        }

        // ============================================================================================
        // 七、源码锁（顺序 / 单点 / 六旗标 / 三道闸）
        // ============================================================================================

        [Fact]
        public void Lock_ConsumeAfterPlace_AndOnlyOncePerCell()
        {
            string host = StripComments(ReadSource("src/CropPatchRuntime.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, "public static BulkPlantReport TryBulkPlant(");

            Assert.True(PlaceBeforeConsume(body), "顺序锁①：必须先 PlacePiece 成功、后 ConsumeResources");
            Assert.Equal(1, CountOf(body, "ConsumeResources("));
            Assert.Equal(1, CountOf(body, "player.PlacePiece("));

            // 反证（源码锁自己的执行面）：把两条语句交换位置后，同一个判据必须判红。
            string mutated = SwapPlaceAndConsume(body);
            Assert.False(PlaceBeforeConsume(mutated), "变异（先扣后放）必须被顺序锁判红");
        }

        [Fact]
        public void Lock_NoConsumeBeforePlace_OnFailurePath()
        {
            string host = StripComments(ReadSource("src/CropPatchRuntime.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, "public static BulkPlantReport TryBulkPlant(");

            // 「放置失败 ⇒ 跳过且不扣」必须显式存在：只靠顺序还不够，失败的格必须 continue 掉。
            int place = body.IndexOf("player.PlacePiece(", StringComparison.Ordinal);
            int placedFlag = body.IndexOf("if (!placed)", StringComparison.Ordinal);
            int consume = body.IndexOf("player.ConsumeResources(", StringComparison.Ordinal);
            Assert.True(placedFlag > place, "放置之后必须有「是否成功」的判定");
            Assert.True(consume > placedFlag, "扣种子必须在「放置成功」判定之后（失败路径 continue 掉）");
        }

        [Fact]
        public void Lock_PlantUpdateHealthPostfix_ExactlyOnceInRepo()
        {
            Assert.Equal(1, CountRepo("src", "[HarmonyPatch(typeof(Plant), \"UpdateHealth\")]"));
        }

        [Fact]
        public void Lock_StatusFieldRefAccess_ExactlyOnceInRepo()
        {
            // 为什么只许一处：`m_status` 是私有字段，任何第二处写入都是「谁改了它」不可追踪的隐式副作用。
            Assert.Equal(1, CountRepo("src", "AccessTools.FieldRefAccess<Plant"));
        }

        [Fact]
        public void Lock_PlacePiecePrefix_ExactlyOnceInRepo()
        {
            Assert.Equal(1, CountRepo("src", "[HarmonyPatch(typeof(Player), \"PlacePiece\")]"));
        }

        [Fact]
        public void Lock_GrowRadius_ReadOnceInHost_FormulaLivesInCore()
        {
            string host = StripComments(ReadSource("src/CropPatchRuntime.cs"));
            string rules = StripComments(ReadSource("src/Core/CropPatchRules.cs"));

            // 步长公式必须在 Core（`max(1.0, 2·growRadius)` / `max(0.8, growRadius)`），宿主只读一次字段并调单源
            Assert.Contains("ResolveStep(", rules);
            Assert.Equal(1, CountOf(host, "m_growRadius"));
            Assert.DoesNotContain("growRadius * 2", host);
            Assert.DoesNotContain("growRadius*2", host);
            Assert.Contains("CropPatchRules.ResolveStep(", host);
        }

        [Fact]
        public void Lock_EarlyExitGate_CoversSixFlags_AndBothBranchesExist()
        {
            string host = StripComments(ReadSource("src/WorldHookRuntime.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, "private static bool HandleW17(");

            // 两个新旗标各被 TryConsume 恰好一次
            Assert.Equal(1, CountOf(body, "\"dd_pending_w17_bulk_plant\""));
            Assert.Equal(1, CountOf(body, "\"dd_pending_w17_simple_plant\""));
            Assert.Contains("TryConsumeFlag(ctx.Soul, \"dd_pending_w17_bulk_plant\"", body);
            Assert.Contains("TryConsumeFlag(ctx.Soul, \"dd_pending_w17_simple_plant\"", body);

            // 早退闸条件必须含两者（变异 M-B4-5：删任一旗标 ⇒ 该定义在早退闸被 return 掉，施放零效果）
            int gateStart = body.IndexOf("if (!wantsRipen", StringComparison.Ordinal);
            Assert.True(gateStart > 0, "找不到早退闸");
            int gateEnd = body.IndexOf("return true;", gateStart, StringComparison.Ordinal);
            Assert.True(gateEnd > gateStart, "找不到早退闸的 return");
            string gate = body.Substring(gateStart, gateEnd - gateStart);
            Assert.Contains("wantsBulkPlant", gate);
            Assert.Contains("wantsSimplePlant", gate);

            // 两个分支各一处，且都调宿主（不是空实现）
            Assert.Equal(1, CountOf(host, "CropPatchRuntime.TryBulkPlant("));
            Assert.Equal(1, CountOf(host, "CropPatchRuntime.AutoTill("));
            Assert.Equal(1, CountOf(host, "CropPatchRuntime.OpenAlignWindow("));

            // 圆心必须尊重选点计划的中心模式（world_terrain ⇒ 玩家看到的那一圈；self ⇒ 施法者）
            Assert.Contains("Selection.IsSphereQuery", body);
            Assert.Contains("plantCenter", body);
        }

        [Fact]
        public void Lock_NewFlags_DoNotFeedLegacyThreeStates()
        {
            string host = StripComments(ReadSource("src/WorldHookRuntime.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, "private static bool HandleW17(");

            // 无副作用铁律：doAura/doMature/doBless 三个派生句只能读四条旧旗标
            Assert.Contains("bool doAura = wantsHarvest || wantsFertile;", body);
            Assert.Contains("bool doMature = wantsRipen || wantsHarvest;", body);
            Assert.Contains("bool doBless = wantsSeed || wantsHarvest;", body);
            Assert.DoesNotContain("doAura = wantsHarvest || wantsFertile || wantsBulkPlant", body);
            Assert.DoesNotContain("doMature = wantsRipen || wantsHarvest || wantsSimplePlant", body);
        }

        [Fact]
        public void Lock_GrowthGate_HasThreeGates()
        {
            string host = StripComments(ReadSource("src/CropPatchRuntime.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, "internal static void ForceHealthyInAura(");

            Assert.Contains("CfgEnabled", body);          // 闸①：总开关关 ⇒ 零行为零查询（T11）
            Assert.Contains("!nv.IsOwner()", body);       // 闸②：客机边界（只对自己拥有的作物写，拍板 #4）
            Assert.Contains("ShouldForceHealthy(", body); // 闸③：七态白名单
            Assert.Equal(1, CountOf(body, "PlantStatusRef(plant) = "));
            // 顺序：先过三道闸，最后才是唯一那次字段写
            int write = body.IndexOf("PlantStatusRef(plant) = ", StringComparison.Ordinal);
            Assert.True(body.IndexOf("CfgEnabled", StringComparison.Ordinal) < write);
            Assert.True(body.IndexOf("!nv.IsOwner()", StringComparison.Ordinal) < write);
            Assert.True(body.IndexOf("ShouldForceHealthy(", StringComparison.Ordinal) < write);
        }

        [Fact]
        public void Lock_AuraHasSingleSource()
        {
            string host = StripComments(ReadSource("src/CropPatchRuntime.cs"));
            string worldHook = StripComments(ReadSource("src/WorldHookRuntime.cs"));

            // 光环三元组只存一份（WorldHookRuntime），CropPatchRuntime 只读不存
            Assert.Contains("WorldHookRuntime.TryGetW17Aura(", host);
            Assert.DoesNotContain("s_w17Aura", host);
            Assert.Equal(1, CountOf(worldHook, "private static float s_w17AuraRadius"));
        }

        [Fact]
        public void Lock_TickIsWiredBeforeCfgGate_AndClearedOnExitWorld()
        {
            string plugin = ReadSource("src/DouluoDalu.cs");
            int tick = plugin.IndexOf("CropPatchRuntime.Tick();", StringComparison.Ordinal);
            Assert.True(tick > 0, "插件 Update 必须挂 CropPatchRuntime.Tick");
            int gate = plugin.IndexOf("if (!CfgEnabled.Value) return;", tick, StringComparison.Ordinal);
            Assert.True(gate > tick, "Tick 必须在 CfgEnabled 早退之前（否则总开关一关就整链丢失）；无窗口时 Tick 首行自行早退");

            string hooks = StripComments(ReadSource("src/SkillSpecialHooks.cs"));
            Assert.Equal(1, CountOf(hooks, "CropPatchRuntime.ClearAll();"));
        }

        [Fact]
        public void Lock_RejectPath_UsesExistingRefundMechanism_OnlyWhenNothingElseHappened()
        {
            string host = StripComments(ReadSource("src/WorldHookRuntime.cs"));
            // 两条整发失败路径（批量种植 / 简易种植）都用既有的 ctx.RefundOnReject ⇐ 退魂力 + 不进 CD（T3）
            Assert.Equal(2, CountOf(host, "if (!anyLegacyFlag) ctx.RefundOnReject = true;"));
        }

        [Fact]
        public void Lock_CultivatePrefabFallbackExists()
        {
            string host = StripComments(ReadSource("src/CropPatchRuntime.cs"));
            Assert.Contains("GetPrefab(\"cultivate\")", host);
            Assert.Contains("GetPrefab(\"cultivate_v2\")", host);
            Assert.Contains("CropPatchRules.TileStepMeters", host);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>顺序判据本体（真源码与变异文本共用同一份判据 —— 这样反证才有意义）。</summary>
        private static bool PlaceBeforeConsume(string body)
        {
            int place = body.IndexOf("player.PlacePiece(", StringComparison.Ordinal);
            int consume = body.IndexOf("player.ConsumeResources(", StringComparison.Ordinal);
            return place >= 0 && consume > place;
        }

        /// <summary>把「扣资源」整句搬到「放置」之前（模拟变异 M-B4-1）。</summary>
        private static string SwapPlaceAndConsume(string body)
        {
            string consumeStmt = "player.ConsumeResources(piece.m_resources, 0, -1, 1);";
            int consume = body.IndexOf(consumeStmt, StringComparison.Ordinal);
            int place = body.IndexOf("player.PlacePiece(", StringComparison.Ordinal);
            Assert.True(consume > place && place >= 0, "反证前提：真源码里扣资源在放置之后");
            string withoutConsume = body.Remove(consume, consumeStmt.Length);
            int placeAgain = withoutConsume.IndexOf("player.PlacePiece(", StringComparison.Ordinal);
            return withoutConsume.Insert(placeAgain, consumeStmt + "\n                ");
        }

        /// <summary>与定义等价的暴力枚举（独立实现，不复用被测代码）。</summary>
        private static void AssertSameAsDefinition(float radius, float step)
        {
            List<DdVec3> actual = CropPatchRules.BuildGrid(new DdVec3(0f, 0f, 0f), 0f, radius, step, int.MaxValue);

            var expected = new List<string>();
            int half = (int)Math.Ceiling(radius / step) + 1;
            float radiusSq = radius * radius;
            for (int i = -half; i <= half; i++)
            {
                for (int j = -half; j <= half; j++)
                {
                    // 用 **float** 算格点：实现也是 float（`i·step` 的浮点乘积）。
                    // 用 double 算会让恰在圆上的格（如 12m/0.8m 的 (9,12)）被浮点尾巴挤出圆外，
                    // 而实现里它们恰好等于半径 ⇒ 差 12 格的假红（本条用例首跑就撞上了这个陷阱）。
                    float x = i * step;
                    float z = j * step;
                    if (x * x + z * z > radiusSq) continue;
                    expected.Add(CellKey(x, z));
                }
            }
            Assert.Equal(expected.Count, actual.Count);

            var actualKeys = new List<string>();
            for (int i = 0; i < actual.Count; i++) actualKeys.Add(CellKey(actual[i].X, actual[i].Z));
            expected.Sort(StringComparer.Ordinal);
            actualKeys.Sort(StringComparer.Ordinal);
            Assert.Equal(expected, actualKeys);
        }

        /// <summary>格点键（保留 2 位小数，吃掉 float/double 的末位噪声）。</summary>
        private static string CellKey(double x, double z)
        {
            return Math.Round(x, 2).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                + "/" + Math.Round(z, 2).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static int CountRepo(string relativeDir, string needle)
        {
            int count = 0;
            string root = Path.Combine(RepoRoot(), relativeDir);
            string[] files = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories);
            for (int i = 0; i < files.Length; i++)
            {
                if (files[i].Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                if (files[i].Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
                count += CountOf(File.ReadAllText(files[i], new UTF8Encoding(false)), needle);
            }
            return count;
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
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
