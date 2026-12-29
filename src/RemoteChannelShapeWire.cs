using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 联机表现 C · Wave 1（#33 引导远端重建，零新 RPC / 零新 ZDO 键 / 零新段）。
    //
    // 两个纯表现件，生命周期寄生在 RemoteCastAreaRuntime 的远端域宿主（`dd_remote_zone_boundary`）上：
    //   ① DdRemoteChannelShapeWire：远端 cone/line 引导的**外圈真实范围线框**（本机对应件 =
    //      ChannelRangeVfx.DdChannelRangeIndicator 的 Cone/Line 外圈分支：同一套网格/同一套摆位公式/
    //      同一 GetRangeWireMaterial 线框材质 + 同一 ChannelRangeRules.OuterAlpha）；
    //   ② DdRemoteChannelFollow：远端引导圆心跟随施法者（自体型选敌时挂到宿主上，每帧把宿主钉到施法者位置）。
    //
    // 纪律（与 RemoteCastAreaRuntime 同一条）：纯表现、不碰结算；零 catch；判空早退；
    //   OnDestroy 显式 Destroy 自己那份实例材质（GetRangeWireMaterial 每次 new）；无独立 TTL
    //   （不算 expireAt / 不排 Destroy(gameObject, t) / 不 Invoke）；销毁随宿主连带（子节点/宿主组件）。
    // ============================================================================================

    /// <summary>
    /// 远端 cone/line 引导的外圈边界线框（宿主 = 远端域 host 的子节点；无独立生命周期）。
    /// 几何取载荷显式传回的绝对值（a = 锥深度/线长，b = 锥张角/线宽），摆位公式镜像
    /// <see cref="DdChannelRangeIndicator"/> 的 Cone/Line 外圈分支（同一常量单源 AimFeedbackRules）。
    /// 施法者仍在场时每帧跟随其位置（宿主跟随）+ 朝向（施法者当前水平 forward）。
    /// </summary>
    public sealed class DdRemoteChannelShapeWire : MonoBehaviour
    {
        private const float Lift = RangeVfxBudgetRules.GroundGapMeters;

        private AimShapeKind _kind;
        private float _a;
        private float _b;
        private Vector3 _fallbackForward;
        private Transform _follower;
        private Material _mat;

        /// <summary>造一枚远端引导线框（非 Cone/Line 或尺寸非法 ⇒ null，不画假形状）。</summary>
        public static DdRemoteChannelShapeWire Spawn(Transform host, AimShapeKind kind, float a, float b,
            float yawDeg, Color color, Transform follower)
        {
            if (host == null) return null;
            if (kind != AimShapeKind.Cone && kind != AimShapeKind.Line) return null;
            if (!(a > 0f) || float.IsNaN(a) || float.IsInfinity(a)) return null;
            if (!(b > 0f) || float.IsNaN(b) || float.IsInfinity(b)) return null;

            Mesh mesh = kind == AimShapeKind.Cone
                ? ProcAssets.GetOrCreateConeSectorMesh(b)
                : ProcAssets.GetOrCreateLineRibbonMesh();
            if (mesh == null) return null;

            var go = new GameObject("dd_remote_channel_shape_wire");
            go.transform.SetParent(host, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            Color wireColor = color;
            wireColor.a = ChannelRangeRules.OuterAlpha;
            Material mat = ProcAssets.GetRangeWireMaterial(wireColor);
            if (mat != null) mr.sharedMaterial = mat;

            var c = go.AddComponent<DdRemoteChannelShapeWire>();
            c._kind = kind;
            c._a = a;
            c._b = b;
            c._fallbackForward = Quaternion.Euler(0f, yawDeg, 0f) * Vector3.forward;
            c._follower = follower;
            c._mat = mat;
            c.Place();
            return c;
        }

        /// <summary>挂起联动（RemoteCastAreaRuntime.Tick 的同一份 shown 布尔）：幂等。</summary>
        public void SetShown(bool shown)
        {
            if (gameObject.activeSelf != shown) gameObject.SetActive(shown);
        }

        void Update()
        {
            Place();
        }

        private void Place()
        {
            Vector3 forward = _follower != null ? _follower.forward : _fallbackForward;
            Vector3 fwd = forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
            Quaternion rot = Quaternion.LookRotation(fwd.normalized, Vector3.up);
            if (_kind == AimShapeKind.Cone)
            {
                transform.localPosition = new Vector3(0f, Lift, 0f);
                transform.rotation = rot;
                transform.localScale = new Vector3(_a, 1f, _a);
            }
            else
            {
                transform.localPosition = new Vector3(0f,
                    Lift + AimFeedbackRules.LineCrossHalfSpan * AimFeedbackRules.LineYSquash * _b, 0f);
                transform.rotation = rot;
                transform.localScale = new Vector3(_b, _b * AimFeedbackRules.LineYSquash, _a);
            }
        }

        void OnDestroy()
        {
            // 实例材质必须显式释放（GetRangeWireMaterial 每次 new；不释放 = 长局泄漏）
            if (_mat != null)
            {
                Destroy(_mat);
                _mat = null;
            }
        }
    }

    /// <summary>
    /// 远端引导圆心跟随（Wave 1 #33）：挂在远端域宿主上，每帧把宿主位置钉到施法者当前位置。
    /// 只由 <see cref="RemoteCastAreaRuntime"/> 在「引导 + 自体型选敌」时挂载；施法者失效即停（宿主清场由 Tick 负责）。
    /// </summary>
    public sealed class DdRemoteChannelFollow : MonoBehaviour
    {
        public Transform Follower;

        void Update()
        {
            if (Follower != null) transform.position = Follower.position;
        }
    }
}
