using System;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillQiGeometryRules：`launch_projectile`（近战赋能剑气）的**几何纯函数单源**
    // （melee-empower-qi S2 片；纯核心层，零 Unity / BepInEx / Harmony 引用）。
    //
    // 分工（spec §3.2.1 / §3.2.3 / §3.3.2）：
    //   宿主只喂**事实**（玩家脚底坐标 / 水平前向 / 出生高度 / 环半径 / 环弹数；手骨骼字段已无几何消费者，
    //   见 QiGeometryInput.Hand 的登记注释），
    //   本类算**几何**（逐发出生点 + forward + up + 初始姿态角；第一帧扫掠起点；贴脸硬闸判据）。
    //   xUnit 只引用 Core ⇒ 这里的每一条判据都能离线直测（宿主层只做 Vector3 适配）。
    //
    // 两个旋转**分开表达**（spec §3.2.1 定稿，2026-12-05 尘拍板；改口径 = 改本类 + 改锁）：
    //   * BaseSpin = **绕本地 Y 轴 90°**，所有方向恒定：把月牙弧带从 XY 平面转到 YZ 平面（侧立）。
    //     为什么是绕 Y 不绕 X：弦（长边 1.4m）在本地 Y 方向、弧顶（0.5m）在本地 +X；
    //     绕 Y 90° ⇒ 弦仍竖直、弧顶转入深度 ⇒ 玩家看到 1.4m 长的光带；
    //     绕 X 90° ⇒ 弦转入深度、只剩 0.5m 宽的短带（看起来像一块短糊糊）——这是本片最容易做反的一处。
    //   * Roll = **绕飞行轴（摆位后的本地 Z）的静态姿态角**，只决定这一发是 `|` `—` `\` `/`：
    //     V=0° / H=90° / D=−45° / U=+45°（D/U 符号以视觉验收片实机定稿，先按 spec 这组值）。
    //     飞行全程**不再旋转**（与既有月牙「平飞不滚转」口径一致；端内看到自旋 = 缺陷）。
    //
    // 出生点（spec §3.2.3 + 2026-12-05 晚尘拍板：T 统一）：
    //   * **全方向（含 T）**出生点 = 身体中心 = 脚底 + up × 出生高度 + fwd（已拍平）× 0.9m；
    //     不吃手骨骼坐标（手骨骼事实仍由宿主采集，但已无几何消费者）；
    //   * y 处理：一律钳到腰部（脚底 + 出生高度，单源 MeleeFxRules.MeleeFxHeight）；
    //     **T 直刺不再例外** —— 直刺与平飞只剩「枪尖造型 + RollTDeg」两处区别。
    //   * R 环形：以脚底为心、半径 ringRadius 的水平圆环取 count 个出生点（腰部高度），各发沿径向飞出。
    //   * X 交叉：**一道剑气** —— **单个弹体挂两片弧带网格**（∓45° 交叉，由 QiShot.SecondRollDeg 表达
    //     第二片），**命中只判一次**、**不消费 count**（恒按 1 发计；spec §9-R2 12-05 晚修正）。
    //
    // 飞行方向（总原则两条，缺一不可）：
    //   ① 恒水平（**全方向，含 T**；2026-12-05 晚尘拍板）—— D/U/T 都不做字面斜飞（20m/s 斜飞在 2-3m 内必钻地，
    //     玩法不可用）；
    //   ② 弧带平面与飞行方向**平行**（靠 BaseSpin 实现），不是垂直于飞行方向（那是现行「凹口朝玩家的 C 形」）。
    // ============================================================================================

    /// <summary>
    /// 一发剑气的几何结果（纯浮点，零 Unity 依赖）：出生点 <c>(Ox,Oy,Oz)</c>、forward <c>(Fx,Fy,Fz)</c>、
    /// up <c>(Ux,Uy,Uz)</c>、初始滚转角 <see cref="RollDeg"/>（绕飞行轴的静态姿态角，已含符号），
    /// 以及可选的**第二片网格滚转角** <see cref="SecondRollDeg"/>（只有 X 交叉码用它：同一弹体挂两片弧带）。
    /// <para><b>BaseSpin 不在本结构里</b>：它是「月牙弧带要不要绕本地 Y 轴站成侧立」的**造型侧**约定，
    /// 对所有方向恒定（<see cref="SkillQiGeometryRules.BaseSpinYDeg"/>），宿主在挂月牙网格时施加一次即可。</para>
    /// </summary>
    public readonly struct QiShot
    {
        /// <summary>出生点 X（世界坐标）。</summary>
        public readonly float Ox;
        /// <summary>出生点 Y（世界坐标）。</summary>
        public readonly float Oy;
        /// <summary>出生点 Z（世界坐标）。</summary>
        public readonly float Oz;
        /// <summary>飞行方向 X（全方向恒水平，含 T）。</summary>
        public readonly float Fx;
        /// <summary>飞行方向 Y。</summary>
        public readonly float Fy;
        /// <summary>飞行方向 Z。</summary>
        public readonly float Fz;
        /// <summary>姿态上方向 X（恒世界 up = (0,1,0)；T 同）。</summary>
        public readonly float Ux;
        /// <summary>姿态上方向 Y。</summary>
        public readonly float Uy;
        /// <summary>姿态上方向 Z。</summary>
        public readonly float Uz;
        /// <summary>绕飞行轴的初始姿态角（度；V=0 / H=90 / D=−45 / U=+45 / T=0 / R 各发=0 / X=首片−45）。</summary>
        public readonly float RollDeg;
        /// <summary>
        /// 第二片网格的绕飞行轴滚转角（度）；<see cref="SkillQiGeometryRules.NoSecondRoll"/>（NaN）= **无**第二片。
        /// 只有 X 交叉码填有效值（+45°）——两片弧带挂在**同一弹体**上，命中只判一次（spec §9-R2）。
        /// </summary>
        public readonly float SecondRollDeg;

        public QiShot(float ox, float oy, float oz, float fx, float fy, float fz,
                      float ux, float uy, float uz, float rollDeg)
            : this(ox, oy, oz, fx, fy, fz, ux, uy, uz, rollDeg, SkillQiGeometryRules.NoSecondRoll)
        {
        }

        public QiShot(float ox, float oy, float oz, float fx, float fy, float fz,
                      float ux, float uy, float uz, float rollDeg, float secondRollDeg)
        {
            Ox = ox; Oy = oy; Oz = oz;
            Fx = fx; Fy = fy; Fz = fz;
            Ux = ux; Uy = uy; Uz = uz;
            RollDeg = rollDeg;
            SecondRollDeg = secondRollDeg;
        }

        /// <summary>本发是否要在同一弹体上再挂一片网格（X 交叉码 = true）。</summary>
        public bool HasSecondBlade { get { return !float.IsNaN(SecondRollDeg); } }

        /// <summary>出生点（Core 原生向量，宿主自行转 Vector3）。</summary>
        public DdVec3 Origin { get { return new DdVec3(Ox, Oy, Oz); } }

        /// <summary>飞行方向（单位向量）。</summary>
        public DdVec3 Forward { get { return new DdVec3(Fx, Fy, Fz); } }

        /// <summary>姿态上方向（单位向量）。</summary>
        public DdVec3 Up { get { return new DdVec3(Ux, Uy, Uz); } }
    }

    /// <summary>
    /// 几何输入 = 玩家侧**事实**（宿主读，本类算）。
    /// 所有字段由调用方保证「已拍平 / 已归一」的只有 <see cref="FwdFlat"/>；本类仍会再归一一次（防脏值）。
    /// <para><b>没有「视线 / aim」字段</b>（2026-12-05 晚尘拍板：T 直刺改吃水平前向）：旧 <c>Aim</c> 字段的唯一
    /// 消费者是 T 码几何，T 统一到身体中心 + 水平前向之后它就是纯死参数 ⇒ 整字段删除，宿主侧连带删掉
    /// <c>GetAimDir</c> 读取。几何从此**结构上不可能**再被玩家俯仰污染（锁见 tests/SkillQiGeometryRulesTests
    /// 的 <c>SourceLock_AimIsNoLongerAnInputAnywhere</c> + <c>CodeT_*</c> 系列）。</para>
    /// </summary>
    public readonly struct QiGeometryInput
    {
        /// <summary>玩家**脚底**世界坐标（= <c>caster.transform.position</c>；贴脸硬闸也从这里量）。</summary>
        public readonly DdVec3 Foot;

        /// <summary>玩家**水平前向**（已拍平 y=0；退化时本类回落 +Z）。</summary>
        public readonly DdVec3 FwdFlat;

        /// <summary>
        /// 右手骨骼世界坐标（可空事实）。
        /// <para><b>已无几何消费者</b>（2026-12-05 端内拍板两项：先 H/V/D/U/X 改身体中心，再 T 统一）——
        /// 保留为宿主事实占位（零漂移）：删除需连宿主 <c>SkillLaunchProjectileRuntime.TryGetRightHand</c>
        /// 一起清，不在本次改口径的单里，见 docs/参数契约.md §18.9.9 的登记。</para>
        /// </summary>
        public readonly DdVec3? Hand;

        /// <summary>出生高度（米，自脚底；= 腰部 <see cref="SkillQiGeometryRules.WaistHeightMeters"/>）。</summary>
        public readonly float SpawnHeight;

        /// <summary>环形出生半径（米；只在 R 码消费）。</summary>
        public readonly float RingRadius;

        /// <summary>环形弹数（只在 R 码消费；其它方向恒一发）。</summary>
        public readonly int RingCount;

        public QiGeometryInput(DdVec3 foot, DdVec3 fwdFlat, DdVec3? hand,
                               float spawnHeight, float ringRadius, int ringCount)
        {
            Foot = foot;
            FwdFlat = fwdFlat;
            Hand = hand;
            SpawnHeight = spawnHeight;
            RingRadius = ringRadius;
            RingCount = ringCount;
        }

        /// <summary>常用构造：只给脚底 + 水平前向，其余取契约缺省（无手骨骼 / 腰部 / 0.8m 环 / 8 发）。</summary>
        public static QiGeometryInput Simple(DdVec3 foot, DdVec3 fwdFlat)
        {
            return new QiGeometryInput(
                foot, fwdFlat, null,
                SkillQiGeometryRules.WaistHeightMeters,
                SkillQiGeometryRules.DefaultRingRadiusMeters,
                SkillLaunchParams.DefaultRingCount);
        }
    }

    /// <summary>
    /// 剑气几何与 `min_distance` 贴脸硬闸的**判据单源**（spec §3.2.1 / §3.2.3 / §3.3.2）。
    /// 改任一常量/判据 = 改端内观感或玩法 = 必须同步改锁（tests/SkillQiGeometryRulesTests）。
    /// </summary>
    public static class SkillQiGeometryRules
    {
        // ---------------- 方向码闭集（内部常量大写；wire 小写映射单源在 SkillLaunchProjectileRules） ----------------

        /// <summary>水平横斩（滚转 90° ⇒ 从玩家看一条横线 `—`）。</summary>
        public const string CodeH = "H";
        /// <summary>垂直竖劈（滚转 0° 侧立基态 ⇒ 竖线 `|`）。</summary>
        public const string CodeV = "V";
        /// <summary>斜 `\`（滚转 −45°）。</summary>
        public const string CodeD = "D";
        /// <summary>斜 `/`（滚转 +45°）。</summary>
        public const string CodeU = "U";
        /// <summary>直刺（forward = **水平前向**；枪尖网格；无基础旋转）。2026-12-05 晚尘拍板：不吃视线/俯仰。</summary>
        public const string CodeT = "T";
        /// <summary>环形扩散（以脚底为心 360° 均分 count 发，各发按 V 基态）。</summary>
        public const string CodeR = "R";
        /// <summary>交叉（**一道剑气**：单弹体挂两片弧带 −45° / +45°，命中只判一次；spec §9-R2 12-05 晚修正）。</summary>
        public const string CodeX = "X";

        /// <summary>方向码闭集（顺序 = 文档表格顺序；X 已入闭集，不再走兜底）。</summary>
        public static readonly System.Collections.Generic.IReadOnlyList<string> Codes =
            new[] { CodeH, CodeV, CodeD, CodeU, CodeT, CodeR, CodeX };

        // ---------------- 两个旋转（spec §3.2.1：基础旋转恒定 + 滚转逐码） ----------------

        /// <summary>
        /// 基础局部旋转角（度，绕本地 Y）：**所有方向恒定 90°**。
        /// 作用 = 把月牙弧带从 XY 平面站到 YZ 平面（侧立、包含飞行轴）⇒ 1.4m 弦始终可见。
        /// **禁改成绕 X**（那会让弦转入深度，只剩 0.5m 宽的短带；spec §3.2.1 几何必核那一节）。
        /// </summary>
        public const float BaseSpinYDeg = 90f;

        /// <summary>V 码滚转（侧立基态，弦竖直）。</summary>
        public const float RollVDeg = 0f;
        /// <summary>H 码滚转（弦转水平）。</summary>
        public const float RollHDeg = 90f;
        /// <summary>D 码滚转（`\`；符号以视觉验收片实机定稿，先按 spec 这组值）。</summary>
        public const float RollDDeg = -45f;
        /// <summary>U 码滚转（`/`；与 D 反号）。</summary>
        public const float RollUDeg = 45f;
        /// <summary>T 码滚转（枪尖网格，零基础旋转 + 零滚转）。</summary>
        public const float RollTDeg = 0f;

        /// <summary>
        /// 「本发没有第二片网格」哨兵（NaN）——`QiShot.SecondRollDeg` 取它 = 只挂一片。
        /// 只有 X 码会让它变成有效角度（+45°）；其它方向的单发结构一字不动。
        /// </summary>
        public const float NoSecondRoll = float.NaN;

        // ---------------- 出生点常量（spec §3.2.3） ----------------

        /// <summary>腰部出生高度（米，自脚底）：与近战演出/月牙同一单源（1.0m）。</summary>
        public const float WaistHeightMeters = MeleeFxRules.MeleeFxHeight;

        /// <summary>
        /// 旧口径胸口起点高度（米，自脚底）：<c>min_distance=0</c> 时第一帧扫掠起点**逐位走旧路径**用的就是它
        /// （= <c>DdPrimitiveProjectile.SpawnVolley</c> 里 <c>transform.position + Vector3.up * 1.15f</c>）。
        /// 这里是**镜像常量**而非改 SpawnVolley（本片禁动既有投送路径）：两边同值锁在
        /// tests/SkillQiGeometryRulesTests（源码里那个 1.15f 也被 grep 锁住，防悄悄漂移）。
        /// </summary>
        public const float LegacyChestHeightMeters = 1.15f;

        /// <summary>
        /// 刀锋近似前移量（米）：旧口径 = 手位置 + 飞行方向 × 本值。
        /// <para><b>已无消费者</b>（2026-12-05 端内拍板两项后，H/V/D/U/X 与 T 一律走身体中心）——保留为历史数值锚
        /// （常量锁仍在），语义已退役；清理与 <see cref="QiGeometryInput.Hand"/> 同批做（§18.9.9 已登记）。</para>
        /// </summary>
        public const float HandForwardOffsetMeters = 0.25f;

        /// <summary>程序化腰部回退的前移量（米）：脚底 + up×出生高度 + fwd×本值（与月牙起手同口径量级）。</summary>
        public const float FallbackForwardOffsetMeters = 0.9f;

        /// <summary>环形出生半径缺省（米）：以脚底为心的水平圆环（不复用 SpawnVolley 的扇形 spread）。</summary>
        public const float DefaultRingRadiusMeters = 0.8f;

        /// <summary>水平分量退化阈值（长度**平方**）：与 CrescentFlightRules / DdHorizontalAim 同值 1e-4f。</summary>
        public const float MinHorizontalSqrMagnitude = 1e-4f;

        /// <summary>世界 up（姿态上方向恒用它，含 T）。</summary>
        public static readonly DdVec3 WorldUp = new DdVec3(0f, 1f, 0f);

        // ---------------- wire → 内部码 ----------------

        /// <summary>
        /// 是否**内部方向码**（大写七值闭集，大小写敏感）：纯函数，供测试与诊断。
        /// </summary>
        public static bool IsCode(string code)
        {
            if (string.IsNullOrEmpty(code)) return false;
            for (int i = 0; i < Codes.Count; i++)
            {
                if (string.Equals(Codes[i], code, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// wire 值（小写 `h/v/d/u/t/r/x`）→ 内部码（大写）；闭集外 / `auto` / 空串 ⇒ false。
        /// 与 <see cref="SkillLaunchProjectileRules.TryParseDirection"/> 同一张字母表（禁第二份词表）。
        /// </summary>
        public static bool TryToCode(string wire, out string code)
        {
            code = null;
            if (string.IsNullOrEmpty(wire)) return false;
            string v = wire.Trim();
            if (v.Length != 1) return false;
            for (int i = 0; i < Codes.Count; i++)
            {
                if (string.Equals(Codes[i], v, StringComparison.OrdinalIgnoreCase))
                {
                    // 只认「单字母」：wire 闭集里没有多字母码，这里再收紧一层防 "hh" 之类被误吃
                    code = Codes[i];
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 运行时方向解析（S2 口径）：显式码直接用；`auto` / 空串 / 闭集外 ⇒ **兜底 H**
        /// （spec §3.2.6：兜底不拒发射；映射表归 S3）。
        /// </summary>
        public static string ResolveCode(string wire)
        {
            string code;
            return TryToCode(wire, out code) ? code : SkillLaunchProjectileRules.FallbackDirection.ToUpperInvariant();
        }

        // ---------------- 几何：逐发 origin / forward / up / roll ----------------

        /// <summary>
        /// 逐发几何（spec §3.2.1 + §3.2.3 逐条实现）。返回条数：H/V/D/U/T/X 恒 1；R = 钳制后的 count。
        /// X 的「交叉」不用两发表达，而是单发 + <see cref="QiShot.SecondRollDeg"/>（同一弹体挂两片网格，命中只判一次；
        /// spec §9-R2）——这样限流帽/预算/命中链都自然按 1 发算。
        /// <paramref name="code"/> 为闭集外/空 ⇒ 按兜底 H 处理（不抛、不返回空数组：剑气是玩家已付费的效果）。
        /// </summary>
        public static QiShot[] ResolveShots(string code, in QiGeometryInput input)
        {
            string c = IsCode(code) ? code : CodeH;
            DdVec3 fwd = NormalizeHorizontal(input.FwdFlat);
            float waistY = ResolveWaistY(input);

            switch (c)
            {
                case CodeT:
                    return new[] { BuildTipShot(input, fwd) };
                case CodeR:
                    return BuildRingShots(input, fwd, waistY);
                case CodeX:
                    // 一道剑气：单发（首片 −45°，与 D 同姿）+ 第二片 +45°（与 U 同姿），同一 GameObject、命中只判一次
                    return new[] { BuildFlatShot(CodeD, input, fwd, RollUDeg) };
                default:
                    return new[] { BuildFlatShot(c, input, fwd) };
            }
        }

        /// <summary>
        /// 第一帧扫掠起点（spec §3.3.2 第二道）：
        /// `minDistance &gt; 0` ⇒ 脚底 + up×出生高度 + dirFlat×minDistance（把「胸口起点」换成「最小距离圈上的点」）；
        /// `minDistance == 0`（含脏值/负值） ⇒ **逐位走旧路径**（胸口起点 1.15m），既有 21 条 baseline 零漂移的前提。
        /// </summary>
        public static DdVec3 ResolveSweepStart(DdVec3 foot, DdVec3 forward, float minDistance)
        {
            if (IsPositiveFinite(minDistance))
            {
                DdVec3 flat = NormalizeHorizontal(forward);
                return new DdVec3(
                    foot.X + flat.X * minDistance,
                    foot.Y + WaistHeightMeters,
                    foot.Z + flat.Z * minDistance);
            }
            return new DdVec3(foot.X, foot.Y + LegacyChestHeightMeters, foot.Z);
        }

        // ---------------- 贴脸硬闸（spec §3.3.2 第一道：权威判据） ----------------

        /// <summary>
        /// 水平距离（**只算 X/Z**，忽略 y）：脚底对脚底的战术距离，跳跃/飞行/身高差不改变判定。
        /// 非有限输入 ⇒ <see cref="float.PositiveInfinity"/>（＝绝不被当成「贴脸」误判）。
        /// </summary>
        public static float HorizontalDistance(DdVec3 a, DdVec3 b)
        {
            float dx = a.X - b.X;
            float dz = a.Z - b.Z;
            float sum = dx * dx + dz * dz;
            if (float.IsNaN(sum) || float.IsInfinity(sum)) return float.PositiveInfinity;
            return (float)Math.Sqrt(sum);
        }

        /// <summary>
        /// 贴脸硬闸判据：`minDistance &gt; 0` 且水平距离 **严格小于** minDistance ⇒ 跳过该目标
        /// （`d == minDistance` 归「外侧」，与 [0,5] 闭区间值域口径一致）。`minDistance &lt;= 0`/NaN ⇒ 不闸。
        /// <para><b>量的是玩家脚底 vs 目标脚底</b>，不是出生点 vs 目标中心（刀锋在身前 1m 不会把 1.5m 圈缩成 0.5m）。</para>
        /// </summary>
        public static bool ShouldSkipByMinDistance(DdVec3 casterFoot, DdVec3 targetFoot, float minDistance)
        {
            if (!IsPositiveFinite(minDistance)) return false;
            return HorizontalDistance(casterFoot, targetFoot) < minDistance;
        }

        // ---------------- 限流帽判据（spec §3.1.7） ----------------

        /// <summary>
        /// 本次命中事件还能不能再发一发（`已发射数 &lt; MaxLaunchesPerHit`）。判据单源在此，
        /// 宿主只调它 —— 帽值改 <see cref="SkillLaunchParams.MaxLaunchesPerHit"/> 即改全局（含 xUnit 锁）。
        /// </summary>
        public static bool CanLaunchMore(int launchesThisHit)
        {
            return launchesThisHit < SkillLaunchParams.MaxLaunchesPerHit;
        }

        /// <summary>
        /// 该方向码的一次发射是否**整组只占 1 个帽额**（当前仅环形 `R`）：一道环 = **一发**剑气，
        /// `count` 个弹体是同一发的形状，不是 `count` 发剑气。
        /// <para>为什么需要（2026-12-05 端内实证 + 尘拍板）：战戟中键 `direction=r` `count=8` 被 4 发帽截成
        /// 「首发=4/8」——环形只剩半圈，玩家看到的是「我明明放了一道环」。环形豁免后 8 发全出、只占 1 个额。</para>
        /// </summary>
        public static bool IsGroupedCapCode(string code)
        {
            return string.Equals(ResolveCode(code), CodeR, StringComparison.Ordinal);
        }

        /// <summary>
        /// 第 <paramref name="shotIndex"/> 个弹体占用的帽额数：普通方向恒 1；分组码（<see cref="IsGroupedCapCode"/>）
        /// 整组只让**第一个**弹体占 1、其余 0。宿主按这个值累加 `ctx.LaunchesThisHit`（禁在宿主里再写一遍条件），
        /// 并且**只对 &gt; 0 的弹体**做 <see cref="CanLaunchMore"/> 闸 —— 否则「已用 3 个额 + 一道环」会在第 2 个
        /// 弹体上被闸掉，环又只剩半圈。
        /// <para>wire 值（`r`）与内部码（`R`）都吃（经 <see cref="ResolveCode"/> 归一）；负下标按 0 处理（防御）。</para>
        /// </summary>
        public static int CapCostOfShot(string code, int shotIndex)
        {
            return shotIndex > 0 && IsGroupedCapCode(code) ? 0 : 1;
        }

        // ---------------- 内部：逐码造型 ----------------

        private static QiShot BuildFlatShot(string code, in QiGeometryInput input, DdVec3 fwd,
            float secondRollDeg = NoSecondRoll)
        {
            float roll;
            switch (code)
            {
                case CodeH: roll = RollHDeg; break;
                case CodeV: roll = RollVDeg; break;
                case CodeD: roll = RollDDeg; break;
                case CodeU: roll = RollUDeg; break;
                default: roll = RollVDeg; break;   // 防御：闭集外一律按 V 基态
            }
            // 出生点一律走**身体中心**（脚底 + 腰部高度 + 前向偏移）—— 2026-12-05 尘端内拍板，不吃手骨骼坐标，
            // 理由见 ResolveFallbackOrigin 的注释（手位置的 X/Z 随挥砍动画摆动 ⇒ 同一套连击的剑气从三个地方冒出来）
            DdVec3 origin = ResolveFallbackOrigin(input, fwd);
            return new QiShot(origin.X, origin.Y, origin.Z,
                fwd.X, fwd.Y, fwd.Z,
                WorldUp.X, WorldUp.Y, WorldUp.Z,
                roll, secondRollDeg);
        }

        /// <summary>
        /// T 直刺：与 <see cref="BuildFlatShot"/> **同一出生点 / 同一飞行方向口径**（2026-12-05 晚尘拍板：
        /// T 不再吃视线 / 俯仰 / 手骨骼）。本码与其它方向只剩两处区别：宿主按 code=T 选**枪尖造型**，
        /// 以及滚转角恒取 <see cref="RollTDeg"/>。
        /// <para>为什么（与平飞同一理由）：aim 带俯仰 ⇒ 往脚下刺时剑气钻进地面、往天上刺时飞成一条上抛线；
        /// 玩家能预判的方向只有「我面朝的水平方向」，统一后同一套连击的所有剑气同源出生、同水平飞。</para>
        /// </summary>
        private static QiShot BuildTipShot(in QiGeometryInput input, DdVec3 fwd)
        {
            DdVec3 origin = ResolveFallbackOrigin(input, fwd);
            return new QiShot(origin.X, origin.Y, origin.Z,
                fwd.X, fwd.Y, fwd.Z,
                WorldUp.X, WorldUp.Y, WorldUp.Z,
                RollTDeg);
        }

        private static QiShot[] BuildRingShots(in QiGeometryInput input, DdVec3 fwd, float waistY)
        {
            int count = input.RingCount;
            if (count < SkillLaunchParams.MinRingCount) count = SkillLaunchParams.DefaultRingCount;
            if (count > SkillLaunchParams.MaxRingCount) count = SkillLaunchParams.MaxRingCount;
            float radius = IsPositiveFinite(input.RingRadius) ? input.RingRadius : DefaultRingRadiusMeters;

            var shots = new QiShot[count];
            for (int i = 0; i < count; i++)
            {
                float angleDeg = 360f * i / count;
                DdVec3 dir = RotateAroundUp(fwd, angleDeg);
                // 出生点 = 脚底 + up×腰部 + 径向×环半径（各发沿径向飞出；手骨骼不参与环形布局）
                DdVec3 origin = new DdVec3(
                    input.Foot.X + dir.X * radius,
                    waistY,
                    input.Foot.Z + dir.Z * radius);
                shots[i] = new QiShot(origin.X, origin.Y, origin.Z,
                    dir.X, dir.Y, dir.Z,
                    WorldUp.X, WorldUp.Y, WorldUp.Z,
                    RollVDeg);
            }
            return shots;
        }

        // ---------------- 内部：出生点 ----------------

        /// <summary>
        /// 身体中心出生点：脚底 + up×腰部高度 + 前向（已拍平）×<see cref="FallbackForwardOffsetMeters"/>。
        /// <para>名字里的 fallback 指「**不吃手骨骼**的回退口径」；2026-12-05 起它是**全部方向（含 T）**的
        /// **唯一**出生点口径。为什么不再用右手骨骼（尘端内实测拍板）：手的 X/Z 随挥砍动画在高位/侧位大幅摆动
        /// ⇒ 同一把刀的三段连击飞出的剑气像从三个不同的地方冒出来，玩家无法预判；能预测的位置只有「我站的地方」。</para>
        /// </summary>
        private static DdVec3 ResolveFallbackOrigin(in QiGeometryInput input, DdVec3 fwd)
        {
            float waistY = ResolveWaistY(input);
            return new DdVec3(
                input.Foot.X + fwd.X * FallbackForwardOffsetMeters,
                waistY,
                input.Foot.Z + fwd.Z * FallbackForwardOffsetMeters);
        }

        private static float ResolveWaistY(in QiGeometryInput input)
        {
            float h = input.SpawnHeight;
            if (float.IsNaN(h) || float.IsInfinity(h) || h < 0f) h = WaistHeightMeters;
            float footY = input.Foot.Y;
            if (float.IsNaN(footY) || float.IsInfinity(footY)) footY = 0f;
            return footY + h;
        }

        // ---------------- 内部：向量数学（Core 零 Unity，自带最小实现） ----------------

        private static bool IsPositiveFinite(float v)
        {
            return v > 0f && !float.IsNaN(v) && !float.IsInfinity(v);
        }

        private static DdVec3 NormalizeHorizontal(DdVec3 v)
        {
            float x = v.X;
            float z = v.Z;
            if (float.IsNaN(x) || float.IsNaN(z) || float.IsInfinity(x) || float.IsInfinity(z))
            {
                return new DdVec3(0f, 0f, 1f);
            }
            float len2 = x * x + z * z;
            if (len2 < MinHorizontalSqrMagnitude) return new DdVec3(0f, 0f, 1f);
            float inv = 1f / (float)Math.Sqrt(len2);
            return new DdVec3(x * inv, 0f, z * inv);
        }

        /// <summary>绕世界 up 轴把水平方向转过 <paramref name="angleDeg"/> 度（右手系；结果仍水平且单位长）。</summary>
        private static DdVec3 RotateAroundUp(DdVec3 v, float angleDeg)
        {
            double rad = angleDeg * Math.PI / 180.0;
            float cos = (float)Math.Cos(rad);
            float sin = (float)Math.Sin(rad);
            float x = v.X * cos + v.Z * sin;
            float z = -v.X * sin + v.Z * cos;
            return new DdVec3(x, v.Y, z);
        }
    }
}
