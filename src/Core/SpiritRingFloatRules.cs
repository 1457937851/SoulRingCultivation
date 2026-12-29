using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // 魂技魂环浮起（M7-05 切片三 + 工单 09 多环浮起修复）纯规则真源，零 Unity/BepInEx 依赖，离线可测。
    //
    // 口径（工单 09 推翻旧「单实例绝不堆叠」，本单为权威）：
    //   - 主动魂技释放时，该技能对应的魂环（技能槽 ↔ 环序对应，复用 GrantFromRing 谱系）演出；
    //   - 复用身周魂环既有槽位（避免同屏两枚相同环穿帮）；仅开魂 0.25s 窗口排队等环建好，超时（1s）才兜底新实例；
    //   - 多环按使用顺序紧凑排槽（最先使用最高/最大）、逐个错开回落；同环重复释放（B/C）排最下并刷新驻留（不闪）、不新增环；A 段命中即闪（含重复）。
    //   - 器武魂无 SpiritPrefab 映射，但环演出照常（触发钩子挂在 SkillSystem 主动技路径，与虚影显现解耦）。

    // 浮起演出姿态（纯值类型）：目标高度/半径、年份色 glow 高亮脉冲强度、整体透明度、
    // 浮起放大倍数、快速旋转角速度、是否结束。
    public readonly struct SpiritRingFloatPose
    {
        public SpiritRingFloatPose(float heightMeters, float radiusMeters, float glowPulse, float alpha,
            float scale, float spinDegPerSecond, bool done)
        {
            HeightMeters = heightMeters;
            RadiusMeters = radiusMeters;
            GlowPulse = glowPulse;
            Alpha = alpha;
            Scale = scale;
            SpinDegPerSecond = spinDegPerSecond;
            Done = done;
        }

        // 浮起目标高度（世界米）：0=脚下，正值=身侧抬高
        public float HeightMeters { get; }
        // 浮起目标半径（世界米）：可见环带中心的世界半径
        public float RadiusMeters { get; }
        // 年份色 glow 高亮脉冲强度（0..1）：升空渐亮 → 驻留脉冲 → 回落渐隐
        public float GlowPulse { get; }
        // 整体透明度（0..1）：兜底新实例升空渐入/回落渐隐；复用槽位全程恒 1
        public float Alpha { get; }
        // 浮起放大倍数（1=不放大；浮起期 FloatScaleMultiplier，回落恢复 1×）
        public float Scale { get; }
        // 浮起期间快速旋转角速度（度/秒）：升空加速 → 驻留匀速快转 → 回落减速归零
        public float SpinDegPerSecond { get; }
        // 演出是否已结束（宿主据此交还时间轴 / 销毁兜底实例）
        public bool Done { get; }
    }

    public static class SpiritRingFloatRules
    {
        // 浮起三段时间轴（秒）
        public const float RiseSeconds = 0.25f;
        public const float ReturnSeconds = 0.35f;
        // 2026-12-22 尘拍板：驻留 0.9 → 1.0 秒（与其它法阵即闪停留 1.0s 对齐）
        public const float DefaultHoldSeconds = 1.0f;
        // 浮起目标高度/半径默认值（[虚影视觉] 魂环浮起高度 / 魂环浮起半径）
        public const float DefaultFloatHeightMeters = 1.15f;
        public const float DefaultFloatRadiusMeters = 0.70f;
        // glow 脉冲角速度（弧度/秒）
        public const float GlowPulseRadPerSecond = 12f;
        // 驻留期 glow 脉冲下限（绝不熄灭到 0 造成「暗环」；2026-12-22 亮起更明显：0.30 → 0.40）
        public const float GlowPulseFloor = 0.40f;
        // glow 强度上限（切片六 C8 初筛 0.8 → 2026-12-22 尘拍板「亮起更明显」抬到 1.0），脉冲区间 [Floor, Ceiling]
        public const float GlowPulseCeiling = 1.0f;
        // 2026-12-22 尘拍板：浮起期间魂环放大倍数（回落恢复 1×）
        public const float FloatScaleMultiplier = 1.25f;
        // 2026-12-22 尘拍板：浮起期间快速旋转角速度（度/秒；同日真机反馈「太快」降一半 480 → 240）
        public const float FloatSpinDegPerSecond = 240f;
        // 切片六（C8）：浮起环整体 alpha 上限（初筛「alpha≤0.85」）
        public const float MaxAlpha = 0.85f;
        // 切片六（C8）：浮起期间脚底常驻环压暗 alpha（初筛「地面同位环 alpha 压 0.25」）
        public const float GroundDimAlpha = 0.25f;
        // 工单 09（r2）：原地闪烁 3 下共约 1.0s（每下约 0.33s；闪烁复用 glow RGB + 透明度通道，不改环年份色）
        public const float BlinkCount = 3f;
        public const float BlinkDurationSeconds = 1.0f;
        // 工单 09（C）：竖向排槽间距（复用锥位间距 0.22m）
        public const float SlotSpacingMeters = 0.22f;
        // 工单 09（C）：多环逐个回落错开秒数（最先使用的先落，各环起落错开 0.25s）
        public const float StaggerReturnSeconds = 0.25f;
        // 工单 09（C）：槽位高度钳制（与 FloatHeight 配置 [0.3,3.0] 同口径，叠加偏移后重新收敛）
        public const float MinFloatHeightMeters = 0.3f;
        public const float MaxFloatHeightMeters = 3.0f;
        // 工单 09：0.25s 窗口排队超时（超时仍无身周环才兜底新实例）
        public const float QueueFallbackTimeoutSeconds = 1.0f;

        /// <summary>
        /// 技能 → 环序（0-based，复用 GrantFromRing 谱系口径）：
        /// Order（获得顺序 = 环序）优先，旧存档 Order&lt;=0 回退 Slot；结果减 1 得 0-based 环序。
        /// 无效输入（order&lt;=0 且 slot&lt;=0）返回 -1（宿主据此不浮起）。
        /// </summary>
        public static int RingIndexForSkill(int order, int slot)
        {
            int seq = order > 0 ? order : slot;
            if (seq <= 0) return -1; // 无效输入统一 -1（宿主据此不浮起）
            return seq - 1;
        }

        /// <summary>环序钳制：环数 &lt;1 或索引越界 → -1（宿主据此不浮起，绝不越界取环）。</summary>
        public static int ClampRingIndex(int index, int ringCount)
        {
            if (ringCount < 1) return -1;
            if (index < 0 || index >= ringCount) return -1;
            return index;
        }

        /// <summary>
        /// 工单 09（F4）：同环重复释放判定——命中环序是否已在浮空集合（按使用顺序排列）中。
        /// 返回其在集合中的槽位位置（0-based）；不在 / 空集合 / null → -1（宿主据此「新增条目」而非「刷新」）。
        /// </summary>
        public static int FindFloatingSlot(IReadOnlyList<int> floatingIndices, int index)
        {
            if (floatingIndices == null) return -1;
            for (int i = 0; i < floatingIndices.Count; i++)
            {
                if (floatingIndices[i] == index) return i;
            }
            return -1;
        }

        /// <summary>
        /// 工单 09（A1）：紧凑使用序重排。给定当前浮空环序列表（按使用顺序，index0=最先使用=最高）与本次命中环序：
        ///   同环复放（已在列表中）→ 移除旧位置后追加到末尾（算新使用排最下/最新）；
        ///   新环（不在列表中）→ 直接追加到末尾。
        /// 返回重排后的环序列表：其余环相对序保持，槽位=列表索引（有界 ≤ count，杜绝无限增长）。
        /// </summary>
        public static List<int> CompactFloatOrder(IReadOnlyList<int> currentOrder, int ringIndex)
        {
            var result = new List<int>();
            if (currentOrder != null)
            {
                for (int i = 0; i < currentOrder.Count; i++)
                {
                    if (currentOrder[i] != ringIndex) result.Add(currentOrder[i]);
                }
            }
            result.Add(ringIndex);
            return result;
        }

        /// <summary>
        /// 工单 09（A1）：环落定离栈——从浮空使用序中移除该环序，剩余环相对序保持（槽位紧凑前移）。
        /// </summary>
        public static List<int> RemoveFloatOrder(IReadOnlyList<int> currentOrder, int ringIndex)
        {
            var result = new List<int>();
            if (currentOrder != null)
            {
                for (int i = 0; i < currentOrder.Count; i++)
                {
                    if (currentOrder[i] != ringIndex) result.Add(currentOrder[i]);
                }
            }
            return result;
        }

        /// <summary>
        /// 工单 09（G1）：复放分派——命中环序已在浮空集合时，判断按「新环」还是「复放排底」处理。
        /// 旧条目为兜底环（Fallback）或身周环已失效（未浮起，被外部销毁/重建）→ 按新环（返回 true，宿主需销毁旧兜底对象）。
        /// 仅「身周环正常浮起中」才复放排底（返回 false）。
        /// </summary>
        public static bool TreatAsNewCast(bool wasFloating, bool oldFallback, bool oldRingActive)
        {
            return wasFloating && (oldFallback || !oldRingActive);
        }

        /// <summary>
        /// 远端魂技环浮起目标解析（切片四 RPC 接收端纯函数）：由技能 order/slot（环序自算）+ 远端玩家
        /// 环年份数组 → 浮起环序与年份。与本地 OnSkillCast 口径逐位一致（RingIndexForSkill → ClampRingIndex → 取年份），
        /// 只是环年份来源不同（本地 soul.Rings / 远端 ZDO RingYears）。
        /// 无效（order/slot 皆 ≤0、环空、越界）返回 false（index=-1，宿主据此不浮起）。
        /// </summary>
        public static bool TryResolveRemoteFloatTarget(int order, int slot, IReadOnlyList<int> ringYears, out int index, out int year)
        {
            index = -1;
            year = 0;
            int idx = RingIndexForSkill(order, slot);
            int count = ringYears != null ? ringYears.Count : 0;
            idx = ClampRingIndex(idx, count);
            if (idx < 0) return false;
            index = idx;
            year = Math.Max(0, ringYears[idx]);
            return true;
        }

        /// <summary>
        /// 器武魂触发判定：环演出只认「主动技」，与是否有 SpiritPrefab 虚影映射无关
        /// （器武魂 W01~W56 无映射 → SpiritPhantom no-op，但环演出照常）。
        /// </summary>
        public static bool RingFloatTriggersForActiveSkill(string skillType)
        {
            return string.Equals(skillType, "active", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 工单 09：原地闪烁 glow 波形。elapsed ∈ [0, BlinkDurationSeconds) 内输出 3 个完整余弦脉冲
        /// （0..1：起点 1 满亮、每周期触底 0 全暗）；窗口外返回 1（= 不闪烁，正常满亮，宿主恒乘无害）。
        /// </summary>
        public static float BlinkGlowFactor(float elapsed)
        {
            if (elapsed < 0f || elapsed >= BlinkDurationSeconds) return 1f;
            float phase = (elapsed / BlinkDurationSeconds) * BlinkCount * 2f * (float)Math.PI;
            return 0.5f + 0.5f * (float)Math.Cos(phase);
        }

        /// <summary>
        /// 工单 09（C）：竖向排槽高度。slotIndex=使用顺序（0=最先使用=最高），后续环依次向下错开 SlotSpacingMeters；
        /// 结果重新收敛到 [MinFloatHeightMeters, MaxFloatHeightMeters]（避开越界叠进地面/穿顶）。
        /// </summary>
        public static float FloatSlotHeight(float baseHeight, int slotIndex)
        {
            float b = SanitizeLength(baseHeight, DefaultFloatHeightMeters);
            int s = slotIndex < 0 ? 0 : slotIndex;
            float h = b - s * SlotSpacingMeters;
            if (float.IsNaN(h) || float.IsInfinity(h)) return b;
            if (h < MinFloatHeightMeters) return MinFloatHeightMeters;
            if (h > MaxFloatHeightMeters) return MaxFloatHeightMeters;
            return h;
        }

        /// <summary>
        /// 工单 09（R4）：脚底浮起环（C）半径按使用槽位梯度——slot0=最先使用=最大（=当前环数开魂倒锥顶环半径 maxConeRadius），
        /// 后续环按锥位半径步长（0.085m）递减；递减越界钳制到最内常驻半径（PersistentRadiusBaseMeters）作下限。
        /// </summary>
        public static float FloatSlotRadius(float maxConeRadius, int slotIndex)
        {
            float m = SanitizeLength(maxConeRadius, DefaultFloatRadiusMeters);
            int s = slotIndex < 0 ? 0 : slotIndex;
            float r = m - s * SoulRingOrbitTimeline.ConeRadiusStepMeters;
            if (float.IsNaN(r) || float.IsInfinity(r)) return m;
            float floor = SoulRingOrbitTimeline.PersistentRadiusBaseMeters;
            if (r < floor) return floor;
            return r;
        }

        /// <summary>
        /// 工单 09（C）：逐个回落——驻留时长按使用顺序错开，最先使用的先落（slot 0 驻留最短、最先回落），
        /// 各环起落错开 StaggerReturnSeconds。
        /// </summary>
        public static float HoldSecondsForSlot(float holdSeconds, int slotIndex)
        {
            float h = holdSeconds < 0f ? 0f : holdSeconds;
            int s = slotIndex < 0 ? 0 : slotIndex;
            return h + s * StaggerReturnSeconds;
        }

        /// <summary>
        /// 工单 09（A）：整队驻留重算。命中开魂 A/H 段（空中）时，把「驻留终点」从现在起再延 holdSeconds 秒。
        /// 时间轴签名不变，控制器层把 HoldDuration 调为 max(0, 当前 elapsed + hold - StageAEnd)；
        /// A 段（升空中，elapsed&lt;StageAEnd）命中同语义：环继续升空到位后按剩余 hold 驻留。
        /// </summary>
        public static float ResetOrbitHoldDuration(float orbitElapsed, float holdSeconds)
        {
            float t = orbitElapsed < 0f ? 0f : orbitElapsed;
            float h = holdSeconds < 0f ? 0f : holdSeconds;
            return Math.Max(0f, t + h - SoulRingOrbitTimeline.StageAEndSeconds);
        }

        /// <summary>
        /// 工单 09（B/F5）：滞留回升 + 延迟回落（三阶段）。
        ///   - 阶段 R（0~RiseSeconds）：EaseInOut 从 start（当前世界位）平滑过渡到 target（槽位/滞留目标高度），glow 满亮；
        ///   - 阶段 H（Rise~Rise+hold）：停在 target，glow 满亮；浮起期放大 + 快转全程同 C 口径；
        ///   - 阶段 B（Rise+hold ~ +ReturnSeconds）：EaseInOut 过渡回 rest（glow 渐隐，放大/转速同步回落）；
        ///   - elapsed &gt;= 总时长：Done=true。
        /// 防御性钳制：负时间按 0、负 hold 按 0、NaN/Inf 高度/半径收敛到安全默认。
        /// </summary>
        public static SpiritRingFloatPose EvaluateSettle(float elapsed, float startHeight, float startRadius,
            float targetHeight, float targetRadius, float restHeight, float restRadius, float holdSeconds)
        {
            float t = elapsed < 0f ? 0f : elapsed;
            float sh = SanitizeLength(startHeight, DefaultFloatHeightMeters);
            float sr = SanitizeLength(startRadius, DefaultFloatRadiusMeters);
            float th = SanitizeLength(targetHeight, sh);
            float tr = SanitizeLength(targetRadius, sr);
            float rh = SanitizeLength(restHeight, 0f);
            float rr = SanitizeLength(restRadius, tr);
            float hold = holdSeconds < 0f ? 0f : holdSeconds;
            float rise = RiseSeconds;
            float ret = ReturnSeconds;
            float total = rise + hold + ret;
            if (t >= total)
            {
                return new SpiritRingFloatPose(rh, rr, 0f, MaxAlpha, 1f, 0f, true);
            }
            if (t < rise)
            {
                float k = EaseInOut(Clamp01(t / rise));
                float h = Lerp(sh, th, k);
                float r = Lerp(sr, tr, k);
                return new SpiritRingFloatPose(h, r, 1f, MaxAlpha,
                    Lerp(1f, FloatScaleMultiplier, k), FloatSpinDegPerSecond * k, false);
            }
            if (t < rise + hold)
            {
                return new SpiritRingFloatPose(th, tr, 1f, MaxAlpha,
                    FloatScaleMultiplier, FloatSpinDegPerSecond, false);
            }
            float rk = EaseInOut(Clamp01((t - rise - hold) / ret));
            float fall = 1f - rk;
            float fh2 = Lerp(th, rh, rk);
            float fr2 = Lerp(tr, rr, rk);
            return new SpiritRingFloatPose(fh2, fr2, fall, MaxAlpha,
                Lerp(FloatScaleMultiplier, 1f, rk), FloatSpinDegPerSecond * fall, false);
        }

        /// <summary>
        /// 浮起时间轴（确定性姿态输出）：
        ///   - 阶段 R（0~RiseSeconds）：高度 rest→floatHeight、半径 rest→floatRadius（EaseInOut），
        ///     glow 0→Ceiling 渐亮；放大 1→FloatScaleMultiplier、转速 0→FloatSpinDegPerSecond；
        ///     transient 时 Alpha 0→1 渐入，复用槽位恒 1；
        ///   - 阶段 H（Rise~Rise+hold）：停在 floatHeight/floatRadius，glow 脉冲 [GlowPulseFloor, Ceiling]，Alpha 1；
        ///     放大保持 FloatScaleMultiplier、转速保持 FloatSpinDegPerSecond；
        ///   - 阶段 B（Rise+hold ~ +ReturnSeconds）：高度/半径 EaseInOut 回落到 rest，放大→1×、转速→0（减速归位）、
        ///     glow →0 渐隐；transient 时 Alpha →0 渐隐（随后销毁），复用槽位 Alpha 恒 1；
        ///   - elapsed &gt;= 总时长：Done=true（姿态为回落终态，宿主不再应用）。
        /// 防御性钳制：负时间按 0、负 hold 按 0、NaN/Inf 高度/半径收敛到安全默认。
        /// </summary>
        public static SpiritRingFloatPose Evaluate(float elapsed, float floatHeight, float floatRadius,
            float restHeight, float restRadius, float holdSeconds, bool transient)
        {
            float t = elapsed < 0f ? 0f : elapsed;
            float fh = SanitizeLength(floatHeight, DefaultFloatHeightMeters);
            float fr = SanitizeLength(floatRadius, DefaultFloatRadiusMeters);
            float rh = SanitizeLength(restHeight, 0f);
            float rr = SanitizeLength(restRadius, fr);
            float hold = holdSeconds < 0f ? 0f : holdSeconds;
            float rise = RiseSeconds;
            float ret = ReturnSeconds;
            float total = rise + hold + ret;

            if (t >= total)
            {
                // 回落终态：回到 rest，glow 熄灭，放大 1×、转速 0；transient 全透明、复用槽位回 MaxAlpha
                return new SpiritRingFloatPose(rh, rr, 0f, transient ? 0f : MaxAlpha, 1f, 0f, true);
            }

            float alpha;
            float glow;
            float height;
            float radius;
            float scale;
            float spin;

            if (t < rise)
            {
                float k = EaseInOut(Clamp01(t / rise));
                height = Lerp(rh, fh, k);
                radius = Lerp(rr, fr, k);
                glow = k * GlowPulseCeiling;
                alpha = transient ? k * MaxAlpha : MaxAlpha;
                scale = Lerp(1f, FloatScaleMultiplier, k);
                spin = FloatSpinDegPerSecond * k;
            }
            else if (t < rise + hold)
            {
                height = fh;
                radius = fr;
                // Cos 起点=1：与升空末帧 glow=Ceiling 连续衔接，随后向下振荡再回升（无跳变）
                float pulse01 = 0.5f + 0.5f * (float)Math.Cos((t - rise) * GlowPulseRadPerSecond);
                glow = GlowPulseFloor + (GlowPulseCeiling - GlowPulseFloor) * pulse01;
                alpha = MaxAlpha;
                scale = FloatScaleMultiplier;
                spin = FloatSpinDegPerSecond;
            }
            else
            {
                float k = EaseInOut(Clamp01((t - rise - hold) / ret));
                float fall = 1f - k;
                height = Lerp(fh, rh, k);
                radius = Lerp(fr, rr, k);
                glow = fall * GlowPulseCeiling;
                alpha = transient ? fall * MaxAlpha : MaxAlpha;
                scale = Lerp(FloatScaleMultiplier, 1f, k);
                spin = FloatSpinDegPerSecond * fall;
            }

            return new SpiritRingFloatPose(height, radius, glow, alpha, scale, spin, false);
        }

        /// <summary>
        /// 工单 09（G2）：C 环槽位紧凑重排的确定性姿态输出——保持 C 浮起的 glow 语义（驻留脉冲/回落渐隐），
        /// 仅把升空段起点从 rest 换成 start（当前世界位），实现「从当前位平滑过渡到新目标」而不切 Settle 恒亮。
        ///   - 阶段 R（0~RiseSeconds）：start→target（EaseInOut），glow 0→Ceiling 渐亮；
        ///   - 阶段 H（Rise~Rise+hold）：停在 target，glow 脉冲 [Floor, Ceiling]（与 Evaluate 驻留段同语义）；
        ///   - 阶段 B（Rise+hold ~ +ReturnSeconds）：target→rest EaseInOut 回落，glow →0 渐隐；
        ///   - elapsed &gt;= 总时长：Done=true。
        /// 放大/快转与 <see cref="Evaluate"/> 同一口径（三函数同源）。
        /// 防御性钳制：负时间按 0、负 hold 按 0、NaN/Inf 收敛到安全默认。
        /// </summary>
        public static SpiritRingFloatPose EvaluateRetarget(float elapsed, float startHeight, float startRadius,
            float targetHeight, float targetRadius, float restHeight, float restRadius, float holdSeconds)
        {
            float t = elapsed < 0f ? 0f : elapsed;
            float sh = SanitizeLength(startHeight, DefaultFloatHeightMeters);
            float sr = SanitizeLength(startRadius, DefaultFloatRadiusMeters);
            float th = SanitizeLength(targetHeight, sh);
            float tr = SanitizeLength(targetRadius, sr);
            float rh = SanitizeLength(restHeight, 0f);
            float rr = SanitizeLength(restRadius, tr);
            float hold = holdSeconds < 0f ? 0f : holdSeconds;
            float rise = RiseSeconds;
            float ret = ReturnSeconds;
            float total = rise + hold + ret;

            if (t >= total)
            {
                return new SpiritRingFloatPose(rh, rr, 0f, MaxAlpha, 1f, 0f, true);
            }

            if (t < rise)
            {
                float k = EaseInOut(Clamp01(t / rise));
                float h = Lerp(sh, th, k);
                float r = Lerp(sr, tr, k);
                return new SpiritRingFloatPose(h, r, k * GlowPulseCeiling, MaxAlpha,
                    Lerp(1f, FloatScaleMultiplier, k), FloatSpinDegPerSecond * k, false);
            }
            if (t < rise + hold)
            {
                float pulse01 = 0.5f + 0.5f * (float)Math.Cos((t - rise) * GlowPulseRadPerSecond);
                float glow = GlowPulseFloor + (GlowPulseCeiling - GlowPulseFloor) * pulse01;
                return new SpiritRingFloatPose(th, tr, glow, MaxAlpha,
                    FloatScaleMultiplier, FloatSpinDegPerSecond, false);
            }
            float rk = EaseInOut(Clamp01((t - rise - hold) / ret));
            float fall = 1f - rk;
            float fh2 = Lerp(th, rh, rk);
            float fr2 = Lerp(tr, rr, rk);
            return new SpiritRingFloatPose(fh2, fr2, fall * GlowPulseCeiling, MaxAlpha,
                Lerp(FloatScaleMultiplier, 1f, rk), FloatSpinDegPerSecond * fall, false);
        }

        private static float SanitizeLength(float v, float fallback)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return fallback;
            if (v < 0f) return 0f;
            return v;
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        private static float Lerp(float a, float b, float t)
        {
            return a + (b - a) * t;
        }

        // 2026-12-22 尘拍板：上浮/回落改缓入缓出（SmoothStep：t²(3-2t)，两端速度为 0），
        // 取代旧的「上浮 EaseOutCubic + 回落线性 Lerp」（观感突兀）
        private static float EaseInOut(float t)
        {
            float u = Clamp01(t);
            return u * u * (3f - 2f * u);
        }
    }
}
