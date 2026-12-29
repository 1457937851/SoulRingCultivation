using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 脚下平台（空中漫步）**消失后的坠落缓冲** —— 纯规则单源（零 Unity 依赖，可离线单测）。
    //
    // 需求（truebody-words-fallcushion 任务 B，尘拍板）：
    //   只有「技能关闭 / 到期 / 断魂 / 换魂等平台消失」时给施法者一段落地前的坠落缓冲（落地零摔伤）；
    //   玩家自己跳出板边 / 走出板 / 蹲键下降离板 → 板仍在（未销毁）⇒ 不挂缓冲 ⇒ 原版摔伤照常。
    //
    // 原版摔伤（反编译 Character.cs:2770-2830 UpdateGroundContact）：
    //   num = max(0, m_maxAirAltitude − 落地 y)；num > 4 ⇒ damage = clamp01((num − 4) / 16) * 100。
    //   m_maxAirAltitude 在空中每帧 Mathf.Max(m_maxAirAltitude, y)（Character.cs:1392-1396）。
    //   ⇒ 缓冲的唯一手段 = 人在空中时每帧把 m_maxAirAltitude 钉到当前 y（宿主走
    //   CharacterAirAltitude.PinToCurrentHeight，禁自反射）；落地时 num ≈ 0 ⇒ 零摔伤。
    //
    // 三态状态机（宿主 FootPlatformRuntime 每帧驱动）：
    //   Idle   ── 板「消失」时 Arm() ──▶ Armed（等离地）
    //   Armed  ── 玩家离地（!IsOnGround）且未落水/未死/未附着/未传送 ──▶ Active（每帧 pin）
    //   Armed  ── 一直站在地面不动，超 ArmedTimeoutSeconds ──▶ Idle（不永久挂着一个「等离地」态）
    //   Active ── 落地（IsOnGround）或入液体/游泳（InLiquid/IsSwimming）──▶ Idle（**落地一次必须解除**，
    //             否则以后正常跳崖也免伤）
    //   任意态 ── 死亡 / 附着 / 传送中 ──▶ Idle（退世界由宿主 ClearAll 清字典，不挂缓冲）
    //
    // 为什么要「等离地」（Armed）：板销毁那一瞬玩家可能仍被原版接触判定判成站着
    //   （Character.IsOnGround() = m_lastGroundTouch < 0.2 ? true : m_body.IsSleeping()，落地计时在
    //   FixedUpdate 每物理 tick 才 +0.02 ⇒ 板消失后约 0.2s 内仍返回 true，而这段时间人已经在往下掉）。
    //   Armed 就是给这段「地面判定滞后」留窗口：一旦 IsOnGround 转假就进 Active 开始钉。
    // ============================================================================================

    /// <summary>空平台消失后坠落缓冲的三态。</summary>
    public enum FallCushionPhase
    {
        /// <summary>无缓冲（常态）。</summary>
        Idle = 0,
        /// <summary>已挂缓冲、等玩家离地（原版地面判定滞后窗口）。</summary>
        Armed = 1,
        /// <summary>人在空中：每帧把摔伤基准钉到当前高度。</summary>
        Active = 2,
    }

    /// <summary>坠落缓冲状态（宿主按 ownerId 存的字典值；纯数据可离线构造）。</summary>
    public struct FallCushionState
    {
        public FallCushionPhase Phase;
        public float ArmedElapsedSeconds;
    }

    /// <summary>脚下平台消失后坠落缓冲的纯规则（状态迁移 + pin 判据；宿主只调本类，不另写判断）。</summary>
    public static class FallCushionRules
    {
        /// <summary>
        /// Armed 态的最长等待（秒）：超过仍没离地 ⇒ 判「本来就在实地上」⇒ 回 Idle。
        /// <para>取 0.5：覆盖原版 IsOnGround 的 0.2s 滞后（m_lastGroundTouch &lt; 0.2）再留 0.3 余量；
        /// 又短到「站在实地上关板 → 之后走跳崖」不会把缓冲带到下一次正常坠落（否则等于永久免摔伤）。</para>
        /// </summary>
        public const float ArmedTimeoutSeconds = 0.5f;

        /// <summary>挂上缓冲（板消失时调）：进入 Armed，等离地。</summary>
        public static FallCushionState Arm()
        {
            return new FallCushionState { Phase = FallCushionPhase.Armed, ArmedElapsedSeconds = 0f };
        }

        /// <summary>常态（无缓冲）。</summary>
        public static FallCushionState Idle()
        {
            return default(FallCushionState);
        }

        /// <summary>是否在缓冲中（Armed 或 Active）——false ⇒ 宿主可把该 owner 从字典里摘掉。
        /// 未知枚举值（脏数据）一律按未在缓冲处理（宁可不给缓冲，也不错给免伤）。</summary>
        public static bool IsEngaged(FallCushionPhase phase)
        {
            return phase == FallCushionPhase.Armed || phase == FallCushionPhase.Active;
        }

        /// <summary>本帧是否该钉 m_maxAirAltitude：**只在 Active（已离地且仍在空中）**。站在地面/水里/Armed 都不钉。</summary>
        public static bool ShouldPin(FallCushionPhase phase)
        {
            return phase == FallCushionPhase.Active;
        }

        /// <summary>
        /// 每帧状态迁移（唯一状态机；宿主对照真实原版判据：
        /// <c>IsDead / IsAttached / IsTeleporting / IsOnGround / InLiquid / IsSwimming</c> 照实传）。
        /// <para><paramref name="deltaSeconds"/> 只用于累加 Armed 等待；NaN/负值按 0 处理。</para>
        /// </summary>
        public static FallCushionState Step(FallCushionState state, float deltaSeconds,
            bool dead, bool attached, bool teleporting, bool onGround, bool inLiquid, bool swimming)
        {
            if (!IsEngaged(state.Phase)) return Idle();
            // 死亡 / 附着（坐船、被抓）/ 传送中：不用缓冲，立即解除
            if (dead || attached || teleporting) return Idle();

            if (state.Phase == FallCushionPhase.Armed)
            {
                // 板消失时人已经在水里（水上模式板消失一般摔不到）⇒ 无需缓冲
                if (inLiquid || swimming) return Idle();
                // 离地 ⇒ 进入 Active（本帧起 pin）
                if (!onGround) return new FallCushionState { Phase = FallCushionPhase.Active, ArmedElapsedSeconds = 0f };
                // 脏计时（NaN/无穷）⇒ 按超时处理（宁可不给缓冲，也不永久挂 Armed）
                if (float.IsNaN(state.ArmedElapsedSeconds) || float.IsInfinity(state.ArmedElapsedSeconds)) return Idle();
                float elapsed = SanitizeDelta(state.ArmedElapsedSeconds) + SanitizeDelta(deltaSeconds);
                // !(elapsed < 上限) 在 NaN 时也为真 ⇒ 同样按超时处理，不永久挂 Armed
                if (!(elapsed < ArmedTimeoutSeconds)) return Idle();
                return new FallCushionState { Phase = FallCushionPhase.Armed, ArmedElapsedSeconds = elapsed };
            }

            // Active：落地 / 入液体 / 游泳 ⇒ 解除（落地一次必须解除，防以后正常跳崖也免伤）
            if (onGround || inLiquid || swimming) return Idle();
            return new FallCushionState { Phase = FallCushionPhase.Active, ArmedElapsedSeconds = 0f };
        }

        private static float SanitizeDelta(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f) return 0f;
            return value;
        }
    }
}
