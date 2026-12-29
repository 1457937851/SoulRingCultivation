using System;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // A02（联机视觉 · Tier 1 收窄版）：「队友看不见持续技能的圈/领域边界」线上载荷的扩展段。
    //
    // 背景：既有 DdSkillCastVisualEx 载荷（SkillCastVisualPayload）只有 skill_id/trueBody/order/slot
    // 四样，远端只能按定义库重放一个写死几何（正前 1.2m / 半径 1.6 / 角度 90 / 长度 10）的预设，
    // 选点落点、真实范围、范围余留圈（DdRangeLingerVfx）、领域边界（DdZoneBoundaryVfx）全部缺失。
    //
    // 本文件只放**纯规则 + 编解码**（Core 零 Unity，xUnit 直测）：
    //   · 线格式 = 沿用同名 RPC（DdSkillCastVisualEx）与同一版本头 ddcastvis1，**只在第 5 段之后追加固定字段**；
    //     旧 5 段报文仍可解析（扩展段缺省 = 全部成分无效 ⇒ 远端回落旧行为），新端绝不因缺字段抛异常；
    //   · 标志位决定「哪些成分有效」：无效成分的数值一律清零（远端不得拿无效数值画假圈）；
    //   · 生命周期纯判据：余留圈只认 >0 且有限的时长（0/负/NaN ⇒ 不画）；领域圈分两档：
    //     · 有限域（无 ZoneUnbounded 位）只认 >0 且有限的时长（旧口径逐位不变）；
    //     · 无限存续开关域（B-1：HasZoneUnbounded + 严格 0 时长）可画常驻圈，只认施法者缺席/死亡 +
    //       结束通知（AreaEnd）/ 退世界清场，不按时间到期（防残留）。
    //     远端圈在「施法者缺席/死亡」「到期」时清场（复用 DdEntityLifecycleRules 单源）。
    // ============================================================================================

    /// <summary>线上载荷事件种类：0=施放（带几何/余留/领域），1=区域结束（领域提前结束/销毁通知）。</summary>
    public static class SkillCastVisualEventKind
    {
        public const int Cast = 0;
        public const int AreaEnd = 1;
    }

    /// <summary>扩展载荷标志位（哪些成分有效由它决定，无效成分不得被远端误用）。</summary>
    [Flags]
    public enum SkillCastRangeFlags
    {
        None = 0,
        /// <summary>预设几何字段有效（impact/yaw/radius/angle/length/wuhunId 来自施放瞬间真实值）。</summary>
        CastGeometry = 1 << 0,
        /// <summary>真身/机制层直线类预设（directionalLine）。</summary>
        DirectionalLine = 1 << 1,
        /// <summary>带骨墙/障碍钩子（hasObstacleHook）。</summary>
        HasObstacleHook = 1 << 2,
        /// <summary>范围余留圈字段有效（LingerShape/LingerPos/LingerA/LingerB/LingerSeconds）。</summary>
        HasLinger = 1 << 3,
        /// <summary>领域边界字段有效（ZoneId/ZoneDuration/ZoneCenter/ZoneRadius）。</summary>
        HasZone = 1 << 4,
        /// <summary>
        /// B-1（F-08）：本领域是「无限存续」开关域（本地 duration=0 哨兵）——远端可画常驻边界，
        /// 只认施法者缺席/死亡 + 结束通知（AreaEnd）/ 退世界清场，不按时间到期。
        /// </summary>
        ZoneUnbounded = 1 << 5,
        /// <summary>
        /// A-1/A-2：本次施放来自「真身怪物技 CSV 路径」（TrueBodyInput.CastMonsterAttack）——
        /// 鹿王原版演出（EikthyrFxRules）第三段门控的远端输入；普通 CastSkill 路径恒 0。
        /// </summary>
        TrueBodyMonsterCast = 1 << 6,
    }

    /// <summary>
    /// 扩展段纯数据（一次施放的远端表现上下文）。缺省值 = 「全部成分无效」（旧报文回落态）。
    /// </summary>
    public sealed class SkillCastRangePayload
    {
        public SkillCastRangeFlags Flags = SkillCastRangeFlags.None;

        // ---- ① 主预设几何（对应 SoulSkillFx.SpawnPresetVfx 的实参）----
        public DdVec3 Impact = DdVec3.Zero;   // 选点/落点世界坐标
        public float YawDeg;                  // 朝向（水平 yaw 度，0=+Z）
        public float Radius;
        public float Angle;
        public float Length;
        public string WuhunId = "";

        // ---- ② 范围余留圈（对应 DdRangeLingerVfx）----
        public float LingerSeconds;
        public AimShapeKind LingerShape = AimShapeKind.None;   // Circle / Cone / Line
        public DdVec3 LingerPos = DdVec3.Zero;                 // 圆心 或 起手锚点（世界坐标）
        public float LingerA;                                  // 圆半径 / 锥深度 / 线长
        public float LingerB;                                  // 锥张角 / 线宽（圆=0）

        // ---- ③ 领域边界（对应 DdZoneBoundaryVfx）----
        public int ZoneId;                    // 施法端实例身份（结束通知按它配对）
        public float ZoneDuration;            // 秒（>0；0=无限存续 → 远端不画）
        public DdVec3 ZoneCenter = DdVec3.Zero;
        public float ZoneRadius;

        // ---- ④ 颜色（本次施放本地解析出的表现色；-1 = 用远端 spec 自己解析的颜色）----
        public int VfxRgb = -1;

        // ---- ⑤ 远端法阵（Slice 4c：扩既有广播包 2 字段；旧字段顺序/语义一律不动）----
        /// <summary>领域元素 wire 字符串（fire/frost/lightning/poison；空 = 中性徽章；非法一律归一为空）。</summary>
        public string ZoneElement = "";
        /// <summary>领域外圈魂环年份色 0xRRGGBB（D14 同源）；-1 = 缺省（远端回退 color/VfxRgb）。</summary>
        public int OuterRgb = -1;
        /// <summary>远端区域类型（Slice 9a）：0=领域（缺省/旧包回落）/ 1=陷阱 / 2=引导。</summary>
        public int ZoneKind;

        // ---- ⑥ 本机解析后的主 VFX 预设名（A-1：第 33 段 vfxPreset；空 = 旧包/未解析 ⇒ 回落 spec.VfxPreset）----
        /// <summary>本机 SoulSkillFx.ResolvePresetName 解析结果的 wire 名（小写 trim；白名单外一律清空）。</summary>
        public string VfxPreset = "";

        // ---- ⑦ 本次施放元素（立体范围特效远端用：第 34 段 element；空 = 中性/未知 ⇒ 远端中性微光幕）----
        /// <summary>元素 wire 字符串（fire/frost/lightning/poison；空 = 中性/未知；非法一律归一为空）。</summary>
        public string Element = "";

        public bool HasCastGeometry { get { return (Flags & SkillCastRangeFlags.CastGeometry) != 0; } }
        public bool DirectionalLine { get { return (Flags & SkillCastRangeFlags.DirectionalLine) != 0; } }
        public bool HasObstacleHook { get { return (Flags & SkillCastRangeFlags.HasObstacleHook) != 0; } }
        public bool HasLinger { get { return (Flags & SkillCastRangeFlags.HasLinger) != 0; } }
        public bool HasZone { get { return (Flags & SkillCastRangeFlags.HasZone) != 0; } }
        /// <summary>B-1：领域为无限存续（本地 duration=0 哨兵）。</summary>
        public bool HasZoneUnbounded { get { return (Flags & SkillCastRangeFlags.ZoneUnbounded) != 0; } }
        /// <summary>A-1/A-2：本次施放来自真身怪物技 CSV 路径。</summary>
        public bool TrueBodyMonsterCast { get { return (Flags & SkillCastRangeFlags.TrueBodyMonsterCast) != 0; } }

        /// <summary>本包是否带任何「圈」类信息（余留圈或领域边界）。</summary>
        public bool HasAnyAreaVisual { get { return HasLinger || HasZone; } }
    }

    /// <summary>解析后的整包（前 5 段 = 旧载荷；扩展段见 <see cref="Range"/>）。</summary>
    public sealed class SkillCastVisualPacket
    {
        public string SkillId = "";
        public bool TrueBody;
        public int Order;
        public int Slot;
        public int EventKind = SkillCastVisualEventKind.Cast;
        public SkillCastRangePayload Range = new SkillCastRangePayload();
    }

    /// <summary>
    /// 扩展载荷的纯规则（消毒 / 可渲染判定 / 生命周期 / 自收守卫）。
    /// 全部零 Unity、无状态、xUnit 直测。
    /// </summary>
    public static class SkillCastRangeRules
    {
        // 旧式报文（无 CastGeometry）的缺省回落值：与 A02 改动前远端写死的魔数逐位一致，
        // 只作「旧包/无上下文」的兜底，正常路径不再使用。
        public const float LegacyImpactForwardMeters = 1.2f;
        public const float LegacyRadius = 1.6f;
        public const float LegacyAngle = 90f;
        public const float LegacyLength = 10f;

        public const int MaxWuhunIdLength = 64;

        /// <summary>A-1：第 33 段 vfxPreset 的最大长度（超长截断后再走白名单校验）。</summary>
        public const int MaxVfxPresetLength = 32;

        /// <summary>远端区域类型枚举值（ZoneKind；Slice 9a）。</summary>
        public const int ZoneKindZone = 0;
        public const int ZoneKindTrap = 1;
        public const int ZoneKindChannel = 2;

        /// <summary>ZoneKind 归一：只认 0/1/2，其余（含越界/脏值）一律回落 0=领域。</summary>
        public static int NormalizeZoneKind(int raw)
        {
            if (raw == ZoneKindTrap || raw == ZoneKindChannel) return raw;
            return ZoneKindZone;
        }

        /// <summary>ZoneKind → 远端法阵骨架族名（ZoneCircleRules.SkeletonKey 入参）：0=zone / 1=trap / 2=channel，其余归一 zone。</summary>
        public static string ZoneCircleKindOf(int zoneKind)
        {
            int kind = NormalizeZoneKind(zoneKind);
            if (kind == ZoneKindTrap) return "trap";
            if (kind == ZoneKindChannel) return "channel";
            return "zone";
        }

        /// <summary>领域远端圈的有限时长上限（防护性上界；内置库最大 40s）。</summary>
        public const float MaxZoneDurationSeconds = 600f;

        /// <summary>已知标志位全集（解析时屏蔽未知位，防未来新位误触发旧语义）。</summary>
        public const int KnownFlagMask = (int)(
            SkillCastRangeFlags.CastGeometry | SkillCastRangeFlags.DirectionalLine |
            SkillCastRangeFlags.HasObstacleHook | SkillCastRangeFlags.HasLinger | SkillCastRangeFlags.HasZone |
            SkillCastRangeFlags.ZoneUnbounded | SkillCastRangeFlags.TrueBodyMonsterCast);

        public static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        public static bool IsFinite(DdVec3 v)
        {
            return IsFinite(v.X) && IsFinite(v.Y) && IsFinite(v.Z);
        }

        /// <summary>归一化 wuhunId：去控制字符 + 超长截断（与 SkillCastVisualPayload.NormalizeSkillId 同口径）。</summary>
        public static string NormalizeWuhunId(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length && sb.Length < MaxWuhunIdLength; i++)
            {
                char c = raw[i];
                if (char.IsControl(c)) continue;
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        /// <summary>
        /// A-1：归一化主 VFX 预设名（第 33 段 vfxPreset）：去控制字符 + trim + 小写 + 截断 ≤
        /// <see cref="MaxVfxPresetLength"/>，再走现有白名单 <see cref="PresentationResourceCatalog.IsKnownVfxPreset"/>
        /// （禁另抄一份名单）；不在名单 ⇒ 清空（旧端/旧语义回落 spec.VfxPreset）。
        /// </summary>
        public static string NormalizeVfxPreset(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length && sb.Length < MaxVfxPresetLength; i++)
            {
                char c = raw[i];
                if (char.IsControl(c)) continue;
                sb.Append(c);
            }
            string s = sb.ToString().Trim().ToLowerInvariant();
            if (s.Length == 0) return "";
            if (!PresentationResourceCatalog.IsKnownVfxPreset(s)) return "";
            return s;
        }

        /// <summary>
        /// 归一化领域元素 wire 字符串（Slice 4c）：只认四元素小写词 fire/frost/lightning/poison；
        /// 其余/null/大小写不符一律归一为空串（远端自然回落中性徽章，禁拿脏串进色表/贴图键）。
        /// </summary>
        public static string NormalizeZoneElement(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            if (s == "fire" || s == "frost" || s == "lightning" || s == "poison") return s;
            return "";
        }

        /// <summary>
        /// 归一化本次施放元素（第 34 段 Element；立体范围特效远端用）：白名单与 <see cref="NormalizeZoneElement"/> 同源单一实现，
        /// 空/未知/大写/脏串一律归一为空串（远端回落中性微光幕）。
        /// </summary>
        public static string NormalizeCastElement(string raw)
        {
            return NormalizeZoneElement(raw);
        }

        /// <summary>余留秒数消毒：非有限或 ≤0 ⇒ 0（不画）；否则钳进既有视觉预算区间（复用 RangeVfxBudgetRules 单源）。</summary>
        public static float SanitizeLingerSeconds(float raw)
        {
            if (!IsFinite(raw) || raw <= 0f) return 0f;
            if (raw < RangeVfxBudgetRules.LingerMinSeconds) return RangeVfxBudgetRules.LingerMinSeconds;
            if (raw > RangeVfxBudgetRules.LingerMaxSeconds) return RangeVfxBudgetRules.LingerMaxSeconds;
            return raw;
        }

        /// <summary>
        /// 领域时长消毒：非有限或 ≤0 ⇒ 0（远端不画——「永不消失的圈」比看不到更糟）；超过上限按上限收敛。
        /// 返回 0 表示「远端不可画」（本地 duration=0 无限域也归此档）。
        /// </summary>
        public static float SanitizeZoneDuration(float raw)
        {
            if (!IsFinite(raw) || raw <= 0f) return 0f;
            return raw > MaxZoneDurationSeconds ? MaxZoneDurationSeconds : raw;
        }

        /// <summary>形状种类是否可画（Circle/Cone/Line 之外的任何值都不可画）。</summary>
        public static bool IsRenderableShape(AimShapeKind kind)
        {
            return kind == AimShapeKind.Circle || kind == AimShapeKind.Cone || kind == AimShapeKind.Line;
        }

        /// <summary>
        /// 载荷消毒（解析后、消费前统一调用；发送前也可调用做自检）：
        /// 标志位与数值必须一致，不一致时**清标志位 + 清数值**（fail-closed：宁可不画，不画错/不留残留）。
        /// 绝不抛异常。
        /// </summary>
        public static void Sanitize(SkillCastRangePayload p)
        {
            if (p == null) return;
            p.Flags = (SkillCastRangeFlags)(((int)p.Flags) & KnownFlagMask);
            p.WuhunId = NormalizeWuhunId(p.WuhunId);

            // 颜色：非法值回落 -1（消费侧用 spec 自己的颜色）；元素/外圈色（Slice 4c）同口径消毒
            if (p.VfxRgb < 0 || p.VfxRgb > 0xFFFFFF) p.VfxRgb = -1;
            if (p.OuterRgb < 0 || p.OuterRgb > 0xFFFFFF) p.OuterRgb = -1;
            p.ZoneElement = NormalizeZoneElement(p.ZoneElement);
            p.ZoneKind = NormalizeZoneKind(p.ZoneKind);
            p.VfxPreset = NormalizeVfxPreset(p.VfxPreset);
            // 第 34 段 Element（立体范围特效远端用）：与 ZoneElement 同口径消毒（四元素小写词之外一律清空）
            p.Element = NormalizeCastElement(p.Element);

            // ① 主预设几何
            if (p.HasCastGeometry)
            {
                bool ok = IsFinite(p.Impact) && IsFinite(p.YawDeg) && IsFinite(p.Radius) &&
                          IsFinite(p.Angle) && IsFinite(p.Length) &&
                          p.Radius > 0f && p.Angle > 0f && p.Length > 0f;
                if (!ok) p.Flags &= ~SkillCastRangeFlags.CastGeometry;
            }
            if (!p.HasCastGeometry)
            {
                p.Flags &= ~(SkillCastRangeFlags.DirectionalLine | SkillCastRangeFlags.HasObstacleHook |
                             SkillCastRangeFlags.TrueBodyMonsterCast);
                p.Impact = DdVec3.Zero;
                p.YawDeg = 0f;
                p.Radius = 0f;
                p.Angle = 0f;
                p.Length = 0f;
                p.WuhunId = "";
                p.Element = "";
            }

            // ② 余留圈
            if (p.HasLinger)
            {
                float sec = SanitizeLingerSeconds(p.LingerSeconds);
                bool shapeOk;
                switch (p.LingerShape)
                {
                    case AimShapeKind.Circle:
                        shapeOk = p.LingerA > 0f && IsFinite(p.LingerA);
                        p.LingerB = 0f;
                        break;
                    case AimShapeKind.Cone:
                    case AimShapeKind.Line:
                        shapeOk = p.LingerA > 0f && p.LingerB > 0f && IsFinite(p.LingerA) && IsFinite(p.LingerB);
                        break;
                    default:
                        shapeOk = false;
                        break;
                }
                bool ok = sec > 0f && shapeOk && IsFinite(p.LingerPos);
                if (!ok) p.Flags &= ~SkillCastRangeFlags.HasLinger;
                else p.LingerSeconds = sec;
            }
            if (!p.HasLinger)
            {
                p.LingerSeconds = 0f;
                p.LingerShape = AimShapeKind.None;
                p.LingerPos = DdVec3.Zero;
                p.LingerA = 0f;
                p.LingerB = 0f;
            }

            // ③ 领域边界
            if (p.HasZone)
            {
                bool unbounded = p.HasZoneUnbounded;
                bool ok;
                if (unbounded && p.ZoneDuration == 0f && IsFinite(p.ZoneDuration))
                {
                    // B-1：无限存续开关域（本地 duration=0 哨兵）——不走到期上限路径，只要求身份/几何合法
                    ok = p.ZoneId != 0 && p.ZoneRadius > 0f && IsFinite(p.ZoneRadius) && IsFinite(p.ZoneCenter);
                }
                else
                {
                    if (unbounded)
                    {
                        // 与「严格 0」不符：有限正时长 ⇒ 清掉 unbounded 位按有限域走旧路径；
                        // 负/NaN/Inf ⇒ 下面 SanitizeZoneDuration 返 0 ⇒ fail-closed 清 HasZone
                        p.Flags &= ~SkillCastRangeFlags.ZoneUnbounded;
                    }
                    float dur = SanitizeZoneDuration(p.ZoneDuration);
                    ok = dur > 0f && p.ZoneRadius > 0f && IsFinite(p.ZoneRadius) && IsFinite(p.ZoneCenter);
                    if (ok) p.ZoneDuration = dur;
                }
                if (!ok) p.Flags &= ~SkillCastRangeFlags.HasZone;
            }
            if (!p.HasZone)
            {
                p.Flags &= ~SkillCastRangeFlags.ZoneUnbounded;
                p.ZoneId = 0;
                p.ZoneDuration = 0f;
                p.ZoneCenter = DdVec3.Zero;
                p.ZoneRadius = 0f;
                p.ZoneElement = "";
                p.OuterRgb = -1;
                p.ZoneKind = ZoneKindZone;
            }
        }

        /// <summary>余留圈是否应渲染（标志位 + 消毒后的时长/形状；接收端 cfg 开关由宿主另判）。</summary>
        public static bool CanRenderLinger(SkillCastRangePayload p)
        {
            if (p == null || !p.HasLinger) return false;
            return SanitizeLingerSeconds(p.LingerSeconds) > 0f && IsRenderableShape(p.LingerShape);
        }

        /// <summary>
        /// 领域边界是否应渲染：有限域只认有限正时长；B-1 无限域（HasZoneUnbounded）只认严格 0 时长。
        /// radius/center 仍须有限合法。
        /// </summary>
        public static bool CanRenderZone(SkillCastRangePayload p)
        {
            if (p == null || !p.HasZone) return false;
            if (!IsFinite(p.ZoneRadius) || p.ZoneRadius <= 0f || !IsFinite(p.ZoneCenter)) return false;
            if (p.HasZoneUnbounded) return p.ZoneDuration == 0f;
            return SanitizeZoneDuration(p.ZoneDuration) > 0f;
        }

        /// <summary>
        /// 远端接收守卫（纯函数，单一真源）：找到施法者 且 不是本机玩家 且 施法者未死 才应用远端表现。
        /// 本机不重播（caster == 本地玩家 ⇒ false）也在这里被钉死。
        /// </summary>
        public static bool ShouldApplyRemoteCast(bool casterFound, bool isLocalCaster, bool casterDead)
        {
            if (!casterFound) return false;
            if (isLocalCaster) return false;
            if (casterDead) return false;
            return true;
        }

        /// <summary>
        /// 远端领域圈的清场判据：施法者缺席/死亡 ⇒ 立刻清；有限时长到期 ⇒ 清；
        /// 非有限/≤0 时长 ⇒ 一律清（fail-closed，绝不留下永不消失的圈）。
        /// 复用 <see cref="DdEntityLifecycleRules.ShouldDespawn"/> 作到期判定单源。
        /// </summary>
        public static bool ZoneShouldDespawn(float nowSeconds, float spawnAtSeconds, float durationSeconds, bool casterMissingOrDead)
        {
            return ZoneShouldDespawn(nowSeconds, spawnAtSeconds, durationSeconds, casterMissingOrDead, false);
        }

        /// <summary>
        /// B-1：5 参重载。无限域（<paramref name="unbounded"/>=true）不按时间到期，只认施法者缺席/死亡
        /// （+ 结束通知/退世界由宿主另行清场）；now/spawnAt 非有限仍 fail-closed 清。
        /// 有限域（unbounded=false）与 4 参旧重载逐位一致（含 0/负/NaN 时长必清）。
        /// </summary>
        public static bool ZoneShouldDespawn(float nowSeconds, float spawnAtSeconds, float durationSeconds,
            bool casterMissingOrDead, bool unbounded)
        {
            if (casterMissingOrDead) return true;
            if (!IsFinite(nowSeconds) || !IsFinite(spawnAtSeconds)) return true;
            if (unbounded) return false;
            if (!IsFinite(durationSeconds) || durationSeconds <= 0f) return true;
            return DdEntityLifecycleRules.ShouldDespawn(nowSeconds, spawnAtSeconds + durationSeconds, false);
        }

        /// <summary>
        /// 区域结束通知是否匹配某个远端领域条目（按发送者 peer + zoneId 配对）。
        /// </summary>
        public static bool AreaEndMatches(long endSenderPeer, int endZoneId, long entrySenderPeer, int entryZoneId)
        {
            return endSenderPeer == entrySenderPeer && endZoneId == entryZoneId && endZoneId != 0;
        }
    }

    /// <summary>
    /// 扩展载荷编解码（纯字符串，xUnit 直测）。
    /// <para>
    /// 线格式 = 既有 5 段前导 + 24 段扩展 + 2 段法阵扩展 + 1 段区域类型 + 1 段本机预设名 + 1 段元素
    /// （共 <see cref="FieldCount"/> = 34 段，'\t' 分隔）：
    /// <c>ddcastvis1 \t skillId \t trueBody \t order \t slot \t eventKind \t flags \t
    /// impactX \t impactY \t impactZ \t yawDeg \t radius \t angle \t length \t wuhunId \t
    /// lingerSeconds \t lingerShape \t lingerPosX \t lingerPosY \t lingerPosZ \t lingerA \t lingerB \t
    /// zoneId \t zoneDuration \t zoneCenterX \t zoneCenterY \t zoneCenterZ \t zoneRadius \t vfxRgb \t
    /// zoneElement \t outerRgb \t zoneKind \t vfxPreset \t element</c>
    /// </para>
    /// <para>
    /// 为什么沿用 ddcastvis1 头 + 追加段（而非升 ddcastvis2）：既有测试/旧端把 5 段布局钉死，
    /// 且旧端收新包会因段数不等于 5 整包拒收（fail-closed，与升头效果相同）；新端收旧 5 段包则按缺省回落，
    /// 不会因为版本/段数差异崩溃。握手按 ModVersion 严格比对，混版根本进不来。
    /// </para>
    /// </summary>
    public static class SkillCastVisualExCodec
    {
        /// <summary>扩展报文总段数（含 5 段前导；Slice 4c 29→31，Slice 9a 31→32：追加 zoneKind；A-1 32→33：追加 vfxPreset；立体范围特效远端 33→34：追加 element，旧 33/32/31/29/5 段包仍可解析）。</summary>
        public const int FieldCount = 34;

        private const char FieldSeparator = '\t';

        /// <summary>把浮点写成不受区域设置影响的往返串；非有限数写 0（绝不写出 NaN 让对端解析歧义）。</summary>
        public static string FloatText(float value)
        {
            if (!SkillCastRangeRules.IsFinite(value)) return "0";
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        /// <summary>序列化一次施放（含扩展段）。<paramref name="range"/> 允许 null（= 全成分无效）。</summary>
        public static string SerializeCast(string skillId, bool trueBody, int order, int slot, SkillCastRangePayload range)
        {
            var packet = new SkillCastVisualPacket
            {
                SkillId = skillId,
                TrueBody = trueBody,
                Order = order,
                Slot = slot,
                EventKind = SkillCastVisualEventKind.Cast,
                Range = range ?? new SkillCastRangePayload(),
            };
            return Serialize(packet);
        }

        /// <summary>序列化「区域结束」事件（同一 RPC，kind=1，带 zoneId 供远端配对清场）。</summary>
        public static string SerializeAreaEnd(string skillId, int zoneId)
        {
            var range = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.HasZone,
                ZoneId = zoneId,
            };
            var packet = new SkillCastVisualPacket
            {
                SkillId = skillId,
                TrueBody = false,
                Order = 0,
                Slot = 0,
                EventKind = SkillCastVisualEventKind.AreaEnd,
                Range = range,
            };
            return Serialize(packet);
        }

        /// <summary>整包序列化（固定 <see cref="FieldCount"/> 段；调用前先消毒一次防写出不一致数值）。</summary>
        public static string Serialize(SkillCastVisualPacket packet)
        {
            if (packet == null) packet = new SkillCastVisualPacket();
            SkillCastRangePayload r = packet.Range ?? new SkillCastRangePayload();
            if (packet.EventKind == SkillCastVisualEventKind.AreaEnd)
            {
                // 结束事件只带 zoneId 配对（不带任何可画几何）；不走普通消毒（普通消毒会清掉无时长的 zone）
                r = new SkillCastRangePayload { Flags = SkillCastRangeFlags.HasZone, ZoneId = r.ZoneId };
            }
            else
            {
                SkillCastRangeRules.Sanitize(r);
            }

            var sb = new StringBuilder(256);
            sb.Append(SkillCastVisualPayload.Header).Append(FieldSeparator)
              .Append(SkillCastVisualPayload.NormalizeSkillId(packet.SkillId)).Append(FieldSeparator)
              .Append(packet.TrueBody ? '1' : '0').Append(FieldSeparator)
              .Append(packet.Order.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(packet.Slot.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(packet.EventKind.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(((int)r.Flags).ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(FloatText(r.Impact.X)).Append(FieldSeparator)
              .Append(FloatText(r.Impact.Y)).Append(FieldSeparator)
              .Append(FloatText(r.Impact.Z)).Append(FieldSeparator)
              .Append(FloatText(r.YawDeg)).Append(FieldSeparator)
              .Append(FloatText(r.Radius)).Append(FieldSeparator)
              .Append(FloatText(r.Angle)).Append(FieldSeparator)
              .Append(FloatText(r.Length)).Append(FieldSeparator)
              .Append(SkillCastRangeRules.NormalizeWuhunId(r.WuhunId)).Append(FieldSeparator)
              .Append(FloatText(r.LingerSeconds)).Append(FieldSeparator)
              .Append(((int)r.LingerShape).ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(FloatText(r.LingerPos.X)).Append(FieldSeparator)
              .Append(FloatText(r.LingerPos.Y)).Append(FieldSeparator)
              .Append(FloatText(r.LingerPos.Z)).Append(FieldSeparator)
              .Append(FloatText(r.LingerA)).Append(FieldSeparator)
              .Append(FloatText(r.LingerB)).Append(FieldSeparator)
              .Append(r.ZoneId.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(FloatText(r.ZoneDuration)).Append(FieldSeparator)
              .Append(FloatText(r.ZoneCenter.X)).Append(FieldSeparator)
              .Append(FloatText(r.ZoneCenter.Y)).Append(FieldSeparator)
              .Append(FloatText(r.ZoneCenter.Z)).Append(FieldSeparator)
              .Append(FloatText(r.ZoneRadius)).Append(FieldSeparator)
              .Append(r.VfxRgb.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(NormalizeZoneElementOrEmpty(r.ZoneElement)).Append(FieldSeparator)
              .Append(r.OuterRgb.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(r.ZoneKind.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(SkillCastRangeRules.NormalizeVfxPreset(r.VfxPreset)).Append(FieldSeparator)
              .Append(SkillCastRangeRules.NormalizeCastElement(r.Element));
            return sb.ToString();
        }

        /// <summary>
        /// 解析扩展报文（向后健壮：5 段旧报文照收；扩展段缺失/截断/数字非法 ⇒ 对应字段回落缺省，绝不抛）。
        /// 前 5 段校验口径与旧 <see cref="SkillCastVisualPayload.TryParse"/> 一致（头不认/段数&lt;5/skill_id 空/真身非 0|1/数字坏 ⇒ false）。
        /// </summary>
        public static bool TryParse(string text, out SkillCastVisualPacket packet, out string error)
        {
            packet = null;
            error = null;
            if (string.IsNullOrEmpty(text))
            {
                error = "演出载荷为空";
                return false;
            }
            string[] parts = text.Split(FieldSeparator);
            if (parts.Length < 5)
            {
                error = "演出载荷段数不合法（期望至少 5 段，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            if (!string.Equals(parts[0], SkillCastVisualPayload.Header, StringComparison.Ordinal))
            {
                error = "演出载荷版本不识别：" + parts[0];
                return false;
            }
            string skillId = SkillCastVisualPayload.NormalizeSkillId(parts[1]);
            if (skillId.Length == 0)
            {
                error = "演出载荷 skill_id 为空（拒绝按槽位猜定义）";
                return false;
            }
            if (parts[2] != "0" && parts[2] != "1")
            {
                error = "演出载荷真身标志不合法：" + parts[2];
                return false;
            }
            int order;
            int slot;
            if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out order))
            {
                error = "演出载荷 order 不合法：" + parts[3];
                return false;
            }
            if (!int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out slot))
            {
                error = "演出载荷 slot 不合法：" + parts[4];
                return false;
            }

            var packetOut = new SkillCastVisualPacket
            {
                SkillId = skillId,
                TrueBody = parts[2] == "1",
                Order = order,
                Slot = slot,
                EventKind = IntAt(parts, 5, SkillCastVisualEventKind.Cast),
                Range = new SkillCastRangePayload
                {
                    Flags = (SkillCastRangeFlags)(IntAt(parts, 6, 0) & SkillCastRangeRules.KnownFlagMask),
                    Impact = new DdVec3(FloatAt(parts, 7, 0f), FloatAt(parts, 8, 0f), FloatAt(parts, 9, 0f)),
                    YawDeg = FloatAt(parts, 10, 0f),
                    Radius = FloatAt(parts, 11, 0f),
                    Angle = FloatAt(parts, 12, 0f),
                    Length = FloatAt(parts, 13, 0f),
                    WuhunId = SkillCastRangeRules.NormalizeWuhunId(parts.Length > 14 ? parts[14] : ""),
                    LingerSeconds = FloatAt(parts, 15, 0f),
                    LingerShape = ShapeAt(parts, 16),
                    LingerPos = new DdVec3(FloatAt(parts, 17, 0f), FloatAt(parts, 18, 0f), FloatAt(parts, 19, 0f)),
                    LingerA = FloatAt(parts, 20, 0f),
                    LingerB = FloatAt(parts, 21, 0f),
                    ZoneId = IntAt(parts, 22, 0),
                    ZoneDuration = FloatAt(parts, 23, 0f),
                    ZoneCenter = new DdVec3(FloatAt(parts, 24, 0f), FloatAt(parts, 25, 0f), FloatAt(parts, 26, 0f)),
                    ZoneRadius = FloatAt(parts, 27, 0f),
                    VfxRgb = IntAt(parts, 28, -1),
                    // Slice 4c：索引 29/30（旧 29 段/5 段包缺字段 ⇒ 空元素 + -1 回落）
                    ZoneElement = SkillCastRangeRules.NormalizeZoneElement(parts.Length > 29 ? parts[29] : ""),
                    OuterRgb = IntAt(parts, 30, -1),
                    // Slice 9a：索引 31（旧 31/29/5 段包缺字段 ⇒ 0 = 领域）
                    ZoneKind = SkillCastRangeRules.NormalizeZoneKind(IntAt(parts, 31, 0)),
                    // A-1：索引 32（旧 32/31/29/5 段包缺字段 ⇒ 空串回落 spec.VfxPreset）
                    VfxPreset = SkillCastRangeRules.NormalizeVfxPreset(parts.Length > 32 ? parts[32] : ""),
                    // 立体范围特效远端：索引 33（旧 33/32/31/29/5 段包缺字段 ⇒ 空串 = 中性微光幕）
                    Element = SkillCastRangeRules.NormalizeCastElement(parts.Length > 33 ? parts[33] : ""),
                },
            };
            if (packetOut.EventKind != SkillCastVisualEventKind.Cast && packetOut.EventKind != SkillCastVisualEventKind.AreaEnd)
            {
                packetOut.EventKind = SkillCastVisualEventKind.Cast;
            }
            // 负向：事件结束包只保留 zone 配对字段，不允许混带可画几何（fail-closed）
            if (packetOut.EventKind == SkillCastVisualEventKind.AreaEnd)
            {
                // 结束事件：只保留 zoneId 配对，其余一律清空（不走普通消毒——它要求 zone 有有限正时长）
                int endZoneId = packetOut.Range.ZoneId;
                packetOut.Range = new SkillCastRangePayload
                {
                    Flags = SkillCastRangeFlags.HasZone,
                    ZoneId = endZoneId,
                };
            }
            else
            {
                SkillCastRangeRules.Sanitize(packetOut.Range);
            }
            packet = packetOut;
            return true;
        }

        private static float FloatAt(string[] parts, int index, float fallback)        {
            if (parts == null || index < 0 || index >= parts.Length) return fallback;
            float value;
            if (!float.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return fallback;
            if (!SkillCastRangeRules.IsFinite(value)) return fallback;
            return value;
        }

        private static int IntAt(string[] parts, int index, int fallback)
        {
            if (parts == null || index < 0 || index >= parts.Length) return fallback;
            int value;
            return int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? value : fallback;
        }

        private static string NormalizeZoneElementOrEmpty(string raw)
        {
            return SkillCastRangeRules.NormalizeZoneElement(raw);
        }

        private static AimShapeKind ShapeAt(string[] parts, int index)
        {
            int raw = IntAt(parts, index, 0);
            if (raw == (int)AimShapeKind.Circle) return AimShapeKind.Circle;
            if (raw == (int)AimShapeKind.Cone) return AimShapeKind.Cone;
            if (raw == (int)AimShapeKind.Line) return AimShapeKind.Line;
            return AimShapeKind.None;
        }
    }
}
