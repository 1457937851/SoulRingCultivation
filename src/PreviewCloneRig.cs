using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ================================================================================================
    // M8-22 工坊预览角色装配：克隆玩家 Visual 到隐藏锚点 + 手动相机 + RenderTexture 拍克隆体，
    // 解决尘「试放被界面挡住」——预览卡展示独立克隆角色，试放/试播动画打在克隆体上，真玩家零接触。
    //
    // 与背包预览 CharPreviewRig 的区别（复用其相机+RT+layer31 思路，不碰 Camera.main）：
    //   · 渲染对象 = 玩家 Visual 的克隆（快照），不是真玩家 —— 真玩家继续正常游玩不被遮；
    //   · 克隆体 Renderer 恒定启用（真身 HidePlayerVisuals 关掉的 Visual 在预览里强制显示）；
    //   · 克隆体专用层 31 常驻（专供预览相机看），主相机 cullingMask 不含 31 故对玩家不可见；
    //   · SkinnedMeshRenderer.updateWhenOffscreen=true + Animator.Update(0.1f) 推一帧刷 bounds；
    //   · Release 同时释放 RT/相机/克隆/锚点/独立材质，幂等可重入。
    //
    // 25a 三项修复：
    //   · A2 独立材质实例——克隆 Renderer 的 sharedMaterial 与真玩家共享同一 Material 对象，真玩家相机阻挡
    //     fade（改 _Color/_SkinColor alpha）连带虚化克隆；改为 new Material(shared) 独立实例（SpiritPhantom
    //     GhostMaterial 同款口径），Release 时销毁零泄漏。
    //   · A3 补 Animator——玩家 humanoid 的 Animator 在 Player 根节点（Visual 下无），克隆 Visual 后需手动
    //     AddComponent<Animator> + 复制源玩家 controller/avatar，否则 _cloneAnim 为 null、路由回落打真玩家。
    //   · A4 拖拽旋转——IDragHandler 绕锚点轨道旋转相机（水平 yaw 环绕 360、垂直 pitch 钳 ±60），看前后左右。
    // ================================================================================================
    public sealed class PreviewCloneRig : MonoBehaviour, IDragHandler
    {
        private const int PreviewLayer = 31;
        private const float DragDegPerPixel = 0.35f;
        private const float SpinDegPerSecond = 90f;   // A4：长按持续旋转速度（度/秒）

        private RawImage _image;
        private Player _sourcePlayer;
        private GameObject _anchor;
        private GameObject _clone;
        private Animator _cloneAnim;
        private RenderTexture _rt;
        private Camera _cam;
        private GameObject _camObj;
        private float _nextTick;
        private bool _released;

        // A4：预览旋转轨道角（yaw 水平环绕、pitch 垂直俯仰钳制）
        private float _yaw;
        private float _pitch;
        private int _spinDir; // -1 左旋持续、0 停、+1 右旋持续

        private readonly List<Renderer> _rendererScratch = new List<Renderer>(64);
        private readonly List<Material> _ownedMaterials = new List<Material>(64);

        // M8-演出精校（动作循环单）：冻结帧预览 + 完整引导预览。
        // Animator.speed 所有权铁律：只在预览克隆体 Animator（_cloneAnim）上写 speed——真玩家本体/
        // 攻击期 speed 由 DdBuffs 单一合成器所有，本类永不触碰（既有教训）。
        private float _frozenSpeed = 1f;
        private bool _frozen;
        private bool _previewActive;
        private DdAnimClipPlan _previewPlan;
        private int _previewPhase;   // 0 起手 / 1 循环段 / 2 结束自然回落
        private int _previewLoops;
        private float _previewUntil;
        private float _previewHoldUntil;

        /// <summary>克隆体是否可路由播动画（SharedAnimRouter 路由前判定，非生命周期语义）。27b A3：controller 缺失亦判不可播，避免路由误判 Clone 后回落真玩家。</summary>
        public bool IsRoutableAnim { get { return !_released && _clone != null && _cloneAnim != null && _cloneAnim.runtimeAnimatorController != null; } }

        /// <summary>克隆体 Animator（预览存活时供 SharedAnimRouter 打动画）。</summary>
        public Animator CloneAnimator { get { return _cloneAnim; } }

        public bool HasActiveRenderTexture { get { return !_released && _rt != null && _rt.IsCreated() && _cam != null; } }

        /// <summary>创建并初始化预览装配（挂在 RawImage 所在 GameObject 上）。</summary>
        public static PreviewCloneRig Create(RawImage image, Player player)
        {
            if (image == null) return null;
            var rig = image.gameObject.AddComponent<PreviewCloneRig>();
            rig.Init(image, player);
            return rig;
        }

        /// <summary>初始化/重建（打开 forge 时调用）：释放旧克隆后从当前玩家快照重建，装备换装重开即同步。</summary>
        public void Init(RawImage image, Player player)
        {
            _image = image;
            _sourcePlayer = player;
            _released = false;
            _nextTick = 0f;
            _yaw = 0f;
            _pitch = 0f;
            _spinDir = 0;
            _frozen = false;
            _frozenSpeed = 1f;
            _previewActive = false;
            RebuildClone();
        }

        void Update()
        {
            // A4：长按 < > 持续旋转（按住不放逐帧转 yaw）
            if (_spinDir != 0 && !_released && _clone != null)
            {
                Rotate(_spinDir * SpinDegPerSecond * Time.unscaledDeltaTime, 0f);
            }
            TickFullPreview();
            TickPreview();
        }

        /// <summary>A4：开始长按持续旋转（dir=-1 左 / +1 右）。</summary>
        public void StartSpin(int dir)
        {
            if (_released) return;
            _spinDir = dir;
            _nextTick = 0f;
        }

        /// <summary>A4：停止长按旋转（仅当当前方向匹配，避免双按钮交叉误停）。</summary>
        public void StopSpin(int dir)
        {
            if (_spinDir == dir) _spinDir = 0;
        }

        /// <summary>拖拽旋转预览（A4）：水平拖绕 Y 轴，垂直拖绕 X 轴俯仰；立即重渲染一帧。</summary>
        public void OnDrag(PointerEventData eventData)
        {
            if (_released || _clone == null) return;
            Rotate(eventData.delta.x * DragDegPerPixel, -eventData.delta.y * DragDegPerPixel);
        }

        /// <summary>旋转轨道角（deltaYaw 水平、deltaPitch 垂直），角度钳制/环绕契约在 ForgePreviewRules。</summary>
        public void Rotate(float deltaYawDeg, float deltaPitchDeg)
        {
            _yaw = ForgePreviewRules.WrapPreviewYaw(_yaw + deltaYawDeg);
            _pitch = ForgePreviewRules.ClampPreviewPitch(_pitch + deltaPitchDeg);
            _nextTick = 0f;
        }

        /// <summary>A4：单击 < > 旋转一步（yaw 固定步进，单源 ForgePreviewRules.StepYaw）。</summary>
        public void RotateStep(int dir)
        {
            _yaw = ForgePreviewRules.StepYaw(_yaw, dir);
            _nextTick = 0f;
        }

        /// <summary>节流渲染一帧预览（0.15s）；forge 关闭/克隆缺失时早退。</summary>
        public void TickPreview()
        {
            if (_released) return;
            if (_clone == null || _anchor == null) return;
            if (_image == null || !_image.gameObject.activeInHierarchy) return;
            if (Time.unscaledTime < _nextTick) return;
            _nextTick = Time.unscaledTime + CharSheetLayoutRules.PreviewCameraParams.RefreshIntervalSeconds;
            try
            {
                EnsureCamera();
                PositionCamera();
                ApplyUvAspect();
                if (_cam != null && _rt != null)
                {
                    _cam.targetTexture = _rt;
                    if (_image.texture != _rt) _image.texture = _rt;
                    _cam.Render();
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[SkillForge] preview tick failed: " + e.Message);
            }
        }

        // ============================================================================================
        // M8-演出精校（动作循环单）：冻结帧预览 + 完整引导预览（全部只打克隆体，绝不回落真玩家）。
        // ============================================================================================

        /// <summary>
        /// 冻结帧预览：克隆体 Animator 切入 state 的归一化时间 t 并 speed=0（Animator.Play(state, 0, t)）。
        /// 铁律：只在克隆体 Animator 上写 speed；克隆缺失/不可路由/状态不存在返回 false（调用方置灰，
        /// 绝不回落真玩家——试放零侵扰边界 §4）。拖柄/进度条实时刷新立即推一帧渲染。
        /// </summary>
        public bool FreezeAt(string stateName, float t)
        {
            if (!IsRoutableAnim) return false;
            if (string.IsNullOrEmpty(stateName)) return false;
            try
            {
                if (!_cloneAnim.HasState(0, Animator.StringToHash(stateName))) return false;
                EndFullPreview(); // 冻结前结束完整引导预览，防两套调度互相踩踏
                if (!_frozen)
                {
                    _frozenSpeed = _cloneAnim.speed;
                    _frozen = true;
                }
                _cloneAnim.Play(stateName, 0, ClampNorm(t));
                _cloneAnim.speed = 0f;
                _nextTick = 0f;
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[SkillForge] freeze preview failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// 退出冻结预览：speed 复位 + Animator.Rebind 回控制器默认态（=常态站姿，不猜状态名），防残留卡帧。幂等。
        /// </summary>
        public void EndFreeze()
        {
            bool wasFrozen = _frozen;
            _frozen = false;
            if (_cloneAnim == null) return;
            try
            {
                if (wasFrozen) _cloneAnim.speed = _frozenSpeed;
                _cloneAnim.Rebind();
                _nextTick = 0f;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[SkillForge] end freeze preview failed: " + e.Message);
            }
        }

        /// <summary>
        /// 完整引导预览：起手 0→a 一次 → 循环 [a,b] FullPreviewLoopRounds 轮 → 结束自然回落（hold: 起手到冻结点后定格展示）。
        /// 复用 DdAnimClipPlan 调度语义（与运行时 DdAnimClipRunner 同款判断），只打克隆体；
        /// 克隆缺失/不可路由/状态不存在返回 false（按钮置灰，绝不回落真玩家）。
        /// </summary>
        public bool StartFullPreview(DdAnimClipPlan plan)
        {
            if (!IsRoutableAnim || !plan.IsValid) return false;
            try
            {
                if (!_cloneAnim.HasState(0, Animator.StringToHash(plan.StateName))) return false;
                EndFullPreview();
                EndFreeze();
                _previewPlan = plan;
                _previewActive = true;
                _previewPhase = 0;
                _previewLoops = 0;
                _previewUntil = Time.unscaledTime + 12f; // 安全上限：自然回落失败也强制收尾
                _previewHoldUntil = 0f;
                _cloneAnim.speed = 1f;
                _cloneAnim.Play(plan.StateName, 0, 0f);
                _nextTick = 0f;
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[SkillForge] full preview failed: " + e.Message);
                return false;
            }
        }

        /// <summary>结束完整引导预览（幂等）：复位速度 + 回常态（防残留卡帧）。</summary>
        public void EndFullPreview()
        {
            if (!_previewActive) return;
            _previewActive = false;
            EndFreeze();
        }

        /// <summary>完整引导预览逐帧调度（Update 内调用，与 TickPreview 同帧序）。speed 触点统一走 _cloneAnim 字段（源码锁锚定）。</summary>
        private void TickFullPreview()
        {
            if (!_previewActive) return;
            if (_cloneAnim == null || _cloneAnim.runtimeAnimatorController == null) { EndFullPreview(); return; }
            if (Time.unscaledTime > _previewUntil) { EndFullPreview(); return; }

            var plan = _previewPlan;
            string state = plan.StateName;
            try
            {
                AnimatorStateInfo st = _cloneAnim.GetCurrentAnimatorStateInfo(0);
                bool inState = st.IsName(state);
                if (plan.Freezes)
                {
                    // hold：起手播到冻结点（StartNorm=HoldNorm）后 speed=0 定格展示，随后收尾回常态
                    if (!inState) { _cloneAnim.Play(state, 0, 0f); return; }
                    if (_previewPhase == 0)
                    {
                        if (st.normalizedTime >= plan.StartNorm)
                        {
                            _previewPhase = 1;
                            _cloneAnim.speed = 0f;
                            _previewHoldUntil = Time.unscaledTime + 1.2f;
                        }
                        return;
                    }
                    if (Time.unscaledTime >= _previewHoldUntil) EndFullPreview();
                    return;
                }

                // seg：起手 → 循环 N 轮 → 结束自然回落（循环判断与 DdAnimClipRunner 同口径）
                if (_previewPhase == 0)
                {
                    if (!inState) { _cloneAnim.Play(state, 0, 0f); return; }
                    if (st.normalizedTime >= plan.StartNorm)
                    {
                        _previewPhase = 1;
                        _cloneAnim.Play(state, 0, plan.StartNorm);
                    }
                }
                else if (_previewPhase == 1)
                {
                    float t = st.normalizedTime % 1f;
                    if (!inState || t > plan.EndNorm || t < plan.StartNorm - 0.05f)
                    {
                        _previewLoops++;
                        if (_previewLoops >= AnimLoopEditorRules.FullPreviewLoopRounds)
                        {
                            _previewPhase = 2; // 最后一轮放完不再回切：结束段自然播到状态退出
                        }
                        else
                        {
                            _cloneAnim.Play(state, 0, plan.StartNorm);
                        }
                    }
                }
                else
                {
                    if (!inState) EndFullPreview(); // 状态自然退出 = 回落完成，回常态
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[SkillForge] full preview tick failed: " + e.Message);
                EndFullPreview();
            }
        }

        private static float ClampNorm(float t)
        {
            if (float.IsNaN(t)) return 0f;
            if (t < 0f) return 0f;
            if (t > 1f) return 1f;
            return t;
        }

        /// <summary>在克隆体 Animator 上播放动作参数（trigger/bool 自判，禁猜名）；参数不存在返回 false。</summary>
        public bool PlayOnClone(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            var a = _cloneAnim;
            if (a == null || a.runtimeAnimatorController == null) return false;
            try
            {
                var ps = a.parameters;
                for (int i = 0; i < ps.Length; i++)
                {
                    if (ps[i] == null || ps[i].name != name) continue;
                    if (ps[i].type == AnimatorControllerParameterType.Trigger)
                    {
                        a.SetTrigger(name);
                        return true;
                    }
                    if (ps[i].type == AnimatorControllerParameterType.Bool)
                    {
                        a.SetBool(name, true);
                        return true;
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[SkillForge] preview anim failed: " + e.Message);
            }
            return false;
        }

        /// <summary>
        /// 从玩家 Visual 重建克隆：非激活暂存父节点挂起 Awake（防 CharacterAnimEvent.Awake NRE）→
        /// Instantiate → PrepareClone（剥事件/脚步/碰撞体/刚体，静音）→ 补 Animator（A3）→ 激活 → 挂隐藏锚点 →
        /// 强制启用 Renderer + 独立材质（A2）+ 切层 31 + SkinnedMesh 离屏更新 → Animator 推一帧刷 bounds。
        /// </summary>
        private void RebuildClone()
        {
            DestroyClone();
            ClearOwnedMaterials();
            if (_sourcePlayer == null || _sourcePlayer.transform == null) return;

            var vis = _sourcePlayer.transform.Find("Visual");
            if (vis == null)
            {
                DouluoPlugin.Log.LogWarning("[SkillForge] preview: no Visual on player");
                return;
            }

            // 源玩家 Animator（Player 根节点；Visual 下通常无 Animator）
            var srcAnim = _sourcePlayer.GetComponentInChildren<Animator>();

            // 隐藏锚点：玩家正前方上空（同 zone 不被剔除，且不落主相机视野）
            _anchor = new GameObject("dd_forge_preview_anchor");
            _anchor.transform.position = _sourcePlayer.transform.position
                + _sourcePlayer.transform.forward * 16f + Vector3.up * 60f;
            _anchor.transform.rotation = _sourcePlayer.transform.rotation;

            GameObject staging = new GameObject("dd_forge_preview_staging");
            staging.SetActive(false);
            try
            {
                var clone = UnityEngine.Object.Instantiate(vis.gameObject, staging.transform);
                clone.name = "dd_forge_preview_clone";

                DdTrueFormAnimDriver.PrepareClone(clone);

                // A2（26a）：移除克隆的 LODGroup——Valheim 相机贴脸 fade 走 SetVisible→LODGroup.localReferencePoint
                // 极远→LOD cull（非材质 alpha，故 25a 独立材质未治住）。预览相机距离固定不需 LOD，移除后 Renderer 恒渲染。
                if (ForgePreviewRules.ShouldStripPreviewLodGroup())
                {
                    var lodGroups = clone.GetComponentsInChildren<LODGroup>(true);
                    for (int i = 0; i < lodGroups.Length; i++)
                    {
                        if (lodGroups[i] != null) UnityEngine.Object.DestroyImmediate(lodGroups[i]);
                    }
                }

                // A3：玩家 humanoid Animator 在根不在 Visual，克隆 Visual 后手动补 Animator 驱动骨骼（staging 非激活，AddComponent 安全）
                _cloneAnim = clone.GetComponentInChildren<Animator>(true);
                if (_cloneAnim == null && srcAnim != null)
                {
                    _cloneAnim = clone.AddComponent<Animator>();
                    _cloneAnim.runtimeAnimatorController = srcAnim.runtimeAnimatorController;
                    _cloneAnim.avatar = srcAnim.avatar;
                }

                staging.SetActive(true);

                clone.transform.SetParent(_anchor.transform, false);
                clone.transform.localPosition = Vector3.zero;
                clone.transform.localRotation = Quaternion.identity;
                // 26a A2 缩放兜底：玩家 humanoid Visual 正常 localScale 恒为 1，fade 缩小时 Instantiate 会继承小缩放；
                // 强制重置 1（兽化/真身放大在 Player 根节点不在 Visual，不受影响），保证抬头看天预览仍是正常尺寸。
                clone.transform.localScale = Vector3.one;

                ForceRenderers(clone);
                SettleAnimator();

                _clone = clone;
            }
            finally
            {
                if (staging != null) UnityEngine.Object.Destroy(staging);
            }
        }

        /// <summary>
        /// 强制启用全部 Renderer + 独立材质实例（A2 防真玩家 fade 连带）+ 切专用层 31 + SkinnedMesh 离屏更新。
        /// 真身 HidePlayerVisuals 已关仍强制显示。
        /// </summary>
        private void ForceRenderers(GameObject clone)
        {
            if (clone == null) return;
            clone.GetComponentsInChildren<Renderer>(true, _rendererScratch);
            for (int i = 0; i < _rendererScratch.Count; i++)
            {
                var r = _rendererScratch[i];
                if (r == null) continue;
                if (!ForgePreviewRules.IncludeRendererForPreview(r is ParticleSystemRenderer, r.gameObject.activeInHierarchy))
                {
                    continue;
                }
                if (ForgePreviewRules.ForcePreviewRendererEnabled())
                {
                    r.enabled = true;
                }
                if (r.gameObject.layer != PreviewLayer) r.gameObject.layer = PreviewLayer;

                // A2：独立材质实例——克隆与真玩家共享 sharedMaterial 时，fade 会连带虚化克隆；new Material 副本隔离。
                var shared = r.sharedMaterials;
                if (shared != null && shared.Length > 0)
                {
                    var inst = new Material[shared.Length];
                    for (int m = 0; m < shared.Length; m++)
                    {
                        if (shared[m] != null)
                        {
                            inst[m] = new Material(shared[m]);
                            _ownedMaterials.Add(inst[m]);
                        }
                        else
                        {
                            inst[m] = null;
                        }
                    }
                    r.sharedMaterials = inst;
                }

                var smr = r as SkinnedMeshRenderer;
                if (smr != null) smr.updateWhenOffscreen = true;
            }
            _rendererScratch.Clear();
        }

        /// <summary>原生 Animator 关 RootMotion + AlwaysAnimate + 推一帧让 SkinnedMesh bounds 从 bind pose 刷到 idle 站姿。</summary>
        private void SettleAnimator()
        {
            if (_cloneAnim == null) return;
            _cloneAnim.applyRootMotion = false;
            _cloneAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            if (_cloneAnim.runtimeAnimatorController != null)
            {
                try { _cloneAnim.Update(0.1f); }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("[SkillForge] preview animator settle failed: " + e.Message); }
            }
        }

        private void EnsureCamera()
        {
            if (_camObj != null) return;
            _camObj = new GameObject("DdForgePreviewCam");
            _cam = _camObj.AddComponent<Camera>();
            _cam.enabled = false; // 只手动 Render，绝不进渲染管线
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = DdUiKit.K(new Color32(0x16, 0x1A, 0x1D, 0xFF));
            _cam.allowHDR = false;
            _cam.allowMSAA = false;
            _cam.useOcclusionCulling = false;
            _cam.cullingMask = 1 << PreviewLayer;

            EnsureRt();
            if (_rt != null) _cam.targetTexture = _rt;
        }

        private void EnsureRt()
        {
            if (_rt != null) return;
            _rt = new RenderTexture(
                CharSheetLayoutRules.PreviewCameraParams.RenderWidth,
                CharSheetLayoutRules.PreviewCameraParams.RenderHeight,
                24, RenderTextureFormat.ARGB32);
            _rt.name = "dd_forge_preview_rt";
            _rt.Create();
        }

        // 摆在克隆体前方回看；A4 绕锚点轨道旋转（yaw 水平环绕、pitch 垂直俯仰）；体型放大按 ComputePreviewPose 等比放远不裁切
        private void PositionCamera()
        {
            if (_camObj == null || _cam == null || _anchor == null || _clone == null) return;
            float scaleY = _clone.transform.lossyScale.y;
            var pose = CharSheetLayoutRules.ComputePreviewPose(scaleY);
            Quaternion orbit = Quaternion.Euler(_pitch, _yaw, 0f);
            Vector3 dir = orbit * _anchor.transform.forward;
            Vector3 pos = _anchor.transform.position + dir * pose.Distance + Vector3.up * pose.Height;
            Vector3 look = _anchor.transform.position + Vector3.up * pose.LookTargetHeight;
            _camObj.transform.position = pos;
            _camObj.transform.rotation = Quaternion.LookRotation(look - pos);
            _cam.fieldOfView = pose.FieldOfView;
            _cam.nearClipPlane = pose.NearClip;
            _cam.farClipPlane = pose.FarClip;
        }

        // 保持 384×576 渲染纹理在 240×340 预览卡比例下人物等比不压扁
        private void ApplyUvAspect()
        {
            if (_image == null) return;
            Rect r = _image.rectTransform.rect;
            if (r.width <= 1f || r.height <= 1f) return;
            float imgAspect = r.width / r.height;
            float rtAspect = (float)CharSheetLayoutRules.PreviewCameraParams.RenderWidth
                / CharSheetLayoutRules.PreviewCameraParams.RenderHeight;
            if (Mathf.Abs(imgAspect - rtAspect) < 0.005f)
            {
                _image.uvRect = new Rect(0f, 0f, 1f, 1f);
            }
            else if (imgAspect < rtAspect)
            {
                float w = imgAspect / rtAspect;
                _image.uvRect = new Rect((1f - w) * 0.5f, 0f, w, 1f);
            }
            else
            {
                float h = rtAspect / imgAspect;
                _image.uvRect = new Rect(0f, (1f - h) * 0.5f, 1f, h);
            }
        }

        /// <summary>释放全部预览资源：RawImage.texture 置空、相机 targetTexture 置空、Destroy 相机/RT/克隆/锚点/独立材质（零泄漏）。幂等。</summary>
        public void Release()
        {
            _released = true;
            _nextTick = 0f;
            _spinDir = 0;
            _rendererScratch.Clear();
            if (_image != null) _image.texture = null;
            if (_cam != null) _cam.targetTexture = null;
            if (_camObj != null)
            {
                UnityEngine.Object.Destroy(_camObj);
                _camObj = null;
                _cam = null;
            }
            if (_rt != null)
            {
                if (RenderTexture.active == _rt) RenderTexture.active = null;
                _rt.Release();
                UnityEngine.Object.Destroy(_rt);
                _rt = null;
            }
            DestroyClone();
            ClearOwnedMaterials();
            _cloneAnim = null;
        }

        private void DestroyClone()
        {
            if (_clone != null)
            {
                UnityEngine.Object.Destroy(_clone);
                _clone = null;
            }
            if (_anchor != null)
            {
                UnityEngine.Object.Destroy(_anchor);
                _anchor = null;
            }
        }

        private void ClearOwnedMaterials()
        {
            for (int i = 0; i < _ownedMaterials.Count; i++)
            {
                if (_ownedMaterials[i] != null) UnityEngine.Object.Destroy(_ownedMaterials[i]);
            }
            _ownedMaterials.Clear();
        }

        void OnDisable()
        {
            if (!_released) Release();
        }

        void OnDestroy()
        {
            if (!_released) Release();
        }
    }
}
