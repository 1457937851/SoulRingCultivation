using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// visual4 补 · **剑气斩月牙「腰高起手 + 定高平飞」回归锁**（端内缺陷：月牙从脚底飞出去）。
    ///
    /// 缺陷成因（逐处证据见 <see cref="CrescentFlightRules"/> 头注释）：
    ///   · 出生点其实一直是对的（脚底 + MeleeFxHeight）——出问题的是**飞行方向从未被约束**：
    ///     通用原语分支用 `(AimPoint - spawnPos).normalized`，而 AimPoint 是相机射线打到的**世界落点**
    ///     （地面/地形/敌人身上）⇒ 方向天生朝下；
    ///   · 月牙几何是竖直弦 1.4m（枢轴在弧带中心），枢轴在腰部时下缘只有 0.25m
    ///     ⇒ 方向只要有一点下倾，弧带可见部分就压到脚踝/地面，读作「从脚底飞出」；
    ///   · 出生之后没有任何一处把 y 钉住：位移推进与撞墙弹射都在改写 y。
    ///
    /// 本文件的锁分两层：
    ///   <b>行为层</b>（<see cref="CrescentFlightRules"/> 四条纯函数，真值表 + 240 帧推进循环）；
    ///   <b>源码层</b>（先剔注释，禁注释满足锁）：两条月牙路径（通用原语 / legacy）都必须
    ///   ① 起手 y 吃 <c>LaunchHeightWorld</c>　② 方向吃 <c>Horizontalize</c>　③ 每帧推进吃 <c>Advance</c>，
    ///   且负向禁回旧写法（`spawnPos.y = ctx.Origin.y + …` / `transform.position += transform.forward …` /
    ///   `player.transform.forward * 1.2f`）。
    /// </summary>
    public sealed class RangeVfxCrescentFlightTests
    {
        // ============================================================================================
        // 行为层 ①：起手高度 = 脚底 + 常量（腰部）
        // ============================================================================================

        [Fact]
        public void LaunchHeight_IsWaistHeightRelativeToFeet()
        {
            // 1.0m 与近战演出同一单源（横扫/弧光/枪尖都吃 MeleeFxHeight），落在拍板带 [0.9, 1.1]
            Assert.Equal(MeleeFxRules.MeleeFxHeight, CrescentFlightRules.LaunchHeightMeters);
            Assert.True(CrescentFlightRules.IsLaunchHeightInBand(),
                "月牙起手高度越出拍板带：" + CrescentFlightRules.LaunchHeightMeters);
            Assert.Equal(0.9f, CrescentFlightRules.LaunchHeightMinMeters);
            Assert.Equal(1.1f, CrescentFlightRules.LaunchHeightMaxMeters);

            // 相对脚底：脚底 y 任意，起手 y 恒为 脚底 + 常量
            Assert.Equal(1.0f, CrescentFlightRules.LaunchHeightWorld(0f), 6);
            Assert.Equal(11.0f, CrescentFlightRules.LaunchHeightWorld(10f), 6);
            Assert.Equal(-3.0f, CrescentFlightRules.LaunchHeightWorld(-4f), 6);
            // 浮点口径：脚底 y 带小数时只是相加，不做取整/吸附
            Assert.Equal(100.37f + CrescentFlightRules.LaunchHeightMeters,
                CrescentFlightRules.LaunchHeightWorld(100.37f), 4);
        }

        [Fact]
        public void LaunchHeight_IllegalFeetYNeverPropagates()
        {
            // 脚底 y 非法时退化为纯高度，绝不把 NaN / Inf 传进 transform（旧口径的隐性坑）
            Assert.Equal(CrescentFlightRules.LaunchHeightMeters, CrescentFlightRules.LaunchHeightWorld(float.NaN));
            Assert.Equal(CrescentFlightRules.LaunchHeightMeters, CrescentFlightRules.LaunchHeightWorld(float.PositiveInfinity));
            Assert.Equal(CrescentFlightRules.LaunchHeightMeters, CrescentFlightRules.LaunchHeightWorld(float.NegativeInfinity));
        }

        [Fact]
        public void LaunchPosition_PutsWaistHeightOnTheWayForward()
        {
            // 起手点 = 脚底沿【水平化】forward 前移 + y 取起手高度。
            // 负向语义（缺陷本体）：forward 带俯仰也**不能**把 y 拉低 —— 这就是旧 `forward * 1.2f` 的病根。
            DdVec3 feet = new DdVec3(5f, 20f, -7f);
            DdVec3 pitched = new DdVec3(0f, -0.9f, 0.4358899f);   // 俯视 -64° 的 forward

            DdVec3 launch = CrescentFlightRules.LaunchPosition(feet, pitched, 1.2f);
            Assert.Equal(feet.Y + CrescentFlightRules.LaunchHeightMeters, launch.Y, 5);
            Assert.Equal(5f, launch.X, 5);
            // 水平前移量 = 1.2m（俯仰分量被丢弃，前移只走水平）
            Assert.Equal(-7f + 1.2f, launch.Z, 5);

            // 水平 forward 的常规情形
            DdVec3 flat = CrescentFlightRules.LaunchPosition(feet, new DdVec3(1f, 0f, 0f), 0.65f);
            Assert.Equal(5.65f, flat.X, 5);
            Assert.Equal(-7f, flat.Z, 5);
            Assert.Equal(feet.Y + CrescentFlightRules.LaunchHeightMeters, flat.Y, 5);

            // 方向完全竖直（退化）⇒ 前移回退 +Z，y 仍是腰部
            DdVec3 degenerate = CrescentFlightRules.LaunchPosition(feet, new DdVec3(0f, -1f, 0f), 1f);
            Assert.Equal(feet.Y + CrescentFlightRules.LaunchHeightMeters, degenerate.Y, 5);
            Assert.Equal(5f, degenerate.X, 5);
            Assert.Equal(-6f, degenerate.Z, 5);
        }

        // ============================================================================================
        // 行为层 ②：方向强制水平（y 分量恒 0）
        // ============================================================================================

        [Fact]
        public void Horizontalize_DropsVerticalComponentAndStaysUnitLength()
        {
            // 典型致命方向：(AimPoint - spawnPos) —— 瞄准点在地面 ⇒ 强烈朝下
            DdVec3 aimStyle = new DdVec3(0f, -0.94f, 10f);
            DdVec3 flat = CrescentFlightRules.Horizontalize(aimStyle, new DdVec3(0f, 0f, 1f));
            Assert.Equal(0f, flat.Y);                       // 逐位 0（不是「很小」）
            Assert.True(CrescentFlightRules.IsHorizontal(flat));
            Assert.Equal(1f, flat.Length3D, 6);             // 单位向量
            Assert.Equal(1f, flat.Z, 6);                    // 水平投影方向保持 +Z

            // 斜向：水平分量按 XZ 归一（丢掉 y 后仍是单位长度）
            DdVec3 diag = CrescentFlightRules.Horizontalize(new DdVec3(3f, -4f, 4f), new DdVec3(0f, 0f, 1f));
            Assert.Equal(0f, diag.Y);
            Assert.Equal(1f, diag.Length3D, 6);
            Assert.Equal(3f / 5f, diag.X, 5);
            Assert.Equal(4f / 5f, diag.Z, 5);

            // 正上方（仰视）同样被拍平
            DdVec3 up = CrescentFlightRules.Horizontalize(new DdVec3(0f, 1f, 0.5f), new DdVec3(0f, 0f, 1f));
            Assert.Equal(0f, up.Y);
            Assert.Equal(1f, up.Length3D, 6);
        }

        [Fact]
        public void Horizontalize_DegenerateFallsBackToFlattenedCasterForward()
        {
            // 方向几乎竖直（俯视地面）⇒ 回退施法者 forward 的**水平化**（俯仰照样丢掉）
            DdVec3 nearVertical = new DdVec3(0.001f, -1f, 0.001f);
            DdVec3 pitchedForward = new DdVec3(0f, -0.8f, 0.6f);
            DdVec3 flat = CrescentFlightRules.Horizontalize(nearVertical, pitchedForward);
            Assert.Equal(0f, flat.Y);
            Assert.Equal(0f, flat.X, 6);
            Assert.Equal(1f, flat.Z, 6);                    // 只留 forward 的水平分量（+Z）

            // 两者都退化 ⇒ +Z 兜底（绝不返回零向量）
            DdVec3 bothDown = CrescentFlightRules.Horizontalize(new DdVec3(0f, -1f, 0f), new DdVec3(0f, -1f, 0f));
            Assert.Equal(0f, bothDown.Y);
            Assert.Equal(1f, bothDown.Z, 6);
            Assert.Equal(1f, bothDown.Length3D, 6);
        }

        // ============================================================================================
        // 行为层 ③：每帧 y 恒等于起手高度（240 帧推进循环）
        // ============================================================================================

        [Fact]
        public void Advance_PinsHeightEveryFrameOverLongRun()
        {
            float launchY = CrescentFlightRules.LaunchHeightWorld(100f);
            DdVec3 pos = new DdVec3(0f, launchY, 0f);
            // 方向故意带强烈俯仰（模拟 (AimPoint - spawnPos) 瞄准地面），步长按 20m/s × 变帧长
            DdVec3 tilted = new DdVec3(0.2f, -0.9f, 1f);
            float step = 1f / 60f * 20f;

            for (int i = 0; i < 240; i++)
            {
                DdVec3 next = CrescentFlightRules.Advance(pos, tilted, step, launchY);
                Assert.Equal(launchY, next.Y);              // 逐位相等：y 只能是起手高度
                Assert.True(next.Z > pos.Z, "第 " + i + " 帧没有水平前进");
                pos = next;
            }
            Assert.Equal(launchY, pos.Y);
            Assert.True(pos.Z > 60f, "240 帧 × 0.333m 应走出 80m 量级，实际 " + pos.Z);
            Assert.Equal(0f, CrescentFlightRules.Horizontalize(tilted, new DdVec3(0f, 0f, 1f)).Y, 6);

            // 垂直分量对位移**零影响**：倾斜方向 vs 拍平方向的推进结果一致
            DdVec3 start = new DdVec3(1f, launchY, 2f);
            DdVec3 withTilt = CrescentFlightRules.Advance(start, tilted, 1.5f, launchY);
            DdVec3 withFlat = CrescentFlightRules.Advance(start, CrescentFlightRules.Horizontalize(tilted, new DdVec3(0f, 0f, 1f)), 1.5f, launchY);
            Assert.Equal(withFlat.X, withTilt.X, 6);
            Assert.Equal(withFlat.Z, withTilt.Z, 6);
            Assert.Equal(withFlat.Y, withTilt.Y);
        }

        [Fact]
        public void Advance_IllegalStepOrHeightIsSanitized()
        {
            float launchY = CrescentFlightRules.LaunchHeightWorld(3f);
            DdVec3 pos = new DdVec3(2f, launchY, 2f);
            DdVec3 dir = new DdVec3(0f, 0f, 1f);

            // step 非法 ⇒ 原地不动（但不产生 NaN 位置）
            DdVec3 nanStep = CrescentFlightRules.Advance(pos, dir, float.NaN, launchY);
            Assert.Equal(2f, nanStep.X); Assert.Equal(2f, nanStep.Z); Assert.Equal(launchY, nanStep.Y);
            DdVec3 negStep = CrescentFlightRules.Advance(pos, dir, -5f, launchY);
            Assert.Equal(2f, negStep.Z);

            // 高度非法 ⇒ 0（仍然有限值，不是 NaN 传播）
            DdVec3 nanHeight = CrescentFlightRules.Advance(pos, dir, 1f, float.NaN);
            Assert.Equal(0f, nanHeight.Y);
            Assert.False(float.IsNaN(nanHeight.X) || float.IsNaN(nanHeight.Z));
        }

        [Fact]
        public void Semantics_FlagsForbidGroundSnappingAndDemandPerFramePin()
        {
            // 语义常量：月牙不贴地、且每帧钉高度（两条负向纪律的机器可读形式）
            Assert.False(CrescentFlightRules.AllowsGroundSnapping);
            Assert.True(CrescentFlightRules.PinsHeightEveryFrame);
            // 退化阈值与宿主层 DdHorizontalAim.MinSqrMagnitude 同值（1e-4f），避免两种口径
            Assert.Equal(1e-4f, CrescentFlightRules.MinHorizontalSqrMagnitude, 12);
        }

        // ============================================================================================
        // 源码层 ①：通用原语路径（剑气斩实际走的 SpawnVolley → SpawnSingle → DdPrimitiveProjectile）
        // ============================================================================================

        [Fact]
        public void SourceLock_PrimitiveCrescentSpawnsAtLaunchHeight()
        {
            string comp = StripComments(ReadRepoText("src", "SkillPrimitiveComponents.cs"));
            // **随动记录（2026-12-05 melee-empower-qi S2）**：签名新增可选参 `LaunchShot shot = null`（void→bool），
            // 锁钡点改前缀；月牙起手 y 仍唯一吃 Core 单源（launch 出去的剑气**不**走这条，见 `&& shot == null` 守卫）。
            string single = ExtractMethodBody(comp, "private static bool SpawnSingle(");

            // 正锁：起手 y 吃 Core 单源（脚底 + 高度常量）
            Assert.Contains("spawnPos.y = CrescentFlightRules.LaunchHeightWorld(ctx.Origin.y)", single);
            // 负向：旧的「宿主侧自己拼 脚底 + MeleeFxHeight」绝迹（口径必须只有一个入口）
            Assert.DoesNotContain("spawnPos.y = ctx.Origin.y + MeleeFxRules.MeleeFxHeight", single);
            // 负向：月牙分支禁任何地形吸附/贴地回填
            Assert.DoesNotContain("SnapToGround", single);
            Assert.DoesNotContain("Raycast", single);
        }

        [Fact]
        public void SourceLock_PrimitiveUpdatePinsHeightEveryFrame()
        {
            string comp = StripComments(ReadRepoText("src", "SkillPrimitiveComponents.cs"));
            string update = ExtractMethodBody(comp, "void Update()", ClassStart(comp, "public sealed class DdPrimitiveProjectile"));

            // 正锁：每帧定高推进吃 Core Advance，且喂的是起手高度 _launchY
            Assert.Contains("CrescentFlightRules.Advance(", update);
            Assert.Contains("_launchY", update);
            // 该调用必须落在 `if (_isCrescent)` 块内（不许对其它弹道生效）
            string block = SourceLockKit.ExtractBracedBlockAfter(update, "if (_isCrescent)", "月牙定高推进块");
            Assert.Contains("CrescentFlightRules.Advance(", block);
            Assert.Contains("nextPos = new Vector3(pinnedPos.X, pinnedPos.Y, pinnedPos.Z);", block);

            // 不可达包裹防线：定高推进的条件祖先只允许 `if (_isCrescent)`（禁 `if (false)` / 额外条件包一层）
            AssertOnlyConditionalAncestors(update, "CrescentFlightRules.Advance(",
                "if (_isCrescent)", "DdPrimitiveProjectile 定高推进");

            // 钉住的 nextPos 必须真的是位移来源：本方法里对 transform.position 的赋值只有一处（最终落位）。
            // 退役批 R3a：撞墙弹射（及其月牙回高行）随 bounce 机制一并删除。
            Assert.Equal(1, CountOf(update, "transform.position = "));
            Assert.Contains("transform.position = nextPos;", update);

            // 负向：月牙更新期禁地形贴合 / 禁 SnapToGround
            Assert.DoesNotContain("SnapToGround", update);
            // 负向：禁出现「直接给 nextPos.y 赋值」这类绕过单源的第二条定高路径
            // （撞墙弹射的 pin 走 transform.position = new Vector3(x, _launchY, z)，不在此列）
            Assert.DoesNotContain("nextPos.y =", update);
        }

        [Fact]
        public void SourceLock_PrimitiveConfigureStoresLaunchHeightAndFlattensDirection()
        {
            string comp = StripComments(ReadRepoText("src", "SkillPrimitiveComponents.cs"));
            string configure = ExtractMethodBody(comp, "private void Configure(");

            // 双保险：Configure 再拍一次平（其它来路喂方向时也不许带俯仰），并记下摆位后的起手高度
            Assert.Contains("CrescentFlightRules.Horizontalize(", configure);
            Assert.Contains("_dir = new Vector3(flatDir.X, flatDir.Y, flatDir.Z);", configure);
            Assert.Contains("_launchY = transform.position.y;", configure);
            // 非月牙弹道行为不变（仍走旧 dir.normalized）
            Assert.Contains("_dir = dir.normalized;", configure);
        }

        // ============================================================================================
        // 源码层 ②：legacy 路径（SpawnCrescent → DdCrescentProjectile）
        // ============================================================================================

        [Fact]
        public void SourceLock_LegacyCrescentUsesFlattenedForwardAndLaunchHeight()
        {
            string proj = StripComments(ReadRepoText("src", "SkillProjectiles.cs"));
            string spawn = ExtractMethodBody(proj,
                "public static void SpawnCrescent(Player player, SoulState soul, LearnedSkill skill, float speed, float radius)");

            // 正锁：朝向/前移吃水平化 forward，起手点吃 Core LaunchPosition
            Assert.Contains("DdHorizontalAim.Flatten(player.transform.forward, Vector3.forward)", spawn);
            Assert.Contains("CrescentFlightRules.LaunchPosition(", spawn);
            Assert.Contains("CrescentFlightRules.LegacyForwardOffsetMeters", spawn);
            Assert.Contains("Quaternion.LookRotation(flatFwd, Vector3.up)", spawn);
            Assert.Contains("go.transform.localScale = Vector3.one", spawn);

            // 负向：旧写法绝迹（俯仰会把 y 一起拉低 —— 端内「从脚底飞出」的摆位一侧病根）
            Assert.DoesNotContain("player.transform.forward * 1.2f", spawn);
            Assert.DoesNotContain("Vector3.up * MeleeFxRules.MeleeFxHeight", spawn);
            Assert.DoesNotContain("Quaternion.LookRotation(player.transform.forward", spawn);
            Assert.DoesNotContain("Quaternion.Euler", spawn);
        }

        [Fact]
        public void SourceLock_LegacyCrescentUpdateAdvancesFlatAtPinnedHeight()
        {
            string proj = StripComments(ReadRepoText("src", "SkillProjectiles.cs"));
            string update = ExtractMethodBody(proj, "void Update()", ClassStart(proj, "public class DdCrescentProjectile"));

            // 正锁：定高平飞吃 Core Advance（喂 _flatDir + _launchY）
            Assert.Contains("CrescentFlightRules.Advance(", update);
            Assert.Contains("_flatDir", update);
            Assert.Contains("_launchY", update);

            // 正锁：Advance 的结果是唯一位置来源（本方法里 transform.position 只被赋一次值）
            AssertOnlyConditionalAncestors(update, "CrescentFlightRules.Advance(", "", "DdCrescentProjectile 定高推进");
            Assert.Equal(1, CountOf(update, "transform.position = "));
            Assert.Contains("transform.position = new Vector3(nextPos.X, nextPos.Y, nextPos.Z);", update);

            // 负向：旧的「沿 transform.forward 推进」绝迹（那条 forward 吃俯仰 = 一路往下扎）
            Assert.DoesNotContain("transform.position += transform.forward", update);
            // 负向：禁地形贴合
            Assert.DoesNotContain("SnapToGround", update);
            Assert.DoesNotContain("Raycast", update);
        }

        [Fact]
        public void SourceLock_LegacyInitCarriesFlightDirectionAndHeight()
        {
            string proj = StripComments(ReadRepoText("src", "SkillProjectiles.cs"));
            // Init 必须把「水平方向 + 起手高度」一起带进组件（否则 Update 无从定高）
            Assert.Contains("public void Init(Player player, SoulState soul, LearnedSkill skill, float speed, float radius, DdVec3 flatDir, float launchY)", proj);
            Assert.Contains("this._flatDir = flatDir;", proj);
            Assert.Contains("this._launchY = launchY;", proj);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        /// <summary>
        /// 「不可达包裹」防线：<paramref name="needle"/> 所在语句的**条件祖先**只允许是
        /// <paramref name="allowedHeader"/>（传空串 = 只许直接待在方法体里，不许被任何条件包住）。
        /// 这是纯 Contains 锁的天花板所在（调用在、但 `if (false)` 包着 = 永不执行），变异实测逼出来的。
        /// </summary>
        private static void AssertOnlyConditionalAncestors(string body, string needle, string allowedHeader, string label)
        {
            int idx = body.IndexOf(needle, StringComparison.Ordinal);
            Assert.True(idx >= 0, label + "：方法体里找不到 " + needle);
            int[] openers = SourceLockKit.EnclosingBlockOpeners(body, idx);
            Assert.True(openers.Length >= 1, label + "：找不到方法体花括号");
            Assert.Equal(0, openers[openers.Length - 1]);   // 最外层恒为方法体自身
            for (int i = 0; i < openers.Length - 1; i++)
            {
                string header = SourceLockKit.BlockHeaderBefore(body, openers[i]);
                if (allowedHeader.Length == 0)
                {
                    Assert.Fail(label + "：不允许被条件包裹，实际祖先块头 = " + header);
                }
                Assert.Equal(allowedHeader, header);
            }
        }

        private static int ClassStart(string text, string classDecl)
        {
            int idx = text.IndexOf(classDecl, StringComparison.Ordinal);
            Assert.True(idx >= 0, "找不到类型声明：" + classDecl);
            return idx;
        }

        [Fact]
        public void SourceLock_AutoScatterArcStaysTwelveDegreesTotal()
        {
            // 保留面（D3）：多射弹自动散开的总弧 = **12° 定值**，spec 明令禁止按旧注记「(count-1)×12°」修正。
            // 退役批 R3a 删掉 pattern=spread 的 35° 分支后，这里是散角的唯一来源 ⇒ 改值必须判红。
            string comp = StripComments(ReadRepoText("src", "SkillPrimitiveComponents.cs"));
            // D22/F10 锁锚同步：SpawnVolley 加可选参 countOverride（蓄力齐放一次放完的已蓄把数，缺省 0 = 旧行为）。
            // 随动记录（联机表现 C · Wave 2 批 B）：12° 定值单源搬到 Core SkillVolleyLayoutRules；
            // SpawnVolley 改调 ResolveSpreadDeg（方法体内不再出现 12f 字面量，定值唯一落在 Core 常量）。
            string volley = ExtractMethodBody(comp, "public static void SpawnVolley(SkillExecutionContext ctx, int countOverride = 0)");
            Assert.Contains("float spreadDeg = SkillVolleyLayoutRules.ResolveSpreadDeg(count);", volley);
            Assert.Equal(0, CountOf(volley, "12f"));
            string layoutRules = StripComments(ReadRepoText("src", "Core", "SkillVolleyLayoutRules.cs"));
            Assert.Contains("public const float SpreadTotalDegMultiShot = 12f;", layoutRules);
            Assert.Equal(1, CountOf(layoutRules, "= 12f;"));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (at <= text.Length)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) break;
                count++;
                at = hit + needle.Length;
            }
            return count;
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ExtractMethodBody(string text, string signature, int startIndex)
        {
            return SourceLockKit.ExtractMethodBody(text, signature, startIndex);
        }

        private static string ReadRepoText(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
