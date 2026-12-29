using System;
using UnityEngine;

namespace DouluoDalu
{
    public static class SkillChoreography
    {
        /// <summary>
        /// 27c A3 → 27g：forge 试放期间抑制本地玩家本体一切状态变化（预览克隆已另播 cast，真玩家零接触）。
        /// 口径：编排层（PlayTriggers 的 trig1/延迟 trig2/格挡 + dash 位移、SoulSkillFx.PlayCast 兑底、
        /// SpawnPresentationVfx 特效、引导循环动画 PlayLoopAnim）与投送层 DashSweep/traversal 本体位移、引导 lock_move
        /// 锁移动、traversal 本体无敌，以及 27g 收口的平砍抑制窗/动画变速/免死封账/格挡反击账/减伤/护盾/增益挂账，
        /// 抑制态下均抑制；音效按 26a 保留；自我治疗保留；对靶伤害/击飞/治疗保留（26a 真伤害打靶怪）。
        /// 仅抑制本地玩家（远程玩家格挡反击/武器编排不受误伤）；OnTrial 里 try/finally 置位。
        /// </summary>
        public static bool SuppressCasterAnim;

        /// <summary>27b A3 试放抑制单源判定：抑制态为真且目标为本地玩家（远程玩家编排不受误伤）。Core 侧 SuppressAnimFor 零 Unity 类型，本助手承接 Player.m_localPlayer 比对。</summary>
        public static bool SuppressFor(Player player)
        {
            return ForgePreviewRules.SuppressAnimFor(SuppressCasterAnim, player == Player.m_localPlayer);
        }

        private static bool HasTrigger(Animator a, string n)
        {
            if (a == null || string.IsNullOrEmpty(n)) return false;
            var ps = a.parameters;
            for (int i = 0; i < ps.Length; i++)
                if (ps[i].type == AnimatorControllerParameterType.Trigger && ps[i].name == n) return true;
            return false;
        }

        /// <summary>Animator 里是否存在同名状态（`Animator.Play` 只认状态名，不存在的才回退 SetTrigger）。</summary>
        private static bool HasState(Animator a, string n)
        {
            if (a == null || string.IsNullOrEmpty(n)) return false;
            return a.HasState(0, Animator.StringToHash(n));
        }

        /// <summary>
        /// M8-08：启动 hold/seg 片段调度。返回是否真的接管了首段动作
        /// （返回 false ⇒ 调用方回退原有 SetTrigger 路径，基线行为零变化）。
        /// </summary>
        private static bool StartClip(Player player, Animator anim, DdAnimClipPlan clip, bool suppressAnim)
        {
            if (anim == null || !clip.IsValid || suppressAnim) return false;
            if (!HasState(anim, clip.StateName)) return false;
            try
            {
                var go = new GameObject("dd_anim_clip");
                var runner = go.AddComponent<DdAnimClipRunner>();
                runner.Init(anim, clip, player);
                return true;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Choreo] clip runner spawn failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// M8-10（08 记债）：引导循环段按 <see cref="DdAnimClipPlan"/> 调度（hold: / seg:）——
        /// 引导期只启一次循环片段，不再每 ≥0.35s SetTrigger 抢动作，避开与片段调度互相踩踏。
        /// 返回 false ⇒ 无片段语义 / 状态名不存在 / 试放抑制态，调用方回退旧 SetTrigger 路径（基线零变化）。
        /// </summary>
        public static bool TryStartChannelLoopClip(Player player, DdAnimClipPlan clip)
        {
            if (player == null || !clip.IsValid) return false;
            bool suppressAnim = SuppressFor(player);
            Animator anim = null;
            try { anim = player.GetComponentInChildren<Animator>(); }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Choreo] loop clip animator lookup failed: " + e.Message);
                return false;
            }
            return StartClip(player, anim, clip, suppressAnim);
        }

        // 直接播放指定动作（技能定制用）：trig1 立即、trig2 延迟；dashForward 前冲；blockSeconds 格挡姿态
        public static void PlayTriggers(Player player, string trig1, string trig2, float delay, float dashForward, float blockSeconds)
        {
            PlayTriggers(player, trig1, trig2, delay, dashForward, 0f, blockSeconds, DdAnimClipPlan.None);
        }

        /// <summary>
        /// M8-08 DSL 消费入口：一次吃掉 anim_spec 的 `dash:`/`back:`/`block:` 与 `hold:`/`seg:` 片段语义。
        /// 缺省（back=0、clip 无效）与旧 6 参重载逐字段等价 ⇒ 基线 505 行表现零变化。
        /// <paramref name="clipSeconds"/> 是片段调度时长（引导技传真实 duration，其它传 0 走缺省）。
        /// </summary>
        public static void PlayTriggers(Player player, DdActionSpec spec, float clipSeconds)
        {
            if (spec == null || spec.ExplicitNone) return;
            PlayTriggers(player, spec.Trigger1, spec.Trigger2, spec.Delay, spec.Dash, spec.Back, spec.BlockSeconds,
                SkillActionParser.ResolveClipPlan(spec, clipSeconds));
        }

        public static void PlayTriggers(
            Player player, string trig1, string trig2, float delay,
            float dashForward, float back, float blockSeconds, DdAnimClipPlan clip)
        {
            if (player == null) return;
            // 27b A3：仅抑制本地玩家试放（远程玩家格挡反击/武器编排不受误伤）；单源判定在 SkillChoreography.SuppressFor
            bool suppressAnim = SuppressFor(player);
            Animator anim = null;
            try { anim = player.GetComponentInChildren<Animator>(); } catch { }
            bool clipStarted = StartClip(player, anim, clip, suppressAnim);
            if (!clipStarted && anim != null && !string.IsNullOrEmpty(trig1) && HasTrigger(anim, trig1))
            {
                if (!suppressAnim) { try { anim.SetTrigger(trig1); } catch { } }
            }
            // 27c：编排层 dash 位移在抑制态下也抑制（投送层 DashSweep 本体位移同样抑制、对靶扫掠伤害保留）
            if (dashForward > 0f && !suppressAnim) { try { Move(player, dashForward, 0f); } catch { } }
            // M8-08：`back:` 消费端（此前解析进 DdActionSpec.Back 却在所有调用点恒传 0）；与 dash 同口径受试放抑制
            if (back > 0f && !suppressAnim)
            {
                try { Move(player, 0f, back); }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Choreo] back move failed: " + e.Message);
                }
            }
            bool needRunner = (anim != null && !string.IsNullOrEmpty(trig2)) || blockSeconds > 0f;
            if (!needRunner) return;
            try
            {
                var go = new GameObject("dd_choreo_custom");
                var runner = go.AddComponent<DdChoreoRunner>();
                runner.Anim = anim;
                runner.Trigger2 = trig2;
                runner.Vfx2 = null;
                runner.SuppressAnim = suppressAnim;
                runner.FireAt = Time.time + Mathf.Max(0.01f, delay);
                runner.BlockPulse = blockSeconds > 0f;
                runner.BlockUntil = Time.time + Mathf.Max(0.1f, blockSeconds);
                runner.Player = player;
                UnityEngine.Object.Destroy(go, Mathf.Max(1.5f, blockSeconds + delay + 1f));
            }
            catch { }
        }
        public static void Play(Player player, SoulState soul, LearnedSkill skill, string effectText)
        {
            if (player == null || skill == null) return;
            var resolved = SkillSystem.Resolve(skill);

            // M2 表现表唯一真源：按 skill_id 直查 skill_presentation.csv 的 anim_spec。
            // 工单 12 已删除旧「技能名关键词猜词链」（For / 旧 skill_actions.csv 统一拆除），
            // 表现表没有 anim_spec 时直接走 SoulSkillFx 默认施法动作兜底。
            string presSkillId = PresentationSkillId(skill);
            string overlayText = soul != null ? soul.PresOverlayText : "";
            // M8-03：演出覆盖层优先（单一真源 SoulSkillFx.ResolvePresentation），缺省回落基线（SkillDefV3 / CSV 同源）
            SkillPresentationRowV2 effRow = SoulSkillFx.ResolvePresentation(presSkillId, overlayText);

            // S2 取值链单源（覆盖层 -> def -> 表现行），与 SkillPrimitiveRunner.PlayPresentation 同一份判据
            PresentationOverlayEntry oe = soul != null && presSkillId.Length > 0 ? soul.GetPresOverlayEntry(presSkillId) : null;
            string animSpec = SkillPresentationResolveRules.ResolveAnimSpec(
                oe != null && oe.HasAnim,
                oe != null ? oe.AnimSpec : "",
                resolved != null ? resolved.AnimSpec : "",
                effRow != null ? effRow.AnimSpec : "");
            if (animSpec.Length > 0)
            {
                DdActionSpec presSpec = SkillActionParser.Parse(animSpec);
                if (presSpec.HasAny)
                {
                    if (!presSpec.ExplicitNone)
                    {
                        // M8-08 DSL 消费：dash/back/block + hold/seg 一次吃掉（缺省与旧行为逐字段等价）
                        PlayTriggers(player, presSpec, 0f);
                    }
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogInfo("[Choreo] " + resolved.Name + " -> presentation/" + presSpec.Raw);
                    }
                    return;
                }
            }

            try { SoulSkillFx.PlayCast(player, SoulSkillFx.Of(soul.SoulId), skill.Slot, resolved.EffectId); } catch { }
        }

        // 表现表查询用 skill_id：只归一化存档 id，**不再按「武魂+类型+槽位」重建基 id**（S2 拆旁路）。
        // 重建分支的职责已单源到 SkillIdFormat.PresentationKeyCandidates（由 SkillPresentationRuntime.TryGet
        // 按候选键查表）：重建会把 W04_A09a/b/c/d 这类同名变体全压成同一个键，表现"看着对、偶发串"。
        private static string PresentationSkillId(LearnedSkill skill)
        {
            if (skill == null) return "";
            return SkillIdFormat.Normalize(skill.SkillId);
        }

        private static void Move(Player player, float forward, float back)
        {
            Vector3 origin = player.transform.position;
            float dist = forward - back;
            if (Mathf.Abs(dist) < 0.01f) return;
            Vector3 dest = origin + player.transform.forward * dist;
            var hit = new RaycastHit();
            if (Physics.Raycast(dest + Vector3.up * 4f, Vector3.down, out hit, 20f))
            {
                if (hit.point.y > dest.y - 4f) dest.y = hit.point.y + 0.1f;
            }
            player.transform.position = dest;
        }
    }

    // 延迟第二段动作 / 起手格挡姿态
    public class DdChoreoRunner : MonoBehaviour
    {
        public Animator Anim;
        public string Trigger2;
        public string Vfx2;
        public float FireAt;
        public bool BlockPulse;
        public float BlockUntil;
        public Player Player;
        public bool SuppressAnim; // 26a A3：试放时抑制本地玩家延迟段/格挡动画

        private bool s_done;
        private bool s_blocking;

        void Update()
        {
            if (Time.time >= FireAt && !s_done)
            {
                s_done = true;
                try
                {
                    if (!SuppressAnim && Anim != null && !string.IsNullOrEmpty(Trigger2)) Anim.SetTrigger(Trigger2);
                    if (!string.IsNullOrEmpty(Vfx2) && Player != null)
                        SkillSystem.SpawnVfx(Vfx2, Player.transform.position + Player.transform.up * 1.2f + Player.transform.forward * 1.4f);
                }
                catch { }
            }
            if (BlockPulse && Anim != null && !SuppressAnim)
            {
                try
                {
                    bool should = Time.time < BlockUntil;
                    if (should != s_blocking) { Anim.SetBool("blocking", should); s_blocking = should; }
                }
                catch { }
            }
        }

        void OnDestroy()
        {
            if (Anim != null && !SuppressAnim)
            {
                try { Anim.SetBool("blocking", false); } catch { }
            }
        }
    }

    /// <summary>
    /// M8-08 DSL 片段调度组件：把 `hold:` / `seg:a,b` 落到 Animator 上
    /// （`Animator.Play(name, layer, normalizedTime)` 切入 + 片段循环 / 冻结姿态）。
    /// 与引导技的定时重触发（PlayLoopAnim 定时 SetTrigger）兼容：只在同名状态存在时接管首段动作，
    /// 到点自行复原 Animator 速度，不与引导循环争用同一 trigger。
    /// </summary>
    public sealed class DdAnimClipRunner : MonoBehaviour
    {
        private Animator _anim;
        private const int Layer = 0;
        private string _state;
        private bool _loops;
        private bool _freezes;
        private float _startNorm;
        private float _endNorm;
        private float _until;
        private float _savedSpeed = 1f;
        private bool _speedTouched;

        public void Init(Animator anim, DdAnimClipPlan clip, Player player)
        {
            _anim = anim;
            _state = clip.StateName;
            _loops = clip.Loops;
            _freezes = clip.Freezes;
            _startNorm = clip.StartNorm;
            _endNorm = clip.EndNorm;
            _until = Time.time + Mathf.Max(0.1f, clip.DurationSeconds);
            if (player != null) transform.position = player.transform.position;
            if (_anim == null) return;
            _anim.Play(_state, Layer, _startNorm);
            if (_freezes)
            {
                _savedSpeed = _anim.speed;
                _anim.speed = 0f;
                _speedTouched = true;
            }
        }

        void Update()
        {
            if (Time.time >= _until) { Cleanup(); return; }
            if (_anim == null || !_loops) return;
            AnimatorStateInfo st = _anim.GetCurrentAnimatorStateInfo(Layer);
            float t = st.normalizedTime % 1f;
            if (!st.IsName(_state) || t > _endNorm || t < _startNorm - 0.05f)
            {
                _anim.Play(_state, Layer, _startNorm);
            }
        }

        private void Cleanup()
        {
            RestoreSpeed();
            Destroy(gameObject);
        }

        void OnDestroy()
        {
            RestoreSpeed();
        }

        private void RestoreSpeed()
        {
            if (_anim == null || !_speedTouched) return;
            _anim.speed = _savedSpeed;
            _speedTouched = false;
        }
    }
}
