using System;

namespace DouluoDalu
{
    // 武魂真身「本体外观隐藏账本」增量刷新的可离线单测决策面（需求真源 .scratch/truebody-v1/requirements.md §A2）。
    //
    // 病灶：BeastMorph.HidePlayerVisuals 只在开身那一刻把 Visual 子树里**当前亮着的** Renderer 关掉并登记；
    // 真身期换/拔/收武器时游戏会新建（或重新点亮）Renderer，账本没人刷新 ⇒ 隐形身体旁边浮着一把剑。
    //
    // 本文件只做**纯判定**（零 Unity / BepInEx 依赖）：宿主把 Unity 侧的 Renderer 归成
    // BodyVisualRendererKind + 两个布尔（当前是否亮着 / 是否已在账本）喂进来，拿回处置枚举。
    // 「要不要扫」「扫到的东西要不要追加」「死引用要不要丢」三件事的唯一真源都在这里，宿主只执行。

    /// <summary>
    /// 本体 Visual 子树里会出现哪些 Renderer（宿主把 UnityEngine.Renderer 子类归一到这里）。
    /// 保守口径：认不出的类型一律 <see cref="Unknown"/>，不参与账本。
    /// </summary>
    public enum BodyVisualRendererKind
    {
        /// <summary>认不出的 Renderer 子类（保守剔除，绝不盲追）。</summary>
        Unknown = 0,

        /// <summary>SkinnedMeshRenderer：身体/防具本体（绝大多数外观）。</summary>
        SkinnedMesh = 1,

        /// <summary>MeshRenderer：武器/盾/披风/头盔等挂件的静态网格——「浮空武器」的元凶。</summary>
        Mesh = 2,

        /// <summary>ParticleSystemRenderer：粒子特效（开身光环、附体染色等）。</summary>
        Particle = 3,

        /// <summary>LineRenderer：线段（射线/连线类表现）。</summary>
        Line = 4,

        /// <summary>TrailRenderer：拖尾（武器挥砍拖尾）。</summary>
        Trail = 5,

        /// <summary>SpriteRenderer：2D 精灵（血条图标类，正常不在 Visual 子树）。</summary>
        Sprite = 6
    }

    /// <summary>一次增量扫描里对单个候选 Renderer 的处置。</summary>
    public enum VisualLedgerAction
    {
        /// <summary>新出现的展示层 Renderer：当场关掉并追加进账本。</summary>
        Append = 0,

        /// <summary>已在账本里但被外部重新点亮：再关一次，**不重复登记**（防账本膨胀）。</summary>
        Reapply = 1,

        /// <summary>当前关着：不动（账本语义 = 只记「我们关掉的、关之前是亮的」）。</summary>
        SkipNotEnabled = 2,

        /// <summary>特效类 Renderer：不进本体账本（理由见 <see cref="TrueBodyVisualLedgerRules.IsPresentationKind"/>）。</summary>
        SkipNotPresentation = 3
    }

    /// <summary>
    /// A2 账本决策唯一真源。三条口径：
    /// 1) 只追加**展示层**（SkinnedMesh/Mesh）：粒子/线段/拖尾是**瞬时**特效，退出时若被我们强行点亮，
    ///    就会出现需求 §A2 明令禁止的「误开本来关着的 Renderer」（特效早已自己收尾，被我们复活成定格）。
    ///    而「浮空武器」这类缺陷只可能由 Mesh/SkinnedMesh 造成，功能性上不缺。
    /// 2) 只记「我们关掉的、关之前是亮的」：当前关着的绝不入账，退出时 Resume 才不会越权点亮。
    /// 3) 已在账本且又被点亮 ⇒ 再关一次但不重复登记；Unity 已销毁的引用一律丢弃（300s 真身期反复换武器
    ///    会累积死引用，字典/列表只能被清理，不能被撑大）。
    /// </summary>
    public static class TrueBodyVisualLedgerRules
    {
        /// <summary>
        /// 增量扫描间隔（秒）。真身期每帧都全量扫 Visual 子树是没必要的开销：
        /// 玩家 Visual 子树约 30~80 个 Transform，GetComponentsInChildren 每次走一遍层级 + 分配一个数组；
        /// 0.1s（10Hz）相对 60fps 的每帧扫描省 6 倍，而漏隐窗口最多 6 帧——武器换装本身带出鞘动画，
        /// 6 帧的残留肉眼不可察，换来的是每帧零成本的原版热路径。
        /// </summary>
        public const float ScanIntervalSeconds = 0.1f;

        /// <summary>该类 Renderer 参与「本体外观隐藏」账本吗（见类注释口径 1）。</summary>
        public static bool IsPresentationKind(BodyVisualRendererKind kind)
        {
            return kind == BodyVisualRendererKind.SkinnedMesh || kind == BodyVisualRendererKind.Mesh;
        }

        /// <summary>
        /// 单个候选的处置。判定序：先剔非展示层（特效类一律不碰），再按「是否已登记 / 是否亮着」二分。
        /// </summary>
        public static VisualLedgerAction Decide(BodyVisualRendererKind kind, bool rendererEnabled, bool alreadyTracked)
        {
            if (!IsPresentationKind(kind)) return VisualLedgerAction.SkipNotPresentation;
            if (!rendererEnabled) return VisualLedgerAction.SkipNotEnabled;
            return alreadyTracked ? VisualLedgerAction.Reapply : VisualLedgerAction.Append;
        }

        /// <summary>
        /// 是否该执行一次增量扫描（宿主在 TickTrueBody 里调用）。
        /// 时间回拨 / NaN（换世界、Time.time 重置）一律视为「该扫」，宁可多扫一次也不漏。
        /// </summary>
        public static bool ShouldScan(float now, float lastScanAt, float intervalSeconds)
        {
            if (float.IsNaN(now) || float.IsNaN(lastScanAt)) return true;
            if (intervalSeconds <= 0f) return true;
            if (lastScanAt <= 0f) return true;
            if (now < lastScanAt) return true;
            return now - lastScanAt >= intervalSeconds;
        }

        /// <summary>
        /// 账本条目是否保留：Unity 侧已被销毁的引用（武器收起后被销毁的 MeshRenderer）必须丢弃，
        /// 否则 300s 真身期反复换装会把列表撑大、且退出时多走一堆空判。
        /// </summary>
        public static bool KeepEntry(bool rendererAlive)
        {
            return rendererAlive;
        }
    }
}
