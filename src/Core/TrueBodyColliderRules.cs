using System;

namespace DouluoDalu
{
    // 武魂真身 A3「碰撞体恒为玩家本体尺度」的纯几何口径（需求真源 .scratch/truebody-v1/requirements.md
    // §A3 与总则 4-c，尘 2026-12-07 拍板）。零 Unity 依赖，xUnit 直接断言数值。
    //
    // 病灶（为什么需要本文件）：
    //   真身期兽/Boss 把玩家根 localScale 放大 ×1.3（附体中再叠 formScale，最高 1.42×1.3=1.846）。
    //   玩家根上的 CapsuleCollider（见 Player.prefab：radius 0.49 / height 1.85 / center (0,0.925,0) /
    //   direction=1(Y)）会被 Unity 一并放大 ⇒ 世界胶囊最高 1.85×1.846≈3.4m，2m 门洞直接过不去。
    //   口径：模型只是装饰层，**碰撞体世界尺寸必须恒等于本体（未缩放）尺寸**。
    //   做法：把 height/radius/center 按「真实生效的缩放」反除，使 lossyScale × local == 原值。
    //
    // Unity/PhysX 的胶囊缩放规则（反除必须按轴分治，不能一律除以同一个数）：
    //   - height（含两端半球的总高）随 **direction 轴**的缩放伸缩；
    //   - radius 随 **两个横轴缩放的较大者** 伸缩（PhysX 胶囊的横截面近似取大值，取小值会在非均匀缩放下偏小）；
    //   - center 是局部偏移，逐轴各自缩放。
    //   ⇒ 均匀缩放（本模组实际口径：Compose 产出三轴同一乘子）退化为「三值同除」；
    //     非均匀缩放（父级带缩放 / 别的 mod 改过 origin）走逐轴分支，仍然精确。
    public readonly struct TrueBodyCapsule
    {
        /// <summary>局部半径下限：Unity 不接受 0/负半径（PhysX 会报错并留下无效 shape）。</summary>
        public const float MinUsableRadius = 0.02f;

        public const int AxisX = 0;
        public const int AxisY = 1;
        public const int AxisZ = 2;

        public readonly float Height;
        public readonly float Radius;
        public readonly float CenterX;
        public readonly float CenterY;
        public readonly float CenterZ;

        /// <summary>CapsuleCollider.direction：0=X 1=Y 2=Z（原版玩家 prefab 为 1）。</summary>
        public readonly int Direction;

        public TrueBodyCapsule(float height, float radius, float centerX, float centerY, float centerZ, int direction)
        {
            Height = height;
            Radius = radius;
            CenterX = centerX;
            CenterY = centerY;
            CenterZ = centerZ;
            Direction = ClampDirection(direction);
        }

        public static int ClampDirection(int direction)
        {
            if (direction < AxisX) return AxisX;
            if (direction > AxisZ) return AxisZ;
            return direction;
        }

        /// <summary>可作为「原始值」使用：三值齐备且为正，center 三轴有限。</summary>
        public bool IsUsable
        {
            get
            {
                return TrueBodyColliderRules.IsFinite(Height) && TrueBodyColliderRules.IsFinite(Radius)
                    && TrueBodyColliderRules.IsFinite(CenterX) && TrueBodyColliderRules.IsFinite(CenterY)
                    && TrueBodyColliderRules.IsFinite(CenterZ)
                    && Height > 0f && Radius > 0f;
            }
        }

        public override string ToString()
        {
            return "h" + Height.ToString("0.###") + " r" + Radius.ToString("0.###")
                + " c(" + CenterX.ToString("0.###") + "," + CenterY.ToString("0.###") + "," + CenterZ.ToString("0.###") + ")"
                + " dir" + Direction;
        }
    }

    /// <summary>
    /// A3 碰撞体反除 / 逃逸收缩的唯一真源（宿主 src/TrueBodyCollider.cs 只做读写与计时）。
    /// </summary>
    public static class TrueBodyColliderRules
    {
        /// <summary>缩放轴低于该值视为脏数据：宁可不反除（保持原值），也绝不反除出一个巨大胶囊。</summary>
        public const float MinLossyAxisScale = 0.01f;

        /// <summary>卡住逃生时在「反除后的本体胶囊」上再缩的比例（0.55 ⇒ 半径 0.377→0.207、高 1.423→0.783）。</summary>
        public const float EscapeShrinkFactor = 0.55f;

        /// <summary>世界尺寸对账容差（米）。</summary>
        public const float WorldSizeEpsilon = 0.001f;

        /// <summary>
        /// 重记原值时的「缩水」容差：新读数的世界尺寸低于账面原值的该比例即视为「已被缩小的脏读数」，拒绝重记。
        /// 只有「变小」需要设防（永久缩水不可逆）；变大是安全的（最多多算一点），一律放行。
        /// </summary>
        public const float ReRecordShrinkTolerance = 0.98f;

        /// <summary>
        /// 回弹探针的半径内缩系数：探针体积刻意取目标胶囊的**子集**，排除「半径刚好擦到墙面/地面」的数值接触假阳性
        /// （假阳性会让回弹永远失败，把玩家永久锁在缩小态——那比偶尔晚 0.8s 回弹糟得多）。
        /// </summary>
        public const float ProbeRadiusFactor = 0.9f;

        /// <summary>回弹探针沿世界 +Y 抬底的高度（米）：排除「站在地形上」的固有穿透假阳性。</summary>
        public const float ProbeFootClearanceMeters = 0.12f;

        public static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        /// <summary>
        /// 归一化「真实生效的缩放」单轴：取绝对值（负缩放等价于镜像，尺寸按 |s| 伸缩）；
        /// 非有限值或过小值回落 1（= 不反除），确保脏数据最多「没生效」，绝不会造出一个 ×100 的胶囊。
        /// </summary>
        public static float SanitizeAxisScale(float scale)
        {
            if (!IsFinite(scale)) return 1f;
            float a = scale < 0f ? -scale : scale;
            return a < MinLossyAxisScale ? 1f : a;
        }

        /// <summary>height 轴缩放：direction 轴自己的缩放。</summary>
        public static float HeightAxisScale(int direction, float scaleX, float scaleY, float scaleZ)
        {
            switch (TrueBodyCapsule.ClampDirection(direction))
            {
                case TrueBodyCapsule.AxisX: return scaleX;
                case TrueBodyCapsule.AxisZ: return scaleZ;
                default: return scaleY;
            }
        }

        /// <summary>radius 轴缩放：两个横轴缩放取大者（PhysX 胶囊横截面口径）。</summary>
        public static float RadiusAxisScale(int direction, float scaleX, float scaleY, float scaleZ)
        {
            switch (TrueBodyCapsule.ClampDirection(direction))
            {
                case TrueBodyCapsule.AxisX: return Math.Max(scaleY, scaleZ);
                case TrueBodyCapsule.AxisZ: return Math.Max(scaleX, scaleY);
                default: return Math.Max(scaleX, scaleZ);
            }
        }

        /// <summary>
        /// 反除：给「原始世界尺寸」的胶囊 + 当前真实缩放，返回该写进 CapsuleCollider 的局部值，
        /// 使 <c>lossyScale × 局部值 == 原始世界值</c>。
        /// <para>
        /// 必须用真实生效的缩放（<c>Transform.lossyScale</c>），不能用 <c>localScale</c>：
        /// lossyScale 已经把父级缩放折进来，而 Collider 的世界尺寸正是随 lossyScale 伸缩的。
        /// 原版玩家的 Player 对象恒为场景根节点（prefab 实测：Player 为根节点、根 localScale=(1,1,1)；
        /// 反编译 Player.cs / Character.cs 全文件无 <c>SetParent</c> 指向玩家），
        /// 因此当前 lossyScale == localScale；用 lossyScale 是**面向未来**的稳妥口径（别的 mod 若给玩家挂父节点也不会错）。
        /// </para>
        /// <para>
        /// 脏数据（原始值不可用 / 缩放非有限）⇒ 原样返回。
        /// <b>钳位口径（R1-4 收口）</b>：返回值只有三种——(a) 世界尺寸**精确等于**原值的局部值；
        /// (b) 原样返回（放弃反除 = A3 未生效）；(c) 把半径钳到 PhysX 下限后的近似值（见 ②，
        /// 这种方向性膨胀是 Unity「不接受更小局部半径」逼出来的，无法绕过）。
        /// 绝不允许出现第四种：靠抬总高 / 抬半径造出一条**比「不反除」还糟**的世界胶囊。
        /// </para>
        /// <para>
        /// ①**局部形状退化成球 ⇒ 放弃反除、原样返回**。PhysX 的胶囊半高 = <c>height/2 - radius</c>，
        /// 为负时 Unity 把半高钳成 0（变成半径 = radius 的球），世界包围盒变成 <c>(r*sx, r*sy, r*sz)</c>：
        /// 非均匀缩放（radius 轴远小于 height 轴）下这个球的某轴可能远高于本体
        /// （实测 lossy=(0.1,1.3,0.1) 时世界高 12.74m），这种位形**无解**——回原值即「A3 未生效」的既有口径，
        /// 又比「把玩家裹在 12m 胶囊里」好得多。
        /// </para>
        /// <para>
        /// ②半径低于 PhysX 下限时钳到 <see cref="TrueBodyCapsule.MinUsableRadius"/>（连同总高钳到直径），
        /// 这会让世界尺寸**偏大**：均匀 1000× 时世界半径 20m。这个膨胀是 Unity「不接受更小局部半径」造成的，
        /// 无法绕过；但它仍远小于「放弃反除」（1000× 下世界半径 490m），并且只在荒诞缩放下才可能出现
        /// （本模组实际最大根缩放 1.846×）。实测：这正是「均匀 1000× ⇒ 世界半径 20m」的来源，已如实写进口径。
        /// </para>
        /// </summary>
        public static TrueBodyCapsule ReverseDivide(TrueBodyCapsule original, float lossyX, float lossyY, float lossyZ)
        {
            if (!original.IsUsable) return original;

            float sx = SanitizeAxisScale(lossyX);
            float sy = SanitizeAxisScale(lossyY);
            float sz = SanitizeAxisScale(lossyZ);

            float heightScale = HeightAxisScale(original.Direction, sx, sy, sz);
            float radiusScale = RadiusAxisScale(original.Direction, sx, sy, sz);

            float radius = original.Radius / radiusScale;
            float height = original.Height / heightScale;
            if (!IsFinite(radius) || !IsFinite(height)) return original;

            // ① 局部形状必须仍是胶囊：半高 = height/2 - radius 为负时 Unity 把半高钳成 0（退化成半径 = radius 的球），
            //    世界包围盒变成 (r*sx, r*sy, r*sz)，非均匀缩放下可能远高于本体（lossy=(0.1,1.3,0.1) ⇒ 12.74m）。
            //    这种位形无解 ⇒ 放弃反除、原样返回（与「A3 未生效」同口径），绝不写出比「不反除」更糟的胶囊。
            if (height * 0.5f - radius < 0f) return original;

            // ② 半径低于 PhysX 下限：只能钳（否则 shape 非法），世界尺寸会随之偏大，边界见方法注释 ②。
            if (radius < TrueBodyCapsule.MinUsableRadius) radius = TrueBodyCapsule.MinUsableRadius;
            // 钳完半径后总高可能已小于直径（Unity 口径：总高 < 直径 ⇒ 半球被压扁，形状不再是胶囊），同步抬到直径。
            if (height < radius * 2f) height = radius * 2f;

            return new TrueBodyCapsule(
                height, radius,
                original.CenterX / sx, original.CenterY / sy, original.CenterZ / sz,
                original.Direction);
        }

        /// <summary>
        /// 卡住逃生：在已反除的局部值上**再缩一档**，height/radius/center 同乘 ⇒
        /// 世界胶囊整体缩小但**底端仍贴脚底**（原版 center.y == height/2，同乘后比例不变）。
        /// factor 非法或 &gt;= 1（不是「缩」）⇒ 原样返回。
        /// </summary>
        public static TrueBodyCapsule ShrinkForEscape(TrueBodyCapsule reversed, float factor)
        {
            if (!reversed.IsUsable) return reversed;
            if (!IsFinite(factor) || factor <= 0f || factor >= 1f) return reversed;
            return new TrueBodyCapsule(
                reversed.Height * factor, reversed.Radius * factor,
                reversed.CenterX * factor, reversed.CenterY * factor, reversed.CenterZ * factor,
                reversed.Direction);
        }

        /// <summary>
        /// 世界尺寸对账（宿主可自检、xUnit 直接断言「反除后世界尺寸 == 原始」）：
        /// 把局部值按真实缩放还原成世界值，逐项与参照（原始世界值）比对。
        /// </summary>
        public static bool WorldSizeMatches(TrueBodyCapsule local, float lossyX, float lossyY, float lossyZ, TrueBodyCapsule worldReference)
        {
            float sx = SanitizeAxisScale(lossyX);
            float sy = SanitizeAxisScale(lossyY);
            float sz = SanitizeAxisScale(lossyZ);
            float worldHeight = local.Height * HeightAxisScale(local.Direction, sx, sy, sz);
            float worldRadius = local.Radius * RadiusAxisScale(local.Direction, sx, sy, sz);
            float worldCenterX = local.CenterX * sx;
            float worldCenterY = local.CenterY * sy;
            float worldCenterZ = local.CenterZ * sz;
            return Near(worldHeight, worldReference.Height)
                && Near(worldRadius, worldReference.Radius)
                && Near(worldCenterX, worldReference.CenterX)
                && Near(worldCenterY, worldReference.CenterY)
                && Near(worldCenterZ, worldReference.CenterZ);
        }

        /// <summary>
        /// 重记原值的「合理性」校验（R1-2 的第二道闸）：
        /// 新读数的世界尺寸明显小于账面原值 ⇒ 说明这次读到的很可能是「已经被我们缩小的值」，
        /// 一旦当原值记下来就是**永久缩水**（之后非活跃期会把它写回碰撞体）。
        /// 只设防「变小」；变大一律放行（prefab 换版、别的 mod 放大都不应被拦）。
        /// </summary>
        public static bool IsPlausibleOriginal(
            TrueBodyCapsule recorded, TrueBodyCapsule candidate, float lossyX, float lossyY, float lossyZ)
        {
            if (!recorded.IsUsable) return true;      // 没有可信基准 ⇒ 不拦（否则会永久拒继记账）
            if (!candidate.IsUsable) return false;    // 读数本身不可用 ⇒ 拒

            float sx = SanitizeAxisScale(lossyX);
            float sy = SanitizeAxisScale(lossyY);
            float sz = SanitizeAxisScale(lossyZ);
            float worldHeight = candidate.Height * HeightAxisScale(candidate.Direction, sx, sy, sz);
            float worldRadius = candidate.Radius * RadiusAxisScale(candidate.Direction, sx, sy, sz);
            if (!IsFinite(worldHeight) || !IsFinite(worldRadius)) return false;

            float minHeight = recorded.Height * ReRecordShrinkTolerance - WorldSizeEpsilon;
            float minRadius = recorded.Radius * ReRecordShrinkTolerance - WorldSizeEpsilon;
            return worldHeight >= minHeight && worldRadius >= minRadius;
        }

        /// <summary>
        /// 回弹探针的世界几何（R1-3）：把「反除后的局部胶囊」换算成 Physics 查询要的三个数——
        /// 世界半径、两端球心到探针中心的距离、以及探针中心相对胶囊中心的**升量**（沿世界 +Y）。零 Unity：
        /// 调用方用 <c>Transform.TransformPoint</c> 把 center 换成世界点、用 <c>transform.up/right/forward</c> 取轴向。
        /// <para>
        /// 探针必须是目标胶囊的**子集**，否则两类假阳性能把回弹永久卡死：
        ///   ① 脚下：真身期玩家本来就贴着地形，按目标底面原样探针 ⇒ 永远报重叠（假阳性）
        ///      ⇒ 底面抬 <see cref="ProbeFootClearanceMeters"/>；
        ///   ② 顶上：抬底后若不同步收顶，探针顶端会高出目标顶 ⇒ 矮洞顶盖误报
        ///      ⇒ 顶球半径小一档（× <see cref="ProbeRadiusFactor"/>）并内切到目标顶球里。
        /// 子集化后仍能拦住矮洞侧壁/顶盖、窄缝、台阶斜面这类真实阻塞（真实阻塞都在侧面/顶面）。
        /// </para>
        /// </summary>
        public static bool TryWorldProbe(
            TrueBodyCapsule local, float lossyX, float lossyY, float lossyZ,
            out float worldRadius, out float halfSegment, out float centerUpMeters)
        {
            worldRadius = 0f;
            halfSegment = 0f;
            centerUpMeters = 0f;
            if (!local.IsUsable) return false;

            float sx = SanitizeAxisScale(lossyX);
            float sy = SanitizeAxisScale(lossyY);
            float sz = SanitizeAxisScale(lossyZ);

            float fullRadius = local.Radius * RadiusAxisScale(local.Direction, sx, sy, sz);
            float worldHeight = local.Height * HeightAxisScale(local.Direction, sx, sy, sz);
            if (!IsFinite(fullRadius) || !IsFinite(worldHeight) || fullRadius <= 0f || worldHeight <= 0f) return false;

            float worldHalf = worldHeight * 0.5f;
            float probeRadius = fullRadius * ProbeRadiusFactor;
            float clearance = ProbeFootClearanceMeters;
            if (clearance > worldHalf * 0.5f) clearance = worldHalf * 0.5f;   // 薄胶囊不许把探针抬出目标

            // 端点取「目标底面 + clearance + 探针半径」到「目标顶上探针半径处」（两端球均内切于目标胶囊）
            float segBottom = -worldHalf + clearance + probeRadius;
            float segTop = worldHalf - probeRadius;
            float half = (segTop - segBottom) * 0.5f;
            float up = (segTop + segBottom) * 0.5f;

            if (!IsFinite(half) || !IsFinite(up) || half < 0f) return false;

            worldRadius = probeRadius;
            halfSegment = half;
            centerUpMeters = up;
            return true;
        }

        private static bool Near(float a, float b)
        {
            if (!IsFinite(a) || !IsFinite(b)) return false;
            return Math.Abs(a - b) <= WorldSizeEpsilon;
        }
    }
}
