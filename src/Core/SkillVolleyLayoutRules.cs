using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 联机表现 C · Wave 2 · 批 B：弹道扇形布局 / 数值解析的 Core 单源（纯函数，xUnit 直测）。
    //
    // 为什么抽到 Core：本地 `DdPrimitiveProjectile.SpawnVolley` / `SpawnSingle` 与远端
    // `RemoteCastProjectileRuntime.RegisterVolley` 必须用**同一套**散角分布、落点环偏移、速度 / 射程 /
    // 寿命解析，否则「本地扇面 12°、队友看到一条直线」这类两端漂移无人能离线发现。
    //
    // 纪律：本文件零 Unity 引用；数值公式逐位照抄改造前的宿主内联写法（含缺省 24m / fall +4m / 0.35s 余量）。
    // ============================================================================================

    public static class SkillVolleyLayoutRules
    {
        /// <summary>单发射击的散角（度）：恒 0。</summary>
        public const float SpreadTotalDegSingleShot = 0f;
        /// <summary>多射弹自动散开的总弧（度）：与改造前 `SpawnVolley` 的 12° 逐位同值（D3 保留面）。</summary>
        public const float SpreadTotalDegMultiShot = 12f;
        /// <summary>天降多弹的落点圆环半径（米）：与 `SpawnVolley` 的 FallRingRadius 逐位同值。</summary>
        public const float FallRingRadiusMeters = 1.2f;
        /// <summary>弹道寿命余量（秒）：`maxDist / speed + 0.35`（与 `Configure` 同值）。</summary>
        public const float LifeMarginSeconds = 0.35f;
        /// <summary>射程全缺省时的兜底（米）：与改造前 `SpawnSingle` 的 24f 同值。</summary>
        public const float DefaultMaxDistMeters = 24f;
        /// <summary>天降弹道最小额外距离（米）：`spawnHeight + 4`，否则射程参数会把它半路扑掉。</summary>
        public const float FallDistanceMarginMeters = 4f;
        /// <summary>
        /// 联机表现 C · Wave 3（弹道拖尾）：远端弹体本地 spawn 拖尾的节拍（秒）。
        /// 单源 = 本机 <c>DdPrimitiveProjectile.Update</c> 的 `_nextTrailAt = Time.time + 0.06f;`（Wave 3 源码锁拴住两边）。
        /// 远端拖尾走本地 spawn（零包），真正的频率上限仍由既有 <c>SkillSystem.SpawnVfxScaled</c> 的
        /// 0.25s/键节流担当（本常量只是「不早于 0.06s 一次」的本地节拍）。
        /// </summary>
        public const float TrailSpawnIntervalSeconds = 0.06f;
        /// <summary>远端弹体拖尾用的原版 prefab（与本机拖尾同款）。</summary>
        public const string TrailVfxPrefab = "vfx_HitSparks";

        /// <summary>弹道速度解析：`Max(1, d.Speed)`（非有限 / &lt;1 ⇒ 1），与改造前 `Mathf.Max(1f, d.Speed)` 逐位同。</summary>
        public static float ResolveSpeed(DeliveryPlan d)
        {
            return ResolveSpeed(d != null ? d.Speed : 0f);
        }

        /// <summary>弹道速度解析（纯数值入口：运行期与自动描述共用同一判据）。</summary>
        public static float ResolveSpeed(float speed)
        {
            if (float.IsNaN(speed) || float.IsInfinity(speed) || speed < 1f) return 1f;
            return speed;
        }

        /// <summary>
        /// 弹道射程解析（与改造前 `SpawnSingle` 内联式逐位同）：
        /// `d.Distance`（&gt;0）→ `Targeting.Range`（&gt;0）→ `Targeting.Length`（&gt;0）→ 24m；
        /// 天降（<paramref name="fall"/>）再抬到至少 `effectiveSpawnHeight + 4m`。
        /// </summary>
        public static float ResolveMaxDist(DeliveryPlan d, TargetingPlan t, bool fall, float effectiveSpawnHeight)
        {
            float maxDist;
            if (d != null && d.Distance > 0f) maxDist = d.Distance;
            else if (t != null && t.Range > 0f) maxDist = t.Range;
            else if (t != null && t.Length > 0f) maxDist = t.Length;
            else maxDist = DefaultMaxDistMeters;
            if (fall)
            {
                float lift = effectiveSpawnHeight + FallDistanceMarginMeters;
                if (lift > maxDist) maxDist = lift;
            }
            return maxDist;
        }

        /// <summary>
        /// 弹道寿命解析单源：`BoundSeconds(whileChanneling, 0, max(1, maxDist) / max(1, speed) + 0.35)`。
        /// 引导绑定态（whileChanneling）⇒ 保守帽 `MaxLifetime`；其余给有限秒数（防永飞鬼弹）。
        /// </summary>
        public static float ResolveLifeSeconds(bool whileChanneling, float maxDist, float speed)
        {
            float m = (float.IsNaN(maxDist) || float.IsInfinity(maxDist) || maxDist < 1f) ? 1f : maxDist;
            float s = (float.IsNaN(speed) || float.IsInfinity(speed) || speed < 1f) ? 1f : speed;
            return SkillChannelLifetimeRules.BoundSeconds(whileChanneling, 0f, (m / s) + LifeMarginSeconds);
        }

        /// <summary>散射总弧（度）：多发 12° / 单发 0°。</summary>
        public static float ResolveSpreadDeg(int count)
        {
            return count > 1 ? SpreadTotalDegMultiShot : SpreadTotalDegSingleShot;
        }

        /// <summary>
        /// 一波多发布局（与改造前 `SpawnVolley` 循环逐位同式）：
        /// 角度偏移 = `count&gt;1 &amp;&amp; spread&gt;0` 时 `-spread/2 + spread * i/(count-1)`，否则 0；
        /// 落点环偏移 = `falling &amp;&amp; count&gt;1` 时 `(cos(2πi/count), sin(2πi/count)) * ringRadius`，否则 0。
        /// </summary>
        public static void Layout(
            int count,
            float spreadDeg,
            float ringRadius,
            bool falling,
            out float[] angleOffsetsDeg,
            out float[] ringDx,
            out float[] ringDz)
        {
            if (count < 0) count = 0;
            angleOffsetsDeg = new float[count];
            ringDx = new float[count];
            ringDz = new float[count];
            for (int i = 0; i < count; i++)
            {
                float angleOffset = 0f;
                if (count > 1 && spreadDeg > 0f)
                {
                    float t = i / (float)(count - 1);
                    angleOffset = -spreadDeg * 0.5f + spreadDeg * t;
                }
                angleOffsetsDeg[i] = angleOffset;
                if (falling && count > 1)
                {
                    float ringAngle = (float)Math.PI * 2f * i / count;
                    ringDx[i] = (float)Math.Cos(ringAngle) * ringRadius;
                    ringDz[i] = (float)Math.Sin(ringAngle) * ringRadius;
                }
            }
        }

        /// <summary>
        /// 绕竖直轴（+Y）转角的纯数值版（Unity `Quaternion.AngleAxis(deg, Vector3.up) * dir` 同式）：
        /// `x' = x cos + z sin`，`y' = y`，`z' = -x sin + z cos`。角度非有限 ⇒ 原样返回。
        /// </summary>
        public static DdVec3 RotateAroundUp(DdVec3 dir, float angleDeg)
        {
            if (float.IsNaN(angleDeg) || float.IsInfinity(angleDeg)) return dir;
            double rad = angleDeg * Math.PI / 180.0;
            float c = (float)Math.Cos(rad);
            float s = (float)Math.Sin(rad);
            return new DdVec3(dir.X * c + dir.Z * s, dir.Y, -dir.X * s + dir.Z * c);
        }
    }
}
