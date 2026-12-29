using System;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // 联机表现 C · Wave 2：事件期视觉载荷（RPC `DdSkillFxEvent`）的纯 Core 编解码单源。
    //
    // 线上形状（ZPackage 两字段，照 AdminRemoteRuntime 先例）：
    //   field 1 = int kind           （SkillFxEventKind：1..4，未知 ⇒ 丢）
    //   field 2 = string payload     （版本化文本，头 `ddsfxevt1` + '\t' 分隔的定段布局）
    //
    // 纪律（fail-closed）：
    //   · 头不认 / 段数不对 / 数字非法 / 关键几何非有限 ⇒ 整包丢弃（false + 中文 error），绝不猜；
    //   · 序列化侧做同样的钳制（写出的数值永远落在解析端接受的闭集内）；
    //   · 浮点一律走 SkillCastVisualExCodec.FloatText（InvariantCulture "R"；非有限写 0）；
    //   · 白名单复核（prefab / weaponPrefab）在这里做一次：网线字符串不可信，名字不在白名单一律归 ""；
    //   · 本文件是纯 Core（零 Unity / Valheim / BepInEx 引用），xUnit 可直测。
    // ============================================================================================

    /// <summary>事件种类（ZPackage 首字段 int 的闭集；Wave 2 现役 1..4 + Wave 3 现役 5 + Boss 真身视觉补充批现役 7，6 保留）。</summary>
    public static class SkillFxEventKind
    {
        public const int ProjectileVolley = 1;
        public const int ChainHop = 2;
        public const int EventFx = 3;
        public const int DashTrail = 4;
        // Wave 3：5 = MeteorDescent（#37 燃烧岩块皮肤）**已现役**；6 = OrbitBlades（#33 环绕飞剑）
        // 保留（Wave 3 拍板「零新包」方案：远端在 Cast 时按本机 TryGetPlan 自动起，不走事件包 ⇒ IsKnown 仍 false）。
        public const int MeteorDescent = 5;
        public const int OrbitBlades = 6;
        // Boss 真身视觉补充批（S07 槽1 陨石雨）：7 = BossMeteorStrike 现役（一包一颗落点，含错峰 delay）。
        public const int BossMeteorStrike = 7;

        /// <summary>现役闭集（1..5 + 7）。保留位 6 不算已知。</summary>
        public static bool IsKnown(int kind)
        {
            return kind == ProjectileVolley || kind == ChainHop || kind == EventFx || kind == DashTrail
                || kind == MeteorDescent || kind == BossMeteorStrike;
        }
    }

    /// <summary>弹道程序化造型枚举（kind 1 visualShape 的闭集 0..5；闭集外归 0）。</summary>
    public static class ProjectileVisualShape
    {
        public const int Sphere = 0;
        public const int SphereBig = 1;
        public const int LanceTip = 2;
        public const int Crescent = 3;
        public const int CrescentDouble = 4;
        public const int Sword = 5;
        public const int Min = 0;
        public const int Max = 5;

        public static bool IsKnown(int shape) { return shape >= Min && shape <= Max; }

        /// <summary>闭集外一律归 0（Sphere）—— 与「枚举越界不崩、回落最保守造型」同口径。</summary>
        public static int Normalize(int raw) { return IsKnown(raw) ? raw : Sphere; }
    }

    /// <summary>EventFx（kind 3）的 fxKind 闭集 1..12（远端重建配方见 <see cref="SkillFxEventRules.RecipeOf"/>）。</summary>
    public static class SkillFxEventFxKind
    {
        public const int FxCrit = 1;
        public const int FxHitSparks = 2;
        public const int FxBackstab = 3;
        public const int FxDynamite = 4;
        public const int CrescentHit = 5;
        public const int SplashRing = 6;
        public const int TrapExplosion = 7;
        public const int OverloadBurst = 8;
        public const int ElementRing = 9;
        // Wave 3（#39 / #32 低频事件环）：prefab @ posB + 环 @ posA
        public const int AllyShareRing = 10;   // fx_shield_start @ posB + 环 @ posA（#39 分摊/降级守护）
        public const int PotionRing = 11;      // vfx_Potion_health_medium @ posB + 环 @ posA（#32 世界钩子/魂肴）
        public const int CritRing = 12;        // fx_crit @ posB + 环 @ posA（#32 骨墙）
        public const int Min = 1;
        public const int Max = 12;

        public static bool IsKnown(int fxKind) { return fxKind >= Min && fxKind <= Max; }
    }

    /// <summary>事件通道的预算 / 钳制上限常量（单源：编解码、发送预算、远端并发上限全读这里）。</summary>
    public static class SkillFxEventLimits
    {
        /// <summary>单包弹道最大发数（与内置 projectile 技最大 count 同量级）。</summary>
        public const int MaxVolleyCount = 12;
        /// <summary>发送端预算：每发送者每秒最多包数（超限整包丢弃，一窗口只记一次 Debug）。</summary>
        public const int MaxPacketsPerSecondPerSender = 80;
        /// <summary>远端存活弹体并发上限（满了 FIFO 淘汰最旧的）。</summary>
        public const int MaxLiveRemoteProjectiles = 64;
        /// <summary>坐标绝对值上限（米）：超出按边界钳制；非有限 ⇒ 整包丢弃。</summary>
        public const float MaxCoordsAbs = 1e5f;
        /// <summary>弹道速度下限 / 上限（米/秒）。</summary>
        public const float MinSpeed = 1f;
        public const float MaxSpeed = 500f;
        /// <summary>弹道射程下限 / 上限（米）。</summary>
        public const float MinMaxDist = 1f;
        public const float MaxMaxDist = 200f;
        /// <summary>弹道寿命下限 / 上限（秒；与 <see cref="SkillProjectileExtras.MaxLifetime"/> 同顶）。</summary>
        public const float MinLifeSeconds = 0.1f;
        public const float MaxLifeSeconds = 30f;
        /// <summary>EventFx 半径下限 / 上限（米，绝对值）。</summary>
        public const float MinRadius = 0.1f;
        public const float MaxRadius = 40f;
        /// <summary>EventFx 时长下限 / 上限（秒）。</summary>
        public const float MinDuration = 0.05f;
        public const float MaxDuration = 5f;
        /// <summary>ChainHop 时长下限 / 上限（秒）。</summary>
        public const float MinChainDuration = 0.1f;
        public const float MaxChainDuration = 2f;
        /// <summary>MeteorDescent 下坠时长下限 / 上限（秒）。</summary>
        public const float MinMeteorDescentSeconds = 0.5f;
        public const float MaxMeteorDescentSeconds = 30f;
        /// <summary>BossMeteorStrike 下落时长下限 / 上限（秒；与本机 BossMechanicRules.MinMeteorFall/MaxMeteorFall 同域）。</summary>
        public const float MinMeteorStrikeFallSeconds = 0.3f;
        public const float MaxMeteorStrikeFallSeconds = 2f;
        /// <summary>BossMeteorStrike 同波错峰延迟上限（秒；8 颗 × 0.2s = 1.4 &lt; 2）。</summary>
        public const float MaxMeteorStrikeDelaySeconds = 2f;
        /// <summary>散布角上限（度）。</summary>
        public const float MaxSpreadDeg = 90f;
        /// <summary>天降环形错开半径上限（米）。</summary>
        public const float MaxRingRadius = 8f;
        /// <summary>表现缩放下限 / 上限（倍）。</summary>
        public const float MinVfxScale = 0.2f;
        public const float MaxVfxScale = 4f;
        /// <summary>EventFx 延迟下限 / 上限（秒）。</summary>
        public const float MinDelaySeconds = 0f;
        public const float MaxDelaySeconds = 1f;
        /// <summary>初始滚转角绝对值上限（度）。</summary>
        public const float MaxRollDeg = 360f;
        /// <summary>字符串字段（skillId / prefab / weaponPrefab）截断长度上限。</summary>
        public const int MaxTokenLength = 64;
    }

    /// <summary>kind 1 `ProjectileVolley` 载荷记录（字段语义见规格 §1.2 kind 1 表）。</summary>
    public sealed class SkillFxProjectileVolley
    {
        public string SkillId = "";
        public DdVec3 SpawnPos;
        public DdVec3 Dir = new DdVec3(0f, 0f, 1f);
        public DdVec3 Up = new DdVec3(0f, 1f, 0f);
        public int Count = 1;
        public float SpreadDeg;
        public float RingRadius;
        public float Speed = 20f;
        public float MaxDist = 24f;
        public float LifeSeconds = 2f;
        public int VisualShape = ProjectileVisualShape.Sphere;
        public float RollDeg;
        public int SpinFlags;
        public float SecondRollDeg;
        public string Prefab = "";
        public string WeaponPrefab = "";
        public float WeaponScale = 1f;
        public float VfxScale = 1f;
        public int Rgb = 0xFFFFFF;
    }

    /// <summary>kind 2 `ChainHop` 载荷记录。</summary>
    public sealed class SkillFxChainHop
    {
        public string SkillId = "";
        public DdVec3 From;
        public DdVec3 To;
        public float Duration = 0.35f;
        public int Rgb = 0xFFFFFF;
    }

    /// <summary>kind 3 `EventFx` 载荷记录（fxKind 闭集 1..9；几何全为发送端绝对值）。</summary>
    public sealed class SkillFxVisualEvent
    {
        public string SkillId = "";
        public int FxKind = SkillFxEventFxKind.FxCrit;
        public DdVec3 PosA;
        public DdVec3 PosB;
        public float Radius = 1f;
        public float Duration = 0.3f;
        public int Rgb = 0xFFFFFF;
        public float DelaySeconds;
    }

    /// <summary>kind 4 `DashTrail` 载荷记录（首尾均为发送端实际 fx 落点，已含抬升）。</summary>
    public sealed class SkillFxDashTrail
    {
        public string SkillId = "";
        public DdVec3 From;
        public DdVec3 To;
    }

    /// <summary>kind 5 `MeteorDescent` 载荷记录（Wave 3；发送端绝对值，远端只做表现重建）。</summary>
    public sealed class SkillFxMeteorDescent
    {
        public string SkillId = "";
        /// <summary>斜线起点（= 落点 + up×150 + 水平偏移 40m；发送端算好的绝对值）。</summary>
        public DdVec3 AirStart;
        /// <summary>落点（= 本机 _resolvedLanding，已过地面高度复核）。</summary>
        public DdVec3 LandPos;
        /// <summary>下坠时长（秒；发送端 = FaderEntranceFxRules.MeteorDescentLandSeconds = 7）。</summary>
        public float Duration = 7f;
    }

    /// <summary>kind 7 `BossMeteorStrike` 载荷记录（S07 槽1 陨石雨单颗落点：目标/下落时长/错峰延迟/颜色）。</summary>
    public sealed class SkillFxBossMeteorStrike
    {
        public string SkillId = "";
        /// <summary>落点（地面坐标，与本地 DdMeteorStrike.Rock.Target 同口径）。</summary>
        public DdVec3 Target;
        /// <summary>下落时长（秒；与本地 profile.FallSeconds 同源）。</summary>
        public float FallSeconds = 0.7f;
        /// <summary>同波内错峰延迟（秒；= i × BossMechanicRules.MeteorPerRockStaggerSeconds）。</summary>
        public float DelaySeconds;
        public int Rgb = 0xFFFFFF;
    }

    /// <summary>解析产物：Kind + 六个可选记录（只有一个非 null）。</summary>
    public sealed class SkillFxEventPacket
    {
        public int Kind;
        public SkillFxProjectileVolley Volley;
        public SkillFxChainHop ChainHop;
        public SkillFxVisualEvent EventFx;
        public SkillFxDashTrail DashTrail;
        public SkillFxMeteorDescent MeteorDescent;
        public SkillFxBossMeteorStrike BossMeteorStrike;
    }

    /// <summary>EventFx 的远端重建配方（纯数据：prefab 名 + 是否叠环 + 环在哪个点 + prefab 抬升）。</summary>
    public sealed class SkillFxEventRecipe
    {
        /// <summary>原版 prefab 名（"" = 不播 prefab）。</summary>
        public readonly string PrefabName;
        /// <summary>是否叠 <c>DdNovaRing</c> 环（半径/时长/颜色取包内 radius/duration/rgb）。</summary>
        public readonly bool HasRing;
        /// <summary>环画在 posB（true）还是 posA（false）。</summary>
        public readonly bool RingAtPosB;
        /// <summary>prefab 落点 y 抬升（米；Wave 2 全部 0 = 直接用包内坐标）。</summary>
        public readonly float PrefabYOffsetMeters;
        /// <summary>prefab 画在 posB（true）还是 posA（false）。</summary>
        public readonly bool PrefabAtPosB;

        public SkillFxEventRecipe(string prefabName, bool hasRing, bool ringAtPosB, bool prefabAtPosB, float prefabYOffsetMeters)
        {
            PrefabName = prefabName ?? "";
            HasRing = hasRing;
            RingAtPosB = ringAtPosB;
            PrefabAtPosB = prefabAtPosB;
            PrefabYOffsetMeters = prefabYOffsetMeters;
        }

        public bool HasPrefab { get { return !string.IsNullOrEmpty(PrefabName); } }
    }

    /// <summary>fxKind 配方表 + 颜色打包（0xRRGGBB）单源。</summary>
    public static class SkillFxEventRules
    {
        public const string PrefabCrit = "fx_crit";
        public const string PrefabHitSparks = "vfx_HitSparks";
        public const string PrefabBackstab = "fx_backstab";
        public const string PrefabDynamite = "fx_dynamite_explosion";
        // Wave 3：两条原版 prefab（只在 Core 配方表里出现；宿主禁硬编码）
        public const string PrefabShieldStart = "fx_shield_start";
        public const string PrefabPotionHealth = "vfx_Potion_health_medium";

        private static readonly SkillFxEventRecipe s_crit = new SkillFxEventRecipe(PrefabCrit, false, false, false, 0f);
        private static readonly SkillFxEventRecipe s_hitSparks = new SkillFxEventRecipe(PrefabHitSparks, false, false, false, 0f);
        private static readonly SkillFxEventRecipe s_backstab = new SkillFxEventRecipe(PrefabBackstab, false, false, false, 0f);
        private static readonly SkillFxEventRecipe s_dynamite = new SkillFxEventRecipe(PrefabDynamite, false, false, false, 0f);
        private static readonly SkillFxEventRecipe s_crescentHit = new SkillFxEventRecipe(PrefabHitSparks, true, true, false, 0f);
        private static readonly SkillFxEventRecipe s_splashRing = new SkillFxEventRecipe(PrefabHitSparks, true, false, true, 0f);
        private static readonly SkillFxEventRecipe s_trapExplosion = new SkillFxEventRecipe(PrefabDynamite, true, false, true, 0f);
        private static readonly SkillFxEventRecipe s_overloadBurst = new SkillFxEventRecipe(PrefabDynamite, true, false, true, 0f);
        private static readonly SkillFxEventRecipe s_elementRing = new SkillFxEventRecipe("", true, false, false, 0f);
        // Wave 3（#39 / #32 低频事件环）：prefab @ posB + 环 @ posA（三表同形，零结构改动）
        private static readonly SkillFxEventRecipe s_allyShareRing = new SkillFxEventRecipe(PrefabShieldStart, true, false, true, 0f);
        private static readonly SkillFxEventRecipe s_potionRing = new SkillFxEventRecipe(PrefabPotionHealth, true, false, true, 0f);
        private static readonly SkillFxEventRecipe s_critRing = new SkillFxEventRecipe(PrefabCrit, true, false, true, 0f);

        /// <summary>取 fxKind 的重建配方；闭集外返回 null（caller 必须按 fail-closed 处理）。</summary>
        public static SkillFxEventRecipe RecipeOf(int fxKind)
        {
            switch (fxKind)
            {
                case SkillFxEventFxKind.FxCrit: return s_crit;
                case SkillFxEventFxKind.FxHitSparks: return s_hitSparks;
                case SkillFxEventFxKind.FxBackstab: return s_backstab;
                case SkillFxEventFxKind.FxDynamite: return s_dynamite;
                case SkillFxEventFxKind.CrescentHit: return s_crescentHit;
                case SkillFxEventFxKind.SplashRing: return s_splashRing;
                case SkillFxEventFxKind.TrapExplosion: return s_trapExplosion;
                case SkillFxEventFxKind.OverloadBurst: return s_overloadBurst;
                case SkillFxEventFxKind.ElementRing: return s_elementRing;
                case SkillFxEventFxKind.AllyShareRing: return s_allyShareRing;
                case SkillFxEventFxKind.PotionRing: return s_potionRing;
                case SkillFxEventFxKind.CritRing: return s_critRing;
                default: return null;
            }
        }

        /// <summary>把 0..1 颜色分量打包成 0xRRGGBB（非有限 / 越界一律钳到 0..1）。</summary>
        public static int PackRgb(float r, float g, float b)
        {
            int ri = (int)(Clamp01(r) * 255f + 0.5f);
            int gi = (int)(Clamp01(g) * 255f + 0.5f);
            int bi = (int)(Clamp01(b) * 255f + 0.5f);
            return ((ri & 0xFF) << 16) | ((gi & 0xFF) << 8) | (bi & 0xFF);
        }

        /// <summary>解包 0xRRGGBB 回 0..1 三分量（忽略高位，按 &amp; 0xFFFFFF 处理）。</summary>
        public static void UnpackRgb(int rgb, out float r, out float g, out float b)
        {
            int v = rgb & 0xFFFFFF;
            r = ((v >> 16) & 0xFF) / 255f;
            g = ((v >> 8) & 0xFF) / 255f;
            b = (v & 0xFF) / 255f;
        }

        private static float Clamp01(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return 0f;
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }
    }

    /// <summary>
    /// `ddsfxevt1` 版本化文本载荷的编解码（kind 1..4 全量；Wave 2 先把四种 kind 的读写都定好，
    /// 其中 kind 1 在批 C 接通收发，kind 2/3/4 的发送点归批 D/E）。
    /// </summary>
    public static class SkillFxEventCodec
    {
        public const string Header = "ddsfxevt1";

        /// <summary>kind 1 段数（含头）。</summary>
        public const int FieldCountVolley = 26;
        /// <summary>kind 2 段数（含头）。</summary>
        public const int FieldCountChainHop = 10;
        /// <summary>kind 3 段数（含头）。</summary>
        public const int FieldCountEventFx = 13;
        /// <summary>kind 4 段数（含头）。</summary>
        public const int FieldCountDashTrail = 8;
        /// <summary>kind 5 段数（含头）。</summary>
        public const int FieldCountMeteorDescent = 9;
        /// <summary>kind 7 段数（含头）。</summary>
        public const int FieldCountBossMeteorStrike = 8;

        private const char FieldSeparator = '\t';

        /// <summary>该 kind 的固定段数；未知 kind 返回 0。</summary>
        public static int FieldCountOf(int kind)
        {
            switch (kind)
            {
                case SkillFxEventKind.ProjectileVolley: return FieldCountVolley;
                case SkillFxEventKind.ChainHop: return FieldCountChainHop;
                case SkillFxEventKind.EventFx: return FieldCountEventFx;
                case SkillFxEventKind.DashTrail: return FieldCountDashTrail;
                case SkillFxEventKind.MeteorDescent: return FieldCountMeteorDescent;
                case SkillFxEventKind.BossMeteorStrike: return FieldCountBossMeteorStrike;
                default: return 0;
            }
        }

        // ----------------------------------------------------------------------------------------
        // 序列化（写前钳制：保证写出数值永远在解析端闭集内）
        // ----------------------------------------------------------------------------------------

        public static string SerializeVolley(SkillFxProjectileVolley v)
        {
            if (v == null) v = new SkillFxProjectileVolley();
            DdVec3 spawn = ClampCoords(v.SpawnPos);
            DdVec3 dir;
            if (!TryNormalizeDir(v.Dir, out dir)) dir = new DdVec3(0f, 0f, 1f);
            DdVec3 up;
            if (!TryNormalizeDir(v.Up, out up)) up = new DdVec3(0f, 1f, 0f);
            var sb = new StringBuilder(160);
            sb.Append(Header).Append(FieldSeparator)
              .Append(NormalizeToken(v.SkillId)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(spawn.X)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(spawn.Y)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(spawn.Z)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(dir.X)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(dir.Y)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(dir.Z)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(up.X)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(up.Y)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(up.Z)).Append(FieldSeparator)
              .Append(ClampInt(v.Count, 1, SkillFxEventLimits.MaxVolleyCount).ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(FiniteClamp(v.SpreadDeg, 0f, SkillFxEventLimits.MaxSpreadDeg))).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(FiniteClamp(v.RingRadius, 0f, SkillFxEventLimits.MaxRingRadius))).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(ClampRange(v.Speed, SkillFxEventLimits.MinSpeed, SkillFxEventLimits.MaxSpeed))).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(ClampRange(v.MaxDist, SkillFxEventLimits.MinMaxDist, SkillFxEventLimits.MaxMaxDist))).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(ClampRange(v.LifeSeconds, SkillFxEventLimits.MinLifeSeconds, SkillFxEventLimits.MaxLifeSeconds))).Append(FieldSeparator)
              .Append(ProjectileVisualShape.Normalize(v.VisualShape).ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(FiniteClamp(v.RollDeg, -SkillFxEventLimits.MaxRollDeg, SkillFxEventLimits.MaxRollDeg))).Append(FieldSeparator)
              .Append((v.SpinFlags & 0b11).ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(FiniteClamp(v.SecondRollDeg, -SkillFxEventLimits.MaxRollDeg, SkillFxEventLimits.MaxRollDeg))).Append(FieldSeparator)
              .Append(NormalizeWhitelisted(v.Prefab, true)).Append(FieldSeparator)
              .Append(NormalizeWhitelisted(v.WeaponPrefab, false)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(SkillProjectileExtras.ResolveWeaponScale(v.WeaponScale))).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(IsFinite(v.VfxScale) ? ClampRange(v.VfxScale, SkillFxEventLimits.MinVfxScale, SkillFxEventLimits.MaxVfxScale) : 1f)).Append(FieldSeparator)
              .Append((v.Rgb & 0xFFFFFF).ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        public static string SerializeChainHop(SkillFxChainHop v)
        {
            if (v == null) v = new SkillFxChainHop();
            DdVec3 from = ClampCoords(v.From);
            DdVec3 to = ClampCoords(v.To);
            var sb = new StringBuilder(96);
            sb.Append(Header).Append(FieldSeparator)
              .Append(NormalizeToken(v.SkillId)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(from.X)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(from.Y)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(from.Z)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(to.X)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(to.Y)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(to.Z)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(ClampRange(v.Duration, SkillFxEventLimits.MinChainDuration, SkillFxEventLimits.MaxChainDuration))).Append(FieldSeparator)
              .Append((v.Rgb & 0xFFFFFF).ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        public static string SerializeEventFx(SkillFxVisualEvent e)
        {
            if (e == null) e = new SkillFxVisualEvent();
            DdVec3 a = ClampCoords(e.PosA);
            DdVec3 b = ClampCoords(e.PosB);
            int fxKind = ClampInt(e.FxKind, SkillFxEventFxKind.Min, SkillFxEventFxKind.Max);
            var sb = new StringBuilder(112);
            sb.Append(Header).Append(FieldSeparator)
              .Append(NormalizeToken(e.SkillId)).Append(FieldSeparator)
              .Append(fxKind.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(a.X)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(a.Y)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(a.Z)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(b.X)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(b.Y)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(b.Z)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(ClampRange(e.Radius, SkillFxEventLimits.MinRadius, SkillFxEventLimits.MaxRadius))).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(ClampRange(e.Duration, SkillFxEventLimits.MinDuration, SkillFxEventLimits.MaxDuration))).Append(FieldSeparator)
              .Append((e.Rgb & 0xFFFFFF).ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(FiniteClamp(e.DelaySeconds, 0f, SkillFxEventLimits.MaxDelaySeconds)));
            return sb.ToString();
        }

        public static string SerializeDashTrail(SkillFxDashTrail d)
        {
            if (d == null) d = new SkillFxDashTrail();
            DdVec3 from = ClampCoords(d.From);
            DdVec3 to = ClampCoords(d.To);
            var sb = new StringBuilder(80);
            sb.Append(Header).Append(FieldSeparator)
              .Append(NormalizeToken(d.SkillId)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(from.X)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(from.Y)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(from.Z)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(to.X)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(to.Y)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(to.Z));
            return sb.ToString();
        }

        public static string SerializeMeteorDescent(SkillFxMeteorDescent m)
        {
            if (m == null) m = new SkillFxMeteorDescent();
            DdVec3 air = ClampCoords(m.AirStart);
            DdVec3 land = ClampCoords(m.LandPos);
            var sb = new StringBuilder(112);
            sb.Append(Header).Append(FieldSeparator)
              .Append(NormalizeToken(m.SkillId)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(air.X)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(air.Y)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(air.Z)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(land.X)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(land.Y)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(land.Z)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(ClampRange(m.Duration, SkillFxEventLimits.MinMeteorDescentSeconds, SkillFxEventLimits.MaxMeteorDescentSeconds)));
            return sb.ToString();
        }

        public static string SerializeBossMeteorStrike(SkillFxBossMeteorStrike s)
        {
            if (s == null) s = new SkillFxBossMeteorStrike();
            DdVec3 target = ClampCoords(s.Target);
            var sb = new StringBuilder(96);
            sb.Append(Header).Append(FieldSeparator)
              .Append(NormalizeToken(s.SkillId)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(target.X)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(target.Y)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(target.Z)).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(ClampRange(s.FallSeconds,
                  SkillFxEventLimits.MinMeteorStrikeFallSeconds, SkillFxEventLimits.MaxMeteorStrikeFallSeconds))).Append(FieldSeparator)
              .Append(SkillCastVisualExCodec.FloatText(FiniteClamp(s.DelaySeconds, 0f,
                  SkillFxEventLimits.MaxMeteorStrikeDelaySeconds))).Append(FieldSeparator)
              .Append((s.Rgb & 0xFFFFFF).ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        // ----------------------------------------------------------------------------------------
        // 解析（统一入口：按 kind 分派，fail-closed，绝不抛）
        // ----------------------------------------------------------------------------------------

        public static bool TryParse(int kind, string payload, out SkillFxEventPacket packet, out string error)
        {
            packet = null;
            error = null;
            if (!SkillFxEventKind.IsKnown(kind))
            {
                error = "未知事件 kind：" + kind.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            if (string.IsNullOrEmpty(payload))
            {
                error = "事件载荷为空";
                return false;
            }
            string[] parts = payload.Split(FieldSeparator);
            int expected = FieldCountOf(kind);
            if (parts.Length != expected)
            {
                error = "事件载荷段数不合法（kind=" + kind.ToString(CultureInfo.InvariantCulture)
                    + " 期望 " + expected.ToString(CultureInfo.InvariantCulture)
                    + " 段，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            if (!string.Equals(parts[0], Header, StringComparison.Ordinal))
            {
                error = "事件载荷版本不识别：" + parts[0];
                return false;
            }
            switch (kind)
            {
                case SkillFxEventKind.ProjectileVolley:
                    return ParseVolley(parts, out packet, out error);
                case SkillFxEventKind.ChainHop:
                    return ParseChainHop(parts, out packet, out error);
                case SkillFxEventKind.EventFx:
                    return ParseEventFx(parts, out packet, out error);
                case SkillFxEventKind.DashTrail:
                    return ParseDashTrail(parts, out packet, out error);
                case SkillFxEventKind.MeteorDescent:
                    return ParseMeteorDescent(parts, out packet, out error);
                case SkillFxEventKind.BossMeteorStrike:
                    return ParseBossMeteorStrike(parts, out packet, out error);
                default:
                    error = "未知事件 kind：" + kind.ToString(CultureInfo.InvariantCulture);
                    return false;
            }
        }

        private static bool ParseVolley(string[] parts, out SkillFxEventPacket packet, out string error)
        {
            packet = null;
            error = null;
            string skillId = NormalizeToken(parts[1]);

            float sx, sy, sz;
            if (!TryFloatAt(parts, 2, "spawnPos.x", out sx, out error)) return false;
            if (!TryFloatAt(parts, 3, "spawnPos.y", out sy, out error)) return false;
            if (!TryFloatAt(parts, 4, "spawnPos.z", out sz, out error)) return false;
            if (!IsFinite(sx) || !IsFinite(sy) || !IsFinite(sz))
            {
                error = "事件载荷 spawnPos 非有限";
                return false;
            }
            DdVec3 spawn = ClampCoords(new DdVec3(sx, sy, sz));

            float dx, dy, dz;
            if (!TryFloatAt(parts, 5, "dir.x", out dx, out error)) return false;
            if (!TryFloatAt(parts, 6, "dir.y", out dy, out error)) return false;
            if (!TryFloatAt(parts, 7, "dir.z", out dz, out error)) return false;
            DdVec3 dir;
            if (!TryNormalizeDir(new DdVec3(dx, dy, dz), out dir))
            {
                error = "事件载荷 dir 非法（非有限或近零）";
                return false;
            }

            float ux, uy, uz;
            if (!TryFloatAt(parts, 8, "up.x", out ux, out error)) return false;
            if (!TryFloatAt(parts, 9, "up.y", out uy, out error)) return false;
            if (!TryFloatAt(parts, 10, "up.z", out uz, out error)) return false;
            if (!IsFinite(ux) || !IsFinite(uy) || !IsFinite(uz))
            {
                error = "事件载荷 up 非有限";
                return false;
            }
            DdVec3 up;
            if (!TryNormalizeDir(new DdVec3(ux, uy, uz), out up)) up = new DdVec3(0f, 1f, 0f);

            int count;
            if (!TryIntAt(parts, 11, "count", out count, out error)) return false;
            float spreadDeg, ringRadius, speed, maxDist, lifeSeconds;
            if (!TryFloatAt(parts, 12, "spreadDeg", out spreadDeg, out error)) return false;
            if (!TryFloatAt(parts, 13, "ringRadius", out ringRadius, out error)) return false;
            if (!TryFloatAt(parts, 14, "speed", out speed, out error)) return false;
            if (!TryFloatAt(parts, 15, "maxDist", out maxDist, out error)) return false;
            if (!TryFloatAt(parts, 16, "lifeSeconds", out lifeSeconds, out error)) return false;
            if (!IsFinite(speed) || !IsFinite(maxDist) || !IsFinite(lifeSeconds))
            {
                error = "事件载荷弹道数值非有限（speed/maxDist/lifeSeconds）";
                return false;
            }
            int visualShape;
            if (!TryIntAt(parts, 17, "visualShape", out visualShape, out error)) return false;
            float rollDeg, secondRollDeg;
            if (!TryFloatAt(parts, 18, "rollDeg", out rollDeg, out error)) return false;
            int spinFlags;
            if (!TryIntAt(parts, 19, "spinFlags", out spinFlags, out error)) return false;
            if (!TryFloatAt(parts, 20, "secondRollDeg", out secondRollDeg, out error)) return false;
            float weaponScale, vfxScale;
            if (!TryFloatAt(parts, 23, "weaponScale", out weaponScale, out error)) return false;
            if (!TryFloatAt(parts, 24, "vfxScale", out vfxScale, out error)) return false;
            int rgb;
            if (!TryIntAt(parts, 25, "rgb", out rgb, out error)) return false;

            packet = new SkillFxEventPacket
            {
                Kind = SkillFxEventKind.ProjectileVolley,
                Volley = new SkillFxProjectileVolley
                {
                    SkillId = skillId,
                    SpawnPos = spawn,
                    Dir = dir,
                    Up = up,
                    Count = ClampInt(count, 1, SkillFxEventLimits.MaxVolleyCount),
                    SpreadDeg = FiniteClamp(spreadDeg, 0f, SkillFxEventLimits.MaxSpreadDeg),
                    RingRadius = FiniteClamp(ringRadius, 0f, SkillFxEventLimits.MaxRingRadius),
                    Speed = ClampRange(speed, SkillFxEventLimits.MinSpeed, SkillFxEventLimits.MaxSpeed),
                    MaxDist = ClampRange(maxDist, SkillFxEventLimits.MinMaxDist, SkillFxEventLimits.MaxMaxDist),
                    LifeSeconds = ClampRange(lifeSeconds, SkillFxEventLimits.MinLifeSeconds, SkillFxEventLimits.MaxLifeSeconds),
                    VisualShape = ProjectileVisualShape.Normalize(visualShape),
                    RollDeg = FiniteClamp(rollDeg, -SkillFxEventLimits.MaxRollDeg, SkillFxEventLimits.MaxRollDeg),
                    SpinFlags = spinFlags & 0b11,
                    SecondRollDeg = FiniteClamp(secondRollDeg, -SkillFxEventLimits.MaxRollDeg, SkillFxEventLimits.MaxRollDeg),
                    Prefab = NormalizeWhitelisted(parts[21], true),
                    WeaponPrefab = NormalizeWhitelisted(parts[22], false),
                    WeaponScale = SkillProjectileExtras.ResolveWeaponScale(weaponScale),
                    VfxScale = IsFinite(vfxScale) ? ClampRange(vfxScale, SkillFxEventLimits.MinVfxScale, SkillFxEventLimits.MaxVfxScale) : 1f,
                    Rgb = rgb & 0xFFFFFF,
                },
            };
            return true;
        }

        private static bool ParseChainHop(string[] parts, out SkillFxEventPacket packet, out string error)
        {
            packet = null;
            error = null;
            string skillId = NormalizeToken(parts[1]);
            float fx, fy, fz, tx, ty, tz;
            if (!TryFloatAt(parts, 2, "from.x", out fx, out error)) return false;
            if (!TryFloatAt(parts, 3, "from.y", out fy, out error)) return false;
            if (!TryFloatAt(parts, 4, "from.z", out fz, out error)) return false;
            if (!TryFloatAt(parts, 5, "to.x", out tx, out error)) return false;
            if (!TryFloatAt(parts, 6, "to.y", out ty, out error)) return false;
            if (!TryFloatAt(parts, 7, "to.z", out tz, out error)) return false;
            if (!IsFinite(fx) || !IsFinite(fy) || !IsFinite(fz) || !IsFinite(tx) || !IsFinite(ty) || !IsFinite(tz))
            {
                error = "事件载荷链跳坐标非有限";
                return false;
            }
            float duration;
            if (!TryFloatAt(parts, 8, "duration", out duration, out error)) return false;
            int rgb;
            if (!TryIntAt(parts, 9, "rgb", out rgb, out error)) return false;
            float dur = IsFinite(duration)
                ? ClampRange(duration, SkillFxEventLimits.MinChainDuration, SkillFxEventLimits.MaxChainDuration)
                : 0.35f;
            packet = new SkillFxEventPacket
            {
                Kind = SkillFxEventKind.ChainHop,
                ChainHop = new SkillFxChainHop
                {
                    SkillId = skillId,
                    From = ClampCoords(new DdVec3(fx, fy, fz)),
                    To = ClampCoords(new DdVec3(tx, ty, tz)),
                    Duration = dur,
                    Rgb = rgb & 0xFFFFFF,
                },
            };
            return true;
        }

        private static bool ParseEventFx(string[] parts, out SkillFxEventPacket packet, out string error)
        {
            packet = null;
            error = null;
            string skillId = NormalizeToken(parts[1]);
            int fxKind;
            if (!TryIntAt(parts, 2, "fxKind", out fxKind, out error)) return false;
            if (!SkillFxEventFxKind.IsKnown(fxKind))
            {
                error = "事件载荷 fxKind 不在闭集 1.." + SkillFxEventFxKind.Max.ToString(CultureInfo.InvariantCulture)
                    + "：" + fxKind.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            float ax, ay, az, bx, by, bz;
            if (!TryFloatAt(parts, 3, "posA.x", out ax, out error)) return false;
            if (!TryFloatAt(parts, 4, "posA.y", out ay, out error)) return false;
            if (!TryFloatAt(parts, 5, "posA.z", out az, out error)) return false;
            if (!TryFloatAt(parts, 6, "posB.x", out bx, out error)) return false;
            if (!TryFloatAt(parts, 7, "posB.y", out by, out error)) return false;
            if (!TryFloatAt(parts, 8, "posB.z", out bz, out error)) return false;
            if (!IsFinite(ax) || !IsFinite(ay) || !IsFinite(az) || !IsFinite(bx) || !IsFinite(by) || !IsFinite(bz))
            {
                error = "事件载荷 posA/posB 非有限";
                return false;
            }
            float radius, duration, delaySeconds;
            if (!TryFloatAt(parts, 9, "radius", out radius, out error)) return false;
            if (!TryFloatAt(parts, 10, "duration", out duration, out error)) return false;
            int rgb;
            if (!TryIntAt(parts, 11, "rgb", out rgb, out error)) return false;
            if (!TryFloatAt(parts, 12, "delaySeconds", out delaySeconds, out error)) return false;
            if (!IsFinite(radius) || !IsFinite(duration))
            {
                error = "事件载荷 radius/duration 非有限";
                return false;
            }
            packet = new SkillFxEventPacket
            {
                Kind = SkillFxEventKind.EventFx,
                EventFx = new SkillFxVisualEvent
                {
                    SkillId = skillId,
                    FxKind = fxKind,
                    PosA = ClampCoords(new DdVec3(ax, ay, az)),
                    PosB = ClampCoords(new DdVec3(bx, by, bz)),
                    Radius = ClampRange(radius, SkillFxEventLimits.MinRadius, SkillFxEventLimits.MaxRadius),
                    Duration = ClampRange(duration, SkillFxEventLimits.MinDuration, SkillFxEventLimits.MaxDuration),
                    Rgb = rgb & 0xFFFFFF,
                    DelaySeconds = IsFinite(delaySeconds)
                        ? ClampRange(delaySeconds, SkillFxEventLimits.MinDelaySeconds, SkillFxEventLimits.MaxDelaySeconds)
                        : 0f,
                },
            };
            return true;
        }

        private static bool ParseDashTrail(string[] parts, out SkillFxEventPacket packet, out string error)
        {
            packet = null;
            error = null;
            string skillId = NormalizeToken(parts[1]);
            float fx, fy, fz, tx, ty, tz;
            if (!TryFloatAt(parts, 2, "from.x", out fx, out error)) return false;
            if (!TryFloatAt(parts, 3, "from.y", out fy, out error)) return false;
            if (!TryFloatAt(parts, 4, "from.z", out fz, out error)) return false;
            if (!TryFloatAt(parts, 5, "to.x", out tx, out error)) return false;
            if (!TryFloatAt(parts, 6, "to.y", out ty, out error)) return false;
            if (!TryFloatAt(parts, 7, "to.z", out tz, out error)) return false;
            if (!IsFinite(fx) || !IsFinite(fy) || !IsFinite(fz) || !IsFinite(tx) || !IsFinite(ty) || !IsFinite(tz))
            {
                error = "事件载荷位移坐标非有限";
                return false;
            }
            packet = new SkillFxEventPacket
            {
                Kind = SkillFxEventKind.DashTrail,
                DashTrail = new SkillFxDashTrail
                {
                    SkillId = skillId,
                    From = ClampCoords(new DdVec3(fx, fy, fz)),
                    To = ClampCoords(new DdVec3(tx, ty, tz)),
                },
            };
            return true;
        }

        private static bool ParseMeteorDescent(string[] parts, out SkillFxEventPacket packet, out string error)
        {
            packet = null;
            error = null;
            string skillId = NormalizeToken(parts[1]);
            float ax, ay, az, lx, ly, lz, duration;
            if (!TryFloatAt(parts, 2, "airStart.x", out ax, out error)) return false;
            if (!TryFloatAt(parts, 3, "airStart.y", out ay, out error)) return false;
            if (!TryFloatAt(parts, 4, "airStart.z", out az, out error)) return false;
            if (!TryFloatAt(parts, 5, "landPos.x", out lx, out error)) return false;
            if (!TryFloatAt(parts, 6, "landPos.y", out ly, out error)) return false;
            if (!TryFloatAt(parts, 7, "landPos.z", out lz, out error)) return false;
            if (!TryFloatAt(parts, 8, "duration", out duration, out error)) return false;
            if (!IsFinite(ax) || !IsFinite(ay) || !IsFinite(az) || !IsFinite(lx) || !IsFinite(ly) || !IsFinite(lz))
            {
                error = "事件载荷陨石坐标非有限";
                return false;
            }
            if (!IsFinite(duration))
            {
                error = "事件载荷陨石 duration 非有限";
                return false;
            }
            packet = new SkillFxEventPacket
            {
                Kind = SkillFxEventKind.MeteorDescent,
                MeteorDescent = new SkillFxMeteorDescent
                {
                    SkillId = skillId,
                    AirStart = ClampCoords(new DdVec3(ax, ay, az)),
                    LandPos = ClampCoords(new DdVec3(lx, ly, lz)),
                    Duration = ClampRange(duration, SkillFxEventLimits.MinMeteorDescentSeconds, SkillFxEventLimits.MaxMeteorDescentSeconds),
                },
            };
            return true;
        }

        private static bool ParseBossMeteorStrike(string[] parts, out SkillFxEventPacket packet, out string error)
        {
            packet = null;
            error = null;
            string skillId = NormalizeToken(parts[1]);
            float tx, ty, tz, fallSeconds, delaySeconds;
            if (!TryFloatAt(parts, 2, "target.x", out tx, out error)) return false;
            if (!TryFloatAt(parts, 3, "target.y", out ty, out error)) return false;
            if (!TryFloatAt(parts, 4, "target.z", out tz, out error)) return false;
            if (!TryFloatAt(parts, 5, "fallSeconds", out fallSeconds, out error)) return false;
            if (!TryFloatAt(parts, 6, "delaySeconds", out delaySeconds, out error)) return false;
            int rgb;
            if (!TryIntAt(parts, 7, "rgb", out rgb, out error)) return false;
            if (!IsFinite(tx) || !IsFinite(ty) || !IsFinite(tz))
            {
                error = "事件载荷陨石雨落点非有限";
                return false;
            }
            if (!IsFinite(fallSeconds))
            {
                error = "事件载荷陨石雨 duration 非有限";
                return false;
            }
            packet = new SkillFxEventPacket
            {
                Kind = SkillFxEventKind.BossMeteorStrike,
                BossMeteorStrike = new SkillFxBossMeteorStrike
                {
                    SkillId = skillId,
                    Target = ClampCoords(new DdVec3(tx, ty, tz)),
                    FallSeconds = ClampRange(fallSeconds,
                        SkillFxEventLimits.MinMeteorStrikeFallSeconds, SkillFxEventLimits.MaxMeteorStrikeFallSeconds),
                    DelaySeconds = IsFinite(delaySeconds)
                        ? ClampRange(delaySeconds, 0f, SkillFxEventLimits.MaxMeteorStrikeDelaySeconds)
                        : 0f,
                    Rgb = rgb & 0xFFFFFF,
                },
            };
            return true;
        }

        // ----------------------------------------------------------------------------------------
        // 数值 / 字符串归一工具
        // ----------------------------------------------------------------------------------------

        private static bool IsFinite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }

        private static bool IsFinite(DdVec3 v) { return IsFinite(v.X) && IsFinite(v.Y) && IsFinite(v.Z); }

        private static float ClampCoord(float v)
        {
            if (!IsFinite(v)) return 0f;
            if (v < -SkillFxEventLimits.MaxCoordsAbs) return -SkillFxEventLimits.MaxCoordsAbs;
            if (v > SkillFxEventLimits.MaxCoordsAbs) return SkillFxEventLimits.MaxCoordsAbs;
            return v;
        }

        private static DdVec3 ClampCoords(DdVec3 p)
        {
            return new DdVec3(ClampCoord(p.X), ClampCoord(p.Y), ClampCoord(p.Z));
        }

        private static bool TryNormalizeDir(DdVec3 raw, out DdVec3 dir)
        {
            dir = default(DdVec3);
            if (!IsFinite(raw)) return false;
            double len = Math.Sqrt((double)raw.X * raw.X + (double)raw.Y * raw.Y + (double)raw.Z * raw.Z);
            if (len < 1e-4) return false;
            dir = new DdVec3((float)(raw.X / len), (float)(raw.Y / len), (float)(raw.Z / len));
            return true;
        }

        private static float ClampRange(float v, float min, float max)
        {
            if (float.IsNaN(v)) return min;
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        /// <summary>非有限 ⇒ 0，再钳到 [min, max]（适合「非有限 ⇒ 0」类字段）。</summary>
        private static float FiniteClamp(float v, float min, float max)
        {
            if (!IsFinite(v)) return 0f;
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        private static int ClampInt(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        /// <summary>skillId 同款归一：剔控制字符 + 截断 ≤64 + 去首尾空白（可空串，仅作日志/节流键）。</summary>
        private static string NormalizeToken(string raw)
        {
            string name = SkillCastVisualPayload.NormalizeSkillId(raw);
            if (name.Length > SkillFxEventLimits.MaxTokenLength)
                name = name.Substring(0, SkillFxEventLimits.MaxTokenLength);
            return name;
        }

        /// <summary>白名单名归一：先走 token 归一（≤64），再复核白名单；不命中一律归 ""（回退程序化造型）。</summary>
        private static string NormalizeWhitelisted(string raw, bool projectile)
        {
            string name = NormalizeToken(raw);
            if (name.Length == 0) return "";
            bool ok = projectile
                ? SkillVanillaProjectileCatalog.IsWhitelisted(name)
                : SkillVanillaWeaponCatalog.IsWhitelisted(name);
            return ok ? name : "";
        }

        private static bool TryIntAt(string[] parts, int index, string name, out int value, out string error)
        {
            value = 0;
            error = null;
            if (!int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                error = "事件载荷 " + name + " 不合法：" + parts[index];
                return false;
            }
            return true;
        }

        private static bool TryFloatAt(string[] parts, int index, string name, out float value, out string error)
        {
            value = 0f;
            error = null;
            if (!float.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                error = "事件载荷 " + name + " 不合法：" + parts[index];
                return false;
            }
            return true;
        }
    }
}
