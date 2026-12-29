using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 联机表现 C · Wave 3（kind 5 `MeteorDescent`）：远端陨石俯冲「燃烧岩块」皮肤（#37 剩余项）。
    /// <para>
    /// 本机 <c>MeteorDescentRuntime.BeginDescent</c> 在起演帧广播一个 kind 5 包（airStart / landPos / duration
    /// 全为发送端绝对值）；远端在这里按同一套观感参数重建一颗跟随施法者的燃烧岩块。
    /// </para>
    /// <para>
    /// <b>同构不抽单源</b>：本机 <c>BuildMeteorVisual</c> / <c>BuildNativeRock</c> / <c>BuildProceduralFallbackRock</c> /
    /// <c>FlyStep</c> 四个方法带 10+ 条逐字锁（改了就要动一堆锁），所以 Wave 3 拍板**本机一字不改**；
    /// 远端在这份新文件里同构重写，全部数值读 Core <see cref="MeteorDescentRules.AirRock*"/> 常量
    /// （由 Wave 3 测试源码锁逐字拴住两边，改一边不改另一边必红）。
    /// </para>
    /// <para>
    /// 纪律：**零 catch**（Gate b 红线）、纯表现（不结算 / 不碰撞 / 不碰命中作用域 / 不写 ZDO）、
    /// 不读本机玩家（施法者由 RPC 发送者反查后传入；自收回环已在 <c>RemoteCastFxRuntime.OnRpc</c> 统一挡掉）。
    /// 共享资产（原版石体网格/材质）**禁止 Destroy**；自建资源（光晕材质 / 兜底扰动网格）在 <c>OnDestroy</c> 里销毁。
    /// </para>
    /// <para>
    /// 已知观感差（尘已知悉接受）：远端会同时看到「队友本体 + 燃烧岩块」两套（本机起演时藏了自己的本体）；
    /// 远端不做隐藏本体（会与 BeastMorph / 魂环渲染打架，超 Wave 3 范围）。
    /// </para>
    /// </summary>
    public static class RemoteCastMeteorRuntime
    {
        private static readonly List<DdRemoteMeteorSkin> s_live = new List<DdRemoteMeteorSkin>();

        /// <summary>当前存活远端岩块数（只读；探针 / 测试用）。</summary>
        public static int LiveCount { get { return s_live.Count; } }

        /// <summary>
        /// 重建一颗远端燃烧岩块。返回 false = 拒绝（载荷为空 / 场景未就绪 / 时长或坐标非法）。
        /// <paramref name="caster"/> 可为 null（发送者已离场 ⇒ 幽灵态：按 Core 进度在 airStart→landPos 间插值）。
        /// </summary>
        public static bool Register(SkillFxMeteorDescent m, Player caster)
        {
            if (m == null) return false;
            if (ZNetScene.instance == null) return false;

            Vector3 airStart = new Vector3(m.AirStart.X, m.AirStart.Y, m.AirStart.Z);
            Vector3 landPos = new Vector3(m.LandPos.X, m.LandPos.Y, m.LandPos.Z);
            float duration = m.Duration;
            if (!IsFinite(airStart) || !IsFinite(landPos)) return false;
            if (!(duration > 0f) || float.IsNaN(duration) || float.IsInfinity(duration)) return false;

            var go = new GameObject("dd_remote_meteor_rock");
            Vector3 startPos = (caster != null ? caster.transform.position : airStart)
                + Vector3.up * MeteorDescentRules.AirRockHeightOffsetMeters;
            go.transform.position = startPos;

            var skin = go.AddComponent<DdRemoteMeteorSkin>();
            skin.Init(caster, airStart, landPos, duration);
            s_live.Add(skin);
            return true;
        }

        internal static void Unregister(DdRemoteMeteorSkin skin)
        {
            if (skin == null) return;
            s_live.Remove(skin);
        }

        /// <summary>退世界清场：销毁全部存活岩块宿主并清空账本（静态 list 不能留悬挂引用）。</summary>
        public static void ResetOnExitWorld()
        {
            for (int i = 0; i < s_live.Count; i++)
            {
                DdRemoteMeteorSkin s = s_live[i];
                if (s != null) UnityEngine.Object.Destroy(s.gameObject);
            }
            s_live.Clear();
        }

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
                && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }
    }

    /// <summary>
    /// 远端燃烧岩块宿主（纯表现）：逐帧跟随施法者（+0.8m）、三轴自转、0.25→1 入场放大；
    /// 落地帧（duration + 0.05s）或施法者死亡即自毁；施法者已离场 ⇒ 幽灵态按 Core 进度插值。
    /// </summary>
    public sealed class DdRemoteMeteorSkin : MonoBehaviour
    {
        private Player _caster;
        private Vector3 _airStart;
        private Vector3 _landPos;
        private float _duration;
        private float _startedAt;
        private Material _glowMat;
        private Mesh _lumpyMesh;

        public void Init(Player caster, Vector3 airStart, Vector3 landPos, float duration)
        {
            _caster = caster;
            _airStart = airStart;
            _landPos = landPos;
            _duration = duration;
            _startedAt = Time.time;

            Mesh rockMesh;
            Material rockMaterial;
            if (FaderEntranceFx.TryGetMeteorRockModel(out rockMesh, out rockMaterial))
            {
                BuildNativeRock(rockMesh, rockMaterial);
            }
            else
            {
                BuildProceduralFallbackRock();
            }

            // 光晕层（与本机同构）：橙色半透明加法球，维持「燃烧」观感；材质自建 ⇒ OnDestroy 里销毁
            GameObject glow = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Collider glowCollider = glow.GetComponent<Collider>();
            if (glowCollider != null) Destroy(glowCollider);
            glow.name = "glow";
            glow.transform.SetParent(transform, false);
            MeshRenderer glowRenderer = glow.GetComponent<MeshRenderer>();
            if (glowRenderer != null)
            {
                _glowMat = ProcAssets.GetGlowMaterial(new Color(
                    MeteorDescentRules.AirRockGlowR, MeteorDescentRules.AirRockGlowG,
                    MeteorDescentRules.AirRockGlowB, MeteorDescentRules.AirRockGlowA));
                if (_glowMat != null) glowRenderer.sharedMaterial = _glowMat;
            }
            glow.transform.localScale = Vector3.one * MeteorDescentRules.AirRockGlowScale;

            transform.localScale = Vector3.one * MeteorDescentRules.AirRockStartScale;
        }

        /// <summary>原版石体支线：共享 mesh / 材质（**不复制、不新建、不销毁**），最长边归一 + 几何中心对齐。</summary>
        private void BuildNativeRock(Mesh mesh, Material material)
        {
            var rock = new GameObject("rock");
            rock.transform.SetParent(transform, false);

            var filter = rock.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = rock.AddComponent<MeshRenderer>();
            if (material != null) renderer.sharedMaterial = material;

            Bounds bounds = mesh.bounds;
            float scale = FaderEntranceFxRules.ResolveAirRockUniformScale(
                bounds.size.x, bounds.size.y, bounds.size.z, FaderEntranceFxRules.MeteorAirRockLongestEdgeMeters);
            rock.transform.localScale = Vector3.one * scale;
            rock.transform.localPosition = -bounds.center * scale;
        }

        /// <summary>兜底支线（资源漂移）：顶点扰动球 + 橙色自发光材质；扰动网格自建 ⇒ OnDestroy 里销毁。</summary>
        private void BuildProceduralFallbackRock()
        {
            GameObject rock = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Collider collider = rock.GetComponent<Collider>();
            if (collider != null) Destroy(collider);
            rock.name = "rock";
            rock.transform.SetParent(transform, false);
            MeshFilter mf = rock.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                // 共享 mesh 不能改顶点：复制一份再扰动
                Mesh lumpy = Instantiate(mf.sharedMesh);
                Vector3[] verts = lumpy.vertices;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 v = verts[i];
                    float noise = Mathf.Sin(v.x * 7.3f) * Mathf.Cos(v.y * 5.1f) * Mathf.Sin(v.z * 6.7f);
                    verts[i] = v * (1f + noise * 0.18f);
                }
                lumpy.vertices = verts;
                lumpy.RecalculateNormals();
                mf.sharedMesh = lumpy;
                _lumpyMesh = lumpy;
            }
            MeshRenderer mr = rock.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                Material mat = ProcAssets.GetMaterial(new Color(
                    MeteorDescentRules.AirRockFallbackR, MeteorDescentRules.AirRockFallbackG,
                    MeteorDescentRules.AirRockFallbackB));
                if (mat != null) mr.sharedMaterial = mat;
            }
            rock.transform.localScale = new Vector3(
                MeteorDescentRules.AirRockFallbackScaleX, MeteorDescentRules.AirRockFallbackScaleY,
                MeteorDescentRules.AirRockFallbackScaleZ);
        }

        void Update()
        {
            if (ZNetScene.instance == null) { Destroy(gameObject); return; }
            if (_caster != null && _caster.IsDead()) { Destroy(gameObject); return; }

            float elapsed = Time.time - _startedAt;
            // 施法者还在 ⇒ 跟人（与本机 FlyStep 同口径）；已离场（Unity fake-null）⇒ 幽灵态按 Core 进度插值
            Vector3 basePos = _caster != null
                ? _caster.transform.position
                : Vector3.Lerp(_airStart, _landPos, MeteorDescentRules.DescentVerticalProgress(elapsed));
            transform.position = basePos + Vector3.up * MeteorDescentRules.AirRockHeightOffsetMeters;

            float dt = Time.deltaTime;
            transform.Rotate(
                dt * MeteorDescentRules.AirRockSpinXDegPerSec,
                dt * MeteorDescentRules.AirRockSpinYDegPerSec,
                dt * MeteorDescentRules.AirRockSpinZDegPerSec,
                Space.Self);
            transform.localScale = Vector3.one * MeteorDescentRules.AirRockScaleAt(elapsed);

            // 落地帧收（本机同帧；+0.05s 余量防网格抖动）
            if (elapsed >= _duration + 0.05f) Destroy(gameObject);
        }

        void OnDestroy()
        {
            RemoteCastMeteorRuntime.Unregister(this);
            if (_glowMat != null)
            {
                Destroy(_glowMat);
                _glowMat = null;
            }
            if (_lumpyMesh != null)
            {
                Destroy(_lumpyMesh);
                _lumpyMesh = null;
            }
        }
    }
}
