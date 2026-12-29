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
    /// melee-empower-qi **S2 片**：剑气几何纯函数 + `min_distance` 贴脸硬闸 + 限流帽的离线锁
    /// （spec §3.2.1 / §3.2.3 / §3.3.2 / §3.1.7；变异 M1-M4 / M8-M10 / M14 / M15 的靶面全在这里或本片邻近测试文件里）。
    ///
    /// 2026-12-05 端内拍板三项改造（尘）：**平飞出生点改身体中心**（F2，与手骨骼解耦）、
    /// **环形 R 豁免限流帽**（F3，一道环只占 1 额）与 **T 直刺统一到同一口径**（F4：水平前向 + 身体中心，
    /// 不再吃 aim / 俯仰 / 手骨骼；`Aim` 输入字段连同宿主 `GetAimDir` 读取一起删除）。靶面：
    /// <see cref="FlatCodes_BirthPointIsBodyCenter_IndependentOfHand"/>（M14 出生点改回 hand.X）、
    /// <see cref="CapCostOfShot_TwoRingPerHitEvent_ModelMatchesCoreRule"/>（M15 R 恢复每弹体占 1 额）、
    /// <see cref="CodeT_SharesBirthAndForwardWithFlatCodes"/>（M16 T 改回吃 aim ⇒ 逐位相等炸）、
    /// <see cref="CodeT_IgnoresHand_AndFlattensPitchedForward"/>（M17 T 改回手位置 ⇒ 出生点炸）。
    ///
    /// 为什么要这么细：几何做反一处（尤其是「基础旋转绕 Y 还是绕 X」）在离线编译与源码锁里都是绿的，
    /// 只有端内看到「一块短糊糊」才发现 —— 所以每一条几何契约在这里都用**数字**钉住，不靠注释承诺。
    /// </summary>
    public sealed class SkillQiGeometryRulesTests
    {
        // ============================================================================================
        // 常量（改值 = 改端内观感/玩法 = 改锁 = 显式拍板）
        // ============================================================================================

        [Fact]
        public void Constants_BaseSpinIsY90_RollsPerCode_SpecValues()
        {
            // 两个旋转分开表达：基础旋转绕本地 Y 90°（**不是** X，绕 X 会让 1.4m 弦转入深度）
            Assert.Equal(90f, SkillQiGeometryRules.BaseSpinYDeg);
            // 滚转（弦长 1.4m 始终可见）：V=0 / H=90 / D=−45 / U=+45（D/U 符号以视觉验收片实机定稿）
            Assert.Equal(0f, SkillQiGeometryRules.RollVDeg);
            Assert.Equal(90f, SkillQiGeometryRules.RollHDeg);
            Assert.Equal(-45f, SkillQiGeometryRules.RollDDeg);
            Assert.Equal(45f, SkillQiGeometryRules.RollUDeg);
            Assert.Equal(0f, SkillQiGeometryRules.RollTDeg);
            // D 与 U 必须反号（同号 = 两片网格重叠，视觉上不成交叉）
            Assert.Equal(-SkillQiGeometryRules.RollDDeg, SkillQiGeometryRules.RollUDeg);

            // 出生点常量
            Assert.Equal(MeleeFxRules.MeleeFxHeight, SkillQiGeometryRules.WaistHeightMeters);
            Assert.Equal(1f, SkillQiGeometryRules.WaistHeightMeters, 3);
            Assert.Equal(1.15f, SkillQiGeometryRules.LegacyChestHeightMeters, 3);
            // 手位置前移量：T 统一口径后已无消费者（语义退役，仅留数值锚），清理登记见 docs/参数契约.md §18.9.9
            Assert.Equal(0.25f, SkillQiGeometryRules.HandForwardOffsetMeters, 3);
            Assert.Equal(0.9f, SkillQiGeometryRules.FallbackForwardOffsetMeters, 3);
            Assert.Equal(0.8f, SkillQiGeometryRules.DefaultRingRadiusMeters, 3);
        }

        [Fact]
        public void Constants_LegacyChestHeightMirrorsSpawnVolleyLiteral()
        {
            // LegacyChestHeightMeters 是 SpawnVolley 里 `transform.position + Vector3.up * 1.15f` 的**镜像常量**
            // （本片禁动既有投送路径，所以不改那边引用）：这里用源码 grep 把两边锁在同一个数上，
            // 防「一边改了 1.15 → 一边没改」的静默漂移。
            string src = ReadSource("src", "SkillPrimitiveComponents.cs");
            Assert.Contains("Vector3.up * 1.15f", src);
        }

        // ============================================================================================
        // 方向码闭集与 wire 映射
        // ============================================================================================

        [Fact]
        public void Codes_AreSevenFixedUpperLetters_AndWireMapsOneToOne()
        {
            Assert.Equal(new[] { "H", "V", "D", "U", "T", "R", "X" }, SkillQiGeometryRules.Codes);

            // 大小写敏感的内部码
            Assert.True(SkillQiGeometryRules.IsCode("H"));
            Assert.False(SkillQiGeometryRules.IsCode("h"));
            Assert.False(SkillQiGeometryRules.IsCode(""));

            // wire（小写）→ 内部码：与 S1 的方向闭集逐一对应（禁第二份字母表 ⇒ 这里显式对一遍）
            for (int i = 0; i < SkillLaunchParams.DirectionWireNames.Count; i++)
            {
                string wire = SkillLaunchParams.DirectionWireNames[i];
                string code;
                if (string.Equals(wire, SkillLaunchParams.DirectionAuto, StringComparison.Ordinal))
                {
                    Assert.False(SkillQiGeometryRules.TryToCode(wire, out code));   // auto 不是几何码
                    continue;
                }
                Assert.True(SkillQiGeometryRules.TryToCode(wire, out code), wire);
                Assert.Equal(wire.ToUpperInvariant(), code);
            }

            Assert.False(SkillQiGeometryRules.TryToCode("z", out _));
            Assert.False(SkillQiGeometryRules.TryToCode("auto", out _));
            Assert.False(SkillQiGeometryRules.TryToCode("", out _));
        }

        [Fact]
        public void ResolveCode_AutoAndGarbageFallBackToH_ExplicitCodesPassThrough()
        {
            // spec §3.2.6：兜底 H；S2 期 auto **一律**兜底 H（映射表归 S3）
            Assert.Equal(SkillQiGeometryRules.CodeH, SkillQiGeometryRules.ResolveCode(SkillLaunchParams.DirectionAuto));
            Assert.Equal(SkillQiGeometryRules.CodeH, SkillQiGeometryRules.ResolveCode("zz"));
            Assert.Equal(SkillQiGeometryRules.CodeH, SkillQiGeometryRules.ResolveCode(null));
            Assert.Equal(SkillQiGeometryRules.CodeH, SkillLaunchProjectileRules.FallbackDirection.ToUpperInvariant());

            foreach (string wire in SkillLaunchParams.DirectionWireNames)
            {
                if (string.Equals(wire, SkillLaunchParams.DirectionAuto, StringComparison.Ordinal)) continue;
                Assert.Equal(wire.ToUpperInvariant(), SkillQiGeometryRules.ResolveCode(wire));
            }
        }

        // ============================================================================================
        // 六码逐码几何（forward / up / roll / 出生点）
        // ============================================================================================

        [Theory]
        [InlineData("H", 90f)]
        [InlineData("V", 0f)]
        [InlineData("D", -45f)]
        [InlineData("U", 45f)]
        public void FlatCodes_ForwardIsHorizontal_UpIsWorldUp_RollPerCode(string code, float expectedRoll)
        {
            // 输入刻意给一个已拍平的 fwd + 一个高位手骨骼：H/V/D/U 必须只吃 fwd（水平），绝不斜飞
            var input = new QiGeometryInput(
                new DdVec3(10f, 2f, 5f),
                new DdVec3(0f, 0f, 2f),          // 未归一 ⇒ 本类内部归一
                new DdVec3(10f, 4f, 5.5f),        // 手骨骼高（y=4 ⇒ 必须被钳到腰部 3.0）
                1f, 0.8f, 8);

            QiShot[] shots = SkillQiGeometryRules.ResolveShots(code, input);
            Assert.Single(shots);
            QiShot s = shots[0];

            Assert.Equal(0f, s.Fy, 5);                       // 飞行方向恒水平
            Assert.Equal(1f, s.Fz, 5);
            Assert.Equal(0f, s.Fx, 5);
            Assert.Equal(0f, s.Ux, 5);                       // up = 世界 up
            Assert.Equal(1f, s.Uy, 5);
            Assert.Equal(0f, s.Uz, 5);
            Assert.Equal(expectedRoll, s.RollDeg);

            // 出生点 = **身体中心**：脚底 + 前向（已拍平）×0.9m，y 钳到腰部（脚底 2 + 1.0 = 3.0）；
            // 手骨骼（y=4 / z=5.5）**完全不参与**（2026-12-05 端内拍板 F2；变异 M14 改回 hand.X 时这条炸）
            Assert.Equal(10f, s.Ox, 4);
            Assert.Equal(3f, s.Oy, 4);
            Assert.Equal(5f + SkillQiGeometryRules.FallbackForwardOffsetMeters, s.Oz, 4);
        }

        [Theory]
        [InlineData("H")]
        [InlineData("V")]
        [InlineData("D")]
        [InlineData("U")]
        [InlineData("X")]
        public void FlatCodes_BirthPointIsBodyCenter_IndependentOfHand(string code)
        {
            // 同一个脚底 + 同一个朝向（斜向前，专门验「偏移沿归一化后的前向」），只改右手骨骼位置：
            // 出生点必须**逐位一样**。为什么钉这条：手骨骼的 X/Z 随挥砍动画摆动，剑气起点跟着动 = 玩家无法预判
            // （2026-12-05 尘端内拍板：平飞一律身体中心；T 直刺已统一到同一口径，见 CodeT_* 系列）。
            var foot = new DdVec3(10f, 2f, 5f);
            var fwd = new DdVec3(1f, 0f, 1f);              // 未归一：内部归一成 (0.7071, 0, 0.7071)

            QiShot farHand = SkillQiGeometryRules.ResolveShots(code,
                new QiGeometryInput(foot, fwd, new DdVec3(-40f, 9f, -7f), 1f, 0.8f, 8))[0];
            QiShot noHand = SkillQiGeometryRules.ResolveShots(code,
                new QiGeometryInput(foot, fwd, null, 1f, 0.8f, 8))[0];

            float offset = SkillQiGeometryRules.FallbackForwardOffsetMeters / (float)Math.Sqrt(2.0);
            Assert.Equal(10f + offset, farHand.Ox, 4);
            Assert.Equal(5f + offset, farHand.Oz, 4);
            Assert.Equal(2f + 1f, farHand.Oy, 4);          // 腰部高度 = 脚底 + 1.0
            // 有没有手骨骼 ⇒ 出生点一字不差（M14 判红出口：改回 hand.X 后 farHand.Ox 会跳到 −40 附近）
            Assert.Equal(farHand.Ox, noHand.Ox, 4);
            Assert.Equal(farHand.Oz, noHand.Oz, 4);
            Assert.Equal(farHand.Oy, noHand.Oy, 4);
        }

        // ----------------------------------------------------------------------------------------
        // T 直刺（2026-12-05 晚尘拍板：与平飞同口径 —— 水平前向 + 身体中心，唯一区别 = 枪尖造型 + RollTDeg）
        // 旧口径的两条锁（`CodeT_UsesAimWithPitch_AndHandHeightIsNotClamped` /
        // `CodeT_DegenerateAimFallsBackToFlatForward`）已按拍板**整体反转**：前者改写为下面的 M16/M17 靶面，
        // 后者合并进 `CodeT_DegenerateForwardFallsBackToPlusZ`。
        // ----------------------------------------------------------------------------------------

        [Theory]
        [InlineData("H")]
        [InlineData("V")]
        [InlineData("D")]
        [InlineData("U")]
        public void CodeT_SharesBirthAndForwardWithFlatCodes(string flatCode)
        {
            // 同一份事实 ⇒ T 与平飞码的出生点 / forward / up **逐位相同**；手骨骼给极端值（-40,9,-7）也不参与。
            // 为什么用逐位相等而不是近似：两者走同一条 ResolveFallbackOrigin + 同一份已归一 fwd，
            // 任何一位不同都说明 T 还在偷吃别的输入（变异 M16：把带俯仰的方向塞回 T 的 forward 时这里炸）。
            var input = new QiGeometryInput(
                new DdVec3(7f, 1.5f, -4f),
                new DdVec3(1f, 0f, 2f),                 // 未归一 ⇒ 内部归一
                new DdVec3(-40f, 9f, -7f),              // 极端手骨骼：两边都不得读它
                1f, 0.8f, 8);

            QiShot t = SkillQiGeometryRules.ResolveShots("T", input)[0];
            QiShot flat = SkillQiGeometryRules.ResolveShots(flatCode, input)[0];

            Assert.Equal(flat.Ox, t.Ox);
            Assert.Equal(flat.Oy, t.Oy);
            Assert.Equal(flat.Oz, t.Oz);
            Assert.Equal(flat.Fx, t.Fx);
            Assert.Equal(flat.Fy, t.Fy);
            Assert.Equal(flat.Fz, t.Fz);
            Assert.Equal(flat.Ux, t.Ux);
            Assert.Equal(flat.Uy, t.Uy);
            Assert.Equal(flat.Uz, t.Uz);

            // T 自身仍须成立的两条：恒水平 + 腰部高度（脚底 1.5 + 1.0）
            Assert.Equal(0f, t.Fy, 5);
            Assert.Equal(1.5f + SkillQiGeometryRules.WaistHeightMeters, t.Oy, 4);

            // 造型侧区别：T 的滚转角恒取 RollTDeg（**实读常量**，禁写死 0），且不带第二片网格
            Assert.Equal(SkillQiGeometryRules.RollTDeg, t.RollDeg);
            Assert.False(t.HasSecondBlade);
            Assert.True(float.IsNaN(t.SecondRollDeg));
        }

        [Fact]
        public void CodeT_IgnoresHand_AndFlattensPitchedForward()
        {
            var foot = new DdVec3(2f, 0.5f, -3f);

            // ① 手骨骼极端值 vs 无手骨骼：T 出生点与方向**逐位不变**（M17 靶面：改回手位置时 Ox/Oy/Oz 一起炸）
            QiShot withHand = SkillQiGeometryRules.ResolveShots("T",
                new QiGeometryInput(foot, new DdVec3(0f, 0f, 1f), new DdVec3(50f, 50f, 50f), 1f, 0.8f, 8))[0];
            QiShot noHand = SkillQiGeometryRules.ResolveShots("T",
                new QiGeometryInput(foot, new DdVec3(0f, 0f, 1f), null, 1f, 0.8f, 8))[0];
            Assert.Equal(noHand.Ox, withHand.Ox);
            Assert.Equal(noHand.Oy, withHand.Oy);
            Assert.Equal(noHand.Oz, withHand.Oz);
            Assert.Equal(noHand.Fx, withHand.Fx);
            Assert.Equal(noHand.Fy, withHand.Fy);
            Assert.Equal(noHand.Fz, withHand.Fz);

            // ② 俯仰**无论从哪条路进来**都被拍平：前向带 0.6 的 y（旧 aim 的典型值）⇒ 输出 forward 严格水平；
            //    出生点也回到腰部（旧口径「手骨骼 y=1.7 + 俯仰×0.25」会给出非腰部高度）
            QiShot pitched = SkillQiGeometryRules.ResolveShots("T",
                new QiGeometryInput(foot, new DdVec3(0f, 0.6f, 0.8f), new DdVec3(0f, 1.7f, 0.3f), 1f, 0.8f, 8))[0];
            Assert.Equal(0f, pitched.Fy, 6);
            Assert.Equal(0f, pitched.Fx, 6);
            Assert.Equal(1f, pitched.Fz, 6);
            Assert.Equal(2f, pitched.Ox, 4);
            Assert.Equal(0.5f + 1f, pitched.Oy, 4);
            Assert.Equal(-3f + SkillQiGeometryRules.FallbackForwardOffsetMeters, pitched.Oz, 4);
        }

        [Fact]
        public void CodeT_DegenerateForwardFallsBackToPlusZ()
        {
            // 旧锁「T 退化回 fwd（aim 为空/脏）」随口径反转失去意义（aim 已不是输入面）⇒ 合并成这条：
            // T 只可能退化在**前向**上，走与 H/V/D/U 同一条 NormalizeHorizontal ⇒ 回落 +Z 并照常前移偏移量。
            var input = new QiGeometryInput(
                new DdVec3(0f, 0f, 0f), new DdVec3(0f, 0f, 0f), null,
                1f, 0.8f, 8);

            QiShot t = SkillQiGeometryRules.ResolveShots("T", input)[0];
            Assert.Equal(0f, t.Fx, 5);
            Assert.Equal(0f, t.Fy, 5);
            Assert.Equal(1f, t.Fz, 5);
            Assert.Equal(SkillQiGeometryRules.RollTDeg, t.RollDeg);
            Assert.Equal(SkillQiGeometryRules.FallbackForwardOffsetMeters, t.Oz, 4);
            Assert.Equal(1f, t.Oy, 4);
        }

        [Fact]
        public void SourceLock_AimIsNoLongerAnInputAnywhere()
        {
            // 「aim 完全不进 T 几何」的最强形式 = **输入面里根本没有 aim**：字段删了，宿主也不再读视线。
            // 结构证明由本文件承担（所有 QiGeometryInput 构造点都是 6 参 foot/fwd/hand/spawn/ring/count，
            // 给 aim 就编译失败）；下面四条子串断言守住「别偷偷复活 aim 通道」。
            string core = ReadSource("src", "Core", "SkillQiGeometryRules.cs");
            Assert.DoesNotContain("DdVec3 Aim", core);
            Assert.DoesNotContain("input.Aim", core);
            Assert.DoesNotContain("NormalizeOr(", core);

            // 宿主侧探针取**调用形** `.GetAimDir(`（注释里允许出现这个词，调用不允许）
            string host = ReadSource("src", "SkillLaunchProjectileRuntime.cs");
            Assert.DoesNotContain(".GetAimDir(", host);
            Assert.Contains("new QiGeometryInput(", host);
        }

        [Fact]
        public void CodeR_RingSpreadsEvenly_RadialBirthOnWaistCircle()
        {
            var input = new QiGeometryInput(
                new DdVec3(3f, 1f, -2f),
                new DdVec3(0f, 0f, 1f),
                new DdVec3(99f, 99f, 99f),      // 环形布局**不读**手骨骼（spec：以脚底为心）
                1f, 0.8f, 4);

            QiShot[] shots = SkillQiGeometryRules.ResolveShots("R", input);
            Assert.Equal(4, shots.Length);

            float sumX = 0f, sumZ = 0f;
            for (int i = 0; i < shots.Length; i++)
            {
                QiShot s = shots[i];
                Assert.Equal(0f, s.Fy, 5);                     // 各发水平
                Assert.Equal(2f, s.Oy, 4);                     // 腰部高度 = 脚底 1 + 1
                Assert.Equal(0f, s.RollDeg);                   // 各发按 V 基态
                Assert.Equal(1f, Math.Sqrt(s.Fx * s.Fx + s.Fz * s.Fz), 4);

                // 出生点落在「脚底为心、0.8m 半径」的水平圆上（y 无关）
                float dx = s.Ox - 3f;
                float dz = s.Oz + 2f;
                Assert.Equal(0.8f, (float)Math.Sqrt(dx * dx + dz * dz), 4);

                // 沿径向飞出：出生点偏移方向 == 飞行方向
                Assert.Equal(s.Fx * 0.8f, dx, 4);
                Assert.Equal(s.Fz * 0.8f, dz, 4);

                sumX += s.Fx;
                sumZ += s.Fz;
            }
            // 360° 均分 ⇒ 向量和 ≈ 0（相邻夹角 90°）
            Assert.Equal(0f, sumX, 4);
            Assert.Equal(0f, sumZ, 4);

            // 相邻两发夹角 90°（点积 0）
            Assert.Equal(0f, shots[0].Fx * shots[1].Fx + shots[0].Fz * shots[1].Fz, 4);
        }

        [Fact]
        public void CodeR_CountIsClampedAndDefaults()
        {
            var input = new QiGeometryInput(
                new DdVec3(0f, 0f, 0f), new DdVec3(0f, 0f, 1f), null,
                1f, 0.8f, 99);
            Assert.Equal(SkillLaunchParams.MaxRingCount, SkillQiGeometryRules.ResolveShots("R", input).Length);

            var zero = new QiGeometryInput(
                new DdVec3(0f, 0f, 0f), new DdVec3(0f, 0f, 1f), null,
                1f, 0.8f, 0);
            Assert.Equal(SkillLaunchParams.DefaultRingCount, SkillQiGeometryRules.ResolveShots("R", zero).Length);
        }

        [Fact]
        public void CodeX_FiresOneShotCarryingTwoBlades_SecondRollIsPlus45()
        {
            // X = **一道剑气**：单发几何（首发 −45°，与 D 同姿）+ SecondRollDeg = +45°（第二片，与 U 同姿）。
            // 命中只判一次、不消费 count（spec §9-R2 12-05 晚修正 / §9-R11）—— 两片网格烘进同一弹体。
            var input = new QiGeometryInput(
                new DdVec3(0f, 0f, 0f), new DdVec3(0f, 0f, 1f), null,
                1f, 0.8f, 8);

            QiShot[] shots = SkillQiGeometryRules.ResolveShots("X", input);
            Assert.Single(shots);                                             // 只发 1 发（不是 2 发）
            QiShot shot = shots[0];
            Assert.Equal(SkillQiGeometryRules.RollDDeg, shot.RollDeg);        // 首发 D 姿（−45°）
            Assert.True(shot.HasSecondBlade);                                 // 带第二片
            Assert.Equal(SkillQiGeometryRules.RollUDeg, shot.SecondRollDeg);  // 第二片 U 姿（+45°）
            Assert.Equal(1f, shot.Fz, 5);                                     // 水平前飞
            Assert.Equal(1f, shot.Oy, 4);                                     // 腰部

            // 其它方向不带第二片（单发结构一字不动）
            foreach (string code in new[] { "H", "V", "D", "U", "T" })
            {
                QiShot[] one = SkillQiGeometryRules.ResolveShots(code, input);
                Assert.Single(one);
                Assert.False(one[0].HasSecondBlade, code + " 不应带第二片网格");
                Assert.True(float.IsNaN(one[0].SecondRollDeg));
            }

            // R 的每一发也不带第二片
            foreach (QiShot ringShot in SkillQiGeometryRules.ResolveShots("R", input))
            {
                Assert.False(ringShot.HasSecondBlade);
            }
        }

        [Fact]
        public void Fallback_NoHand_UsesWaistPlusFlatForwardOffset()
        {
            var input = new QiGeometryInput(
                new DdVec3(1f, 0f, 2f),
                new DdVec3(0f, 0f, 1f),
                null,                                            // 取不到骨骼
                1f, 0.8f, 8);

            QiShot s = SkillQiGeometryRules.ResolveShots("V", input)[0];
            Assert.Equal(1f, s.Ox, 4);
            Assert.Equal(1f, s.Oy, 4);                            // 脚底 0 + 1.0
            Assert.Equal(2f + 0.9f, s.Oz, 4);                     // fwd×0.9
        }

        [Fact]
        public void DegenerateForward_FallsBackToPlusZ()
        {
            var input = new QiGeometryInput(
                new DdVec3(0f, 0f, 0f), new DdVec3(0f, 0f, 0f), null,
                1f, 0.8f, 8);

            QiShot s = SkillQiGeometryRules.ResolveShots("H", input)[0];
            Assert.Equal(0f, s.Fx, 5);
            Assert.Equal(1f, s.Fz, 5);                            // 退化 ⇒ +Z
        }

        [Fact]
        public void UnknownCode_FallsBackToHorizontalShot_NotEmptyArray()
        {
            var input = QiGeometryInput.Simple(new DdVec3(0f, 0f, 0f), new DdVec3(0f, 0f, 1f));
            QiShot[] shots = SkillQiGeometryRules.ResolveShots("Q", input);   // 闭集外
            Assert.Single(shots);
            Assert.Equal(SkillQiGeometryRules.RollHDeg, shots[0].RollDeg);    // = H 兜底
            Assert.Equal(1f, shots[0].Fz, 5);
        }

        [Fact]
        public void WaistHeightIsSanitizedForNanInput()
        {
            var input = new QiGeometryInput(
                new DdVec3(0f, 0f, 0f), new DdVec3(0f, 0f, 1f), null,
                float.NaN, float.NaN, 8);

            QiShot s = SkillQiGeometryRules.ResolveShots("V", input)[0];
            Assert.False(float.IsNaN(s.Oy));
            Assert.Equal(SkillQiGeometryRules.WaistHeightMeters, s.Oy, 4);

            // 环比半径脏值 ⇒ 回退缺省半径（不产出 NaN 出生点）
            QiShot ringShot = SkillQiGeometryRules.ResolveShots("R", input)[0];
            Assert.False(float.IsNaN(ringShot.Ox));
            Assert.False(float.IsNaN(ringShot.Oz));
        }

        // ============================================================================================
        // min_distance 贴脸硬闸（spec §3.3.2 第一道；变异 M1/M2 的靶面）
        // ============================================================================================

        [Fact]
        public void MinDistance_StrictlyLessBoundary_1499Skips_15And1501Hit()
        {
            var foot = new DdVec3(0f, 0f, 0f);

            // 1.499 < 1.5 ⇒ 跳过（不加入 _hitIds，跑远后仍可被后续帧命中）
            Assert.True(SkillQiGeometryRules.ShouldSkipByMinDistance(foot, new DdVec3(1.499f, 0f, 0f), 1.5f));
            // 1.5 == 边界 ⇒ **允许命中**（严格小于；变异 M1 把 < 改成 <= 时这条会炸）
            Assert.False(SkillQiGeometryRules.ShouldSkipByMinDistance(foot, new DdVec3(1.5f, 0f, 0f), 1.5f));
            // 1.501 > 边界 ⇒ 命中
            Assert.False(SkillQiGeometryRules.ShouldSkipByMinDistance(foot, new DdVec3(1.501f, 0f, 0f), 1.5f));
        }

        [Fact]
        public void MinDistance_UsesHorizontalXzOnly()
        {
            var foot = new DdVec3(0f, 0f, 0f);

            // 三维距离 5.1m 但水平只有 1.0m ⇒ 仍算贴脸（跳过）：贴脸是地面战术概念，身高差不改变判定
            Assert.True(SkillQiGeometryRules.ShouldSkipByMinDistance(foot, new DdVec3(1f, 5f, 0f), 1.5f));
            // 竖直差 20m 但水平 3m ⇒ 不跳过（命中）
            Assert.False(SkillQiGeometryRules.ShouldSkipByMinDistance(foot, new DdVec3(3f, 20f, 0f), 1.5f));
            // 纯 Z 方向同样按水平算
            Assert.True(SkillQiGeometryRules.ShouldSkipByMinDistance(foot, new DdVec3(0f, 0f, -1.4f), 1.5f));

            // 水平距离函数本身只吃 X/Z（变异 M2 把判据换成三维距离时上面两条会炸）
            Assert.Equal(1f, SkillQiGeometryRules.HorizontalDistance(foot, new DdVec3(1f, 99f, 0f)), 4);
            Assert.Equal(5f, SkillQiGeometryRules.HorizontalDistance(foot, new DdVec3(3f, 0f, 4f)), 4);
        }

        [Fact]
        public void MinDistance_ZeroOrDirtyDisablesTheGate()
        {
            var foot = new DdVec3(0f, 0f, 0f);
            var same = new DdVec3(0f, 0f, 0f);

            Assert.False(SkillQiGeometryRules.ShouldSkipByMinDistance(foot, same, 0f));       // 0 = 关闭
            Assert.False(SkillQiGeometryRules.ShouldSkipByMinDistance(foot, same, -1f));      // 负值 = 关闭
            Assert.False(SkillQiGeometryRules.ShouldSkipByMinDistance(foot, same, float.NaN)); // NaN = 关闭
            Assert.True(SkillQiGeometryRules.ShouldSkipByMinDistance(foot, same, 1.5f));
        }

        [Fact]
        public void MinDistance_MeasuresFromCasterFoot_NotFromSpawnPoint()
        {
            // spec §3.3.4：硬闸恒从**玩家脚底**量 ⇒ 「刀锋在身前 1m」不会把 1.5m 圈缩成 0.5m。
            // 这里直接锁语义：casterFoot 给脚底时，身前 1.0m 的目标仍被闸（若误用出生点就会判「命中」）。
            var foot = new DdVec3(10f, 3f, 10f);
            var target = new DdVec3(11f, 3f, 10f);      // 水平 1.0m
            Assert.True(SkillQiGeometryRules.ShouldSkipByMinDistance(foot, target, 1.5f));
        }

        // ============================================================================================
        // 扫掠起点前移（spec §3.3.2 第二道；变异 M3 的靶面）
        // ============================================================================================

        [Fact]
        public void SweepStart_ForwardedToMinDistanceCircle_OnWaistHeight()
        {
            var foot = new DdVec3(2f, 1f, 3f);
            DdVec3 start = SkillQiGeometryRules.ResolveSweepStart(foot, new DdVec3(0f, 0f, 1f), 1.5f);

            Assert.Equal(2f, start.X, 4);
            Assert.Equal(1f + SkillQiGeometryRules.WaistHeightMeters, start.Y, 4);   // 腰部（不是胸口 1.15）
            Assert.Equal(3f + 1.5f, start.Z, 4);
        }

        [Fact]
        public void SweepStart_IgnoresPitch_AndKeepsZeroPathWhenGateOff()
        {
            var foot = new DdVec3(0f, 0f, 0f);

            // **拍平是拍板选择，不是遗漏**（spec §3.3.4，2026-12-05 尘拍板 B 案）：
            // T 直刺的三维 dir 沿视线前移 1.5m 时，45° 斜射会让起点沉入地下或抬高 1 米，首帧扫掠反而漏判；
            // 所以扫掠起点**一律拍平水平并取腰部高度**，与贴脸硬闸（水平 XZ、脚底对脚底）保持同一口径；
            // 斜射时两道判据略有差异，以硬闸为权威（保守方向：宁可少打，不可贴脸双判）。
            // 带俯仰的 forward 也要拍平后再前移（防止「斜射时起点沉进地面」）
            DdVec3 pitched = SkillQiGeometryRules.ResolveSweepStart(foot, new DdVec3(0f, 0.6f, 0.8f), 2f);
            Assert.Equal(0f, pitched.Y - SkillQiGeometryRules.WaistHeightMeters, 4);
            Assert.Equal(2f, pitched.Z, 4);

            // min_distance == 0 ⇒ **逐位走旧路径**（胸口 1.15m，x/z 不动）—— 21 条基线零漂移的前提
            DdVec3 legacy = SkillQiGeometryRules.ResolveSweepStart(foot, new DdVec3(0f, 0f, 1f), 0f);
            Assert.Equal(0f, legacy.X, 5);
            Assert.Equal(SkillQiGeometryRules.LegacyChestHeightMeters, legacy.Y, 5);
            Assert.Equal(0f, legacy.Z, 5);

            // NaN / 负值同样走旧路径（不产出 NaN 起点）
            Assert.Equal(SkillQiGeometryRules.LegacyChestHeightMeters,
                SkillQiGeometryRules.ResolveSweepStart(foot, new DdVec3(0f, 0f, 1f), float.NaN).Y, 5);
            Assert.Equal(SkillQiGeometryRules.LegacyChestHeightMeters,
                SkillQiGeometryRules.ResolveSweepStart(foot, new DdVec3(0f, 0f, 1f), -3f).Y, 5);
        }

        // ============================================================================================
        // 限流帽（spec §3.1.7；变异 M9 的靶面）
        // ============================================================================================

        [Fact]
        public void LaunchCap_AllowsFourPerHitEvent_ThenStops()
        {
            Assert.Equal(4, SkillLaunchParams.MaxLaunchesPerHit);

            Assert.True(SkillQiGeometryRules.CanLaunchMore(0));
            Assert.True(SkillQiGeometryRules.CanLaunchMore(1));
            Assert.True(SkillQiGeometryRules.CanLaunchMore(2));
            Assert.True(SkillQiGeometryRules.CanLaunchMore(3));
            // 第 5 发起跳过（变异 M9：帽值改 0 / 判据恒 true 时这条会炸）
            Assert.False(SkillQiGeometryRules.CanLaunchMore(4));
            Assert.False(SkillQiGeometryRules.CanLaunchMore(5));
        }

        [Fact]
        public void CapCostOfShot_RingCostsOneUnitPerRing_OtherCodesOnePerShot()
        {
            // 环形 R：整道环只有第 0 个弹体占 1 个帽额、其余 0（2026-12-05 端内实证「首发=4/8」的修法，尘拍板）
            for (int i = 0; i < SkillLaunchParams.MaxRingCount; i++)
            {
                Assert.Equal(i == 0 ? 1 : 0, SkillQiGeometryRules.CapCostOfShot("R", i));
                Assert.Equal(i == 0 ? 1 : 0, SkillQiGeometryRules.CapCostOfShot("r", i));   // wire 值同口径
            }

            // 其余方向（含 T 直刺 / X 交叉 / 闭集外兜底 H）仍是「一个弹体 1 额」
            foreach (string code in new[] { "H", "V", "D", "U", "T", "X", "", "Q" })
            {
                for (int i = 0; i < SkillLaunchParams.MaxRingCount; i++)
                {
                    Assert.Equal(1, SkillQiGeometryRules.CapCostOfShot(code, i));
                }
            }

            Assert.True(SkillQiGeometryRules.IsGroupedCapCode("r"));
            Assert.True(SkillQiGeometryRules.IsGroupedCapCode("R"));
            Assert.False(SkillQiGeometryRules.IsGroupedCapCode("h"));
            Assert.False(SkillQiGeometryRules.IsGroupedCapCode("t"));
            Assert.False(SkillQiGeometryRules.IsGroupedCapCode(""));
        }

        [Fact]
        public void CapCostOfShot_TwoRingPerHitEvent_ModelMatchesCoreRule()
        {
            // 行为模型（与 SkillLaunchProjectileRuntime 的 ④/⑤ 同形：0 额弹体不过闸、按 Core 帽额累加）
            int counter = 0;

            // ① 单块 8 发环：**8 发全出、计数只 +1**（旧行为 = 4 发 + 计数 4 ⇒ 变异 M15 的判红出口）
            Assert.Equal(8, SimulateLaunchBlock("r", 8, ref counter));
            Assert.Equal(1, counter);

            // ② 4 条不同技能各发一道环（共享同一命中事件计数）⇒ 32 发全出、计数正好用满帽 4
            counter = 0;
            int total = 0;
            for (int e = 0; e < 4; e++) total += SimulateLaunchBlock("r", 8, ref counter);
            Assert.Equal(32, total);
            Assert.Equal(SkillLaunchParams.MaxLaunchesPerHit, counter);

            // ③ 第 5 道环：帽已满 ⇒ 一发不放（环形只是「按一道计」，不是不受限流）
            Assert.Equal(0, SimulateLaunchBlock("r", 8, ref counter));
            Assert.Equal(SkillLaunchParams.MaxLaunchesPerHit, counter);

            // ④ 已用 3 额 + 一道环：环仍全出（0 额弹体不再过闸，否则环又只剩半圈）
            counter = 3;
            Assert.Equal(8, SimulateLaunchBlock("r", 8, ref counter));
            Assert.Equal(4, counter);

            // ⑤ 非环形逐位不变：8 发 H 仍被帽截到 4 发
            counter = 0;
            Assert.Equal(4, SimulateLaunchBlock("h", 8, ref counter));
            Assert.Equal(4, counter);

            // ⑥ 顺序语义：H 先把帽用满 ⇒ 后面的环一发不放
            counter = 0;
            Assert.Equal(4, SimulateLaunchBlock("h", 8, ref counter));
            Assert.Equal(0, SimulateLaunchBlock("r", 8, ref counter));
        }

        // ============================================================================================
        // 宿主接线锁（S2 的「接线没接错」面；离线只能锁形状，行为归端内）
        // ============================================================================================

        [Fact]
        public void Wiring_HardGateSitsInHitLoop_AfterDedup_AndIsGuardedByMinDistance()
        {
            string src = ReadSource("src", "SkillPrimitiveComponents.cs");

            // 硬闸在 _hitIds 去重之后、距离判定之前（顺序是语义：被闸掉的目标不进 _hitIds）
            int dedup = src.IndexOf("if (_hitIds.Contains(cid)) continue;", StringComparison.Ordinal);
            int gate = src.IndexOf("SkillQiGeometryRules.ShouldSkipByMinDistance(", StringComparison.Ordinal);
            int dist = src.IndexOf("Vector3.Distance(closest, targetCenter) > _hitRadius", StringComparison.Ordinal);
            Assert.True(dedup > 0 && gate > dedup && dist > gate,
                "贴脸硬闸必须夹在 _hitIds 去重之后、命中半径判定之前（dedup=" + dedup + " gate=" + gate + " dist=" + dist + "）");

            // 只在 minDistance > 0 时才进判据（既有 21 条 projectile 零开销零漂移）
            Assert.Contains("if (_minDistance > 0f)", src);
            // Configure 的新参数缺省 0（既有调用点逐位不变）
            Assert.Contains("float minDistance = 0f", src);
        }

        [Fact]
        public void Wiring_SpawnVolleyStillCallsSpawnSingleWithoutLaunchShot()
        {
            // 本片禁动既有投送路径：SpawnVolley 的调用点必须仍传 `shot = null`（不带 LaunchShot ⇒ 旧口径）。
            // 批 3 · P1-16 在 shot 之后追加三个可选的落点跟踪参数（fallTarget / fallLockRadius / fallOffset），
            // 本锁随之改成新调用形态；语义不变：第 6 参仍是 null（SpawnVolley 不走 launch 子计划）。
            string src = ReadSource("src", "SkillPrimitiveComponents.cs");
            Assert.Contains("SpawnSingle(ctx, chestOrigin, shotSpawn, dir, extras, null,", src);
            Assert.Contains("fallTarget, fallLockRadius, shotSpawn - spawnPos);", src);
        }

        [Fact]
        public void Wiring_LaunchedShotConsumesPatternPrefabAndSpinRollOrder()
        {
            string src = ReadSource("src", "SkillPrimitiveComponents.cs");

            // 造型：载荷 `prefab`（已过白名单归一）接进造型选取链（白名单外 ⇒ 程序化回退，不拒发射）
            Assert.Contains("Prefab = launch.Prefab", src);
            Assert.Contains("shot != null && !string.IsNullOrEmpty(shot.Prefab)", src);

            // 造型方向以**解析后**的码为准（S2 兜底 h / S3 映射后可能是 t；auto→t 不得错拿月牙网格）
            Assert.Contains("string.IsNullOrEmpty(resolvedDirection) ? launch.Direction : resolvedDirection", src);

            // 枪尖造型与 pierce 开关**解耦**：pierce=0 的直刺仍是一把枪尖，不能当场变成一颗球
            Assert.Contains("else if (pierce || (shot != null && !shot.Crescent))", src);

            // 两个旋转的组合顺序：look * Rz(roll) * Ry(BaseSpin)（先站侧立、再绕飞行轴滚转）
            Assert.Contains(
                "Quaternion.Euler(0f, 0f, shot.RollDeg) * Quaternion.Euler(0f, SkillQiGeometryRules.BaseSpinYDeg, 0f)", src);
            // X 交叉码：第二片烘进**同一张网格**（同一 MeshFilter / 同一弹体，不是第二个弹体/第二套命中）
            // 随动记录（联机表现 C · Wave 2 批 B）：双片网格计算随造型段迁到单源 SkillProjectileVisualBuilder（spec 同值）。
            Assert.Contains("shot != null && shot.HasSecondBlade", src);
            string builder = ReadSource("src", "SkillProjectileVisualBuilder.cs");
            Assert.Contains("SkillProjectiles.GetOrCreateDoubleCrescentMesh(", builder);
            Assert.Contains("Quaternion.Inverse(localFirst) * localSecond", builder);
            Assert.Contains("Quaternion localSecond = Quaternion.Euler(0f, 0f, spec.SecondRollDeg) * baseFirst;", builder);
            // 原版克隆件（自带作者朝向）不加基础旋转/滚转
            Assert.Contains("if (shot != null && !vanillaVisual)", src);

            // min_distance 与子计划一路贯到 Configure / 弹体字段
            Assert.Contains("shot != null ? shot.MinDistance : 0f", src);
            Assert.Contains("comp._executePlan = shot.ChildPlan;", src);
        }

        [Fact]
        public void Wiring_RunnerUsesChildPlanOnlyWhenItExists()
        {
            // 弹体命中执行子伤害计划（临时换 Plan，try/finally 还原）——绝不能把载体计划直接重放
            string src = ReadSource("src", "SkillPrimitiveComponents.cs");
            Assert.Contains("private void ExecuteHitPayloads(", src);
            Assert.Contains("SkillPrimitivePlan saved = _ctx.Plan;", src);
            Assert.Contains("_ctx.Plan = _executePlan;", src);
            Assert.Contains("_ctx.Plan = saved;", src);
            Assert.Contains("ExecuteHitPayloads(new Character[] { target }, target.transform.position);", src);
        }

        [Fact]
        public void Wiring_RuntimeUsesCorePredicates_AndCountsLaunches()
        {
            string src = ReadSource("src", "SkillLaunchProjectileRuntime.cs");
            Assert.Contains("SkillQiGeometryRules.ResolveShots(", src);
            // 限流：闸与记账都吃 Core 帽额（环形整道环 1 额，其余每发 1 额 —— 禁宿主自己再写一遍条件）
            Assert.Contains("int capCost = SkillQiGeometryRules.CapCostOfShot(code, i);", src);
            Assert.Contains("if (capCost > 0 && !SkillQiGeometryRules.CanLaunchMore(ctx.LaunchesThisHit))", src);
            Assert.Contains("ctx.LaunchesThisHit += capCost;", src);
            Assert.DoesNotContain("ctx.LaunchesThisHit++", src);   // 逐发 ++ 是「环形被截成半圈」的旧形
            Assert.Contains("SkillQiGeometryRules.ResolveSweepStart(", src);
            Assert.Contains("if (MeleeQiMapRules.IsRangedHitExcluded(ctx.HitWasRanged)) return 0;", src);   // 远程命中闸（S3 已接线，判据单源在 Core）
            Assert.Contains("DdPrimitiveProjectile.SpawnLaunched(", src);  // 禁第二份弹体实现
            Assert.Contains("launch, shot.RollDeg, sweepStart, wire, shot.SecondRollDeg)", src);  // 造型吃解析后方向 + X 第二片滚转角

            // 修复批 M-1：ClearCache 必须连日志去重槽一起复位（退世界/重载后同一桩问题要能再报一次）
            Assert.Contains("s_warned.Clear();", src);
            // 修复批 M-3：子计划缓存与注册表 SkillEmpowerRules 同口径（Ordinal；skill id 是 wire 值，大小写敏感）
            Assert.Contains("new Dictionary<string, ChildEntry>(StringComparer.Ordinal)", src);
            Assert.DoesNotContain("StringComparer.OrdinalIgnoreCase", src);
            // B-1：右手骨骼读取是纯 null 守卫链，不留无日志的静默 catch（Gate b 双棘轮零新增）
            Assert.DoesNotContain("catch (Exception)", src);
        }

        [Fact]
        public void Wiring_ExecutorHasTheBranch_AndLaunchCounterScopeIsHitEvent()
        {
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Contains("case SkillPayloadKind.LaunchProjectile:", executor);
            Assert.Contains("SkillLaunchProjectileRuntime.Execute(ctx, p);", executor);
            // S3 限流作用域裁决（spec §3.1.7）：清零从执行器批入口**移到**赋能钩子入口（一次命中事件一次，
            // 多条 launch 赋能共享总帽）—— 执行器里不得再有无条件清零（否则每条赋能又各自满额）。
            Assert.DoesNotContain("ctx.LaunchesThisHit = 0;", executor);
            Assert.Contains("SkillLaunchProjectileRuntime.ClearCache();", executor);  // 子计划缓存失效点
        }

        // ============================================================================================
        // 零漂移：21 条 projectile 基线行计划编译快照（spec §6#6 / 本片验收 #4）
        // ============================================================================================

        [Fact]
        public void BaselineProjectilePlans_CompileBitIdentical_TwentyOneRows()
        {
            List<ActiveSkillRowV2> rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);

            var actual = new List<string>();
            foreach (ActiveSkillRowV2 row in rows)
            {
                if (row.Delivery != SkillDelivery.Projectile) continue;
                SkillPrimitivePlan plan;
                string error;
                Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), row.SkillId + " 编译失败：" + error);

                var kinds = new StringBuilder();
                for (int i = 0; i < plan.Payloads.Count; i++)
                {
                    if (i > 0) kinds.Append(',');
                    kinds.Append(SkillV2Enums.ToWire(plan.Payloads[i].Kind));
                }

                // 退役批 R3a：pattern / spread_deg 两列随机制删除，快照只剩后继可观察量
                actual.Add(row.SkillId
                    + "|" + SkillParamSyntax.Fmt(plan.Delivery.Speed)
                    + "|" + SkillParamSyntax.Fmt(plan.Delivery.SplashRadius)
                    + "|" + (plan.Delivery.Pierce ? 1 : 0)
                    + "|" + plan.Delivery.Count
                    + "|" + SkillParamSyntax.Fmt(plan.Delivery.Radius)
                    + "|" + SkillParamSyntax.Fmt(plan.Delivery.Distance)
                    + "|" + kinds);
            }

            // 快照 = 直接从 data/active_skill_defs.csv 的 21 行 delivery/payloads 列读出（禁按解析器自证）
            string[] expected =
            {
                "W01_A01|20|0|0|0|0|0|damage",
                "W07_A01|24|0|0|0|0|0|damage",
                "W07_A09|24|0|0|0|0|0|damage",
                "W08_A01|24|0|0|0|0|0|damage",
                "W08_A02|24|0|0|0|0|0|damage",
                "W08_A03|24|0|0|0|0|0|damage,apply_debuff",
                "W10_A01|24|0|0|0|0|0|damage",
                "W10_A02|24|0|0|0|0|0|damage",
                "W10_A03|24|0|0|0|0|0|damage",
                "W10_A04|24|0|0|0|0|0|damage",
                "W21_A02|24|0|0|0|0|0|damage",
                "B09_A01|24|0|0|0|0|0|damage",
                "B10_A09|20|0|0|0|0|0|damage",
                "B14_A04|20|0|0|0|0|0|damage",
                "B15_A02|18|2.5|0|0|0|0|damage",
                "B20_A02|18|2.5|0|0|0|0|damage",
                "B22_A01|24|0|0|0|0|0|damage",
                "B28_A09|20|0|0|0|0|0|damage",
                "S06_A03|20|0|0|0|0|0|damage",
                "S06_A05|22|2|0|0|0|0|damage",
                "S06_A09|20|0|0|0|0|0|damage",
            };

            Assert.Equal(expected.Length, actual.Count);
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Equal(expected[i], actual[i]);
            }
        }

        [Fact]
        public void BaselineProjectileRows_CarryNoLaunchKeys_SoMinDistanceIsAlwaysZeroThere()
        {
            // min_distance / direction 只活在 payload 域且基线 0 存量 ⇒ 21 条的「minDistance 缺省 0 路径」
            // 是构造性的（不是「默认值碰巧取 0」）：键在本域根本没有生产能力（spec §3.3.3）。
            List<ActiveSkillRowV2> rows = LoadActiveRows();
            int projectile = 0;
            foreach (ActiveSkillRowV2 row in rows)
            {
                for (int i = 0; i < row.Payloads.Count; i++)
                {
                    Assert.NotEqual(SkillPayloadKind.LaunchProjectile, row.Payloads[i].Kind);
                    Assert.False(row.Payloads[i].Params.Has(SkillLaunchParams.MinDistanceKey));
                    Assert.False(row.Payloads[i].Params.Has(SkillLaunchParams.DirectionKey));
                }
                Assert.False(row.DeliveryParams.Has(SkillLaunchParams.MinDistanceKey),
                    row.SkillId + " 的投送域不该有 min_distance（本批不进 delivery 域）");
                if (row.Delivery == SkillDelivery.Projectile) projectile++;
            }
            Assert.Equal(21, projectile);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            string path = Path.Combine(RepoRoot(), "data", "active_skill_defs.csv");
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            List<ActiveSkillRowV2> rows = SkillCsvV2Parser.ParseActiveCsv(text, "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            return rows;
        }

        /// <summary>
        /// `SkillLaunchProjectileRuntime.Execute` 逐发循环的离线模型（与那几句宿主代码同形）：
        /// 帽额取自 Core <see cref="SkillQiGeometryRules.CapCostOfShot"/>，只对 &gt; 0 的弹体过闸。
        /// 为什么要有模型：宿主在 Unity 侧跑不了 xUnit，所以「帽额怎么算」必须是 Core 纯函数，
        /// 模型只把「循环怎么用它」写下来；接线那一侧由 <see cref="Wiring_RuntimeUsesCorePredicates_AndCountsLaunches"/> 锁形状。
        /// </summary>
        private static int SimulateLaunchBlock(string code, int shots, ref int counter)
        {
            int launched = 0;
            for (int i = 0; i < shots; i++)
            {
                int capCost = SkillQiGeometryRules.CapCostOfShot(code, i);
                if (capCost > 0 && !SkillQiGeometryRules.CanLaunchMore(counter)) break;
                counter += capCost;
                launched++;
            }
            return launched;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
