using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    /// <summary>
    /// 护盾条内鎏金流光的驱动组件（v3 三层视差斜掠流光；v3.1 起单层掠光匀速）。
    ///
    /// 极薄宿主层：相位推进 / 相位规范化 / 呼吸 / 闪光衰减全部下沉 <see cref="ShieldSheenRules"/>，
    /// 本类只负责「取时间 + 逐层写 uvRect 与 color」。
    ///
    /// - **三层**：halo（宽而暗的底晕）/ mid（中间金带）/ core（窄而亮的斜向白热高光），
    ///   各带自己的周期与相位偏移 → 三层以不同速度交错扫过（每层自身匀速），不再是一整块平移；
    /// - **滚动方式（v3.1 起匀速）**：<c>uvRect.x = WrapPhase(phase + 相位偏移)</c>，贴图沿 U 是无缝周期斜光带、uvRect 宽取 1
    ///   → 相位单向连绵推进、速度恒定无起伏（尘拍板去掉正弦速度起伏），跨 0.999→0 回绕无跳变；
    /// - **明暗**：alpha = 基准 alpha × BreatheScale(·) × (1 + 获盾闪光衰减 × boost)；
    /// - **时间源用 Time.unscaledDeltaTime**：游戏暂停 / 慢动作（Time.timeScale≈0）时血条仍画在屏幕上，
    ///   流光若跟着 timeScale 停住会像卡死；这是本层刻意与游戏时间解耦的一点，不影响任何 gameplay；
    /// - **方向**：Rebuild 时按「血条局部 +X 在屏幕竖轴上的投影」算一次并 Bind 进来
    ///   （符号换算见 ShieldSheenRules.UvScrollSign：uvRect.x 递增 = 图案朝局部 -X 移动）；
    /// - **显隐**：挂 holder 本体，盾归零 → holder SetActive(false) → 本组件 Update 自然停止，无需另判显隐；
    ///   仍保留逐层 image == null 早退（层被销毁/重建期间的防御，避免空引用刷日志）；
    /// - **每帧零分配**：三层参数存三个 struct 字段，不 new 数组、不用 LINQ、不闭包捕获。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ShieldSheenFlow : MonoBehaviour
    {
        /// <summary>层槽位：halo（宽暗底晕），Bind 的第一个实参。</summary>
        public const int SlotHalo = 0;

        /// <summary>层槽位：mid（中间金带）。</summary>
        public const int SlotMid = 1;

        /// <summary>层槽位：core（亮核条纹带）。</summary>
        public const int SlotCore = 2;

        /// <summary>呼吸缩放下限（小于 1 = 会轻微变淡）——端内验收微调项。</summary>
        private const float BreatheMinScale = 0.82f;

        /// <summary>呼吸缩放上限：取 1 表示只向下呼吸、绝不把 alpha 顶过基准值——端内验收微调项。</summary>
        private const float BreatheMaxScale = 1f;

        /// <summary>获盾闪光持续时间（秒）：短促一瞬，看得出「刚获得护盾」而不拖成常亮——端内验收微调项。</summary>
        private const float BurstDuration = 0.6f;

        /// <summary>获盾闪光的 alpha 提升幅度：0.9 = 峰值约 1.9 倍基准 alpha——端内验收微调项。</summary>
        private const float BurstBoost = 0.9f;

        /// <summary>alpha 写回量化步数：1/250 一档，肉眼连续，又不会逐帧标脏重建 HUD 画布。</summary>
        private const float AlphaQuantSteps = 250f;

        /// <summary>单层参数（struct：三层各一份字段，避免每帧数组分配）。</summary>
        private struct Layer
        {
            public RawImage Image;
            public float Period;
            public float PhaseOffset;
            public float Phase;
            public Color BaseColor;   // 建层时从 RawImage.color 读回（已过 DdUiKit.K 线性化），基准 alpha 在 a 里
            public float LastAlpha;   // 上一次写回的量化 alpha（相同值不重复写，省画布重建）
        }

        private Layer halo;
        private Layer mid;
        private Layer core;
        private float scrollSign = -1f;
        private float burstElapsed;
        private bool burstActive;

        /// <summary>
        /// 绑定一层（Rebuild 建层时对三层各调一次；重复绑定幂等，相位归零便于重绑后从头扫过）。
        /// 基准色从 <paramref name="target"/>.color 读回：建层时工厂已做过 K() 线性化，本类不再算一遍
        /// （金色仍是 NativePalette.Gold 单源，不会分叉出第二套口径）。
        /// period ≤ 0 时 AdvancePhase 会安全地不推进（流光静止而非 NaN）——不在此处另做钳制，避免两处默认值。
        /// </summary>
        public void Bind(int slot, RawImage target, float cycleSeconds, float phaseOffset, float uvScrollSign)
        {
            scrollSign = uvScrollSign;

            Layer layer;
            layer.Image = target;
            layer.Period = cycleSeconds;
            layer.PhaseOffset = phaseOffset;
            layer.Phase = 0f;
            layer.BaseColor = target != null ? target.color : Color.white;
            layer.LastAlpha = layer.BaseColor.a;

            if (slot == SlotHalo) halo = layer;
            else if (slot == SlotMid) mid = layer;
            else if (slot == SlotCore) core = layer;
        }

        /// <summary>
        /// 获盾闪光：重置计时器（护盾值上升时由 ShieldBarOverlay.Tick 调用）。
        /// 只重置时间、不改任何持久状态——连续获盾就是持续把闪光拉回峰值，符合「一有盾就亮一下」的观感。
        /// </summary>
        public void Burst()
        {
            burstElapsed = 0f;
            burstActive = true;
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (burstActive)
            {
                burstElapsed += dt;
                if (burstElapsed >= BurstDuration) burstActive = false;
            }

            float burst = burstActive
                ? ShieldSheenRules.BurstDecay(burstElapsed, BurstDuration) * BurstBoost
                : 0f;

            Step(ref halo, dt, burst);
            Step(ref mid, dt, burst);
            Step(ref core, dt, burst);
        }

        /// <summary>
        /// 单层推进一帧：相位推进 → 相位规范化（叠本层偏移）写 uvRect → 呼吸 / 闪光调 alpha。全字段运算，零分配。
        /// 三层共用本方法（同样的算式、不同的周期/偏移/基准色），不做三份实现。
        /// </summary>
        private void Step(ref Layer layer, float dt, float burst)
        {
            if (layer.Image == null) return;

            layer.Phase = ShieldSheenRules.AdvancePhase(layer.Phase, dt * scrollSign, layer.Period);
            // v3.1 起改匀速（尘拍板）：相位仍是单向连绵推进，但不再叠加正弦速度起伏，
            // 光带以恒定速度掠光；wrap 与推进共用 Core 的同一口径（单源）
            float shown = ShieldSheenRules.WrapPhase(layer.Phase + layer.PhaseOffset);
            layer.Image.uvRect = new Rect(shown, 0f, 1f, 1f);

            float breathe = ShieldSheenRules.BreatheScale(
                layer.Phase + layer.PhaseOffset, BreatheMinScale, BreatheMaxScale);
            float alpha = Mathf.Clamp01(layer.BaseColor.a * breathe * (1f + burst));
            // Graphic.color 每次变更都会标脏重建画布：量化到 1/250 一档再比，逐帧浮点抖动不再白重建
            alpha = Mathf.Round(alpha * AlphaQuantSteps) / AlphaQuantSteps;

            if (alpha != layer.LastAlpha)
            {
                layer.LastAlpha = alpha;
                Color color = layer.BaseColor;
                color.a = alpha;
                layer.Image.color = color;
            }
        }
    }
}
