using UnityEngine;

namespace DouluoDalu
{
    // 工单 13 全局安全销毁收口（根因：带 ZNetView 的预制体克隆若走 UnityEngine.Object.Destroy，
    // ZNetView.OnDestroy 不清理 ZNetScene.m_instances、不调 DestroyZDO、也不重置 zdo.Created，
    // 留下 FindInstance==null 的僵尸 ZDO -> ZNetScene.IsAreaReady(出生点) 永久 false -> 复活死锁）。
    // 规则：
    //   1) 有效 ZNetView -> 非本端先 ClaimOwnership，再 ZNetScene.instance.Destroy(go)；
    //   2) ZNetView 无效但其 ZDO 仍注册在 ZDOMan -> 同样优先走 ZNetScene.instance.Destroy(go)；
    //   3) 确认无有效 ZNetView 且无残留 ZDO -> 才允许 UnityEngine.Object.Destroy(go)。
    // 全部路径显式判空、零 catch：任何异常都按 Unity 常规炸出日志，绝不静默吞掉。
    //
    // m8-s07-meteor-s6 追加 SafeDestroyZNetTree / ScheduleDestroyTree：**自带嵌套 ZNetView 的 prefab**
    // （例：fx_fader_meteorsmash = 根 + 子物体 sfx_fader_spawn_meteor_arrival 各一个 ZNetView）必须逐个 ZDO
    // 走原版销毁链。为什么单递归版不够：ZNetScene.Destroy 只读 go.GetComponent<ZNetView>()（根，不含子物体，
    // 反编译 ZNetScene.cs:116-130）⇒ 子 ZDO 留在 ZDOMan 里 Created=true 却无活实例（僵尸），
    // 该区 IsAreaReady 永久 false（片 5.1 S-1 同型回归）。递归版语义 = 每个 ZNetView 各自按上面 1)/2)/3) 收尾。
    public static class ZNetDestroyUtil
    {
        public static void SafeDestroyZNet(GameObject go)
        {
            if (go == null) return;
            if (DestroyZdoOf(go.GetComponent<ZNetView>())) return;
            UnityEngine.Object.Destroy(go);
        }

        /// <summary>
        /// 递归版安全销毁（m8-s07-meteor-s6）：先按「深 → 浅」逐个清掉层级内**所有** ZNetView 的 ZDO，
        /// 再兜底销毁根本体。<c>GetComponentsInChildren</c> 自根向下返回 ⇒ 逆序遍历即「子先根后」：
        /// 子先死，根的销毁就不会把「还没清 ZDO 的子物体」连同对象一起带走（那正是僵尸 ZDO 的成因）。
        /// </summary>
        public static void SafeDestroyZNetTree(GameObject go)
        {
            if (go == null) return;
            ZNetView[] views = go.GetComponentsInChildren<ZNetView>(true);
            for (int i = views.Length - 1; i >= 0; i--)
            {
                ZNetView view = views[i];
                if (view == null) continue;
                GameObject target = view.gameObject;
                if (DestroyZdoOf(view)) continue;   // 原版销毁链已包含 Object.Destroy(target)
                UnityEngine.Object.Destroy(target);
            }
            // 兜底：没有 ZNetView 的层级（或 ZNetScene 不可用时的退世界路径）
            UnityEngine.Object.Destroy(go);
        }

        /// <summary>
        /// 单个 ZNetView 的 ZDO 收尾。返回值 = 是否已交给 <c>ZNetScene.instance.Destroy</c>（它自己会
        /// Object.Destroy 目标对象）；false = 这个 ZNetView 不需要/不能走原版链，调用方按普通销毁处理。
        /// </summary>
        private static bool DestroyZdoOf(ZNetView nv)
        {
            if (nv == null || ZNetScene.instance == null) return false;
            if (nv.IsValid())
            {
                if (!nv.IsOwner()) nv.ClaimOwnership();
                ZNetScene.instance.Destroy(nv.gameObject);
                return true;
            }
            ZDO zdo = nv.GetZDO();
            if (zdo == null || ZDOMan.instance == null) return false;
            if (ZDOMan.instance.GetZDO(zdo.m_uid) == null) return false;
            if (!nv.IsOwner()) nv.ClaimOwnership();
            ZNetScene.instance.Destroy(nv.gameObject);
            return true;
        }

        // 统一延迟销毁入口：所有"定时自毁"一律挂 DdTimedZNetDestroy，由组件在到期时走 SafeDestroyZNet
        public static void ScheduleDestroy(GameObject go, float delay)
        {
            Arm(go, delay, false);
        }

        /// <summary>
        /// 延迟**递归**销毁：自带嵌套 ZNetView 的演出 prefab 专用（见类头）。与 <see cref="ScheduleDestroy"/>
        /// 共用同一个定时组件，只是到期时改走 <see cref="SafeDestroyZNetTree"/>。
        /// </summary>
        public static void ScheduleDestroyTree(GameObject go, float delay)
        {
            Arm(go, delay, true);
        }

        private static void Arm(GameObject go, float delay, bool recursive)
        {
            if (go == null) return;
            var td = go.GetComponent<DdTimedZNetDestroy>();
            if (td == null) td = go.AddComponent<DdTimedZNetDestroy>();
            td.Recursive = recursive;
            td.DestroyAt = Time.time + Mathf.Max(0f, delay);
        }
    }

    // 轻量定时销毁组件：Update 到达 DestroyAt（Time.time）后调用 SafeDestroyZNet(gameObject)
    // （Recursive=true 时走 SafeDestroyZNetTree：递归清层级内每个 ZDO，见 ZNetDestroyUtil 类头）。
    // 对象若被其它路径提前销毁，本组件随对象一并消亡；不实现 OnDisable/OnDestroy，避免二次触发额外逻辑。
    public class DdTimedZNetDestroy : MonoBehaviour
    {
        public float DestroyAt = -1f;

        /// <summary>到期时是否递归清层级内全部 ZDO（自带嵌套 ZNetView 的 prefab 必须为 true）。</summary>
        public bool Recursive;

        void Update()
        {
            if (DestroyAt < 0f) return;
            if (Time.time >= DestroyAt)
            {
                DestroyAt = float.MaxValue; // 防重入：销毁回调链里若再进 Update，不再触发
                if (Recursive) ZNetDestroyUtil.SafeDestroyZNetTree(gameObject);
                else ZNetDestroyUtil.SafeDestroyZNet(gameObject);
            }
        }
    }
}
