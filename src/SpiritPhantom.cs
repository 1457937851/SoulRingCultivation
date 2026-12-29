using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // 武魂拟态（虚影替身）宿主层 —— M7-05 切片一 + 切片二：事件驱动生命周期 + 怪物音效 + 防重叠节流。
    //
    // 切片一已落地：
    //   - 开魂亮相：克隆 SpiritPrefab.Visual → PrepareClone 剥离 → 按 PhantomRules 锚点挂玩家身后；
    //   - 幽灵材质：单色半透剪影（剥贴图 + tint + alpha 随状态机渐入渐出），不隐藏玩家；
    //   - 状态机 FadeIn(0.5s) → Hold(默认 0.7s 可配，切片十e：从扩大完成起算) → FadeOut(0.8s)；激活期再触发只刷新 Hold，绝不实例化第二个；
    //   - 统一驱动管理器（单个 MonoBehaviour 驱动全部虚影，禁逐实例 Update）；
    //   - 关魂/死亡/真身切换清除（幂等）。
    //
    // 切片二本片新增：
    //   - 开魂吼叫：BeastForm.Enter 亮相时播放该怪物原版吼叫/idle 音效（运行时引用克隆体 AudioSource clip，零新资源零改原版）；
    //   - 防重叠（硬口径）：每玩家单 AudioSource 同时最多一个 clip；叫声最小间隔节流（默认 0.8s 可配，窗口内跳过叫声）；
    //   - M7-05 精修 r1：通用仪式声 morph_partial.wav 已让位（开魂只播怪物本体吼叫），M7-06 卫生债清理删除该孤儿 wav。
    //
    // 切片三/06（不在本片）：魂环浮起、远端玩家虚影重建、逐技能动画/音效语义映射、全彩半透。
    // 切片十c：删魂技触发虚影——放魂技只动魂环、不再显现虚影（虚影仅开魂 U 一次性亮相；DdSkillCastVisual RPC 保留供魂环远端同步）。
    // 公开 API：Show(soulId)（开魂亮相+吼叫）/ Dismiss / ResetAll。
    public static class SpiritPhantom
    {
        public const float FadeInSeconds = 0.5f;
        public const float FadeOutSeconds = 0.8f;

        // 三态配置：parts | phantom | both（本地玩家自身表现；远端渲染统一新语义「无部件+染色+放大+虚影」，不受本地 mode 影响）。
        // 切片五：mode 决策收口至 PhantomRules 纯函数（NormalizeMode/ModeShowsPhantom/ModeShowsParts，离线单测覆盖）。
        public static string CurrentMode
        {
            get
            {
                return DouluoPlugin.CfgSpiritPhantomMode != null ? DouluoPlugin.CfgSpiritPhantomMode.Value : "both";
            }
        }

        // 是否显现虚影：phantom/both 显现，parts 不显现。
        public static bool Enabled
        {
            get { return PhantomRules.ModeShowsPhantom(CurrentMode); }
        }

        // 满尺寸驻留秒数（本地配置，越界自动收敛到 [0.1, 30]；切片十e：从扩大完成起算，区间口径 0.5~0.8s）
        public static float HoldSeconds
        {
            get
            {
                if (DouluoPlugin.CfgPhantomHoldSeconds == null) return PhantomRules.DefaultHoldSeconds;
                return Mathf.Clamp(DouluoPlugin.CfgPhantomHoldSeconds.Value, 0.1f, 30f);
            }
        }

        // 虚影叫声音量（本地配置，越界收敛到 [0, 1]）
        public static float PhantomVolume
        {
            get
            {
                if (DouluoPlugin.CfgPhantomVolume == null) return PhantomRules.DefaultPhantomVolume;
                return Mathf.Clamp(DouluoPlugin.CfgPhantomVolume.Value, 0f, 1f);
            }
        }

        // 叫声最小间隔（本地配置，负值视为不节流）
        public static float SoundThrottleSeconds
        {
            get
            {
                if (DouluoPlugin.CfgPhantomSoundThrottleSeconds == null) return PhantomRules.DefaultSoundThrottleSeconds;
                return Mathf.Max(0f, DouluoPlugin.CfgPhantomSoundThrottleSeconds.Value);
            }
        }

        // 虚影目标 alpha（单一全局变量驱动，随生命周期渐变乘算；本地配置，越界收敛到 [0.05, 1.0]）
        // 切片八：默认 0.40→0.60；切片十b2：0.60→0.50（原版颜色真透明后更透，cfg 可调）。
        public static float PhantomAlpha
        {
            get
            {
                if (DouluoPlugin.CfgPhantomAlpha == null) return 0.50f;
                return Mathf.Clamp(DouluoPlugin.CfgPhantomAlpha.Value, 0.05f, 1.0f);
            }
        }

        // 切片九：材质覆盖 A/B 开关（默认 true）。false 时 Spawn 跳过 GhostMaterial.Apply，保留原版材质
        // 仅挂生命周期/锚点（不写 alpha/贴图/tint），用于渲染根因定位（近纯白/侧视全灭疑似材质覆盖所致）。
        public static bool MaterialOverride
        {
            get
            {
                if (DouluoPlugin.CfgPhantomMaterialOverride == null) return true;
                return DouluoPlugin.CfgPhantomMaterialOverride.Value;
            }
        }

        // 切片十b：透明主体 shader 强制备胎开关（默认 false=auto Standard 优先）。
        // true 时 GhostMaterial 强制走 Sprites/Default 备胎（真 alpha 混合写死天然 alpha），供 A/B 诊断。
        public static bool PhantomForceFallbackShader
        {
            get
            {
                if (DouluoPlugin.CfgPhantomForceFallbackShader == null) return false;
                return DouluoPlugin.CfgPhantomForceFallbackShader.Value;
            }
        }

        // 切片十d：小型兽放大系数（[虚影视觉] 小型兽放大系数，默认 3.0）。worldH = 玩家参考身高 × 此值。
        // 只对 nativeH < 玩家参考身高的小型兽生效（Boss/大型兽恒原大）；越界收敛到 [0.1, 20]（下限防除零/负缩放，上限防手滑误设）。
        public static float SmallBeastFactor
        {
            get
            {
                if (DouluoPlugin.CfgPhantomSmallBeastPlayerFactor == null) return PhantomRules.SmallBeastPlayerFactor;
                return Mathf.Clamp(DouluoPlugin.CfgPhantomSmallBeastPlayerFactor.Value, 0.1f, 20f);
            }
        }

        private static SpiritPhantomDriver s_driver;
        // 切片三：远端玩家开魂边沿追踪（SoulActive false→true 才重建亮相，避免逐 tick 刷新驻留导致永不消散）
        private static readonly Dictionary<int, bool> s_remoteSoulSeen = new Dictionary<int, bool>();

        // ---------- M7-05 齿轮：每兽声音/pose 选择目录（懒建缓存，UI 列表 + ZDO 索引导出共用） ----------
        private static readonly Dictionary<string, PhantomChoiceList> s_choiceLists = new Dictionary<string, PhantomChoiceList>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> s_choiceListBuilt = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 供 UI 齿轮面板枚举的真实名表（排序后，跨端确定性一致；无映射/采集失败返回空表）。
        public static IReadOnlyList<string> ChoiceClipNames(string soulId)
        {
            PhantomChoiceList l = GetChoiceList(soulId);
            return l != null ? l.ClipNames : (IReadOnlyList<string>)Array.Empty<string>();
        }

        public static IReadOnlyList<string> ChoiceTriggerNames(string soulId)
        {
            PhantomChoiceList l = GetChoiceList(soulId);
            return l != null ? l.TriggerNames : (IReadOnlyList<string>)Array.Empty<string>();
        }

        // 本地 json 名字 → 排序名表索引 → ZDO 字节（0=自动）。供 CoopSyncManager 写端调用（缓存 O(1)）。
        public static int ChoiceSndWireByte(string soulId)
        {
            PhantomChoice c = PhantomChoiceStore.Get(soulId);
            if (c.IsAutoSnd) return PhantomChoiceCodec.AutoWireByte;
            PhantomChoiceList l = GetChoiceList(soulId);
            int idx = PhantomChoiceCodec.IndexInList(l != null ? l.ClipNames : null, c.SndName);
            return PhantomChoiceCodec.EncodeIndex(idx);
        }

        public static int ChoicePoseWireByte(string soulId)
        {
            PhantomChoice c = PhantomChoiceStore.Get(soulId);
            if (c.IsAutoPose) return PhantomChoiceCodec.AutoWireByte;
            PhantomChoiceList l = GetChoiceList(soulId);
            int idx = PhantomChoiceCodec.IndexInList(l != null ? l.TriggerNames : null, c.PoseName);
            return PhantomChoiceCodec.EncodeIndex(idx);
        }

        private static PhantomChoiceList GetChoiceList(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return null;
            PhantomChoiceList l;
            if (s_choiceLists.TryGetValue(soulId, out l)) return l;
            if (s_choiceListBuilt.Contains(soulId)) return null; // 已建过且为空（无映射/采集失败）
            l = BuildChoiceList(soulId);
            s_choiceListBuilt.Add(soulId);
            if (l != null) s_choiceLists[soulId] = l;
            return l;
        }

        // 目录条目：排序后名表（跨端确定性）+ 名字→clip 引用（零拷贝）。
        private sealed class PhantomChoiceList
        {
            public string[] ClipNames;
            public string[] TriggerNames;
            public Dictionary<string, AudioClip> ClipsByName;
        }

        // 从原始 prefab 枚举真实 clip 集 + 攻击 trigger 集，各自 Ordinal 排序（跨端同 prefab 枚举确定性一致）。
        private static PhantomChoiceList BuildChoiceList(string soulId)
        {
            string prefabName = BeastFormRules.SpiritPrefab(soulId);
            if (string.IsNullOrEmpty(prefabName)) return null;
            var znet = ZNetScene.instance;
            if (znet == null) return null;
            var prefab = znet.GetPrefab(prefabName);
            if (prefab == null) return null;
            var vis = prefab.transform.Find("Visual");
            if (vis == null) return null;

            var byName = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);
            var names = new List<string>();
            PhantomState.CollectAudioClips(prefab, byName, names);
            string[] clipNames = names.ToArray();
            Array.Sort(clipNames, StringComparer.Ordinal);

            // 声音目录同隐患核实：clip 采集走 GetComponentsInChildren<AudioSource/ZSFX>(true)（含未激活子节点），
            // 原始 prefab 即可读到，与 spawn BuildVoice 口径一致，无「未激活读空」隐患。
            // trigger 目录必须从激活克隆读（原始 prefab Visual 的 Animator 未激活时 parameters 为空，
            // 端内 B08/S04 实证 spawn 从激活克隆取到 attack/attack_bite），故此处临时实例化+激活+读+销毁。
            string[] triggerNames = PhantomState.CollectAttackTriggerNamesFromActiveClone(vis);

            return new PhantomChoiceList { ClipNames = clipNames, TriggerNames = triggerNames, ClipsByName = byName };
        }

        /// <summary>开魂亮相：无虚影则创建，已有虚影则刷新驻留（换 soul 重建）。mode=parts 时无操作。</summary>
        public static void Show(string soulId)
        {
            if (!Enabled) return;
            if (string.IsNullOrEmpty(soulId)) return;
            var p = Player.m_localPlayer;
            if (p == null || p.IsDead()) return;
            // 真身激活时玩家视觉被完整怪物替换，虚影不叠加（真身切换清除）
            if (BeastMorph.TrueActive) return;

            EnsureDriver();
            if (s_driver == null) return;

            int pid = p.GetInstanceID();
            PhantomState st;
            if (s_driver.TryGet(pid, out st) && st != null)
            {
                if (string.Equals(st.SoulId, soulId, StringComparison.Ordinal))
                {
                    st.RefreshHold();
                    return;
                }
                s_driver.Dismiss(pid);
            }
            // M7-05 齿轮：本地玩家用自己的选择（本地 json → 字节）；远端玩家由 SyncRemote 用 ZDO 字节。
            int sndByte = ChoiceSndWireByte(soulId);
            int poseByte = ChoicePoseWireByte(soulId);
            s_driver.Spawn(p, soulId, sndByte, poseByte);
            // 开魂亮相：新虚影首次现身播放所选（或自动）吼叫/idle 音效
            if (s_driver.TryGet(pid, out st) && st != null) st.PlayRoar();
        }

        /// <summary>关魂/死亡/真身切换清除（幂等，无虚影时不报错）。</summary>
        public static void Dismiss()
        {
            if (s_driver == null) return;
            var p = Player.m_localPlayer;
            if (p == null) return;
            s_driver.Dismiss(p.GetInstanceID());
        }

        // 切片三：远端玩家虚影重建（零新 ZDO 键，复用 soulId/visScale/tint 既有同步）。
        // 远端开魂（SoulActive false→true 边沿）本地重建虚影亮相（外观 only，不播叫声避免双端叠音）；
        // 远端关魂/真身/阵亡清除。魂技触发的远端虚影显现依赖魂技释放同步（本片不新增 RPC，现状与建议见报告）。
        public static void SyncRemote(Player player, PlayerVisualState state)
        {
            if (!Enabled) return;
            if (player == null) return;
            if (player == Player.m_localPlayer) return; // 本地玩家走 Show
            int pid = player.GetInstanceID();

            // 真身（MorphMode>=2）时玩家视觉被怪物替换，虚影不叠加；死亡亦不显示
            bool want = state != null && state.SoulActive
                && !string.IsNullOrEmpty(state.SoulId)
                && state.MorphMode < 2
                && !player.IsDead();

            bool seen;
            s_remoteSoulSeen.TryGetValue(pid, out seen);

            if (want && !seen)
            {
                // 开魂边沿：本地重建远端虚影亮相（Spawn 内部对无 SpiritPrefab 映射的器武魂返回 null，自然 no-op）。
                // M7-05 齿轮：远端播「施放者所选」声音/pose（ZDO 字节），改「远端不播声」为「远端播施放者所选声」；
                // 防双端叠音口径：本地玩家走 Show 播自己的、远端玩家走此处播别人的（本地玩家已被上面 return 排除）。
                EnsureDriver();
                if (s_driver != null)
                {
                    s_driver.Spawn(player, state.SoulId, state.SndByte, state.PoseByte);
                    PhantomState remoteSt;
                    if (s_driver.TryGet(pid, out remoteSt) && remoteSt != null) remoteSt.PlayRoar();
                }
            }
            s_remoteSoulSeen[pid] = want;

            if (!want)
            {
                EnsureDriver();
                if (s_driver != null) s_driver.Dismiss(pid);
            }
        }

        /// <summary>清场全部虚影（换世界/调试命令）。</summary>
        public static void ResetAll()
        {
            if (s_driver != null)
            {
                s_driver.DismissAll();
                UnityEngine.Object.Destroy(s_driver.gameObject);
            }
            s_driver = null;
            s_remoteSoulSeen.Clear();
        }

        private static void EnsureDriver()
        {
            if (s_driver != null) return;
            var go = new GameObject("DouluoDalu_SpiritPhantomDriver");
            UnityEngine.Object.DontDestroyOnLoad(go);
            s_driver = go.AddComponent<SpiritPhantomDriver>();
        }

        // 切片九：单 Renderer 渲染诊断读数（只读快照，dd_phantom 探针格式化用）
        public readonly struct PhantomRendererInfo
        {
            public readonly string Name;      // Renderer 所在 GameObject 名
            public readonly bool Visible;     // Renderer.isVisible（本帧是否被任一相机可见，含视锥剔除）
            public readonly string Shader;    // 首材质 shader 名
            public readonly int Queue;        // 首材质 renderQueue
            public readonly float ColA;       // 首材质 _Color.a（-1=无 _Color 属性）
            public readonly float SkinA;      // 首材质 _SkinColor.a（-1=无 _SkinColor 属性）
            public readonly bool Emission;    // 首材质 _EMISSION keyword 开/关
            public readonly Vector3 BoundsCenter; // Renderer 世界包围盒中心
            public readonly Vector3 BoundsSize;   // Renderer 世界包围盒尺寸

            public PhantomRendererInfo(string name, bool visible, string shader, int queue,
                float colA, float skinA, bool emission, Vector3 center, Vector3 size)
            {
                Name = name;
                Visible = visible;
                Shader = shader;
                Queue = queue;
                ColA = colA;
                SkinA = skinA;
                Emission = emission;
                BoundsCenter = center;
                BoundsSize = size;
            }
        }

        // dd_phantom 探针返回的单玩家虚影读数（只读快照，供控制台命令格式化输出）
        public readonly struct PhantomProbeInfo
        {
            public readonly string PlayerName;
            public readonly string SoulId;
            public readonly string Phase;        // 渐入/驻留/渐出
            public readonly float Alpha;         // 状态机 alpha（0..1）
            public readonly float FinalAlpha;    // 最终应用 alpha（含相机因子×目标 alpha）
            public readonly float MatAlpha;      // 切片八：首个幽灵材质 _Color.a（同帧取证；-1=无可用材质）
            public readonly float CamDistance;   // 相机到包围盒中心距离（米，切片十f：root 语义变化 → 中心）
            public readonly float CamFactor;     // CameraAlphaFactor
            public readonly float AnchorX;       // 锚点世界坐标
            public readonly float AnchorY;
            public readonly float AnchorZ;
            public readonly float WorldHeight;   // 虚影世界高（bounds 高×k）
            public readonly float SpawnBottomY;  // 齿轮r5：姿态无关 spawn bounds 底边世界 Y（满尺寸口径，排除运行时动画漂移）
            public readonly float ScaleK;        // 缩放系数 k
            public readonly int PartsCount;      // 视觉部件数
            // 切片九：虚影根节点 + 前 3 个 Renderer 渲染诊断（渲染根因 A/B 定位，只读快照）
            public readonly bool RootActiveInHierarchy; // 虚影根节点 activeInHierarchy
            public readonly float RootScaleX;    // 虚影根节点 lossyScale
            public readonly float RootScaleY;
            public readonly float RootScaleZ;
            public readonly List<PhantomRendererInfo> Renderers; // 前 3 个 Renderer（非粒子）诊断

            public PhantomProbeInfo(string playerName, string soulId, string phase, float alpha, float finalAlpha,
                float matAlpha, float camDistance, float camFactor, Vector3 anchor, float worldHeight, float spawnBottomY,
                float scaleK, int partsCount, bool rootActive, Vector3 rootScale, List<PhantomRendererInfo> renderers)
            {
                PlayerName = playerName;
                SoulId = soulId;
                Phase = phase;
                Alpha = alpha;
                FinalAlpha = finalAlpha;
                MatAlpha = matAlpha;
                CamDistance = camDistance;
                CamFactor = camFactor;
                AnchorX = anchor.x;
                AnchorY = anchor.y;
                AnchorZ = anchor.z;
                WorldHeight = worldHeight;
                SpawnBottomY = spawnBottomY;
                ScaleK = scaleK;
                PartsCount = partsCount;
                RootActiveInHierarchy = rootActive;
                RootScaleX = rootScale.x;
                RootScaleY = rootScale.y;
                RootScaleZ = rootScale.z;
                Renderers = renderers;
            }
        }

        /// <summary>探针：返回每玩家虚影状态快照（空列表=当前无虚影）。dd_phantom 控制台命令读取。</summary>
        public static List<PhantomProbeInfo> Probe()
        {
            var list = new List<PhantomProbeInfo>();
            if (s_driver == null) return list;
            var states = s_driver.SnapshotStates();
            for (int i = 0; i < states.Count; i++)
            {
                var st = states[i];
                if (st == null || st.Clone == null) continue;
                string pname = st.Source != null ? st.Source.GetPlayerName() : "?";
                list.Add(new PhantomProbeInfo(
                    pname, st.SoulId, st.PhaseName, st.Alpha, st.FinalAlpha, st.MatAlpha,
                    st.CamDistance, st.CamFactor, st.AnchorWorldPos,
                    st.WorldHeight, st.SpawnBottomY, st.ScaleK, st.PartsCount,
                    st.RootActiveInHierarchy, st.RootLossyScale, st.RendererDiagnostics()));
            }
            return list;
        }

        // 精修r2：立即把新 override 作用到当前活跃虚影（soulId 大小写不敏感匹配；不匹配/无虚影则下次 Spawn 生效）。
        // 返回受影响的虚影数（命令层提示用）。只动满尺寸目标量，不重启状态机。
        public static int ApplyTuneToLive(string soulId, float dy, float scaleOverride)
        {
            if (string.IsNullOrEmpty(soulId) || s_driver == null) return 0;
            var states = s_driver.SnapshotStates();
            int n = 0;
            for (int i = 0; i < states.Count; i++)
            {
                var st = states[i];
                if (st == null || st.Clone == null) continue;
                if (!string.Equals(st.SoulId, soulId, StringComparison.OrdinalIgnoreCase)) continue;
                st.ApplyTune(dy, scaleOverride);
                n++;
            }
            return n;
        }

        // 包围盒实测（世界米口径）：多 Renderer 世界包围盒并集，返回中心 + 尺寸。
        // 切片七：缩放基轴选择需要全三维（四足按水平主尺寸、有翼按翼展），不再只看高度。
        // 切片十f：中心用于相机淡出度量（相机→中心距离）；尺寸.y 用于枢轴→包围盒底边对齐补偿（脚底落地）。
        private static bool MeasureBounds(GameObject go, out Vector3 center, out Vector3 size)
        {
            center = Vector3.zero;
            size = Vector3.zero;
            if (go == null) return false;
            var rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs == null || rs.Length == 0) return false;
            Bounds b = default(Bounds);
            bool has = false;
            for (int i = 0; i < rs.Length; i++)
            {
                if (rs[i] == null) continue;
                if (!has) { b = rs[i].bounds; has = true; }
                else b.Encapsulate(rs[i].bounds);
            }
            if (!has) return false;
            center = b.center;
            size = b.size;
            return true;
        }

        // 视觉部件数：非粒子 Renderer 数（剥离后、材质替换前的稳定计数，探针 parts 数口径）。
        private static int CountVisualParts(GameObject go)
        {
            if (go == null) return 0;
            var rs = go.GetComponentsInChildren<Renderer>(true);
            int n = 0;
            for (int i = 0; i < rs.Length; i++)
            {
                if (rs[i] == null || rs[i] is ParticleSystemRenderer) continue;
                n++;
            }
            return n;
        }

        // ---------- 切片十a：shader 探针 + 透明/rim 选型（只读，不改任何材质/渲染路径，10b 才接） ----------
        // 端内执行 dd_shaderprobe：枚举全部已加载 shader + Shader.Find 候选 + PhantomShaderResolver 选型。
        // 输出走 DouluoPlugin.Log（bridge 可读），结构化 [ShaderProbe] 行便于落盘提炼；控制台命令据此简短回显。

        // 候选名单（细案 §2.2 候选表，含非透明主体的信息性候选）
        private static readonly string[] s_shaderProbeCandidates = new string[]
        {
            "Standard",
            "Standard (Specular setup)",
            "Legacy Shaders/Transparent/Diffuse",
            "Legacy Shaders/Transparent/Bumped Diffuse",
            "Unlit/Transparent",
            "Sprites/Default",
            "Legacy Shaders/Particles/Additive",
            "Unlit/Color",
        };

        private static void LogShaderProbe(string msg)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[ShaderProbe] " + msg);
        }

        // Shader 无 HasProperty(string)（该 API 在 Material/MaterialPropertyBlock 上）；
        // shader 侧等价探测用 FindPropertyIndex >= 0（-1 = 不存在）。只读不改。
        private static bool ShaderHasProperty(Shader sh, string name)
        {
            if (sh == null || string.IsNullOrEmpty(name)) return false;
            try { return sh.FindPropertyIndex(name) >= 0; }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[ShaderProbe] prop check fail [" + name + "] " + e.Message); return false; }
        }

        // 单 shader → 探针记录（只读探测属性存在性，不改 shader 本身）
        private static ShaderProbeRecord BuildShaderRecord(Shader sh)
        {
            var r = new ShaderProbeRecord();
            if (sh == null) return r;
            r.Name = sh.name;
            r.HasSrcBlend = ShaderHasProperty(sh, "_SrcBlend");
            r.HasDstBlend = ShaderHasProperty(sh, "_DstBlend");
            r.HasZWrite = ShaderHasProperty(sh, "_ZWrite");
            r.HasColor = ShaderHasProperty(sh, "_Color");
            r.HasEmissionColor = ShaderHasProperty(sh, "_EmissionColor");
            r.HasFresnelFade = ShaderHasProperty(sh, "_FresnelFade");
            r.HasFresnelFadePower = ShaderHasProperty(sh, "_FresnelFadePower");
            r.HasEdgeGlow = ShaderHasProperty(sh, "_EdgeGlow");
            r.HasGlowColor = ShaderHasProperty(sh, "_GlowColor");
            r.HasGlowPower = ShaderHasProperty(sh, "_GlowPower");
            return r;
        }

        // 详查单 shader：属性表（数量 + 全属性名 + HasProperty 探测）两行落盘
        private static void DumpShaderDetail(string shaderName)
        {
            Shader sh;
            try { sh = Shader.Find(shaderName); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[ShaderProbe] detail [" + shaderName + "] find fail " + e.Message); return; }
            if (sh == null) { LogShaderProbe("detail [" + shaderName + "] null"); return; }

            int n;
            try { n = sh.GetPropertyCount(); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[ShaderProbe] detail [" + shaderName + "] propcount fail " + e.Message); return; }

            var names = new List<string>(n);
            for (int i = 0; i < n; i++)
            {
                try { names.Add(sh.GetPropertyName(i)); }
                catch (Exception e) { names.Add("?[" + i + "]"); DouluoPlugin.Log.LogWarning("[ShaderProbe] detail [" + shaderName + "] propname " + i + " fail " + e.Message); }
            }

            LogShaderProbe("detail [" + shaderName + "] props=" + n
                + " src=" + (ShaderHasProperty(sh, "_SrcBlend") ? 1 : 0)
                + " dst=" + (ShaderHasProperty(sh, "_DstBlend") ? 1 : 0)
                + " zwrite=" + (ShaderHasProperty(sh, "_ZWrite") ? 1 : 0)
                + " color=" + (ShaderHasProperty(sh, "_Color") ? 1 : 0)
                + " emission=" + (ShaderHasProperty(sh, "_EmissionColor") ? 1 : 0)
                + " fresnel=" + (ShaderHasProperty(sh, "_FresnelFade") ? 1 : 0)
                + " fresnelPower=" + (ShaderHasProperty(sh, "_FresnelFadePower") ? 1 : 0)
                + " edgeGlow=" + (ShaderHasProperty(sh, "_EdgeGlow") ? 1 : 0)
                + " glowColor=" + (ShaderHasProperty(sh, "_GlowColor") ? 1 : 0)
                + " glowPower=" + (ShaderHasProperty(sh, "_GlowPower") ? 1 : 0));
            LogShaderProbe("detail [" + shaderName + "] props=[" + string.Join("|", names.ToArray()) + "]");
        }

        /// <summary>dd_shaderprobe 探针：枚举全部已加载 shader + Shader.Find 候选 + resolver 选型。
        /// singleName 非空时只详查单个 shader（补查用），返回 null；全量模式返回 resolver 选型结果。
        /// 纯只读，不改任何材质/渲染路径。</summary>
        public static PhantomShaderSelection ShaderProbe(string singleName)
        {
            if (!string.IsNullOrEmpty(singleName))
            {
                LogShaderProbe("find [" + singleName + "] = " + (Shader.Find(singleName) != null ? "found" : "null"));
                DumpShaderDetail(singleName);
                return null;
            }

            var records = new List<ShaderProbeRecord>();
            var byName = new Dictionary<string, ShaderProbeRecord>(StringComparer.Ordinal);

            Shader[] all;
            try { all = Resources.FindObjectsOfTypeAll<Shader>(); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[ShaderProbe] enum fail " + e.Message); return PhantomShaderResolver.Resolve(records); }
            if (all == null) all = new Shader[0];

            for (int i = 0; i < all.Length; i++)
            {
                var r = BuildShaderRecord(all[i]);
                if (string.IsNullOrEmpty(r.Name)) continue;
                if (byName.ContainsKey(r.Name)) continue;
                byName[r.Name] = r;
                records.Add(r);
            }

            // 防爆量：全部已加载 shader 只输出 name 一行汇总
            LogShaderProbe("loaded count=" + records.Count);
            for (int i = 0; i < records.Count; i++)
            {
                LogShaderProbe("shader [" + records[i].Name + "]");
            }

            // 候选逐个 Shader.Find（found/null）；命中但未在枚举列表的补进 records
            for (int i = 0; i < s_shaderProbeCandidates.Length; i++)
            {
                string cname = s_shaderProbeCandidates[i];
                Shader found;
                try { found = Shader.Find(cname); }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("[ShaderProbe] find [" + cname + "] fail " + e.Message); continue; }
                LogShaderProbe("find [" + cname + "] = " + (found != null ? "found" : "null"));
                if (found != null && !byName.ContainsKey(cname))
                {
                    var r = BuildShaderRecord(found);
                    r.Name = cname;
                    byName[cname] = r;
                    records.Add(r);
                }
            }

            // 详查：候选命中 + 含透明/边缘光属性的 shader 输出全属性表
            for (int i = 0; i < records.Count; i++)
            {
                var r = records[i];
                bool isCandidate = Array.IndexOf(s_shaderProbeCandidates, r.Name) >= 0;
                bool hasTranspOrRim = r.HasSrcBlend || r.HasDstBlend || r.HasZWrite || r.HasColor
                    || r.HasEmissionColor || r.HasFresnelFade || r.HasFresnelFadePower
                    || r.HasEdgeGlow || r.HasGlowColor || r.HasGlowPower;
                if (isCandidate || hasTranspOrRim)
                {
                    DumpShaderDetail(r.Name);
                }
            }

            // resolver 选型（纯函数，离线已测）
            var sel = PhantomShaderResolver.Resolve(records);
            LogShaderProbe("resolve body=[" + (sel.RecommendedBodyShader ?? "null") + "]"
                + " usable=" + (sel.HasUsableTransparentShader ? 1 : 0)
                + " rim=[" + string.Join(",", sel.RimCandidates.ToArray()) + "]");
            return sel;
        }

        // ---------- 统一驱动管理器（单 MonoBehaviour，禁逐实例 Update） ----------

        public sealed class SpiritPhantomDriver : MonoBehaviour
        {
            private readonly List<PhantomState> m_states = new List<PhantomState>();
            private readonly Dictionary<int, PhantomState> m_byPlayer = new Dictionary<int, PhantomState>();

            public bool TryGet(int pid, out PhantomState st)
            {
                return m_byPlayer.TryGetValue(pid, out st);
            }

            public void Spawn(Player p, string soulId, int sndByte, int poseByte)
            {
                PhantomState st = PhantomState.Spawn(p, soulId, sndByte, poseByte);
                if (st == null) return;
                int pid = p.GetInstanceID();
                // 单实例防重叠：同一玩家绝不同时存在两个虚影
                Dismiss(pid);
                m_states.Add(st);
                m_byPlayer[pid] = st;
            }

            public void Dismiss(int pid)
            {
                PhantomState st;
                if (!m_byPlayer.TryGetValue(pid, out st)) return;
                m_byPlayer.Remove(pid);
                m_states.Remove(st);
                st.Destroy();
            }

            public void DismissAll()
            {
                for (int i = 0; i < m_states.Count; i++)
                {
                    if (m_states[i] != null) m_states[i].Destroy();
                }
                m_states.Clear();
                m_byPlayer.Clear();
            }

            // 探针快照：返回当前全部存活虚影实例（不含 null，供 dd_phantom 只读探针遍历）
            public List<PhantomState> SnapshotStates()
            {
                var list = new List<PhantomState>(m_states.Count);
                for (int i = 0; i < m_states.Count; i++)
                {
                    if (m_states[i] != null) list.Add(m_states[i]);
                }
                return list;
            }

            private void Update()
            {
                for (int i = m_states.Count - 1; i >= 0; i--)
                {
                    var st = m_states[i];
                    // 幂等清除：克隆丢失 / 源玩家丢失或死亡 / 真身切换 → 立即清场
                    if (st == null || st.Clone == null || st.Source == null || st.Source.IsDead() || BeastMorph.TrueActive)
                    {
                        m_byPlayer.Remove(st != null && st.Source != null ? st.Source.GetInstanceID() : 0);
                        if (st != null) st.Destroy();
                        m_states.RemoveAt(i);
                        continue;
                    }
                    if (st.Tick(Time.deltaTime, Camera.main))
                    {
                        m_byPlayer.Remove(st.Source.GetInstanceID());
                        st.Destroy();
                        m_states.RemoveAt(i);
                    }
                }
            }
        }

        // ---------- 单玩家虚影实例状态机 ----------

        public sealed class PhantomState
        {
            public readonly Player Source;
            public readonly string SoulId;
            public readonly GameObject Clone;

            private readonly Animator m_anim;
            private readonly List<GhostMatRef> m_mats;
            private readonly string m_attackTrigger;   // 通用攻击 trigger（真实存在于克隆 Animator，空=无攻击动画）
            private readonly AudioSource m_voice;      // 单一独立叫声源（同时最多一个 clip，硬验收）
            private readonly AudioClip m_roarClip;     // 吼叫/idle clip（原版 prefab 运行时引用，零拷贝）
            private float m_alpha;      // 状态机 alpha（0..1）
            private int m_phase;        // 0=渐入 1=驻留 2=渐出
            private float m_holdLeft;   // 驻留剩余秒数
            private float m_lastSoundTime = -1f;   // 上次叫声时间（-1=未播过）
            private int m_lastLogPhase = -1;       // 切片八：上次已 LogDebug 的生命周期 phase（-1=未记，相位切换时留痕一次）

            // 切片七：探针读数用（Spawn 时锁定，Tick 每帧更新相机相关读数）
            private readonly SpawnGeo m_geo;                   // 精修r2：spawn 原始几何（bounds/baseK/baseScale/localBottomOffset/锚点/缩放反除，供 live tune 重算）
            private readonly int m_partsCount;                 // 视觉部件数（非粒子 Renderer 数）
            private readonly Vector3 m_boundsCenterLocal;      // 切片十f：枢轴→包围盒中心偏移（克隆本地网格口径，相机淡出中心距离用）
            // 精修r2：以下三量随 live tune 可重算（m_scaleK=最终缩放 effK = 巨大化 k × scale override）
            private float m_scaleK;                            // 最终缩放系数（探针 k / WorldHeight 口径）
            private Vector3 m_fullScale;                       // 满尺寸 localScale（切片十b）
            private Vector3 m_anchorLocal;                     // 锚点（玩家局部，世界米反除 lossyScale；含 dy override）
            private Scale3 m_fullCompensation;                 // 满尺寸下包围盒底边对齐补偿（玩家局部单位，切片十f）
            private float m_growElapsed;                 // 切片十b2：扩大已耗时（秒，驱动 GrowProgress）
            private bool m_poseTriggered;                // 切片十e：亮相摆动作是否已触发（扩大启动首帧一次）
            private float m_lastCamFactor = 1f;   // 上次相机 alpha 因子
            private float m_lastCamDist = 0f;     // 上次相机到包围盒中心距离（切片十f：root 语义变化 → 中心）
            private float m_lastFinalAlpha = 0f;  // 上次应用的最终 alpha

            // 精修r2：虚影 spawn 原始几何（供 live tune 重算满尺寸缩放/补偿/锚点，只依赖克隆自身与玩家缩放，与玩家世界位置无关）。
            private readonly struct SpawnGeo
            {
                public readonly Bounds3 Bounds;
                public readonly float BaseK;            // 巨大化 k（不含 scale override）
                public readonly Scale3 BaseScale;       // 克隆原始 localScale
                public readonly Scale3 LocalBottomOffset; // 枢轴→包围盒底边（克隆本地网格口径）
                public readonly float AnchorX;          // 锚点基础偏移（a.Offset*，未含 dy）
                public readonly float AnchorY;
                public readonly float AnchorZ;
                public readonly float InvX;             // 1/|lossyScale|（玩家缩放反除）
                public readonly float InvY;
                public readonly float InvZ;

                public SpawnGeo(Bounds3 bounds, float baseK, Scale3 baseScale, Scale3 localBottomOffset,
                    float ax, float ay, float az, float ix, float iy, float iz)
                {
                    Bounds = bounds;
                    BaseK = baseK;
                    BaseScale = baseScale;
                    LocalBottomOffset = localBottomOffset;
                    AnchorX = ax;
                    AnchorY = ay;
                    AnchorZ = az;
                    InvX = ix;
                    InvY = iy;
                    InvZ = iz;
                }
            }

            // 仅供本类 Spawn 构建实例（外部不可直接 new，杜绝绕过统一驱动管理器）
            private PhantomState(Player source, string soulId, GameObject clone, Animator anim, List<GhostMatRef> mats,
                string attackTrigger, AudioSource voice, AudioClip roarClip,
                SpawnGeo geo, float effectiveK, int partsCount, Vector3 fullScale, Vector3 anchorLocal, Scale3 fullCompensation,
                Vector3 boundsCenterLocal)
            {
                Source = source;
                SoulId = soulId ?? "";
                Clone = clone;
                m_anim = anim;
                m_mats = mats ?? new List<GhostMatRef>();
                m_attackTrigger = attackTrigger;
                m_voice = voice;
                m_roarClip = roarClip;
                m_geo = geo;
                m_scaleK = effectiveK;
                m_partsCount = partsCount;
                m_fullScale = fullScale;
                m_anchorLocal = anchorLocal;
                m_fullCompensation = fullCompensation;
                m_boundsCenterLocal = boundsCenterLocal;
                m_growElapsed = 0f;
                m_poseTriggered = false;
                m_alpha = 0f;
                m_phase = 0;
                m_holdLeft = SpiritPhantom.HoldSeconds;
            }

            public void RefreshHold()
            {
                // 渐出中再触发：拉回驻留，绝不二次实例化
                if (m_phase == 2) m_phase = 1;
                m_holdLeft = SpiritPhantom.HoldSeconds;
            }

            // 精修r2：live tune——按新 dy/scale override 重算满尺寸缩放/补偿/锚点（下次 ApplyGrowTransform 生效）。
            // 只动满尺寸目标量，不重启状态机、不重摆动作（growFactor 沿用当前进度，瞬时平滑过渡）。
            public void ApplyTune(float dy, float scaleOverride)
            {
                float effectiveK = PhantomRules.EffectiveScaleK(m_geo.BaseK, scaleOverride);
                Scale3 compWorld = PhantomRules.BoundsCenterCompensationWorld(m_geo.LocalBottomOffset, m_geo.BaseScale, effectiveK);
                PhantomRules.GuardedCompensation guarded = PhantomRules.GuardBoundsCenterCompensation(compWorld, m_geo.Bounds, effectiveK);
                if (guarded.Clamped)
                {
                    DouluoPlugin.Log.LogWarning("[Phantom] " + SoulId
                        + " tune compensation clamped: raw=" + compWorld.ToString()
                        + " bounds=" + m_geo.Bounds.Width.ToString("0.00") + "x" + m_geo.Bounds.Height.ToString("0.00") + "x" + m_geo.Bounds.Depth.ToString("0.00"));
                }
                m_scaleK = effectiveK;
                m_fullScale = new Vector3(
                    m_geo.BaseScale.X * effectiveK * m_geo.InvX,
                    m_geo.BaseScale.Y * effectiveK * m_geo.InvY,
                    m_geo.BaseScale.Z * effectiveK * m_geo.InvZ);
                m_anchorLocal = new Vector3(
                    m_geo.AnchorX * m_geo.InvX,
                    PhantomRules.EffectiveAnchorOffsetY(m_geo.AnchorY, dy) * m_geo.InvY,
                    m_geo.AnchorZ * m_geo.InvZ);
                m_fullCompensation = new Scale3(
                    guarded.Value.X * m_geo.InvX,
                    guarded.Value.Y * m_geo.InvY,
                    guarded.Value.Z * m_geo.InvZ);
            }

            /// <summary>开魂亮相吼叫：播放该怪物原版吼叫/idle 音效（仅新虚影首现身时调用一次）。</summary>
            public void PlayRoar()
            {
                PlayVoice(m_roarClip);
            }

            // 切片十b：亮相摆动作（一次性）——克隆体自身 Animator 摆一个攻击/吼叫动作；无 trigger 静默跳过；玩家 Animator 零接触。
            private void TriggerEntrancePose()
            {
                if (m_anim != null && !string.IsNullOrEmpty(m_attackTrigger))
                {
                    // m_attackTrigger 由 PickAttackTrigger 确保真实存在于克隆 Animator 参数表（禁猜名），SetTrigger 不会静默失效
                    m_anim.SetTrigger(m_attackTrigger);
                }
            }

            // 单一叫声源播放：节流判定（窗口内跳过，虚影照常显现）+ Stop→赋值→Play 硬保证同时最多一个 clip。
            private void PlayVoice(AudioClip clip)
            {
                if (m_voice == null || clip == null) return;
                float now = Time.time;
                if (!PhantomRules.ShouldPlaySound(now - m_lastSoundTime, SpiritPhantom.SoundThrottleSeconds)) return;
                m_lastSoundTime = now;
                m_voice.Stop();
                m_voice.clip = clip;
                m_voice.volume = SpiritPhantom.PhantomVolume;
                m_voice.Play();
                // 卫生债⑪：真实播放落日志（clip 名/音量/来源 soul），端内可用 bridge 读 [Phantom] PlayVoice 行。
                DouluoPlugin.Log.LogInfo("[Phantom] PlayVoice soul=" + SoulId
                    + " clip=" + clip.name
                    + " volume=" + SpiritPhantom.PhantomVolume.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            }

            // 返回 true 表示生命周期结束，调用方应销毁
            public bool Tick(float dt, Camera cam)
            {
                switch (m_phase)
                {
                    case 0: // 渐入（alpha 0→1 共 0.5s）+ 扩大（0.3→1 共 0.25s，与 alpha 渐入解耦）
                        m_alpha += dt / Mathf.Max(0.001f, SpiritPhantom.FadeInSeconds);
                        if (m_alpha > 1f) m_alpha = 1f;

                        // 切片十e：扩大启动即摆亮相动作（攻击/roar 与 0.25s 扩大同步，不再等扩大完成）。
                        m_growElapsed += dt;
                        if (!m_poseTriggered && PhantomRules.ShouldTriggerEntrancePose(m_growElapsed))
                        {
                            m_poseTriggered = true;
                            TriggerEntrancePose();
                        }

                        // 切片十e：驻留计时起点 = 扩大完成时刻——到最大后停留 HoldSeconds（不含扩大段）。
                        // 扩大完成即启动驻留倒计时，与 alpha 渐入尾段（0.25s~0.5s）重叠，保证满尺寸总时长 = HoldSeconds。
                        if (PhantomRules.GrowProgress(m_growElapsed) >= 1f)
                        {
                            m_holdLeft -= dt;
                            if (m_holdLeft <= 0f) { m_phase = 2; break; }
                        }

                        if (m_alpha >= 1f)
                        {
                            m_phase = 1;
                        }
                        break;
                    case 1: // 驻留（驻留倒计时已在扩大完成时启动，此处仅续扣）
                        m_holdLeft -= dt;
                        if (m_holdLeft <= 0f) m_phase = 2;
                        break;
                    case 2: // 渐出
                        m_alpha -= dt / Mathf.Max(0.001f, SpiritPhantom.FadeOutSeconds);
                        if (m_alpha <= 0f) return true;
                        break;
                }

                // 切片十b2：扩大演出——独立 GrowSeconds 时长（0.25s），scale 与位置补偿同步随 growFactor；
                // 完成后恒满尺寸 + 恒满补偿（渐出不缩）。
                ApplyGrowTransform();

                float camFactor = CameraFade(cam);
                float finalAlpha = Mathf.Clamp01(m_alpha) * camFactor * SpiritPhantom.PhantomAlpha;
                m_lastCamFactor = camFactor;
                m_lastFinalAlpha = finalAlpha;
                SetAlpha(finalAlpha);
                // 切片八：同帧取证——相位切换时 LogDebug 输出首个幽灵材质 _Color.a（flash 疑 S04 a040 帧连薄雾都没有，
                // 需端内对照「实际写入 alpha」与「渲染结果」；LogDebug 只在 debug 日志级别启用，不污染常规日志）。
                if (m_phase != m_lastLogPhase)
                {
                    m_lastLogPhase = m_phase;
                    DouluoPlugin.Log.LogDebug("[Phantom] soul=" + SoulId + " phase=" + PhaseName
                        + " alpha=" + m_alpha.ToString("0.00")
                        + " final=" + finalAlpha.ToString("0.00")
                        + " matA=" + MatAlpha.ToString("0.00"));
                }
                return false;
            }

            // 相机贴近淡出（切片六口径 + 切片八体型自适应 + 切片十f 中心度量）：按虚影世界高缩放并加帽的淡出阈值，
            // 度量改「相机→包围盒中心距离」（中心随缩放/补偿更新，TransformPoint 自动换算世界坐标）。
            // dist<=hideDist 完全隐藏、dist>=fadeStart 恢复目标 alpha、之间线性（纯函数 PhantomRules.CameraAlphaFactor）。
            private float CameraFade(Camera cam)
            {
                if (cam == null) { m_lastCamDist = 0f; return 1f; }
                // 切片十f（尘拍板 A）：脚底落地后 root 升回地面，按 root 距离会在默认机位把巨龙淡没；改按包围盒中心距离。
                Vector3 centerWorld = Clone.transform.TransformPoint(m_boundsCenterLocal);
                float d = Vector3.Distance(cam.transform.position, centerWorld);
                m_lastCamDist = d;
                return PhantomRules.CameraAlphaFactor(d, WorldHeight);
            }

            private void SetAlpha(float alpha)
            {
                for (int i = 0; i < m_mats.Count; i++)
                {
                    var m = m_mats[i];
                    if (m == null || m.Mat == null) continue;
                    // 切片十b2：保留原版颜色 RGB（读回当前色仅覆写 alpha），不再单色 tint 覆盖
                    if (m.HasColor)
                    {
                        Color c = m.Mat.GetColor("_Color");
                        c.a = alpha;
                        m.Mat.SetColor("_Color", c);
                    }
                    if (m.HasSkinColor)
                    {
                        Color c = m.Mat.GetColor("_SkinColor");
                        c.a = alpha;
                        m.Mat.SetColor("_SkinColor", c);
                    }
                }
            }

            // 切片十b2：扩大演出（scale + 位置补偿）。进度由 GrowProgress(m_growElapsed) 独立驱动（GrowSeconds=0.25s），
            // 与 alpha 渐入解耦；growFactor = GrowScale(GrowStartFactor, 1, progress) 从 0.3× 到 1×。
            // 切片十f（尘拍板 A）：补偿改「枢轴→包围盒底边」，随 growFactor 同比——扩大过程底边恒贴地、向上长高。
            private void ApplyGrowTransform()
            {
                if (Clone == null) return;
                float growFactor = PhantomRules.GrowScale(
                    PhantomRules.GrowStartFactor, 1f, PhantomRules.GrowProgress(m_growElapsed));
                Clone.transform.localScale = new Vector3(
                    m_fullScale.x * growFactor, m_fullScale.y * growFactor, m_fullScale.z * growFactor);
                Scale3 comp = PhantomRules.ScaleBoundsCenterCompensation(m_fullCompensation, growFactor);
                Clone.transform.localPosition = new Vector3(
                    m_anchorLocal.x - comp.X, m_anchorLocal.y - comp.Y, m_anchorLocal.z - comp.Z);
            }

            public void Destroy()
            {
                if (m_mats != null)
                {
                    for (int i = 0; i < m_mats.Count; i++)
                    {
                        if (m_mats[i] != null && m_mats[i].Mat != null) UnityEngine.Object.Destroy(m_mats[i].Mat);
                    }
                    m_mats.Clear();
                }
                if (Clone != null) ZNetDestroyUtil.SafeDestroyZNet(Clone);
            }

            // ---------- 探针只读读数（dd_phantom 控制台命令用，切片七） ----------

            public string PhaseName
            {
                get { return m_phase == 0 ? "渐入" : (m_phase == 1 ? "驻留" : "渐出"); }
            }

            public float Alpha { get { return m_alpha; } }          // 状态机 alpha（0..1）
            public float FinalAlpha { get { return m_lastFinalAlpha; } } // 最终应用 alpha（含相机因子×目标 alpha）
            public float MatAlpha { get { return ReadFirstMatAlpha(m_mats); } } // 切片八：首个幽灵材质 _Color.a（或 _SkinColor.a），同帧取证用
            public float CamDistance { get { return m_lastCamDist; } }
            public float CamFactor { get { return m_lastCamFactor; } }
            public float ScaleK { get { return m_scaleK; } }
            public float WorldHeight { get { return m_geo.Bounds.Height * m_scaleK; } }  // 虚影世界高
            public int PartsCount { get { return m_partsCount; } }

            // 齿轮r5：姿态无关 spawn bounds 底边世界 Y（spawn 时刻稳定姿态测的 union bounds 底边，满尺寸口径）。
            // 排除运行时动画（B08 驻留手臂下垂拖低 live bounds）的姿态漂移，供脚本 FEET-ON-GROUND 门禁改姿态无关口径。
            public float SpawnBottomY
            {
                get { return AnchorWorldPos.y + m_geo.LocalBottomOffset.Y * m_geo.BaseScale.Y * m_scaleK; }
            }

            // 首个幽灵材质 _Color.a（或 _SkinColor.a）读数：-1=无可用材质。
            // 切片八同帧取证：对照「SetAlpha 实际写入」与「渲染结果」（flash 疑 S04 a040 帧连薄雾都没有）。
            private static float ReadFirstMatAlpha(List<GhostMatRef> mats)
            {
                if (mats == null) return -1f;
                for (int i = 0; i < mats.Count; i++)
                {
                    var m = mats[i];
                    if (m == null || m.Mat == null) continue;
                    if (m.HasColor && m.Mat.HasProperty("_Color")) return m.Mat.GetColor("_Color").a;
                    if (m.HasSkinColor && m.Mat.HasProperty("_SkinColor")) return m.Mat.GetColor("_SkinColor").a;
                }
                return -1f;
            }

            // 切片九：首材质摘要（一次性 LogInfo）——首 Renderer 首个材质 shader/queue/_Color/_SkinColor/_EmissionColor。
            // override=true 读幽灵材质、false 读原版材质（首 Renderer 首个 slot）。渲染根因 A/B 定位。
            private static string FirstMaterialSummary(GameObject go)
            {
                if (go == null) return "no-go";
                var rs = go.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rs.Length; i++)
                {
                    var r = rs[i];
                    if (r == null || r is ParticleSystemRenderer) continue;
                    Material m = r.sharedMaterial;
                    if (m == null) continue;
                    string shader = m.shader != null ? m.shader.name : "null";
                    string col = m.HasProperty("_Color") ? FmtColor(m.GetColor("_Color")) : "n/a";
                    string skin = m.HasProperty("_SkinColor") ? FmtColor(m.GetColor("_SkinColor")) : "n/a";
                    string emit = m.HasProperty("_EmissionColor") ? FmtColor(m.GetColor("_EmissionColor")) : "n/a";
                    return "r=" + r.gameObject.name
                        + " shader=" + shader
                        + " queue=" + m.renderQueue.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " _Color=" + col
                        + " _SkinColor=" + skin
                        + " _EmissionColor=" + emit;
                }
                return "no-material";
            }

            // 颜色简写 RGBA（各分量 0.00 精度，诊断日志用）
            private static string FmtColor(Color c)
            {
                return c.r.ToString("0.00") + "," + c.g.ToString("0.00") + "," + c.b.ToString("0.00") + "," + c.a.ToString("0.00");
            }

            // 锚点世界坐标（虚影根节点世界位置）
            public Vector3 AnchorWorldPos
            {
                get { return Clone != null ? Clone.transform.position : Vector3.zero; }
            }

            // 切片九：虚影根节点 activeInHierarchy（渲染根因定位——侧视全灭疑似根节点被 deactivate）
            public bool RootActiveInHierarchy
            {
                get { return Clone != null && Clone.activeInHierarchy; }
            }

            // 切片九：虚影根节点 lossyScale（渲染根因定位——极端缩放可能触发退化/剔除）
            public Vector3 RootLossyScale
            {
                get { return Clone != null ? Clone.transform.lossyScale : Vector3.zero; }
            }

            // 切片九：前 3 个 Renderer 渲染诊断（只读快照，dd_phantom 探针格式化用）——
            // vis/shader/queue/_Color.a/_SkinColor.a/_EMISSION/bounds，定位近纯白/侧视全灭渲染路径问题。
            public List<PhantomRendererInfo> RendererDiagnostics()
            {
                var list = new List<PhantomRendererInfo>(3);
                if (Clone == null) return list;
                var rs = Clone.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rs.Length && list.Count < 3; i++)
                {
                    var r = rs[i];
                    if (r == null || r is ParticleSystemRenderer) continue;
                    Material m = r.sharedMaterial;
                    bool vis = r.isVisible;
                    string shader = m != null && m.shader != null ? m.shader.name : "null";
                    int queue = m != null ? m.renderQueue : -1;
                    float colA = m != null && m.HasProperty("_Color") ? m.GetColor("_Color").a : -1f;
                    float skinA = m != null && m.HasProperty("_SkinColor") ? m.GetColor("_SkinColor").a : -1f;
                    bool emit = m != null && m.IsKeywordEnabled("_EMISSION");
                    Bounds b = r.bounds;
                    list.Add(new PhantomRendererInfo(r.gameObject.name, vis, shader, queue, colA, skinA, emit, b.center, b.size));
                }
                return list;
            }

            // ---------- 克隆构建（照抄真身安全流程，含 NRE 防护；不隐藏玩家） ----------

            public static PhantomState Spawn(Player p, string soulId, int sndByte, int poseByte)
            {
                string prefabName = BeastFormRules.SpiritPrefab(soulId);
                // 无映射回落：不显现虚影（魂环浮起不依赖本映射，切片二照常）
                if (string.IsNullOrEmpty(prefabName)) return null;

                var znet = ZNetScene.instance;
                if (znet == null) return null;
                var prefab = znet.GetPrefab(prefabName);
                if (prefab == null)
                {
                    DouluoPlugin.Log.LogWarning("[Phantom] prefab missing: " + prefabName);
                    return null;
                }
                var vis = prefab.transform.Find("Visual");
                if (vis == null)
                {
                    DouluoPlugin.Log.LogWarning("[Phantom] no Visual on " + prefabName);
                    return null;
                }

                var anchor = PhantomRules.AnchorForSoul(soulId);
                if (anchor == null)
                {
                    DouluoPlugin.Log.LogWarning("[Phantom] no anchor rule for " + soulId);
                    return null;
                }
                PhantomAnchor a = anchor.Value;

                // 非激活暂存父节点：挂起克隆 Awake，消除裸 Visual 克隆 CharacterAnimEvent.Awake 的 NRE（端内已实证）
                GameObject staging = new GameObject("dd_phantom_staging");
                staging.SetActive(false);
                try
                {
                    var go = UnityEngine.Object.Instantiate(vis.gameObject, staging.transform);
                    go.name = "dd_phantom_" + prefabName;

                    Vector3 baseScale = go.transform.localScale;

                    // 唤醒前剥离 AI/碰撞/音效（复刻 DdTrueFormAnimDriver.PrepareClone 安全流程，真身共用不改）
                    DdTrueFormAnimDriver.PrepareClone(go);
                    // 切片六（B4）：phantom 专属残留剥离（特效组件；真身行为绝不在此改动）
                    StripPhantomResidueComponents(go);
                    staging.SetActive(true);
                    // 齿轮r3b：激活后强制 Animator 推进一帧，让 SkinnedMeshRenderer bounds 从 bind pose 更新到
                    // idle 站姿再测，消除「bind vs idle 姿态 bounds 底边漂移」（B08 Troll 真陷 2.1m 根因之一）；
                    // S04/B01 bind≈idle 不受影响。applyRootMotion=false 防推进期间位移。
                    var settleAnim = go.GetComponentInChildren<Animator>(true);
                    if (settleAnim != null && settleAnim.runtimeAnimatorController != null)
                    {
                        settleAnim.applyRootMotion = false;
                        settleAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        try { settleAnim.Update(0.1f); }
                        catch (Exception e) { DouluoPlugin.Log.LogWarning("[Phantom] animator settle update failed: " + e.Message); }
                    }
                    // 切片六（B4）：细长网格按包围盒阈值剔除（需激活后测真实 bounds）；切片七加名字启发黑名单。
                    // 切片十d：先按名字黑名单剔除（不依赖包围盒），再以本体高度 nativeH 为参考做阈值剔除，避免特效网格污染 nativeH 测量。
                    StripResidueRenderersByName(go);
                    Vector3 roughCenter, roughSize;
                    bool roughMeasured = MeasureBounds(go, out roughCenter, out roughSize);
                    float residueHeightRef = roughMeasured && roughSize.y > PhantomRules.MinMeasurableBoundsHeight
                        ? roughSize.y
                        : PhantomRules.PlayerReferenceHeightMeters;
                    StripThinRenderers(go, residueHeightRef);

                    Vector3 boundsCenterWorld, boundsSizeWorld;
                    bool measured = MeasureBounds(go, out boundsCenterWorld, out boundsSizeWorld);
                    Bounds3 bounds = measured
                        ? new Bounds3(boundsSizeWorld.x, boundsSizeWorld.y, boundsSizeWorld.z)
                        : default(Bounds3);
                    BodyPlan? plan = PhantomRules.Classify(soulId);
                    float smallBeastFactor = SmallBeastFactor;
                    float k = plan.HasValue
                        ? PhantomRules.ScaleFactor(plan.Value, bounds, smallBeastFactor)
                        : PhantomRules.ScaleFactor(bounds, smallBeastFactor);

                    // 精修r2：每兽 dy/scale override（叠在巨大化 k 之上；默认 0/1 零偏移原大）。dy 正=抬升、负=下移（悬空补偿）。
                    PhantomTune tune = PhantomTuningStore.Get(soulId);
                    float effectiveK = PhantomRules.EffectiveScaleK(k, tune.Scale);
                    float tuneDy = tune.Dy;

                    // 切片十b3（修复）+ 切片十f（脚底落地）：补偿输入必须在 reparent 之前（克隆仍挂 staging 根下）反推，
                    // 得到枢轴→包围盒中心的「克隆本地网格口径」偏移，与玩家世界位置无关——
                    // 杜绝陈旧世界中心经 InverseTransformPoint 反推成 −playerPos 的甩飞量。
                    // 切片十f（尘拍板 A）：补偿改「枢轴→包围盒底边」= 中心 − (0, 局部包围盒高/2, 0)（X/Z 仍对齐玩家中心）；
                    // 数学：compWorld = localBottomOffset ⊙ baseScale ⊙ k（世界米）；
                    // 挂玩家后再 ÷lossyScale 转玩家局部单位（下文），扩大过程随 growFactor 同比（ApplyGrowTransform 内，底边恒贴地）。
                    Vector3 localCenterOffset = measured
                        ? go.transform.InverseTransformPoint(boundsCenterWorld)
                        : Vector3.zero;
                    float localBoundsHeight = measured
                        && !float.IsNaN(baseScale.y) && !float.IsInfinity(baseScale.y) && Mathf.Abs(baseScale.y) > 1e-5f
                        ? boundsSizeWorld.y / baseScale.y
                        : 0f;
                    Scale3 localBottomOffset = PhantomRules.BoundsBottomOffsetLocal(
                        new Scale3(localCenterOffset.x, localCenterOffset.y, localCenterOffset.z),
                        localBoundsHeight);
                    Scale3 compWorld = PhantomRules.BoundsCenterCompensationWorld(
                        localBottomOffset,
                        new Scale3(baseScale.x, baseScale.y, baseScale.z),
                        effectiveK);
                    // 防御守卫：补偿量级超过包围盒尺寸 × k × 系数 → LogWarning 留证 + 钳制（杜绝甩飞无声；精修r2：用最终 effK）
                    PhantomRules.GuardedCompensation guarded = PhantomRules.GuardBoundsCenterCompensation(compWorld, bounds, effectiveK);
                    if (guarded.Clamped)
                    {
                        DouluoPlugin.Log.LogWarning("[Phantom] " + soulId
                            + " bounds-center compensation clamped: raw=" + compWorld.ToString()
                            + " bounds=" + bounds.Width.ToString("0.00") + "x" + bounds.Height.ToString("0.00") + "x" + bounds.Depth.ToString("0.00")
                            + " -> " + guarded.Value.ToString());
                    }

                    BeastTint bt = BeastFormRules.TintFor(soulId);
                    Color tint = new Color(bt.R, bt.G, bt.B, 1f);
                    int partsCount = CountVisualParts(go);
                    // 切片九：材质覆盖 A/B 开关——false 跳过 GhostMaterial.Apply，保留原版材质（仅挂生命周期/锚点，渲染根因定位）
                    List<GhostMatRef> mats = MaterialOverride
                        ? GhostMaterial.Apply(go, tint)
                        : new List<GhostMatRef>();
                    // 切片八：Spawn 关键节点 LogDebug 首个幽灵材质 _Color.a（预 tick，应为 1.00 纯色不透明；override=off 时 -1=未替换）
                    DouluoPlugin.Log.LogDebug("[Phantom] spawn soul=" + soulId
                        + " override=" + (MaterialOverride ? "on" : "off")
                        + " firstMatA=" + ReadFirstMatAlpha(mats).ToString("0.00") + " (pre-tick)");

                    // 挂玩家中心：局部偏移按玩家 lossyScale 反除，保证世界米口径不随附体体型漂移。
                    go.transform.SetParent(p.transform, false);
                    Vector3 ls = p.transform.lossyScale;
                    float sx = Mathf.Max(0.001f, Mathf.Abs(ls.x));
                    float sy = Mathf.Max(0.001f, Mathf.Abs(ls.y));
                    float sz = Mathf.Max(0.001f, Mathf.Abs(ls.z));

                    // 切片十f（尘拍板 A）：锚点=玩家脚底（OffsetY=0）+ 包围盒底边对齐（非枢轴/中心）。
                    // 满尺寸补偿世界米 ÷ lossyScale = 玩家局部单位；扩大过程随 growFactor 同比缩放（底边恒贴地）。
                    // 精修r2：锚点 Y 叠 dy override（正=抬升、负=下移，补 S04 飞行/攻击姿态悬空）；补偿仍随 effK 同比。
                    Vector3 anchorLocal = new Vector3(a.OffsetX / sx, PhantomRules.EffectiveAnchorOffsetY(a.OffsetY, tuneDy) / sy, a.OffsetZ / sz);
                    Scale3 fullCompensation = new Scale3(
                        guarded.Value.X / sx,
                        guarded.Value.Y / sy,
                        guarded.Value.Z / sz);

                    go.transform.localRotation = Quaternion.Euler(0f, a.YawDeg, 0f);
                    Vector3 fullScale = new Vector3(baseScale.x * effectiveK / sx, baseScale.y * effectiveK / sy, baseScale.z * effectiveK / sz);
                    // 亮相起点：scale=满×GrowStartFactor，位置=锚点-补偿×GrowStartFactor（包围盒底边仍对齐脚底）
                    float growStartFactor = PhantomRules.GrowStartFactor;
                    go.transform.localScale = fullScale * growStartFactor;
                    Scale3 compStart = PhantomRules.ScaleBoundsCenterCompensation(fullCompensation, growStartFactor);
                    go.transform.localPosition = new Vector3(
                        anchorLocal.x - compStart.X, anchorLocal.y - compStart.Y, anchorLocal.z - compStart.Z);

                    // 原生 Animator：关 RootMotion、强制 AlwaysAnimate（idle 站姿；攻击 trigger 由亮相摆动作 TriggerEntrancePose 驱动）
                    var anim = go.GetComponentInChildren<Animator>(true);
                    string attackTrigger = null;
                    string[] attackTriggerNames = Array.Empty<string>();
                    if (anim != null)
                    {
                        anim.applyRootMotion = false;
                        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        // CollectAttackTriggerNames 已返回 Ordinal 排序名表（排序单真源 PhantomRules.SortedAttackTriggers），
                        // 与目录侧同一 helper，保证 dd_vis_pose 索引跨端字节级一致。
                        attackTriggerNames = CollectAttackTriggerNames(anim);
                        attackTrigger = attackTriggerNames.Length > 0 ? attackTriggerNames[0] : null;
                    }
                    // M7-05 齿轮：pose 选择越界回退默认（自动=首个攻击 trigger）；字节缺省/越界回落自动。
                    int poseIndex = PhantomChoiceCodec.ResolveIndex(poseByte, attackTriggerNames.Length);
                    if (poseIndex >= 0) attackTrigger = attackTriggerNames[poseIndex];

                    // 原版音频集：从原始 prefab（非剥离克隆）采集 clip 并按关键词分类（切片五修复：原版生物音效走 ZSFX 运行时赋值，
                    // 克隆体 AudioSource.clip 恒为 null 故切片二 roarClip 全 none）。运行时引用原版资源零拷贝零新资源。
                    // 单一独立 AudioSource（m_voice）负责全部叫声，硬保证「同时最多一个 clip」。
                    // M7-05 齿轮：声音选择越界回退默认（自动=PickRoarClip），见 BuildVoice。
                    AudioClip roarClip;
                    AudioSource voice = BuildVoice(go, prefab, sndByte, out roarClip);

                    DouluoPlugin.Log.LogInfo("[Phantom] " + soulId + " -> " + prefabName
                        + " plan=" + (plan?.ToString() ?? "?")
                        + " bounds=" + bounds.Width.ToString("0.00") + "x" + bounds.Height.ToString("0.00") + "x" + bounds.Depth.ToString("0.00")
                        + " k=" + k.ToString("0.00")
                        + " tune=" + tune.ToString()
                        + " effK=" + effectiveK.ToString("0.00")
                        + " parts=" + partsCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " attack=" + (attackTrigger ?? "none")
                        + " roar=" + (roarClip != null ? roarClip.name : "none"));
                    // 切片九：首材质摘要（一次性 LogInfo）——shader/queue/_Color/_SkinColor/_EmissionColor，渲染根因 A/B 定位
                    DouluoPlugin.Log.LogInfo("[PhantomMat] " + soulId + " first=" + FirstMaterialSummary(go));
                    SpawnGeo geo = new SpawnGeo(bounds, k,
                        new Scale3(baseScale.x, baseScale.y, baseScale.z),
                        localBottomOffset,
                        a.OffsetX, a.OffsetY, a.OffsetZ,
                        1f / sx, 1f / sy, 1f / sz);
                    return new PhantomState(p, soulId, go, anim, mats, attackTrigger, voice, roarClip, geo, effectiveK, partsCount, fullScale, anchorLocal, fullCompensation, localCenterOffset);
                }
                catch (Exception e)
                {
                    DouluoPlugin.Log.LogWarning("[Phantom] spawn failed: " + e.Message);
                    return null;
                }
                finally
                {
                    // 绝不泄漏暂存父节点（无论成功或异常）
                    if (staging != null) UnityEngine.Object.Destroy(staging);
                }
            }

            // 切片六（B4）：phantom 专属残留剥离——TrailRenderer/LineRenderer/ParticleSystem(+Renderer)/Light+LightFlicker+LightLod/LensFlare/Projector 销毁。
            // 注意：DdTrueFormAnimDriver.PrepareClone 与真身共用，严禁改其真身行为——本 pass 在虚影克隆后独立执行。
            // R-s1b 定案：`LightFlicker` 必须与 `Light` **同一次 non-active 阶段一起剥**——本 pass 把 `Light` 全销毁，
            // 若留下同节点的 `LightFlicker`（原版点光常成对挂 Light+LightFlicker），激活瞬间 `LightFlicker.Awake` 的
            // `m_light = GetComponent&lt;Light&gt;()` 拿到 null ⇒ NRE（实证见 SkillProjectiles.StripOrphanLightFlickers 注释：
            // assembly_valheim.dll 里 m_light 是 private 非序列化字段、Awake 自绑定）。投射物路径是「只剥孤儿」，
            // 本 pass 是「全剥光」，语义不同故不复用其函数，只沿用同一套组件处理。
            // ⑧′ G 轮裁决追加（2026-12-15）：同型漏剥 = `LightLod`（Valheim 光 LOD 驱动件，同样以 Light 为被驱动件）——
            // 真身入场（B15/B20 dd_truebody → BeastForm.Enter → SpiritPhantom.Show）三次触发 `LightLod.Awake` 空引用 NRE。
            // 修法：`LightLod` 与 `LightFlicker` 同批、先于 `Light` 摘除（驱动件先走，不留孤儿）。
            private static void StripPhantomResidueComponents(GameObject go)
            {
                if (go == null) return;
                var trails = go.GetComponentsInChildren<TrailRenderer>(true);
                for (int i = 0; i < trails.Length; i++) if (trails[i] != null) UnityEngine.Object.DestroyImmediate(trails[i]);
                var lines = go.GetComponentsInChildren<LineRenderer>(true);
                for (int i = 0; i < lines.Length; i++) if (lines[i] != null) UnityEngine.Object.DestroyImmediate(lines[i]);
                var ps = go.GetComponentsInChildren<ParticleSystem>(true);
                for (int i = 0; i < ps.Length; i++) if (ps[i] != null) UnityEngine.Object.DestroyImmediate(ps[i]);
                var psr = go.GetComponentsInChildren<ParticleSystemRenderer>(true);
                for (int i = 0; i < psr.Length; i++) if (psr[i] != null) UnityEngine.Object.DestroyImmediate(psr[i]);
                // 先摘驱动件再摘被驱动件：Light 一旦先没了，留着的 LightFlicker / LightLod 就是自造孤儿（激活即 NRE）。
                var flickers = go.GetComponentsInChildren<LightFlicker>(true);
                for (int i = 0; i < flickers.Length; i++) if (flickers[i] != null) UnityEngine.Object.DestroyImmediate(flickers[i]);
                var lods = go.GetComponentsInChildren<LightLod>(true);
                for (int i = 0; i < lods.Length; i++) if (lods[i] != null) UnityEngine.Object.DestroyImmediate(lods[i]);
                var lights = go.GetComponentsInChildren<Light>(true);
                for (int i = 0; i < lights.Length; i++) if (lights[i] != null) UnityEngine.Object.DestroyImmediate(lights[i]);
                var flares = go.GetComponentsInChildren<LensFlare>(true);
                for (int i = 0; i < flares.Length; i++) if (flares[i] != null) UnityEngine.Object.DestroyImmediate(flares[i]);
                var projectors = go.GetComponentsInChildren<Projector>(true);
                for (int i = 0; i < projectors.Length; i++) if (projectors[i] != null) UnityEngine.Object.DestroyImmediate(projectors[i]);
            }

            // 切片六（B4）+ 切片七 + 切片十d：特效网格剥离拆两阶段——
            //   阶段一（名字黑名单，不依赖包围盒）：子物体名含 vfx/effect/projectile/trail/flare 语义的 MeshRenderer 剔除（纯函数 PhantomRules.IsResidueName）；
            //   阶段二（阈值剔除，依赖本体高度 nativeH）：任一维 > nativeH×1.5 的细长 MeshRenderer（条纹球/飘带）销毁。
            // 只扫 MeshRenderer（不含 SkinnedMeshRenderer 主体），避免误伤怪物本体。
            // 切片十d：拆两阶段是为了让 nativeH 测量不受特效网格污染（先删名字语义特效，再测 nativeH，再阈值剔无名细长网格）。
            // 每条剥离动作 LogInfo 留痕（端内对照定性白色细丝来源）。
            private static void StripResidueRenderersByName(GameObject go)
            {
                if (go == null) return;
                var mrs = go.GetComponentsInChildren<MeshRenderer>(true);
                for (int i = mrs.Length - 1; i >= 0; i--)
                {
                    var mr = mrs[i];
                    if (mr == null) continue;
                    if (PhantomRules.IsResidueName(mr.gameObject.name))
                    {
                        DouluoPlugin.Log.LogInfo("[PhantomStrip] " + mr.gameObject.name + " residueName=true");
                        UnityEngine.Object.DestroyImmediate(mr.gameObject);
                    }
                }
            }

            private static void StripThinRenderers(GameObject go, float bodyHeightRef)
            {
                if (go == null) return;
                float maxDim = Mathf.Max(0.2f, bodyHeightRef * 1.5f);
                var mrs = go.GetComponentsInChildren<MeshRenderer>(true);
                for (int i = mrs.Length - 1; i >= 0; i--)
                {
                    var mr = mrs[i];
                    if (mr == null) continue;
                    Bounds b = mr.bounds;
                    bool thin = b.size.x > maxDim || b.size.y > maxDim || b.size.z > maxDim;
                    if (thin)
                    {
                        DouluoPlugin.Log.LogInfo("[PhantomStrip] " + mr.gameObject.name
                            + " thin=true"
                            + " size=" + b.size.x.ToString("0.00") + "x" + b.size.y.ToString("0.00") + "x" + b.size.z.ToString("0.00")
                            + " maxDim=" + maxDim.ToString("0.00"));
                        UnityEngine.Object.DestroyImmediate(mr.gameObject);
                    }
                }
            }

            // 从克隆/预制体 Animator 参数表收集全部攻击语义 trigger 名（禁猜名，只保留真实存在且攻击语义的 Trigger），
            // 返回 Ordinal 升序名表（排序单真源 PhantomRules.SortedAttackTriggers，目录与 spawn 共用，跨端确定性一致）。
            internal static string[] CollectAttackTriggerNames(Animator anim)
            {
                if (anim == null) return Array.Empty<string>();
                var ps = anim.parameters;
                if (ps == null || ps.Length == 0) return Array.Empty<string>();
                var names = new List<string>(ps.Length);
                for (int i = 0; i < ps.Length; i++)
                {
                    var pr = ps[i];
                    if (pr != null && pr.type == AnimatorControllerParameterType.Trigger) names.Add(pr.name);
                }
                return PhantomRules.SortedAttackTriggers(names);
            }

            // M7-05 齿轮r2：从激活的 Visual 克隆采集攻击 trigger 名（原始 prefab Visual 的 Animator 未激活时
            // parameters 为空，必须临时实例化 + PrepareClone（静音/剥离 CharacterAnimEvent 防 NRE）+ 激活再读，
            // 与 spawn 路径完全一致；读完即销毁，不残留）。
            internal static string[] CollectAttackTriggerNamesFromActiveClone(Transform visual)
            {
                if (visual == null) return Array.Empty<string>();
                GameObject staging = new GameObject("dd_phantom_choice_staging");
                staging.SetActive(false);
                try
                {
                    var go = UnityEngine.Object.Instantiate(visual.gameObject, staging.transform);
                    DdTrueFormAnimDriver.PrepareClone(go);
                    staging.SetActive(true);
                    var anim = go.GetComponentInChildren<Animator>(true);
                    return CollectAttackTriggerNames(anim);
                }
                catch (Exception e)
                {
                    DouluoPlugin.Log.LogWarning("[Phantom] trigger collect from active clone failed: " + e.Message);
                    return Array.Empty<string>();
                }
                finally
                {
                    if (staging != null) UnityEngine.Object.Destroy(staging);
                }
            }

            // 采集原始 prefab 音频 clip 集并按 PhantomRules 分类吼叫 clip，创建单一独立叫声源挂克隆体。
            // 切片五修复：采集源从「剥离克隆」改为「原始 prefab」——原版生物音效走 ZSFX 运行时赋值（ZSFX.Play 随机选
            // m_audioClips 写入 AudioSource.clip），克隆体 AudioSource.clip 恒为 null，切片二因此 roarClip 全 none。
            // 切片十c：删 attackClip 采集（魂技触发虚影已删，叫声仅剩开魂亮相吼叫，攻击 clip 无消费方）。
            private static AudioSource BuildVoice(GameObject clone, GameObject prefab, int sndByte, out AudioClip roarClip)
            {
                roarClip = null;
                if (clone == null) return null;

                var byName = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);
                var names = new List<string>();
                CollectAudioClips(prefab, byName, names);

                // M7-05 齿轮：声音选择——字节缺省/越界回退自动（PickRoarClip），否则取排序名表所选索引（跨端确定性一致）。
                string[] sortedNames = names.ToArray();
                Array.Sort(sortedNames, StringComparer.Ordinal);
                string roarName = PhantomRules.PickRoarClip(names);
                int sndIndex = PhantomChoiceCodec.ResolveIndex(sndByte, sortedNames.Length);
                if (sndIndex >= 0) roarName = sortedNames[sndIndex];
                AudioClip rc;
                if (!string.IsNullOrEmpty(roarName) && byName.TryGetValue(roarName, out rc)) roarClip = rc;

                // 采集失败不静默：LogWarning 带 prefab 名与采集数，端内可据以追因（而非切片二那般日志只显示 none）。
                if (names.Count == 0)
                {
                    DouluoPlugin.Log.LogWarning("[Phantom] no audio clips collected from prefab " + (prefab != null ? prefab.name : "null"));
                }

                // M7-05 精修 r1：采集结果全量落盘（INFO）——物种正确性取证用。
                // B01 Wolf 现采到 ZombieDog_Growl1（狗叫语义债），全量名表让端内一次开魂即可枚举该 prefab
                // 真实音频集，据此选物种相符的吼叫/growl（禁猜名，不在此硬编码任何 clip 名）。
                DouluoPlugin.Log.LogInfo("[PhantomClips] " + (prefab != null ? prefab.name : "null")
                    + " count=" + names.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " clips=[" + string.Join(",", names.ToArray()) + "]");

                // 单一独立叫声源（3D 空间声随虚影位置；playOnAwake=false 避免克隆唤醒即播）
                var voice = clone.AddComponent<AudioSource>();
                voice.playOnAwake = false;
                voice.spatialBlend = 1f;
                voice.loop = false;
                return voice;
            }

            // 从原版 prefab 采集音频 clip 集（零拷贝零新资源，仅运行时引用原版资源）。三路采集：
            //   ①根 prefab 子树内 AudioSource.clip（含循环音等静态 clip）；
            //   ②根 prefab 子树内 ZSFX.m_audioClips（原版生物叫声/攻击音真实存储处，ZSFX.Play 运行时随机选 clip 写 AudioSource）；
            //   ③BaseAI/Character 的 EffectList（m_idleSound/m_alertedEffects/m_hitEffects/m_deathEffects/m_jumpEffects）
            //     引用的音效子 prefab（可能不在根 prefab 子树内，需显式采集）上的 clip。
            internal static void CollectAudioClips(GameObject root, Dictionary<string, AudioClip> byName, List<string> names)
            {
                if (root == null) return;
                AddSources(root, byName, names);

                var ai = root.GetComponent<BaseAI>();
                if (ai != null)
                {
                    AddEffectList(ai.m_idleSound, byName, names);
                    AddEffectList(ai.m_alertedEffects, byName, names);
                }
                var chr = root.GetComponent<Character>();
                if (chr != null)
                {
                    AddEffectList(chr.m_hitEffects, byName, names);
                    AddEffectList(chr.m_deathEffects, byName, names);
                    AddEffectList(chr.m_jumpEffects, byName, names);
                }
            }

            // 采集单个 GameObject 子树内全部 AudioSource.clip + ZSFX.m_audioClips（含未激活子节点）。
            private static void AddSources(GameObject go, Dictionary<string, AudioClip> byName, List<string> names)
            {
                if (go == null) return;
                var sources = go.GetComponentsInChildren<AudioSource>(true);
                for (int i = 0; i < sources.Length; i++)
                {
                    var s = sources[i];
                    if (s == null || s.clip == null) continue;
                    AddClip(s.clip, byName, names);
                }
                var sfx = go.GetComponentsInChildren<ZSFX>(true);
                for (int i = 0; i < sfx.Length; i++)
                {
                    var z = sfx[i];
                    if (z == null || z.m_audioClips == null) continue;
                    for (int j = 0; j < z.m_audioClips.Length; j++)
                    {
                        if (z.m_audioClips[j] != null) AddClip(z.m_audioClips[j], byName, names);
                    }
                }
            }

            // 采集单个 EffectList 引用的全部音效子 prefab 上的 clip（EffectData.m_prefab 可能是独立 prefab 资产）。
            private static void AddEffectList(EffectList list, Dictionary<string, AudioClip> byName, List<string> names)
            {
                if (list == null || list.m_effectPrefabs == null) return;
                for (int i = 0; i < list.m_effectPrefabs.Length; i++)
                {
                    var ed = list.m_effectPrefabs[i];
                    if (ed == null || ed.m_prefab == null) continue;
                    AddSources(ed.m_prefab, byName, names);
                }
            }

            // 去重后按 clip 名登记（大小写不敏感唯一），采集顺序即分类优先级顺序。
            private static void AddClip(AudioClip clip, Dictionary<string, AudioClip> byName, List<string> names)
            {
                if (clip == null) return;
                string n = clip.name;
                if (string.IsNullOrEmpty(n) || byName.ContainsKey(n)) return;
                byName[n] = clip;
                names.Add(n);
            }
        }

        // ---------- 切片十b：透明主体 shader 实例获取（静态缓存） ----------
        // 探针实证：Shader.Find("Standard") 运行时=null，但 Standard 在已加载枚举（FindObjectsOfTypeAll<Shader>）内且
        // _SrcBlend/_DstBlend/_ZWrite/_Color 四要件齐备。必须按名从枚举取 Standard 实例；取不到 → 备胎 Shader.Find("Sprites/Default")。
        // 日志 [PhantomMat] shader=<名> source=enum|find|fallback 留证（enum=枚举命中 / fallback=Sprites/Default 备胎）。
        private static class GhostShaderSource
        {
            private static Shader s_body;               // 选定透明主体 shader 实例（可为 null）
            private static bool s_cachedForceFallback;  // 缓存时是否处于强制备胎模式
            private static bool s_resolved;             // 是否已解析（静态缓存）

            public static Shader ResolveBodyShader(bool forceFallback)
            {
                // 缓存命中：同模式下直接复用，避免每 spawn 重复枚举（cfg 无热重载，模式会话内恒定）
                if (s_resolved && s_cachedForceFallback == forceFallback) return s_body;

                Shader result = null;
                string source = "fallback";

                if (forceFallback)
                {
                    // 强制备胎：Sprites/Default 可 Shader.Find，混合写死天然 alpha（诊断 A/B）
                    result = FindByFind("Sprites/Default");
                    source = "fallback";
                }
                else
                {
                    // auto：枚举已加载 shader → resolver 选型 → 按名取实例（Standard 无法 Shader.Find，只能枚举）
                    var records = BuildLoadedRecords();
                    var sel = PhantomShaderResolver.Resolve(records);
                    if (sel.HasUsableTransparentShader)
                    {
                        Shader sh = FindLoadedByName(sel.RecommendedBodyShader);
                        if (sh != null) { result = sh; source = "enum"; }
                    }
                    if (result == null)
                    {
                        result = FindByFind("Sprites/Default");
                        source = "fallback";
                    }
                }

                s_body = result;
                s_cachedForceFallback = forceFallback;
                s_resolved = true;

                DouluoPlugin.Log.LogInfo("[PhantomMat] shader=" + (result != null ? result.name : "null")
                    + " source=" + source);
                return result;
            }

            // 从已加载 shader 枚举里按名取实例（Shader.Find 取不到被剥离的内建 shader 时用）
            private static Shader FindLoadedByName(string name)
            {
                if (string.IsNullOrEmpty(name)) return null;
                Shader[] all;
                try { all = Resources.FindObjectsOfTypeAll<Shader>(); }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("[PhantomMat] enum fail " + e.Message); return null; }
                if (all == null) return null;
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] != null && string.Equals(all[i].name, name, StringComparison.Ordinal)) return all[i];
                }
                return null;
            }

            // Shader.Find 取实例（Sprites/Default 等可 Find 的备胎）
            private static Shader FindByFind(string name)
            {
                try { return Shader.Find(name); }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("[PhantomMat] find [" + name + "] fail " + e.Message); return null; }
            }

            // 枚举全部已加载 shader → ShaderProbeRecord 列表（复用切片十a 的 BuildShaderRecord 属性探测）
            private static List<ShaderProbeRecord> BuildLoadedRecords()
            {
                var records = new List<ShaderProbeRecord>();
                var byName = new Dictionary<string, ShaderProbeRecord>(StringComparer.Ordinal);
                Shader[] all;
                try { all = Resources.FindObjectsOfTypeAll<Shader>(); }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("[PhantomMat] enum fail " + e.Message); return records; }
                if (all == null) all = new Shader[0];
                for (int i = 0; i < all.Length; i++)
                {
                    var r = BuildShaderRecord(all[i]);
                    if (string.IsNullOrEmpty(r.Name)) continue;
                    if (byName.ContainsKey(r.Name)) continue;
                    byName[r.Name] = r;
                    records.Add(r);
                }
                return records;
            }
        }

        // ---------- 幽灵材质（原版颜色 + 真透明） ----------

        private sealed class GhostMatRef
        {
            public Material Mat;
            public bool HasColor;
            public bool HasSkinColor;
        }

        private static class GhostMaterial
        {
            /// <summary>把整棵克隆的全部 Renderer（排除粒子）材质替换为透明材质（保留原版颜色/贴图/法线），返回材质引用列表供状态机驱动 alpha。</summary>
            public static List<GhostMatRef> Apply(GameObject go, Color tint)
            {
                var list = new List<GhostMatRef>();
                var renderers = go.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    var r = renderers[i];
                    if (r == null) continue;
                    if (r is ParticleSystemRenderer) continue; // 切片六：排除粒子（已在残留剥离 pass 处理）
                    var shared = r.sharedMaterials;
                    if (shared == null || shared.Length == 0) continue;
                    var built = new Material[shared.Length];
                    for (int m = 0; m < shared.Length; m++)
                    {
                        GhostMatRef builtRef = Build(shared[m], tint);
                        built[m] = builtRef != null ? builtRef.Mat : shared[m];
                        if (builtRef != null) list.Add(builtRef);
                    }
                    r.sharedMaterials = built;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }
                return list;
            }

            // 切片十b2（尘改向）：材质=生物原版颜色/贴图 + 真透明。
            // 不再剥 _MainTex/_BumpMap、不再单色 tint 覆盖、不再金属/光滑归零、不再 emission 清零。
            // 保留原版 _Color/_SkinColor/贴图/法线/自发光颜色，只换透明主体 shader（Standard 真透明优先 / Sprites/Default 备胎）+ alpha 混合。
            private static GhostMatRef Build(Material src, Color tint)
            {
                if (src == null) return null;
                Material mat = new Material(src);

                // 换透明主体 shader：Custom/Creature 是 opaque shader（无 _SrcBlend/_DstBlend/_ZWrite/_Mode），
                // 不换 shader 则 alpha 永远不吃（细案 v2 §1 病根）。原版颜色/贴图/法线随材质克隆保留。
                Shader target = GhostShaderSource.ResolveBodyShader(PhantomForceFallbackShader);
                if (target != null && mat.shader != target) mat.shader = target;

                // 换 shader 后按新 shader 属性名存在性重判（Standard/Sprites 只有 _Color，_SkinColor 随换 shader 自然丢弃）
                bool hasColor = mat.HasProperty("_Color");
                bool hasSkin = mat.HasProperty("_SkinColor");

                // 保留原版自发光颜色（龙 eye 等局部辉光是原版观感一部分）。Standard 下自发光靠 _EMISSION keyword，
                // 非黑才开（不再无脑清零）；近纯白病根是「单色白底 + HDR emission」，原版贴图下不存在。实测有问题留日志。
                if (mat.HasProperty("_EmissionColor"))
                {
                    Color e = mat.GetColor("_EmissionColor");
                    bool keepEmission = e.r > 0f || e.g > 0f || e.b > 0f;
                    if (keepEmission)
                    {
                        mat.EnableKeyword("_EMISSION");
                        DouluoPlugin.Log.LogInfo("[PhantomMat] emission kept r=" + e.r.ToString("0.00")
                            + " g=" + e.g.ToString("0.00") + " b=" + e.b.ToString("0.00"));
                    }
                    else
                    {
                        mat.DisableKeyword("_EMISSION");
                    }
                }
                else
                {
                    mat.DisableKeyword("_EMISSION");
                }

                // 换 Standard 后 _Mode/_SrcBlend/_DstBlend/_ZWrite 齐备，TryEnableTransparent 才真正生效；
                // Sprites/Default 无这些属性（混合写死天然 alpha），只走 SetOverrideTag/keyword/renderQueue。
                TryEnableTransparent(mat);

                // Cull Off（双面渲染）：避免薄片/翻面缺面（Sprites/Default 无 _Cull/_CullMode，天然单面）
                if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", 0);
                if (mat.HasProperty("_CullMode")) mat.SetInt("_CullMode", 0);

                // 切片六（B6）：魂灵感 rim 探测——仅当 shader 暴露 rim/fresnel 能力时设参，否则不硬造（零新依赖，06 定制 shader 评估）
                ApplyRimIfSupported(mat, tint);

                if (!hasColor && !hasSkin)
                {
                    DouluoPlugin.Log.LogWarning("[PhantomMat] material has no _Color/_SkinColor, cannot drive alpha: " + (mat.shader != null ? mat.shader.name : "null"));
                }
                return new GhostMatRef { Mat = mat, HasColor = hasColor, HasSkinColor = hasSkin };
            }

            // 尝试把材质切换为透明混合（Standard 风格参数 + renderQueue=Transparent）。
            // 若 shader 不支持透明混合（无 _SrcBlend/_DstBlend 等属性），端内将表现为不透明，实测结论留端内日志。
            private static void TryEnableTransparent(Material mat)
            {
                if (mat.HasProperty("_Mode")) mat.SetFloat("_Mode", 3f); // Standard: Transparent
                if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.EnableKeyword("_ALPHABLEND_ON");
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.renderQueue = 3000;
            }

            // 切片六（B6）：rim 能力探测。Custom/Creature shader 是否暴露 fresnel/边缘光参数无法离线核实（shader 编译在游戏侧），
            // 故此处运行时探测：有 _RimColor/_RimPower/_RimIntensity/_FresnelPower 或 shader 名含 rim/fresnel 才设参；
            // 不支持则不硬造（零新依赖底线），记一次性日志留 06 定制 shader 评估。
            private static bool s_rimSupportLogged;
            private static void ApplyRimIfSupported(Material mat, Color tint)
            {
                if (mat == null) return;
                bool supported = mat.HasProperty("_RimColor")
                    || mat.HasProperty("_RimPower")
                    || mat.HasProperty("_RimIntensity")
                    || mat.HasProperty("_FresnelPower")
                    || (mat.shader != null && mat.shader.name.IndexOf("rim", StringComparison.OrdinalIgnoreCase) >= 0)
                    || (mat.shader != null && mat.shader.name.IndexOf("fresnel", StringComparison.OrdinalIgnoreCase) >= 0);
                if (!supported)
                {
                    if (!s_rimSupportLogged)
                    {
                        s_rimSupportLogged = true;
                        DouluoPlugin.Log.LogInfo("[PhantomMat] rim not supported by shader " + (mat.shader != null ? mat.shader.name : "null") + " — defer to 06 custom shader");
                    }
                    return;
                }
                // 魂色提亮 1.4×、边缘 alpha 0.75；rim=pow(1-dot(N,V),2.5) 由 shader 内部实现，这里只设暴露参数
                Color rim = new Color(Mathf.Clamp01(tint.r * 1.4f), Mathf.Clamp01(tint.g * 1.4f), Mathf.Clamp01(tint.b * 1.4f), 0.75f);
                if (mat.HasProperty("_RimColor")) mat.SetColor("_RimColor", rim);
                if (mat.HasProperty("_RimPower")) mat.SetFloat("_RimPower", 2.5f);
                if (mat.HasProperty("_RimIntensity")) mat.SetFloat("_RimIntensity", 0.6f);
                if (mat.HasProperty("_FresnelPower")) mat.SetFloat("_FresnelPower", 2.5f);
                DouluoPlugin.Log.LogInfo("[PhantomMat] rim supported, applied: " + (mat.shader != null ? mat.shader.name : "null"));
            }
        }
    }
}
