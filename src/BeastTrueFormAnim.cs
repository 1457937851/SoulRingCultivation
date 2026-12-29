using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // M4 工单 03（武魂真身动画驱动）路线甲原型切片：
    // 驱动克隆体自带的原生 Animator —— 用源玩家的 locomotion 参数/速度/攻击状态实时镜像到克隆体，
    // 消除「怪物站桩滑行」违和。全部符号经 probe 反编译 IL 核实（Character.m_runSpeed 公开、
    // Attack.Start 的 trigger 拼接规则、Player.InAttack 的过渡期 tagHash 语义、s_animatorTagAttack = StringToHash("attack")）。
    //
    // Gate b 铁律：本文件 0 空 catch、0 静默 catch —— 全部用判空/早退代替 try/catch。
    public class DdTrueFormAnimDriver : MonoBehaviour
    {
        // Attach 时由 BeastMorph 注入
        public Player Source;
        public GameObject Prefab;
        public string SoulId;

        // 活跃驱动注册表（OnDestroy 时据此判断「是否还有其它克隆体在驱动同一源玩家」）
        private static readonly List<DdTrueFormAnimDriver> s_active = new List<DdTrueFormAnimDriver>();

        private bool _initialized;
        private bool _driverActive;

        private Animator _anim;
        private Animator _srcAnim;
        private AnimatorCullingMode _srcOrigCulling;
        private bool _srcCullingForced;
        private AnimatorCullingMode _origCulling;
        private bool _origApplyRootMotion;

        private Dictionary<int, AnimatorControllerParameterType> _paramTypes = new Dictionary<int, AnimatorControllerParameterType>();
        private readonly List<int> _floatHashes = new List<int>();
        private readonly List<int> _boolHashes = new List<int>();
        private int[] _validAttackTriggers = new int[0];
        private string[] _validAttackTriggerNames = new string[0];

        private int _forwardHash;
        private int _sidewayHash;
        private int _attackTagHash;
        private bool _wasAttacking;
        private int _nextAttackIdx;

        // ---------- m15 真身演出协调（片 2）：施法显式 trigger + 动画长度测量 ----------
        // 轮换抑制窗不在这里记截止（三审中低-3/中低-4）：唯一真源是 TrueFormCastRuntime.SuppressesRotation
        //   （长度跟随本次锁窗，不再固定 1.5s）——驱动只负责问，不自己算、也不写秒数。
        // _castMeasureFrame / _castPreStateHash：打完 trigger 的那一帧只记「当前状态 hash + 帧号」，
        //   之后每帧由 TrueFormCastMeasureRules 判「读到的状态是不是本次攻击态」（有界重试 ≤10 帧，口径卡 §51），
        //   settle 后读一次动画长度（Q2=B 的「运行时动画长度」口径），读完一次性交给 TrueFormCastRuntime。
        private int _castMeasureFrame = -1;
        private int _castPreStateHash;
        // B7（K8·规格 §2.5）：测量那一帧顺手抄下的当前 clip 命中比例与动画器速度，
        // 与 length 一起由 PublishMeasuredAttackLength 发布（同一测量帧、同一次发布）。
        private float[] _castMeasureHitRatios = Array.Empty<float>();
        private float _castMeasureAnimatorSpeed = 1f;

        // ---------- P2 真身攻击模板：模板招的动画长度回传（拉取式一次性缓冲，取走即清） ----------
        // 为什么驱动侧要再存一份读数：模板招（`BeastAttackRuntime`）也必须知道「这次动画多长」才能把判定
        //   排到中点，而这个正确读数只有本类拿得到（需要 `_anim` + 「trigger 后有界重试到攻击态 settle、
        //   过渡期读 next 状态」这套排程，宿主无法在同样时机读到同一个值）。
        // 为什么是拉取而不是事件/委托：生产点每帧至多一次、消费点每帧一次；拉取避免在 Update 里回调外部代码
        //   （重入风险），空缓冲时消费方一次引用比较就返回 —— 旧施法路径零感知、零行为变化。
        // 为什么匹配键带 trigger 名：施法与模板两套动作共用本测量排程，名字不同即不是同一次动作，
        //   消费方按名字判等 ⇒ 同帧交错也不会互相套用动画长度。
        private string _castTriggerName = "";
        private static Player s_measureSource;
        private static string s_measureTrigger = "";
        private static float s_measureLength;
        private static float s_measureAnimatorSpeed = 1f;
        private static float[] s_measureHitRatios = Array.Empty<float>();
        private static int s_measureFrame = -1;

        // ---------- T3a R1-1：远端施法者的轮换抑制窗 ----------
        // 为何需要单独一份：本地施法者的抑制窗在 TrueFormCastRuntime（按 s_caster 引用判等），
        // 远端施法者永远不可能是 s_caster ⇒ 那套窗口对远端恒 false ⇒ 远端克隆体会同时吃
        // 「轮换 trigger」与「显式施法 trigger」两个 SetTrigger，表现抽搐/重置。
        // 为何落在**实例字段**而不是静态 per-playerId 表：实例随克隆体销毁自然消失，
        // 没有「忘了清表」这条泄露面（需求 R1-1 要的「销毁时清理」在这里是结构保证，不是又一处清理代码）。
        private float _externalRotationSuppressUntil;
        // R2-5：本次远端施法的**起算时刻**。实测长度回来后窗截止要从这里起算
        //（与本地 TrueFormCastRuntime 的「锁截止 = 施法时刻 + 长度」同一口径，不白送读长度那一两帧）。
        private float _externalCastStartedAt;

        // flying 专用通道（M8 飞行动画片）：三个参数的 hash + 「克隆体真有该参数且类型对」标志。
        // 不走镜像集合（源玩家控制器无 flying，镜像恒失效），只由 Update 直写；无参数时整段跳过。
        private int _flyingHash;
        private int _takeoffHash;
        private int _landHash;
        private bool _hasFlying;
        private bool _hasTakeoff;
        private bool _hasLand;
        private bool _wasFlying;
        // A01（联机飞行镜像）：远端源的飞行态由 CoopSyncManager 从 dd_vis_fly 镜像喂入（SetRemoteFlying）。
        // 为什么不直读 Source.m_flying：TrueBodyFlight 的 Harmony 前缀只对本地玩家生效，客机上的远端
        // Player.m_flying 恒 false。本地源不使用这两个字段（判定收口在 BeastAnimRules.ResolveFlying）。
        private bool _remoteFlying;
        private bool _hasRemoteFlying;

        private float _computedGain = 1f;
        private float _appliedGain = 1f;

        // 只读诊断属性（dd_trueanim 探针用）
        public bool DriverActive { get { return _driverActive; } }
        public float ComputedGain { get { return _computedGain; } }
        public float AppliedGain { get { return _appliedGain; } }
        public int ValidAttackTriggerCount { get { return _validAttackTriggers != null ? _validAttackTriggers.Length : 0; } }

        // 在克隆体激活前调用（挂起 Awake 的暂存父节点内）：
        //  - 同步剥离 CharacterAnimEvent 与 FootStep（DestroyImmediate —— staging 处于非激活态，同步剥离安全；
        //    staging.SetActive(true) 时组件已物理不存在，CharacterAnimEvent.Awake NRE = 0，切片 2 实测修复）；
        //  - 销毁 Collider（延时，与原剥离等价）与 Rigidbody（同步，防同帧物理介入）；
        //  - 静音全部 AudioSource（防双份循环呼吸音）。
        public static void PrepareClone(GameObject clone)
        {
            if (clone == null) return;

            var animEvents = clone.GetComponentsInChildren<CharacterAnimEvent>(true);
            for (int i = 0; i < animEvents.Length; i++)
            {
                if (animEvents[i] == null) continue;
                animEvents[i].enabled = false;
                UnityEngine.Object.DestroyImmediate(animEvents[i]);
            }

            var footSteps = clone.GetComponentsInChildren<FootStep>(true);
            for (int i = 0; i < footSteps.Length; i++)
            {
                if (footSteps[i] == null) continue;
                footSteps[i].enabled = false;
                UnityEngine.Object.DestroyImmediate(footSteps[i]);
            }

            var cols = clone.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null) UnityEngine.Object.Destroy(cols[i]);
            }

            var rbs = clone.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < rbs.Length; i++)
            {
                if (rbs[i] != null) UnityEngine.Object.DestroyImmediate(rbs[i]);
            }

            var sources = clone.GetComponentsInChildren<AudioSource>(true);
            for (int i = 0; i < sources.Length; i++)
            {
                if (sources[i] == null) continue;
                sources[i].mute = true;
            }
        }

        // 在克隆体挂到玩家之后调用：附加驱动组件并注入上下文。
        // 注意初始化放在 Start()：AddComponent 会同步触发 Awake，此刻字段尚未赋值。
        public static DdTrueFormAnimDriver Attach(GameObject clone, Player source, GameObject prefab, string soulId)
        {
            if (clone == null) return null;
            var driver = clone.AddComponent<DdTrueFormAnimDriver>();
            driver.Source = source;
            driver.Prefab = prefab;
            driver.SoulId = soulId;
            return driver;
        }

        private void Awake()
        {
            // 无操作：初始化统一放 Start()，保证 Attach 注入的字段已就绪。
        }

        private void Start()
        {
            if (_initialized) return;
            _initialized = true;

            _anim = GetComponentInChildren<Animator>(true);
            if (_anim == null)
            {
                DouluoPlugin.Log.LogWarning("[TrueFormAnim] clone has no Animator — driver disabled for "
                    + (gameObject != null ? gameObject.name : "?") + " (soul=" + (SoulId ?? "") + ")");
                enabled = false;
                return;
            }

            // 记录原值供探针打印，再强制设置：
            _origApplyRootMotion = _anim.applyRootMotion;
            _origCulling = _anim.cullingMode;
            _anim.applyRootMotion = false;                          // 防克隆体脱离脚底乱飞
            _anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;  // 防 LOD 冻结

            // 源玩家 Animator：隐藏渲染器后其状态机可能被 Unity 冻结，需确保 AlwaysAnimate。
            _srcAnim = Source != null ? Source.GetComponentInChildren<Animator>() : null;
            if (_srcAnim != null && !_srcAnim.transform.IsChildOf(transform))
            {
                _srcOrigCulling = _srcAnim.cullingMode;
                _srcAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                _srcCullingForced = true;
            }

            _attackTagHash = Animator.StringToHash("attack");
            _forwardHash = Animator.StringToHash("forward_speed");
            _sidewayHash = Animator.StringToHash("sideway_speed");

            // 克隆体 Animator 参数字典：只扫一次，避免每帧 GC。
            var ps = _anim.parameters;
            _paramTypes = new Dictionary<int, AnimatorControllerParameterType>(ps.Length);
            for (int i = 0; i < ps.Length; i++)
            {
                var pr = ps[i];
                if (pr == null) continue;
                if (!_paramTypes.ContainsKey(pr.nameHash)) _paramTypes[pr.nameHash] = pr.type;
            }

            // 只驱动「克隆体与源玩家共有」的 locomotion 参数。
            for (int i = 0; i < BeastAnimRules.LocomotionFloats.Length; i++)
            {
                int h = Animator.StringToHash(BeastAnimRules.LocomotionFloats[i]);
                if (_paramTypes.ContainsKey(h) && HasParameter(_srcAnim, h)) _floatHashes.Add(h);
            }
            for (int i = 0; i < BeastAnimRules.LocomotionBools.Length; i++)
            {
                int h = Animator.StringToHash(BeastAnimRules.LocomotionBools[i]);
                if (_paramTypes.ContainsKey(h) && HasParameter(_srcAnim, h)) _boolHashes.Add(h);
            }

            // flying 专用通道（M8 飞行动画片）：绕开镜像循环直写克隆体——原版玩家控制器没有 flying 参数
            // （基线 dev/baselines/anim_triggers_baseline.json 实证 150 参数无 flying），镜像集合永远收不到它。
            // 三个参数各自「运行时发现 + 类型校验」：缺参数或类型不符一律视为无（B13 夜蝠恒飞 / S07 青焰龙王
            // 无飞行状态机），发现结果写进下面 attached 日志的 flyParam/flyTrig，绝不静默跳过。
            int flyHash = Animator.StringToHash(BeastAnimRules.FlyingParamName);
            AnimatorControllerParameterType flyType;
            if (_paramTypes.TryGetValue(flyHash, out flyType) && flyType == AnimatorControllerParameterType.Bool)
            {
                _flyingHash = flyHash;
                _hasFlying = true;
            }
            int takeoffHash = Animator.StringToHash(BeastAnimRules.FlyTakeoffTriggerName);
            if (IsTriggerParam(takeoffHash))
            {
                _takeoffHash = takeoffHash;
                _hasTakeoff = true;
            }
            int landHash = Animator.StringToHash(BeastAnimRules.FlyLandTriggerName);
            if (IsTriggerParam(landHash))
            {
                _landHash = landHash;
                _hasLand = true;
            }
            // 边沿基准起手 = 当前源值：克隆体在玩家已飞行时创建（先起飞再开真身）不应补打一次起飞 trigger，
            // flying 布尔写入本身已能把状态机切进飞行态。
            _wasFlying = Source != null && Source.m_flying;
            // A01（克隆体晚到）：远端克隆体创建前镜像先有值（SetRemoteFlying 已写到本组件）时，
            // 以镜像态为边沿基准——与本地「已起飞再开真身」同口径，不补打起飞 trigger，仅切飞行状态。
            if (Source != null && Source != Player.m_localPlayer && _hasRemoteFlying) _wasFlying = _remoteFlying;

            // 增益：ComputedGain 按真实跑速比计算，AppliedGain 直接采用计算值（切片 2 实测
            // 小龙 2.333 / 巨魔 1.167 匹配步频，不再锁 1.0）。
            _computedGain = ComputeGain();
            _appliedGain = _computedGain;

            BuildValidAttackTriggers();

            _driverActive = true;
            s_active.Add(this);

            DouluoPlugin.Log.LogInfo("[TrueFormAnim] attached soul=" + (SoulId ?? "")
                + " animator=" + (_anim.gameObject != null ? _anim.gameObject.name : "?")
                + " params=" + ps.Length
                + " sharedF=" + _floatHashes.Count
                + " sharedB=" + _boolHashes.Count
                + " attacks=" + _validAttackTriggers.Length
                + " flyParam=" + (_hasFlying ? 1 : 0)
                + " flyTrig=" + ((_hasTakeoff ? 1 : 0) + (_hasLand ? 1 : 0))
                + " gainComputed=" + _computedGain.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        }

        private void Update()
        {
            if (!_driverActive) return;
            if (Source == null || _anim == null || _srcAnim == null)
            {
                // 安全停止：源玩家或动画器丢失时禁用驱动，绝不空转。
                _driverActive = false;
                enabled = false;
                return;
            }

            // locomotion float：forward/sideway 乘以增益，turn_speed 原样；NaN/Inf 一律净化。
            // _floatHashes 在 Start 已用 _paramTypes 过滤过，此处无需重复 ContainsKey 判定。
            for (int i = 0; i < _floatHashes.Count; i++)
            {
                int h = _floatHashes[i];
                float v = _srcAnim.GetFloat(h);
                if (h == _forwardHash || h == _sidewayHash) v *= _appliedGain;
                _anim.SetFloat(h, BeastAnimRules.SanitizeFinite(v, 0f));
            }

            // locomotion bool 直接镜像（同样已在 Start 过滤，无需重复 ContainsKey 判定）。
            for (int i = 0; i < _boolHashes.Count; i++)
            {
                int h = _boolHashes[i];
                _anim.SetBool(h, _srcAnim.GetBool(h));
            }

            // flying 专用通道（M8 飞行动画片）：源玩家 Character.m_flying（public 字段，与镜像的无源飞行布尔同源
            // 真值）直写克隆体 flying 布尔——原版 Character.UpdateFlying 只对玩家自己 SetBool，而玩家控制器根本没该
            // 参数（基线 dev/baselines/anim_triggers_baseline.json 实证），所以必须由本驱动补写，克隆体才能离开
            // 地面 Movement_Ground、不再把 6/13/24 m/s 飞行速度当跑步速度播走路循环。
            // 边沿语义：上升沿（false→true）打 fly_takeoff，下降沿（true→false）打 fly_land——降落态 Descending 由
            // 宿主写 m_flying=false（src/TrueBodyFlight.cs 的 EnterDescending/TickDescending），源值天然回落 ⇒ 动画
            // 自动切回走路（尘 2026-12-02 拍板），无需额外状态判定。
            // 克隆体没有 flying 参数（B13 夜蝠本就恒飞、S07 青焰龙王无飞行状态机）时整段跳过、零写入。
            if (_hasFlying)
            {
                bool srcFlying = Source.m_flying;
                // A01（联机飞行镜像）：远端源改读镜像态；本地源保持直读 Source.m_flying（不重复驱动）。
                srcFlying = BeastAnimRules.ResolveFlying(
                    Source == Player.m_localPlayer, srcFlying, _hasRemoteFlying, _remoteFlying);
                _anim.SetBool(_flyingHash, srcFlying);
                if (srcFlying != _wasFlying)
                {
                    if (srcFlying)
                    {
                        if (_hasTakeoff) _anim.SetTrigger(_takeoffHash);
                    }
                    else if (_hasLand)
                    {
                        _anim.SetTrigger(_landHash);
                    }
                    _wasFlying = srcFlying;
                }
            }

            // 速度镜像：只读源玩家 srcAnim.speed（ADR-0003：禁止任何 Tick 覆盖玩家 Animator.speed；
            // 这里写入的是克隆体自己的 Animator，不触碰玩家）。近似相等时跳过写入，避免无谓脏标记。
            float targetSpeed = BeastAnimRules.SanitizeFinite(_srcAnim.speed, 1f);
            if (!Mathf.Approximately(_anim.speed, targetSpeed)) _anim.speed = targetSpeed;

            // 攻击检测：逐层还原 Player.InAttack 语义（过渡期优先 next 状态 tagHash）。
            bool isAttacking = false;
            int layers = _srcAnim.layerCount;
            for (int l = 0; l < layers; l++)
            {
                bool inTransition = _srcAnim.IsInTransition(l);
                int currentTag = _srcAnim.GetCurrentAnimatorStateInfo(l).tagHash;
                int nextTag = inTransition ? _srcAnim.GetNextAnimatorStateInfo(l).tagHash : 0;
                if (BeastAnimRules.MatchesAttackTag(currentTag, nextTag, inTransition, _attackTagHash))
                {
                    isAttacking = true;
                    break;
                }
            }

            // 上升沿触发：每次攻击只打一个 trigger，轮换候选提升变体观感。
            // 索引对长度取模回写，防长时游戏后 int 溢出出现负下标。
            // m15：显式施法抑制窗内跳过轮换（否则显式 trigger 与轮换 trigger 会抢同帧的状态）；
            // 窗长 = 本次锁窗（TrueFormCastRuntime 单源计算），短动画施法后不再有 1.5s 死区。
            // T3a R1-1：判定入口收成一个 RotationSuppressed()，本地/远端同一处问。
            // B3（K3/K9）：**模板魂（AppliesTo）停用上升沿轮播**——旧轮播触发源是玩家本体攻击上升沿，
            // K9 禁本体后它已失效；兽改由 mod 按键游标驱动（CastTemplateAttack）。
            // BA5（K-B1）：AppliesTo 放开 Boss 后 **Boss 也停**（Boss 左键同样由按键游标驱动）——字面量保留，
            // 门随 AppliesTo 自动覆盖 Boss；旧路径（非模板魂：器/辅助/黑名单兽）的 TriggersFor 空行回落轮播不变。
            if (BeastAnimRules.ShouldFireAttack(_wasAttacking, isAttacking) && _validAttackTriggers.Length > 0
                && !RotationSuppressed()
                && !MonsterAttackTemplateRules.AppliesTo(SoulId))
            {
                int idx = _nextAttackIdx % _validAttackTriggers.Length;
                _nextAttackIdx = (_nextAttackIdx + 1) % _validAttackTriggers.Length;
                _anim.SetTrigger(_validAttackTriggers[idx]);
            }
            _wasAttacking = isAttacking;

            // m15：施法动作长度测量（打完 trigger 的下一帧读，读完一次即止）
            if (_castMeasureFrame >= 0) UpdateCastLockMeasurement();
        }

        /// <summary>
        /// m15 Q2=B＋**B23fix-v2（口径卡 §51 · 修缺陷 B）**：施法 trigger 打完的下一帧起读克隆体本次攻击态的
        /// 动画长度，交给 <see cref="TrueFormCastRuntime"/> 结算锁窗截止（真身施法期间锁移动的时长来源）。
        ///
        /// 口径与驱动的攻击检测同源：过渡期（IsInTransition）当前状态还是**上一个**动作，此时必须读 next 状态，
        /// 否则会拿「待机循环长度」当攻击动画长度。身份判据单源在 Core
        /// <see cref="TrueFormCastMeasureRules.ResolveSettleDecision"/>：要读的那个状态 tag 必须是本次 trigger
        /// 的攻击态（复用驱动已有的 <see cref="_attackTagHash"/>）；读到旧状态 / Idle / locomotion blend ⇒
        /// **有界重试**到攻击态 settle（≤ <see cref="TrueFormCastMeasureRules.MeasureSettleMaxFrames"/> 帧）；
        /// 超预算 ⇒ 送无效读数 0f 由 Core 的坏值门判 Fallback 走兜底（绝不拿读错的 clip 长度硬算；
        /// 锁窗在此之前一直是 BeginLock 的乐观兜底 1.0s，另有六安全阀，不会卡死）。
        /// </summary>
        private void UpdateCastLockMeasurement()
        {
            int frameDelta = Time.frameCount - _castMeasureFrame;
            if (frameDelta < 1) return; // 同一帧内状态机还没进新状态，绝不早读

            bool inTransition = _anim.IsInTransition(0);
            var current = _anim.GetCurrentAnimatorStateInfo(0);
            int nextTagHash = inTransition ? _anim.GetNextAnimatorStateInfo(0).tagHash : 0;
            bool stateChanged = current.shortNameHash != _castPreStateHash;
            int settle = TrueFormCastMeasureRules.ResolveSettleDecision(
                inTransition, current.tagHash, nextTagHash, stateChanged, _attackTagHash, frameDelta);
            if (settle == TrueFormCastMeasureRules.MeasureSettleRetry) return; // 还没 settle 到本次攻击态：下一帧再看（有界 ≤10 帧）

            // 只有身份判据确认「读到的是本次攻击态」才取长度；超预算（MeasureSettleFallback）保持 0f 这个无效读数，
            // 交 Core 坏值门判 Fallback 走兜底（不读错值硬算）。
            float length = 0f;
            if (settle == TrueFormCastMeasureRules.MeasureSettleReadNext) length = _anim.GetNextAnimatorStateInfo(0).length;
            else if (settle == TrueFormCastMeasureRules.MeasureSettleReadCurrent) length = current.length;
            // B4（K5 防护① M-3）：测量那一帧同时读克隆体 Animator.speed，与长度一起发布。
            // AnimatorStateInfo.length 会被 Animator.speed 除（端内实测 speed=0 → len 15277.78），
            // 速度有效性判据单源在 Core（ResolveLockSeconds 的 animatorSpeed 参），宿主不自判。
            float animatorSpeed = _anim.speed;
            // B7（K8·规格 §2.5）：同一测量帧顺手读本次攻击态 clip 的命中事件时刻列表（过渡期读 next），
            // 与 length/speed 一起发布；剥掉 CharacterAnimEvent 不影响读事件（事件在 AnimationClip 资产上）。
            // 超预算回落（MeasureSettleFallback）时不给命中比例（空数组 ⇒ Core 旧中点/0.5 回落），绝不拿错 clip 的事件硬排。
            _castMeasureHitRatios = settle == TrueFormCastMeasureRules.MeasureSettleFallback
                ? Array.Empty<float>()
                : ReadCurrentClipHitRatios(settle == TrueFormCastMeasureRules.MeasureSettleReadNext);
            // K-B6（规格 §2.1.3／T-B06／BA6）：串联状态机招（仅 S08 两条 double 招，烘焙表单源在 Core
            // MonsterAttackChainRules）。运行时读不到 AnimatorController 转移 ⇒ 只按「本次 settle 到的状态短名
            // hash」查 Core 烘焙表；命中即把本次实测长度从「第一状态墙钟」升级为「整链总墙钟（含第二段）」，
            // 命中比例同步换成链合并后的两段时刻（比例 = 段时刻 ÷ 整链总墙钟 ⇒ 下游「实测长度 × 比例」复算
            // 仍精确得到 [1.429, 2.763]，下游零改口径）。未命中（其余 45 条）原样返回，旧路径一字不动。
            // 复用 BA5 已放开的 AppliesTo：Boss 进模板招链路后走的就是这条测量通道（不新增门）。
            if (settle != TrueFormCastMeasureRules.MeasureSettleFallback)
            {
                int settledStateHash = settle == TrueFormCastMeasureRules.MeasureSettleReadNext
                    ? _anim.GetNextAnimatorStateInfo(0).shortNameHash
                    : current.shortNameHash;
                var chain = MonsterAttackChainRules.ResolveChainedLockAndSegments(settledStateHash, length);
                if (chain.Chained)
                {
                    length = chain.LockSeconds;
                    _castMeasureHitRatios = chain.SegmentHitRatios;
                }
            }
            _castMeasureAnimatorSpeed = animatorSpeed;
            _castMeasureFrame = -1;
            // P2：同一份实测长度同时发布给模板招的排程（本地玩家自己的克隆体才发布；远端观察到的克隆体
            // 不参与本地判定排程，与 TrueFormCastRuntime 只认 s_caster 同源）。
            PublishMeasuredAttackLength(length);
            // T3a R2-5：按施法者分流回传。
            // 本地：仍交 TrueFormCastRuntime（唯一真源，别动）。
            // 远端（= 本机观察到的队友）：绝不进那台本地状态机（它按 s_caster 引用判等，进去只会被静默丢弃），
            //   而是拿**同一份实测长度**把自己的轮换抑制窗收紧到 min(RotationSuppressSeconds, 实测锁窗)。
            //   否则快速爪击也会僵满 1.5s（本地不会）——两边手感不一致。
            if (Source != null && Source == Player.m_localPlayer)
            {
                TrueFormCastRuntime.OnAnimLengthMeasured(Source, length, animatorSpeed);
                return;
            }
            // 没有已开的远端窗 ⇒ 不回写（不凭空造窗：本方法只由 TryPlayCastTrigger 排程，
            // 而远端排程恒伴随 SuppressRotation；这里只是防御式早退）。
            if (_externalRotationSuppressUntil <= 0f) return;
            // 公式：起点 + min(RotationSuppressSeconds, 实测长度)；读数不可用（NaN/Inf/≤0）时
            // ResolveRotationSuppressSeconds 自身的契约就是「回落 RotationSuppressSeconds」——
            // 与需求 R2-5 的验收尺寸一致（本地那条路会先经 ResolveLockSeconds 落到 0.9s 档回值；
            // 远端没有“移动锁”要护，坏读数宁长不短更安全，故直接走单步）。
            _externalRotationSuppressUntil = _externalCastStartedAt
                + TrueFormCastAnimRules.ResolveRotationSuppressSeconds(length);
        }

        // ---------- m15：按施法者过滤的施法演出入口（片 2） ----------

        /// <summary>
        /// 取**该玩家**的真身克隆驱动（按 Source 引用判等）。
        /// 为什么不复用 <see cref="TriggerAllActive"/>：后者是「全局首个命中」，联机下会打到别人的克隆体
        /// （m15 红线：只打本地施法者自己的克隆）。
        /// </summary>
        public static DdTrueFormAnimDriver DriverForSource(Player source)
        {
            if (source == null) return null;
            for (int i = 0; i < s_active.Count; i++)
            {
                DdTrueFormAnimDriver d = s_active[i];
                if (d == null) continue;
                if (ReferenceEquals(d.Source, source)) return d;
            }
            return null;
        }

        /// <summary>
        /// 把一条施法动作 trigger 打给**指定玩家**的克隆体（m15 唯一施法演出入口，源 = 本地施法者）。
        /// 参数不存在 / 该玩家没有克隆体 → false（调用方据此试下一个候选，全不命中就静默回落轮换）。
        /// </summary>
        public static bool TriggerForSource(Player source, string name)
        {
            DdTrueFormAnimDriver driver = DriverForSource(source);
            if (driver == null) return false;
            return driver.TryPlayCastTrigger(name);
        }

        /// <summary>
        /// B3/K3 去随机（T-13）：只读问「该玩家的真身克隆体有没有这个 Trigger 参数」。
        /// 复用既有 IsTriggerParam；先 DriverForSource，不依赖 TriggerForSource 副作用（绝不打 trigger）。
        /// 克隆体/驱动不在场 → false（调用方 Core 回落展开序第一个，R-6）。
        /// </summary>
        public static bool HasTriggerParam(Player source, string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            DdTrueFormAnimDriver driver = DriverForSource(source);
            if (driver == null) return false;
            return driver.IsTriggerParam(Animator.StringToHash(name));
        }

        /// <summary>
        /// T3a R1-1：**远端施法者**的显式施法 trigger —— 打动作与开抑制窗**原子成对**。
        /// 为何不暴露两个公开方法让调用方自己拼：本地路径的抑制窗由 TrueFormCastRuntime 在 Play 里
        /// 同时建锁窗与抑制窗（一处成对）；远端若拆成两次调用，将来任何人漏写第二句就是“打了显式
        /// trigger 却没抑制轮换”的抢帧复发，且不会红任何测试 —— 所以把成对关系钉在单一入口里。
        /// 窗口长度取 Core 单源（<see cref="TrueFormCastAnimRules.RotationSuppressSeconds"/>），本类不写魔数。
        /// </summary>
        public static bool TriggerForRemoteCast(Player source, string name)
        {
            DdTrueFormAnimDriver driver = DriverForSource(source);
            if (driver == null) return false;
            if (!driver.TryPlayCastTrigger(name)) return false;
            driver.SuppressRotation(TrueFormCastAnimRules.RotationSuppressSeconds);
            return true;
        }

        /// <summary>
        /// A01（联机飞行镜像）：把远端玩家的飞行态喂给**其真身克隆体**的驱动（状态镜像，不是一次性事件）。
        /// 为什么不用 DdTrueFormAttackAnim 那种一次性 trigger RPC：飞行是持续状态，下一帧就会被
        /// SetBool(flying,false) 拉回，必须走状态镜像；复用既有 4Hz 镜像 dd_vis_fly，零新增 RPC。
        /// 与远端施放动作抑制窗互不打架：本方法不读不写 _externalRotationSuppressUntil；飞行只写
        /// flying 布尔（及其起飞/落地边沿 trigger），施法只打显式 trigger 并开轮换抑制窗；Update 里
        /// 飞行通道在前、攻击轮换判定在后，轮换抑制只拦自动攻击 trigger，不拦起飞/落地 trigger，
        /// 同帧同时到达时两条通道各自生效。
        /// 守卫：本地玩家返回 false（自己直读 Source.m_flying，绝不让镜像重复驱动）；没有真身克隆体
        /// （普通形态/附体）返回 false（忽略镜像飞行位，不给普通形态打飞行动画）。
        /// 克隆体刚建、Start 尚未把它登记进 s_active 时回退 BeastMorph.TrueFormDriver 取组件，保证
        /// 「镜像先有值、克隆体后到」也能当拍接上（Start 用 _hasRemoteFlying 作边沿基准，不误打起飞 trigger）。
        /// </summary>
        public static bool SetRemoteFlying(Player source, bool flying)
        {
            if (source == null || source == Player.m_localPlayer) return false;
            DdTrueFormAnimDriver driver = DriverForSource(source);
            if (driver == null) driver = BeastMorph.TrueFormDriver(source);
            if (driver == null) return false;
            driver._remoteFlying = flying;
            driver._hasRemoteFlying = true;
            return true;
        }

        /// <summary>
        /// T3a R1-1：打开本克隆体的远端轮换抑制窗（秒数由调用方从 Core 单源取，本类不自己算）。
        /// 取 max：连发短动画不得把后一次的窗截短（与本地 <c>_rotationUntil</c> 的写入口径同源）。
        /// </summary>
        public void SuppressRotation(float seconds)
        {
            if (seconds <= 0f) return;
            _externalCastStartedAt = Time.time;
            float until = _externalCastStartedAt + seconds;
            if (until > _externalRotationSuppressUntil) _externalRotationSuppressUntil = until;
        }

        /// <summary>
        /// T3a R1-1：“现在能不能打轮换 trigger”的**唯一判定入口**（本地/远端都过这里）。
        /// 本地施法者：口径单源仍是 <see cref="TrueFormCastRuntime.SuppressesRotation"/>（锁窗质量/短动画无死区那套不动）。
        /// 远端施法者：本地状态机只认 s_caster 引用、对远端恒 false ⇒ 改查本实例的抑制窗。
        /// </summary>
        private bool RotationSuppressed()
        {
            if (Source != null && Source == Player.m_localPlayer) return TrueFormCastRuntime.SuppressesRotation(Source);
            return Time.time < _externalRotationSuppressUntil;
        }

        /// <summary>
        /// 施法显式 trigger（m15）：与 <see cref="TryTestTrigger"/> 同一命中判定（参数真实存在且是 Trigger 才打），
        /// 额外做两件事——① 安排下一帧读动画长度（锁窗时长来源）；② 让驱动探针能读到本次 trigger 名。
        /// 抑制窗与秒数全在 TrueFormCastRuntime（本方法不收秒数参数：原先那个 fallbackSeconds 是死参，三审 G1 已删）。
        /// </summary>
        public bool TryPlayCastTrigger(string name)
        {
            if (_anim == null || string.IsNullOrEmpty(name)) return false;
            if (!IsTriggerParam(Animator.StringToHash(name))) return false;

            _anim.SetTrigger(name);
            _castTriggerName = name;
            _castMeasureFrame = Time.frameCount;
            _castPreStateHash = _anim.GetCurrentAnimatorStateInfo(0).shortNameHash;
            return true;
        }

        /// <summary>
        /// P2（真身攻击模板）：取走「最近一次 trigger 的实测动画长度」（拉取式，取走即清）。
        /// 施法者不是该玩家 / trigger 名不同 / 没有新读数 ⇒ false（调用方据此继续等或走回落）。
        /// 读数质量（NaN / Infinity / &lt;=0，例如读到了待机循环）**不在这里挡**：回落判据单源在
        /// <see cref="MonsterAttackTimingRules.ResolveStrikeDelaySeconds"/>，宿主不得写第二份。
        /// </summary>
        public static bool TryConsumeMeasuredAttackLength(Player source, string triggerName, out float length)
        {
            float unusedSpeed;
            float[] unusedRatios;
            return TryConsumeMeasuredAttackLength(source, triggerName, out length, out unusedSpeed, out unusedRatios);
        }

        /// <summary>
        /// B7（K8/K6·规格 §2.5）：同一次测量的**完整档案**（长度＋测量帧动画器速度＋命中比例列表），取走即清。
        /// 旧三参签名逐字保留（L-11 锁钉住它），本重载供模板招排程消费。
        /// </summary>
        public static bool TryConsumeMeasuredAttackLength(Player source, string triggerName, out float length,
            out float animatorSpeed, out float[] hitRatios)
        {
            length = 0f;
            animatorSpeed = 1f;
            hitRatios = Array.Empty<float>();
            if (source == null || string.IsNullOrEmpty(triggerName)) return false;
            if (s_measureFrame < 0) return false;
            if (!ReferenceEquals(s_measureSource, source)) return false;
            if (!string.Equals(s_measureTrigger, triggerName, StringComparison.Ordinal)) return false;
            length = s_measureLength;
            animatorSpeed = s_measureAnimatorSpeed;
            hitRatios = s_measureHitRatios ?? Array.Empty<float>();
            s_measureSource = null;
            s_measureTrigger = "";
            s_measureLength = 0f;
            s_measureAnimatorSpeed = 1f;
            s_measureHitRatios = Array.Empty<float>();
            s_measureFrame = -1;
            return true;
        }

        /// <summary>发布一次实测长度（唯一生产点 = <see cref="UpdateCastLockMeasurement"/>）。</summary>
        private void PublishMeasuredAttackLength(float length)
        {
            if (Source == null || Source != Player.m_localPlayer) return;
            s_measureSource = Source;
            s_measureTrigger = _castTriggerName;
            s_measureLength = length;
            s_measureAnimatorSpeed = _castMeasureAnimatorSpeed;
            s_measureHitRatios = _castMeasureHitRatios ?? Array.Empty<float>();
            s_measureFrame = Time.frameCount;
        }

        /// <summary>
        /// B7（K8·规格 §2.5）：只读抄出当前（过渡期=next，与测长同口径）clip 上原版命中事件（`Hit`/`OnAttackTrigger`）
        /// 的比例列表（时刻/片段长度）。函数名过滤/比例/排序全在 Core（`MonsterAttackTimingRules.ResolveHitEventRatios`），
        /// 宿主只搬 Unity 的 `AnimationClip.events` 字段；零 catch、零写入。读不到/无事件 ⇒ 空数组（Core 回落现中点）。
        /// </summary>
        private float[] ReadCurrentClipHitRatios(bool inTransition)
        {
            if (_anim == null) return Array.Empty<float>();
            var clipInfos = inTransition ? _anim.GetNextAnimatorClipInfo(0) : _anim.GetCurrentAnimatorClipInfo(0);
            if (clipInfos == null || clipInfos.Length == 0 || clipInfos[0].clip == null) return Array.Empty<float>();
            var clip = clipInfos[0].clip;
            var events = clip.events;
            if (events == null || events.Length == 0) return Array.Empty<float>();
            int n = 0;
            for (int i = 0; i < events.Length; i++)
            {
                if (events[i] == null) continue;
                if (!MonsterAttackTimingRules.IsHitEventFunctionName(events[i].functionName)) continue;
                n++;
            }
            if (n == 0) return Array.Empty<float>();
            float[] times = new float[n];
            string[] names = new string[n];
            int k = 0;
            for (int i = 0; i < events.Length; i++)
            {
                if (events[i] == null) continue;
                if (!MonsterAttackTimingRules.IsHitEventFunctionName(events[i].functionName)) continue;
                times[k] = events[i].time;
                names[k] = events[i].functionName;
                k++;
            }
            return MonsterAttackTimingRules.ResolveHitEventRatios(times, names, clip.length);
        }

        private void OnDestroy()
        {
            s_active.Remove(this);
            // T3a R1-1：远端抑制窗随实例一起作废（本字段就是窗口本体，不存在外部表需要回清）
            _externalRotationSuppressUntil = 0f;
            // 还原源玩家 cullingMode：仅当玩家与 srcAnim 仍有效、且没有其它克隆体还在驱动同一源玩家时。
            if (_srcAnim != null && _srcCullingForced)
            {
                bool otherActive = false;
                for (int i = 0; i < s_active.Count; i++)
                {
                    var d = s_active[i];
                    if (d != null && !ReferenceEquals(d, this) && ReferenceEquals(d._srcAnim, _srcAnim))
                    {
                        otherActive = true;
                        break;
                    }
                }
                if (!otherActive && Source != null)
                {
                    _srcAnim.cullingMode = _srcOrigCulling;
                }
                _srcCullingForced = false;
            }
        }

        // ---------- 内部工具（全部判空/早退，无 try/catch） ----------

        private static bool HasParameter(Animator a, int hash)
        {
            if (a == null) return false;
            var ps = a.parameters;
            for (int i = 0; i < ps.Length; i++)
            {
                var pr = ps[i];
                if (pr != null && pr.nameHash == hash) return true;
            }
            return false;
        }

        // 参数存在且类型为 Trigger（_paramTypes 只含克隆体真实参数，Start 里建好）。
        private bool IsTriggerParam(int hash)
        {
            AnimatorControllerParameterType type;
            return _paramTypes.TryGetValue(hash, out type) && type == AnimatorControllerParameterType.Trigger;
        }

        private float ComputeGain()
        {
            float playerRun = -1f;
            float prefabRun = -1f;
            if (Source != null) playerRun = Source.m_runSpeed; // Character 公开字段（probe 已核实）
            if (Prefab != null)
            {
                var ch = Prefab.GetComponent<Character>();
                if (ch != null) prefabRun = ch.m_runSpeed;
            }
            if (playerRun <= 0f || prefabRun <= 0f) return 1f;
            return BeastAnimRules.LocomotionGain(playerRun, prefabRun);
        }

        private void BuildValidAttackTriggers()
        {
            // 攻击候选收集（M4 工单 03 切片 2 重写）：
            //  - 生物自身 Attack 组件（含未激活子物体）；
            //  - Humanoid 武器池真实字段（probe 已核实，全部 public）：m_defaultItems / m_unarmedWeapon /
            //    m_randomWeapon / m_randomSets(ItemSet.m_items) / m_randomItems(RandomItem.m_prefab)；
            //  - 从 ItemDrop.m_itemData.m_shared 提取 m_attack / m_secondaryAttack 的动画候选；
            //  - 最后经 MergeTriggerCandidates 与克隆 Animator 真实 Trigger 参数名合并兑底，确保攻击触发器永不落空。
            var explicitCandidates = new List<string>();
            if (Prefab != null)
            {
                var attacks = Prefab.GetComponentsInChildren<Attack>(true);
                for (int i = 0; i < attacks.Length; i++)
                {
                    CollectAttackCandidates(attacks[i], explicitCandidates);
                }

                var humanoid = Prefab.GetComponent<Humanoid>();
                if (humanoid != null)
                {
                    CollectWeaponPrefabCandidates(humanoid.m_defaultItems, explicitCandidates);
                    CollectItemDropCandidates(humanoid.m_unarmedWeapon, explicitCandidates);
                    CollectWeaponPrefabCandidates(humanoid.m_randomWeapon, explicitCandidates);
                    var sets = humanoid.m_randomSets;
                    if (sets != null)
                    {
                        for (int i = 0; i < sets.Length; i++)
                        {
                            if (sets[i] == null) continue;
                            CollectWeaponPrefabCandidates(sets[i].m_items, explicitCandidates);
                        }
                    }
                    var randoms = humanoid.m_randomItems;
                    if (randoms != null)
                    {
                        for (int i = 0; i < randoms.Length; i++)
                        {
                            if (randoms[i] == null) continue;
                            CollectWeaponPrefabCandidates(randoms[i].m_prefab, explicitCandidates);
                        }
                    }
                }
            }

            // 克隆 Animator 全部真实 Trigger 参数名（按声明顺序，保序稳定）
            var triggerNames = new List<string>();
            var ps = _anim.parameters;
            for (int i = 0; i < ps.Length; i++)
            {
                var pr = ps[i];
                if (pr == null) continue;
                if (pr.type != AnimatorControllerParameterType.Trigger) continue;
                triggerNames.Add(pr.name);
            }

            // 兜底合并：武器候选命中保留 + 攻击前缀/近战词 Trigger 兑底（修复 Dragon attack=0）
            var merged = BeastAnimRules.MergeTriggerCandidates(explicitCandidates, triggerNames);

            var validHashes = new List<int>();
            var validNames = new List<string>();
            for (int i = 0; i < merged.Length; i++)
            {
                int h = Animator.StringToHash(merged[i]);
                AnimatorControllerParameterType type;
                if (!_paramTypes.TryGetValue(h, out type)) continue;
                if (type != AnimatorControllerParameterType.Trigger) continue;
                if (validHashes.Contains(h)) continue;
                validHashes.Add(h);
                validNames.Add(merged[i]);
            }
            _validAttackTriggers = validHashes.ToArray();
            _validAttackTriggerNames = validNames.ToArray();
        }

        private static void CollectAttackCandidates(Attack a, List<string> candidates)
        {
            if (a == null || string.IsNullOrEmpty(a.m_attackAnimation)) return;
            var cs = BeastAnimRules.BuildAttackTriggerCandidates(a.m_attackAnimation, a.m_attackChainLevels, a.m_attackRandomAnimations);
            for (int k = 0; k < cs.Length; k++)
            {
                if (!candidates.Contains(cs[k])) candidates.Add(cs[k]);
            }
        }

        private static void CollectWeaponPrefabCandidates(GameObject[] items, List<string> candidates)
        {
            if (items == null) return;
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] == null) continue;
                CollectWeaponPrefabCandidates(items[i], candidates);
            }
        }

        private static void CollectWeaponPrefabCandidates(GameObject item, List<string> candidates)
        {
            if (item == null) return;
            var drops = item.GetComponentsInChildren<ItemDrop>(true);
            for (int i = 0; i < drops.Length; i++)
            {
                CollectItemDropCandidates(drops[i], candidates);
            }
        }

        // 从 ItemDrop 提取 m_itemData.m_shared.m_attack / m_secondaryAttack 的攻击动画候选（判空链，零 catch）。
        private static void CollectItemDropCandidates(ItemDrop drop, List<string> candidates)
        {
            if (drop == null || drop.m_itemData == null || drop.m_itemData.m_shared == null) return;
            var shared = drop.m_itemData.m_shared;
            CollectAttackCandidates(shared.m_attack, candidates);
            CollectAttackCandidates(shared.m_secondaryAttack, candidates);
        }

        private bool ComputeAttackNow()
        {
            if (_srcAnim == null) return false;
            int layers = _srcAnim.layerCount;
            for (int l = 0; l < layers; l++)
            {
                bool inTransition = _srcAnim.IsInTransition(l);
                int currentTag = _srcAnim.GetCurrentAnimatorStateInfo(l).tagHash;
                int nextTag = inTransition ? _srcAnim.GetNextAnimatorStateInfo(l).tagHash : 0;
                if (BeastAnimRules.MatchesAttackTag(currentTag, nextTag, inTransition, _attackTagHash)) return true;
            }
            return false;
        }

        // ---------- 只读诊断探针（dd_trueanim） ----------

        public string GetSummaryLine()
        {
            string animName = _anim != null && _anim.gameObject != null ? _anim.gameObject.name : "none";
            if (!_driverActive || _anim == null)
            {
                return "dd: trueanim driver=off animator=" + animName
                    + " reason=" + (_anim == null ? "no-animator-on-clone" : "stopped")
                    + " soul=" + (SoulId ?? "");
            }
            var controller = _anim.runtimeAnimatorController;
            int clips = controller != null ? controller.animationClips.Length : 0;
            string attackNames = string.Join(",", _validAttackTriggerNames);
            // 当前状态只读快照（M8 飞行动画片验收用）：shortNameHash 证明进的是哪个状态，stateClip 给出正在播的
            // clip 名（人可直读，如 Movement_Flying 之类状态下的扇翼循环）——不猜状态名、不驱动，只回显。
            var st = _anim.GetCurrentAnimatorStateInfo(0);
            var clipInfos = _anim.GetCurrentAnimatorClipInfo(0);
            string stateClip = clipInfos != null && clipInfos.Length > 0 && clipInfos[0].clip != null
                ? clipInfos[0].clip.name : "none";
            return "dd: trueanim driver=on"
                + " animator=" + animName
                + " applyRootMotion=" + _anim.applyRootMotion
                + " origApplyRootMotion=" + _origApplyRootMotion
                + " culling=" + _anim.cullingMode
                + " origCulling=" + _origCulling
                + " controller=" + (controller != null ? controller.name : "none")
                + " clips=" + clips
                + " params=" + _anim.parameterCount
                + " sharedF=" + _floatHashes.Count
                + " sharedB=" + _boolHashes.Count
                + " attack=" + (_validAttackTriggers.Length > 0 ? _validAttackTriggers.Length + " [" + attackNames + "]" : "0")
                + " flyParam=" + (_hasFlying ? 1 : 0)
                + " flyTrig=" + ((_hasTakeoff ? 1 : 0) + (_hasLand ? 1 : 0))
                + " flying=" + (_hasFlying ? _anim.GetBool(_flyingHash).ToString() : "n/a")
                + " srcFlying=" + (Source != null ? Source.m_flying.ToString() : "none")
                + " state=" + st.shortNameHash
                + " stateClip=" + stateClip
                + " castanim=" + TrueFormCastRuntime.LastTriggerText()
                + " castlen=" + TrueFormCastRuntime.LastMeasuredLengthText()
                + " castspeed=" + TrueFormCastRuntime.LastMeasuredSpeedText()
                + " castlock=" + TrueFormCastRuntime.RemainingSecondsText(Source)
                + " castsrc=" + TrueFormCastRuntime.LastCastSourceName()
                + " gainComputed=" + _computedGain.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
                + " gainApplied=" + _appliedGain.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
                + " soul=" + (SoulId ?? "");
        }

        public string[] DumpParameters()
        {
            if (_anim == null) return new[] { "animator=none" };
            var ps = _anim.parameters;
            var lines = new string[ps.Length];
            for (int i = 0; i < ps.Length; i++)
            {
                var pr = ps[i];
                if (pr == null) { lines[i] = i.ToString() + ": null"; continue; }
                string val;
                switch (pr.type)
                {
                    case AnimatorControllerParameterType.Float: val = _anim.GetFloat(pr.nameHash).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture); break;
                    case AnimatorControllerParameterType.Int: val = _anim.GetInteger(pr.nameHash).ToString(); break;
                    case AnimatorControllerParameterType.Bool: val = _anim.GetBool(pr.nameHash).ToString(); break;
                    default: val = "(trigger)"; break;
                }
                lines[i] = pr.name + " [" + pr.type + "] = " + val;
            }
            return lines;
        }

        /// <summary>
        /// B7（P9甲·规格 §2.5）：`dd_trueanim events` 子命令的数据源——只读回显当前状态（过渡期额外带 next）
        /// clip 上的动画事件函数名＋时刻（供 G-17 端内与离线 62/62 命中事件表逐条对照）。零 catch、零写入。
        /// </summary>
        public string[] DumpCurrentClipEvents()
        {
            var lines = new List<string>();
            if (_anim == null) { lines.Add("clip=none events=0"); return lines.ToArray(); }
            AppendClipEventLines(lines, "current", _anim.GetCurrentAnimatorClipInfo(0));
            if (_anim.IsInTransition(0)) AppendClipEventLines(lines, "next", _anim.GetNextAnimatorClipInfo(0));
            return lines.ToArray();
        }

        private static void AppendClipEventLines(List<string> lines, string tag, AnimatorClipInfo[] clipInfos)
        {
            if (clipInfos == null || clipInfos.Length == 0 || clipInfos[0].clip == null)
            {
                lines.Add(tag + ": clip=none events=0");
                return;
            }
            var clip = clipInfos[0].clip;
            var events = clip.events;
            int count = events != null ? events.Length : 0;
            int hits = 0;
            if (events != null)
            {
                for (int i = 0; i < events.Length; i++)
                {
                    if (events[i] == null) continue;
                    if (MonsterAttackTimingRules.IsHitEventFunctionName(events[i].functionName)) hits++;
                }
            }
            lines.Add(tag + ": clip=" + clip.name
                + " len=" + clip.length.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
                + " events=" + count + " hits=" + hits);
            if (events == null) return;
            for (int i = 0; i < events.Length; i++)
            {
                var e = events[i];
                if (e == null) continue;
                string fn = e.functionName ?? "";
                bool isHit = MonsterAttackTimingRules.IsHitEventFunctionName(fn);
                lines.Add(tag + ":  [" + i + "] t="
                    + e.time.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
                    + " fn=" + fn + (isHit ? " (hit)" : ""));
            }
        }

        public string[] DumpMonoBehaviours()
        {
            var mbs = GetComponentsInChildren<MonoBehaviour>(true);
            var counts = new Dictionary<string, int>();
            int mbCount = 0;
            for (int i = 0; i < mbs.Length; i++)
            {
                if (mbs[i] == null) continue;
                mbCount++;
                string n = mbs[i].GetType().Name;
                int c;
                counts.TryGetValue(n, out c);
                counts[n] = c + 1;
            }
            var sources = GetComponentsInChildren<AudioSource>(true);
            int audioCount = sources != null ? sources.Length : 0;
            var lines = new List<string>();
            lines.Add("monobehaviours=" + mbCount + " audioSources=" + audioCount);
            foreach (var kv in counts)
            {
                lines.Add("  " + kv.Key + " x" + kv.Value);
            }
            return lines.ToArray();
        }

        public string GetSourceSnapshot()
        {
            if (Source == null) return "dd: src source player gone";
            var fresh = Source.GetComponentInChildren<Animator>();
            bool playerAnimatorIsFirst = ReferenceEquals(fresh, _srcAnim); // R5 不变量：首次查找应命中缓存实例
            string animPart;
            if (_srcAnim != null)
            {
                animPart = "animator=" + (_srcAnim.gameObject != null ? _srcAnim.gameObject.name : "?")
                    + " culling=" + _srcAnim.cullingMode
                    + " forcedAlwaysAnimate=" + _srcCullingForced
                    + " origCulling=" + _srcOrigCulling;
            }
            else
            {
                animPart = "animator=none";
            }
            string loc = "";
            if (_srcAnim != null)
            {
                for (int i = 0; i < BeastAnimRules.LocomotionFloats.Length; i++)
                {
                    int h = Animator.StringToHash(BeastAnimRules.LocomotionFloats[i]);
                    if (HasParameter(_srcAnim, h))
                        loc += BeastAnimRules.LocomotionFloats[i] + "=" + _srcAnim.GetFloat(h).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " ";
                }
                for (int i = 0; i < BeastAnimRules.LocomotionBools.Length; i++)
                {
                    int h = Animator.StringToHash(BeastAnimRules.LocomotionBools[i]);
                    if (HasParameter(_srcAnim, h))
                        loc += BeastAnimRules.LocomotionBools[i] + "=" + _srcAnim.GetBool(h) + " ";
                }
                loc += "speed=" + _srcAnim.speed.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            }
            return "dd: src playerAnimatorIsFirst=" + playerAnimatorIsFirst
                + " " + animPart
                + " inAttack=" + ComputeAttackNow()
                + " locomotion [" + loc.Trim() + "]";
        }

        public bool TryTestTrigger(string name)
        {
            if (_anim == null || string.IsNullOrEmpty(name)) return false;
            var ps = _anim.parameters;
            for (int i = 0; i < ps.Length; i++)
            {
                var pr = ps[i];
                if (pr == null) continue;
                if (pr.type == AnimatorControllerParameterType.Trigger && pr.name == name)
                {
                    _anim.SetTrigger(name);
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 对当前所有激活的真身克隆体试打一个 trigger（m14 S04 片 2：咆哮演出用）。
        /// 真身期玩家本体模型被隐藏，观感由克隆体承担，而克隆体的 Animator 参数集随模型而异——
        /// 故逐个试、命中即算成功（哪个克隆体有该 trigger 就打哪个，全没命中就只保留音效）。
        /// 与 <see cref="TryTestTrigger"/> 同一实现（本方法只是把注册表遍历包一层，供演出层调用）。
        /// </summary>
        public static bool TriggerAllActive(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            for (int i = 0; i < s_active.Count; i++)
            {
                DdTrueFormAnimDriver d = s_active[i];
                if (d == null) continue;
                if (d.TryTestTrigger(name)) return true;
            }
            return false;
        }
    }
}
