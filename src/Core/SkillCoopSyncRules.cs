using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    /// <summary>
    /// 远端魂技演出扩展的线上载荷（M8-13b2 · 工单 13 范围 4「演出同步扩展」）。
    ///
    /// 背景：M7-05 的 <c>DdSkillCastVisual</c> 只带 <c>ZDOID + order + slot</c>，远端靠环序自算做魂环浮起，
    /// **完全不知道远端玩家放的是哪个自定义魂技**（自定义定义只在施法者本机的定义库里）。
    /// 13a/13b1 已把定义同步到客机，所以远端手里其实有同一份定义——缺的只是一个「定义引用」。
    ///
    /// 线上形状（与 13b1 <see cref="SkillCleanseTagPayload"/> 同风格：单字符串四段，便于同名字内演进）：
    /// <c>ddcastvis1\t&lt;skill_id&gt;\t&lt;true_body 0|1&gt;\t&lt;order&gt;\t&lt;slot&gt;</c>
    /// - 走**新 RPC 名**（<c>DdSkillCastVisualEx</c>），与 13b1 的 <c>DdCleanseAllyTags</c> 同构：
    ///   旧端不认识新名 ⇒ 原版静默丢弃 ⇒ 旧端仍只走老 RPC 的魂环浮起（不崩、不误演）。
    ///   为什么不给老 RPC 加尾字段：老端注册的是三参强类型，包布局一旦对不上就是
    ///   <c>EndOfStreamException</c>（13b1 §5.2 已记录同类事故），新名字分治双向都安全。
    /// - <c>order/slot</c> 冗余自包含：远端不用它反查定义（只认 skill_id），但排障日志要能对上是哪一槽；
    ///   也保证本包与老包的到达顺序不影响结果（魂环浮起仍由老 RPC 负责，新包只补演出）。
    /// </summary>
    public static class SkillCastVisualPayload
    {
        /// <summary>载荷版本头（= 四段布局的版本号）。</summary>
        public const string Header = "ddcastvis1";

        /// <summary>skill_id 长度上限（与定义 id 上限同量级，防撑爆单包）。</summary>
        public const int MaxSkillIdLength = 64;

        private const char FieldSeparator = '\t';

        /// <summary>归一化 skill_id：去首尾空白、剥掉控制字符（制表/换行会破坏四段布局）、超长截断。</summary>
        public static string NormalizeSkillId(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length && sb.Length < MaxSkillIdLength; i++)
            {
                char c = raw[i];
                if (char.IsControl(c)) continue;
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        public static string Serialize(string skillId, bool trueBodyActive, int order, int slot)
        {
            var sb = new StringBuilder(48);
            sb.Append(Header).Append(FieldSeparator)
              .Append(NormalizeSkillId(skillId)).Append(FieldSeparator)
              .Append(trueBodyActive ? '1' : '0').Append(FieldSeparator)
              .Append(order.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(slot.ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>
        /// 解析：版本头不认 / 段数不对 / 数字不合法 / skill_id 为空 → false + 中文 error
        /// （调用方**整包丢弃**：既不做扩展演出，也不退回「按 order+slot 猜定义」——猜出来的会是别的技能）。
        /// </summary>
        public static bool TryParse(string text, out string skillId, out bool trueBodyActive, out int order, out int slot, out string error)
        {
            skillId = "";
            trueBodyActive = false;
            order = 0;
            slot = 0;
            error = null;
            if (string.IsNullOrEmpty(text))
            {
                error = "演出载荷为空";
                return false;
            }

            string[] parts = text.Split(FieldSeparator);
            if (parts.Length != 5)
            {
                error = "演出载荷段数不合法（期望 5 段，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            if (!string.Equals(parts[0], Header, StringComparison.Ordinal))
            {
                error = "演出载荷版本不识别：" + parts[0];
                return false;
            }
            skillId = NormalizeSkillId(parts[1]);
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
            trueBodyActive = parts[2] == "1";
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
            return true;
        }
    }

    /// <summary>
    /// 远端解析出来的演出参数快照（纯数据，宿主层拿去播 VFX/音效）。
    /// <see cref="IsFallback"/> = 远端没有这条定义（或定义没配演出）⇒ **回落旧演出**（只浮环，不播任何自定义演出）。
    /// </summary>
    public sealed class RemoteCastVisualSpec
    {
        public string SkillId = "";
        public bool IsFallback;
        /// <summary>G41：本次演出是否吃了真身态变体的 <c>vfx_preset</c> 覆盖。</summary>
        public bool TrueBodyVariantApplied;
        /// <summary>
        /// A-1（联机表现 A）：本次施放是否处于真身态（来自 Ex 包第 3 段 <c>packet.TrueBody</c>，
        /// 与本地 <c>SkillTrueBodyState.IsActive(soul)</c> 发送侧同源）——远端附加原版演出（长老践踏/咆哮）门控输入。
        /// </summary>
        public bool TrueBodyActive;
        public string VfxPreset = "";
        /// <summary>0xRRGGBB（缺省白 = 宿主侧按元素色回落）。</summary>
        public int VfxRgb = SkillCastVisualRules.DefaultVfxRgb;
        /// <summary>
        /// S21（远端 cone 门控）：本次远端演出所用定义的**真实选敌形状**（与本地 plan 同源：
        /// <c>def.Targeting</c>，v4 targeting 经适配器保真进 SkillDefV3）。
        /// 远端本来就会按 skill_id 回查定义 ⇒ 由 <see cref="SkillCastVisualRules.Build"/> 填进快照，**零载荷改动**；
        /// 缺省 <see cref="SkillTargeting.None"/>（Fallback/旧构造）⇒ cone 不画，与 S14 门控缺省一致。
        /// </summary>
        public SkillTargeting Targeting = SkillTargeting.None;
        public float VfxScale = 1f;
        /// <summary>空 = 不播音效；<c>prefab</c> / <c>file</c> / <c>none</c>。</summary>
        public string SoundKind = "";
        public string SoundName = "";
        public float Volume = 1f;
        public float Pitch = 1f;
        /// <summary>
        /// A02（联机视觉 Tier 1）：本次施放的扩展几何/余留圈/领域边界载荷（由 Ex 包扩展段解析而来）。
        /// 缺省（旧 5 段报文 / 未设）⇒ <see cref="SkillCastRangePayload.HasCastGeometry"/> 等标志位全假，
        /// 消费侧回落旧写死参数、不画余留圈与领域边界。
        /// </summary>
        public SkillCastRangePayload Range;
        /// <summary>发来本包的 peer id（区域结束通知按 sender+zoneId 配对清场）。</summary>
        public long SenderPeer;

        /// <summary>是否有可播的东西（false ⇒ 宿主层直接不播，等价旧行为）。</summary>
        public bool HasAnyCue
        {
            get
            {
                bool hasVfx = !string.IsNullOrEmpty(VfxPreset);
                bool hasSound = (SoundKind == "prefab" || SoundKind == "file") && !string.IsNullOrEmpty(SoundName);
                return hasVfx || hasSound;
            }
        }
    }

    /// <summary>
    /// 定义 → 远端演出参数的**纯解析**（xUnit 直测；不碰 UnityEngine / 定义库 / RPC）。
    ///
    /// 口径（最小正确）：
    /// <list type="number">
    /// <item>传的是**定义引用**（skill_id），演出参数一律由远端**本地查表**得到——不把颜色/预设/音效整天过网，
    ///   换包面最小，且定义改了以后远端自动跟上（无需重发新载荷格式）。</item>
    /// <item>远端查不到定义（基线技不在自定义定义库 / 客机还没拉到这条定义 / 旧存档引用已删）⇒
    ///   <see cref="RemoteCastVisualSpec.IsFallback"/>，宿主层回落旧演出（只浮环），**绝不抛、不猜别的技能**。</item>
    /// <item>G41 技能态变体：<c>trueBodyActive</c> 且 <c>true_body_variant.enabled</c> 且变体给了
    ///   <c>vfx_preset</c> ⇒ 用变体预设覆盖主预设（其余字段沿用主定义）。变体字段随定义同步（13a 序列化已含
    ///   <c>true_body_variant</c> 整段），本层只负责「按施法瞬间的技能态选哪一份演出」。</item>
    /// </list>
    /// </summary>
    public static class SkillCastVisualRules
    {
        public const int DefaultVfxRgb = 0xFFFFFF;
        public const float MinVfxScale = 0.5f;
        public const float MaxVfxScale = 2.5f;

        /// <summary>远端没有这条定义时的回落快照（IsFallback=true，无任何演出）。</summary>
        public static RemoteCastVisualSpec Fallback(string skillId)
        {
            return new RemoteCastVisualSpec
            {
                SkillId = SkillCastVisualPayload.NormalizeSkillId(skillId),
                IsFallback = true,
                VfxPreset = "",
                SoundKind = "",
                SoundName = "",
            };
        }

        /// <summary>
        /// 把一条定义解析成远端演出快照（<paramref name="def"/> 为 null ⇒ <see cref="Fallback"/>）。
        /// <para>
        /// <paramref name="pres"/>（表现表修复波 · S2 · 规格 §5.7 裁决 D7）：宿主按候选链解析出的**本机表现行**，
        /// 可选（缺省 null = 旧口径「只读 def」）。本/远必须对齐，否则出现「自己看不到、队友看得到」：
        /// 本地补上行档后，远端也要按同一条 **def → 行 → 默认** 链取值。
        /// </para>
        /// <para>
        /// **anim 不进远端载荷**（远端只播 vfx + 音效，动作由远端本地编排）；
        /// **本快照的音效仍只认 `def.sound_key`（不从行取）**：2026-12-24 器武魂音效修复只改了本地表现表音效链
        /// （<c>SkillSounds.Resolve</c> 按候选键直查 → 剥变体后缀查表），未改本远端快照口径。
        /// </para>
        /// </summary>
        public static RemoteCastVisualSpec Build(
            SkillDefV3 def, bool trueBodyActive, string skillId, SkillPresentationRowV2 pres = null)
        {
            if (def == null) return Fallback(skillId);

            string rowPreset = pres != null ? (pres.VfxPreset ?? "") : "";
            string rowColor = pres != null ? (pres.VfxColor ?? "") : "";
            float rowScale = pres != null ? pres.VfxScale : 0f;

            var spec = new RemoteCastVisualSpec
            {
                SkillId = SkillCastVisualPayload.NormalizeSkillId(
                    string.IsNullOrEmpty(skillId) ? def.SkillId : skillId),
                IsFallback = false,
                // S21：真实选敌形状随快照带给远端播放层（供 SpawnPresetVfx 的 cone/shield 门控，零载荷改动）
                Targeting = def.Targeting,
                // A-1：真身态（远端附加原版演出门控输入；与 packet.TrueBody 同一位）
                TrueBodyActive = trueBodyActive,
                // 预设：def → 行 → 空（与本地 ResolvePresetName 同序；真身变体覆盖仍在其后）
                VfxPreset = !string.IsNullOrEmpty(def.VfxPreset) ? def.VfxPreset : rowPreset,
                // 缩放：判据单源（def 非中性值 → 行 → 1）
                VfxScale = SkillPresentationResolveRules.ResolveVfxScale(def.VfxScale, rowScale),
                Volume = Clamp01(def.Volume),
                Pitch = ClampPitch(def.Pitch),
            };
            int rgb;
            // 颜色：判据单源（此面无抽签元素 ⇒ 传空串走 def → 行 → 默认白）
            switch (SkillPresentationResolveRules.DecideVfxColor("", def.VfxColor, rowColor))
            {
                case PresentationColorSource.Def:
                    spec.VfxRgb = TryParseVfxColor(def.VfxColor, out rgb) ? rgb : DefaultVfxRgb;
                    break;
                case PresentationColorSource.Row:
                    spec.VfxRgb = TryParseVfxColor(rowColor, out rgb) ? rgb : DefaultVfxRgb;
                    break;
                default:
                    spec.VfxRgb = DefaultVfxRgb;
                    break;
            }

            string kind;
            string name;
            if (TryParseSoundKey(def.SoundKey, out kind, out name))
            {
                spec.SoundKind = kind;
                spec.SoundName = name;
            }

            // G41：技能态变体（真身态覆盖）——只覆盖 vfx_preset（变体的其余字段归 12 单玩法消费）
            // 变体定义本身随定义同步（13a 的 SkillDefV3Json 已序列化 true_body_variant 整段），
            // 所以这里不需要额外的同步通道，只决定「施法瞬间该用主预设还是变体预设」。
            if (trueBodyActive && def.TrueBodyVariant != null && def.TrueBodyVariant.Enabled)
            {
                // 复用同一套字符串归一化（剥控制字符 + 截断），不为 vfx 预设另写第二套清洗
                string variantPreset = SkillCastVisualPayload.NormalizeSkillId(def.TrueBodyVariant.VfxPreset);
                if (variantPreset.Length > 0)
                {
                    spec.VfxPreset = variantPreset;
                    spec.TrueBodyVariantApplied = true;
                }
            }
            return spec;
        }

        public static float ClampScale(float scale)
        {
            if (float.IsNaN(scale) || scale <= 0f) return 1f;
            if (scale < MinVfxScale) return MinVfxScale;
            if (scale > MaxVfxScale) return MaxVfxScale;
            return scale;
        }

        public static float ClampPitch(float pitch)
        {
            if (float.IsNaN(pitch) || pitch <= 0f) return 1f;
            if (pitch < 0.1f) return 0.1f;
            if (pitch > 3f) return 3f;
            return pitch;
        }

        /// <summary>
        /// 音量钳到 0~1（NaN/越界回落 1）——本类原本私有的 <see cref="Clamp01"/> 的**对外单源出口**
        /// （m14 S04 微补 V5：咆哮音量不再自己写一份 0~1 钳制，避免同语义两处各写）。
        /// 实现仍是同一个 Clamp01，不另立第二套边界。
        /// </summary>
        public static float ClampVolume(float volume)
        {
            return Clamp01(volume);
        }

        private static float Clamp01(float v)
        {
            if (float.IsNaN(v)) return 1f;
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        /// <summary>`#RRGGBB` 或 `RRGGBB`（可带首尾空白）→ 0xRRGGBB。非法一律 false（调用方回落白）。</summary>
        public static bool TryParseVfxColor(string raw, out int rgb)
        {
            rgb = DefaultVfxRgb;
            if (string.IsNullOrEmpty(raw)) return false;
            string s = raw.Trim();
            if (s.Length == 7 && s[0] == '#') s = s.Substring(1);
            if (s.Length != 6) return false;
            int value = 0;
            for (int i = 0; i < 6; i++)
            {
                int digit = HexDigit(s[i]);
                if (digit < 0) return false;
                value = (value << 4) | digit;
            }
            rgb = value;
            return true;
        }

        private static int HexDigit(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        /// <summary>
        /// `sound_key` 的纯解析（与 `SkillSounds.Parse` 同语法，但**只输出 kind+name**，把 Unity 播放留给宿主层）：
        /// 空 / `none` / `无` / `空` / `-` → ("none", "")；`file:xxx.wav` → ("file", "xxx.wav")；
        /// `random:a,b,c` → 取第一个候选（远端演出是一次性氛围音，不追求随机分布，取首个=确定可测）；
        /// 其余 → ("prefab", 原串)。
        /// </summary>
        public static bool TryParseSoundKey(string raw, out string kind, out string name)
        {
            kind = "";
            name = "";
            if (string.IsNullOrEmpty(raw)) return false;
            string s = raw.Trim();
            if (s.Length == 0) return false;
            string low = s.ToLowerInvariant();
            if (low == "none" || low == "无" || low == "空" || low == "-")
            {
                kind = "none";
                return true;
            }
            if (low.StartsWith("random:", StringComparison.Ordinal))
            {
                string[] picks = s.Substring(7).Split(',');
                for (int i = 0; i < picks.Length; i++)
                {
                    string pick = picks[i].Trim();
                    if (pick.Length == 0) continue;
                    if (pick.ToLowerInvariant().StartsWith("file:", StringComparison.Ordinal))
                    {
                        kind = "file";
                        name = pick.Substring(5).Trim();
                    }
                    else
                    {
                        kind = "prefab";
                        name = pick;
                    }
                    return name.Length > 0;
                }
                kind = "none";
                return true;
            }
            if (low.StartsWith("file:", StringComparison.Ordinal))
            {
                kind = "file";
                name = s.Substring(5).Trim();
                return name.Length > 0;
            }
            kind = "prefab";
            name = s;
            return true;
        }
    }

    /// <summary>位移事后审计的判定档位。</summary>
    public enum SkillDashAuditVerdict
    {
        /// <summary>报告距离在授权预算内（含 25% 物理余量）且没跨域 ⇒ 正常。</summary>
        Allowed = 0,
        /// <summary>超出预算但未到回拉阈值，或域翻转（mp-client-restrict-relax R4 降级为只记日志）⇒ 只记日志（防离散步长/丢包导致的假阳性误伤）。</summary>
        Suspicious = 1,
        /// <summary>报告距离超过回拉阈值（名义距离 × RejectMultiplier）⇒ 服务器发回拉指令 + 记日志。</summary>
        Rejected = 2,
    }

    /// <summary>一次位移审计的判定结果（纯数据）。</summary>
    public sealed class SkillDashAuditResult
    {
        public SkillDashAuditVerdict Verdict;
        /// <summary>服务器从**自己的权威定义**算出来的名义位移距离（米）。</summary>
        public float AuthorizedMeters;
        /// <summary>允许的上限 = 名义距离 × <see cref="SkillDashAuditRules.BudgetTolerance"/>。</summary>
        public float LimitMeters;
        /// <summary>回拉阈值 = 名义距离 × <see cref="SkillDashAuditRules.RejectMultiplier"/>。</summary>
        public float RejectMeters;
        /// <summary>客户端报告的水平位移（米）。</summary>
        public float ReportedMeters;
        public bool DomainCrossing;
        public string Reason = "";
    }

    /// <summary>
    /// 位移服务器事后审计的**纯判定**（M8-13b2 · 工单 13 范围 4「位移服务器校验」）。
    ///
    /// 为什么是「事后审计」而不是「服务器执行」：Valheim 的玩家位置是 **owner 客户端权威**
    /// （ZDOMan 里 owner 每帧写自己的 position），服务器没有强制位移的能力——服务器改 ZDO 会被 owner 下一帧覆盖。
    /// 所以正确口径是：客户端按本地物理扫掠执行（手感零延迟），执行完向服务器**报告一次**（起点/终点/技能），
    /// 服务器用自己的权威定义算上限并判定（超限 → 回拉指令 + 日志）。回拉也只能靠客户端配合执行，
    /// 真正抗作弊必须靠 14 单的服务端治理（本片只把链路与判定接通）。
    ///
    /// 三条硬判定（全部纯函数，xUnit 直测）：
    /// <list type="number">
    /// <item><b>距离上限</b>：报告的水平距离 &gt; 名义距离 × 1.25 ⇒ 可疑；&gt; × 3 ⇒ 拒绝回拉。
    ///   为什么留 25%：dash 扫掠是 0.5m 离散步推进 + 安全余量 0.25m + 贴地对齐，
    ///   逐帧位移（speed&gt;0）还会因帧长把最后一段走满，实测略超名义值属正常。
    ///   mp-client-restrict-relax（R4）：回拉倍数 2→3（超 2 倍就拉太可疑，抬到 3 倍）；
    ///   距离优先判定，最大恶意位移仍回拉。</item>
    /// <item><b>域翻转</b>：起点与落点的 <c>Character.InInterior</c> 布尔不等价 ⇒ 仅记可疑日志不回拉
    ///   （mp-client-restrict-relax R4 降级：该判据对穿层/上下楼位移偏敏感，误触代价是把玩家拉回危险处）；
    ///   判据仍复用 <see cref="SkillDashPhysicsRules.IsDomainCrossing"/>，与 R3-c 本地判定同源。</item>
    /// <item><b>取不到真值</b>（服务器没这条定义 / 报告距离非有限数）⇒ **放行**（判不了就不改变旧行为）。</item>
    /// </list>
    /// 水面判定不在这里重复：本地位移路径（TraversalRuntime 的 C31 三道门）已在每 0.5m 步拦水面，
    /// 服务器侧拿不到「落点地面高」的可靠真值（远处区块未加载时射线必空），强行判定会误伤正常位移。
    /// </summary>
    public static class SkillDashAuditRules
    {
        /// <summary>物理余量倍数（离散步 + 安全余量 + 逐帧走满最后一段）。</summary>
        public const float BudgetTolerance = 1.25f;

        /// <summary>回拉阈值倍数（远超物理余量 ⇒ 只能是定义不一致或作弊）。mp-client-restrict-relax（R4）：2→3。</summary>
        public const float RejectMultiplier = 3f;

        /// <summary>名义距离下限（与 dash 执行口 `Mathf.Max(0.5f, DashDistance)` 同口径）。</summary>
        public const float MinimumAuthorizedMeters = 0.5f;

        /// <summary>mp-client-restrict-relax（R4）：客机被回拉时的一行居中提示（单源文案，原为纯静默日志）。</summary>
        public const string RecallNoticeZh = "位移被判定超出允许范围，已被拉回起点";

        /// <summary>名义距离下限归一：0/负/NaN 一律按 <see cref="MinimumAuthorizedMeters"/> 起算。</summary>
        private static float ResolveAuthorized(float authoritativeDashDistance)
        {
            if (float.IsNaN(authoritativeDashDistance) || authoritativeDashDistance < MinimumAuthorizedMeters)
            {
                return MinimumAuthorizedMeters;
            }
            return authoritativeDashDistance;
        }

        /// <summary>水平距离（Core 不引 UnityEngine，分量入参）。</summary>
        public static float HorizontalDistance(float dx, float dz)
        {
            if (float.IsNaN(dx) || float.IsNaN(dz)) return 0f;
            double d = (double)dx * dx + (double)dz * dz;
            return (float)Math.Sqrt(d);
        }

        /// <summary>
        /// 单次位移审计判定（纯函数）。<paramref name="startInterior"/> / <paramref name="landingInterior"/> 由
        /// 调用侧用原版 <c>Character.InInterior(Vector3)</c> 取（= <c>position.y &gt; 3000f</c>）。
        /// </summary>
        public static SkillDashAuditResult Evaluate(
            float authoritativeDashDistance,
            float reportedMeters,
            bool startInterior,
            bool landingInterior)
        {
            var result = new SkillDashAuditResult
            {
                AuthorizedMeters = ResolveAuthorized(authoritativeDashDistance),
                ReportedMeters = float.IsNaN(reportedMeters) ? 0f : reportedMeters,
            };
            result.LimitMeters = result.AuthorizedMeters * BudgetTolerance;
            result.RejectMeters = result.AuthorizedMeters * RejectMultiplier;
            result.DomainCrossing = SkillDashPhysicsRules.IsDomainCrossing(startInterior, landingInterior);

            // mp-client-restrict-relax（R4）：距离优先（最大恶意的仍回拉）；域翻转降级为可疑（只记日志不回拉）。
            if (result.ReportedMeters > result.RejectMeters)
            {
                result.Verdict = SkillDashAuditVerdict.Rejected;
                result.Reason = "位移距离超授权上限 " + RejectMultiplier.ToString("0.#", CultureInfo.InvariantCulture) + " 倍";
                return result;
            }
            if (result.DomainCrossing)
            {
                result.Verdict = SkillDashAuditVerdict.Suspicious;
                result.Reason = "位移跨地牢/室内域边界（仅记录，不回拉）";
                return result;
            }
            if (result.ReportedMeters > result.LimitMeters)
            {
                result.Verdict = SkillDashAuditVerdict.Suspicious;
                result.Reason = "位移距离超授权上限 25% 余量";
                return result;
            }
            result.Verdict = SkillDashAuditVerdict.Allowed;
            result.Reason = "";
            return result;
        }
    }
}
