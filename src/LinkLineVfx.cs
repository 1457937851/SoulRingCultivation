using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// B 波 · B3：**生命链接的本地绿色连线**（<c>DdLinkLine</c>，纯本地表现，零 RPC、零 ZDO、零 cfg）。
    ///
    /// 存在理由：机制早就能替队友分摊伤害，但玩家在屏幕上完全看不出「谁连着我」。本组件把
    /// <see cref="AllyDamageShareRuntime"/> 的既有链接画成一条两端跟随的绿线——**只画，不参与任何结算**，
    /// 也绝不向网络侧写任何东西（队友看不到你的线：本地-only 是 2026-12-07 规格拍板 #3 的取舍）。
    ///
    /// 为什么复用 ProcAssets 而不自拼几何：
    ///   · 网格 = <see cref="ProcAssets.GetOrCreateLineRibbonMesh"/>（与一次性线光带 DdLineStreakVfx 同一份交叉光带）；
    ///   · 材质 = <see cref="ProcAssets.GetRangeWireMaterial"/>（每次 new 一份实例材质，清主纹理 ⇒ 无 UV 网格也照常染色）；
    ///   · 宽度换算 = <see cref="LinkLineRules.MeshScaleFor"/>（转调 LineStreakFxRules，横向全宽单源）。
    /// 本文件因此**不出现任何 GameObject.CreatePrimitive**（禁令区：3D 实体禁代码自拼几何）。
    ///
    /// 材质与网格归属：实例材质由本组件在 <c>OnDestroy</c> 释放；网格是 ProcAssets 的**共享**缓存，绝不 Destroy
    /// （误删会让同屏其它线一起消失，且下次重建期间所有引用同一网格的视觉变空白）。
    /// </summary>
    public sealed class DdLinkLine : MonoBehaviour
    {
        private Transform _from;
        private Transform _to;
        private Material _mat;
        private float _widthScale;
        private float _bornAt;

        /// <summary>
        /// 建立一条线（**唯一的 GameObject 创建点**）。两端都需要 Transform：任一端为空直接返回 null，
        /// 调用方（<see cref="LinkLineVfx"/>）会在下一帧重试或摘表。
        /// </summary>
        public static DdLinkLine Spawn(Transform from, Transform to)
        {
            if (from == null || to == null) return null;

            var go = new GameObject("dd_link_line");
            var mat = ProcAssets.GetRangeWireMaterial(BaseColor);
            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = ProcAssets.GetOrCreateLineRibbonMesh();
            var renderer = go.AddComponent<MeshRenderer>();
            if (mat != null) renderer.sharedMaterial = mat;

            var line = go.AddComponent<DdLinkLine>();
            line._from = from;
            line._to = to;
            line._mat = mat;
            line._widthScale = LinkLineRules.MeshScaleFor(LinkLineRules.WidthMeters);
            line._bornAt = Time.time;
            // 首帧就摆一次：否则这一帧会停在原点，读到的是「一根穿过世界原点的怪线」
            line.Refresh();
            return line;
        }

        private static Color BaseColor
        {
            get { return new Color(LinkLineRules.ColorR, LinkLineRules.ColorG, LinkLineRules.ColorB, LinkLineRules.AlphaStart); }
        }

        void LateUpdate()
        {
            // LateUpdate 是刻意的：角色位置在 Update 里被算完（含 Animator/物理推挤）之后才取，
            // 否则线头会永远落后角色一帧，快速跑动时看得很清楚。
            Refresh();
        }

        /// <summary>按两端胸口点重摆位置/朝向/拉伸，并刷新呼吸宽度与 alpha。</summary>
        internal void Refresh()
        {
            if (_from == null || _to == null)
            {
                Destroy(gameObject);
                return;
            }

            Vector3 from = _from.position + Vector3.up * LinkLineRules.EndpointHeightMeters;
            Vector3 to = _to.position + Vector3.up * LinkLineRules.EndpointHeightMeters;

            DdVec3 direction;
            float length;
            if (!LinkLineRules.TrySegment(
                    new DdVec3(from.x, from.y, from.z),
                    new DdVec3(to.x, to.y, to.z),
                    out _,
                    out direction,
                    out length))
            {
                // 两端重合（&lt; 0.05m，多为同格叠人/瞬移同帧）：此时方向无意义，直接摘线，等下一帧重建
                Destroy(gameObject);
                return;
            }

            // 网格 z∈[0,1] 沿 +Z 生长（与 DdLineStreakVfx 同口径）⇒ 原点钉在起点，长度交给 localScale.z
            transform.position = from;
            Vector3 forward = new Vector3(direction.X, direction.Y, direction.Z);
            // 队友正好在头顶/脚底时 forward 与 up 几乎平行，LookRotation 会退化 ⇒ 换一个辅助轴
            Vector3 up = Mathf.Abs(forward.normalized.y) > 0.99f ? Vector3.right : Vector3.up;
            transform.rotation = Quaternion.LookRotation(forward, up);

            float width = _widthScale * LinkLineRules.WidthScaleAt(Time.time - _bornAt);
            transform.localScale = new Vector3(width, width, length);

            if (_mat != null)
            {
                Color color = BaseColor;
                color.a = LinkLineRules.AlphaAt(Time.time - _bornAt);
                ProcAssets.SetMaterialColor(_mat, color);
            }
        }

        void OnDestroy()
        {
            // 只释放**自己的**实例材质（GetRangeWireMaterial 每次 new）；共享网格不动
            if (_mat != null)
            {
                Destroy(_mat);
                _mat = null;
            }
        }
    }

    /// <summary>
    /// 生命链接连线的本地登记表（<see cref="DdLinkLine"/> 的宿主）。
    ///
    /// **单源纪律（本片最重要的不变量）**：这里**不是**第二份链接状态。伤害分摊的真源仍然是
    /// <see cref="AllyDamageShareRuntime"/> 的 <c>s_activeLinksByProtector</c> 账本与本机发出的注册 RPC；
    /// 本表只保存「画哪些线」所需的引用（两端 Player + 寿命 + 半径），并且：
    ///   · 受术端（我是被保护的一方）每帧**回查账本**（<see cref="AllyDamageShareRuntime.TryGetActiveLink"/>），
    ///     账本记录消失/到期 ⇒ 线同帧摘掉，寿命与半径也直接取账本值，不另算一份；
    ///   · 两端断线判据只有一条纯函数 <see cref="LinkLineRules.ShouldKeepLine"/>（内部转调
    ///     <see cref="AllyDamageShareRules.IsEligibleAlly"/>，与伤害分摊同一个谓词）。
    ///
    /// **零网络**：本文件不引用 ZRoutedRpc / ZDO / ZNetScene，也不发任何 RPC——线只画在本地这台机器上。
    /// </summary>
    public static class LinkLineVfx
    {
        private sealed class LineEntry
        {
            /// <summary>施法者 / 保护者（分摊方）。受术端在解析成功前为 null。</summary>
            public Player Protector;

            /// <summary>施法端的队友（受术端只用本地玩家，不存）。</summary>
            public Player Ally;

            /// <summary>非 0 ⇒ 受术端登记：寿命/半径每帧回查账本，保护者按此 peer id 惰性解析。</summary>
            public long LedgerPeerId;

            /// <summary>到期时刻（秒）。受术端每帧用账本 <c>LinkRecord.ExpireAt</c> 覆盖。</summary>
            public float ExpireAt;

            /// <summary>有效半径（米）。受术端每帧用账本 <c>LinkRecord.RadiusMeters</c> 覆盖。</summary>
            public float RadiusMeters;

            /// <summary>视觉实例（尚未建出时为 null，<see cref="Tick"/> 会补建）。</summary>
            public DdLinkLine Line;
        }

        private static readonly List<LineEntry> s_entries = new List<LineEntry>();

        /// <summary>当前登记的线条数（只读；诊断/回归读数，<see cref="Tick"/> 之外不驱动任何行为）。</summary>
        public static int ActiveLineCount
        {
            get { return s_entries.Count; }
        }

        /// <summary>
        /// 施法端登记：两端都已知（<see cref="AllyDamageShareRuntime.ExecuteShareOrDegrade"/> 的链接循环里调）。
        /// 时长/半径与本次 RPC 携带的完全一致，因此线消失的时点与队友账本到期的时点对齐。
        /// </summary>
        public static void Link(Player protector, Player ally, float seconds, float radiusMeters)
        {
            if (protector == null || ally == null || protector == ally) return;
            if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds <= 0f) return;

            // 同一对（施法者, 队友）重复施放 = 刷新寿命，**不叠加**第二条线：
            // 队友账本本来就是「每保护者一条」，视觉必须同数（否则重施一次就会把 8 条额度吃光，
            // 且两条重叠线的 alpha 会相叠变成一条更亮的线）。
            for (int i = 0; i < s_entries.Count; i++)
            {
                if (s_entries[i].LedgerPeerId == 0L && s_entries[i].Protector == protector && s_entries[i].Ally == ally)
                {
                    s_entries[i].ExpireAt = Time.time + seconds;
                    s_entries[i].RadiusMeters = NormalizeRadius(radiusMeters);
                    return;
                }
            }

            if (s_entries.Count >= LinkLineRules.MaxLines) return;   // T7：满 8 条后新线不画（链接本身照旧生效）

            var entry = new LineEntry
            {
                Protector = protector,
                Ally = ally,
                ExpireAt = Time.time + seconds,
                RadiusMeters = NormalizeRadius(radiusMeters)
            };
            s_entries.Add(entry);
            entry.Line = DdLinkLine.Spawn(protector.transform, ally.transform);
        }

        /// <summary>
        /// 受术端登记（<see cref="AllyDamageShareRuntime.ReceiveLinkRegistration"/> 末尾调）：
        /// 保护者此刻可能还没进场景，故只记 peer id，由 <see cref="Tick"/> 每帧惰性解析。
        /// 同一保护者重复注册 = 刷新寿命，**不叠加**第二条线（账本本身就是「每保护者一条」）。
        /// </summary>
        public static void Link(Player local, long protectorPeerId, float seconds, float radiusMeters)
        {
            if (local == null || protectorPeerId == 0L) return;
            if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds <= 0f) return;

            for (int i = 0; i < s_entries.Count; i++)
            {
                if (s_entries[i].LedgerPeerId == protectorPeerId)
                {
                    s_entries[i].ExpireAt = Time.time + seconds;
                    s_entries[i].RadiusMeters = NormalizeRadius(radiusMeters);
                    return;
                }
            }

            if (s_entries.Count >= LinkLineRules.MaxLines) return;

            var entry = new LineEntry
            {
                LedgerPeerId = protectorPeerId,
                ExpireAt = Time.time + seconds,
                RadiusMeters = NormalizeRadius(radiusMeters)
            };
            s_entries.Add(entry);
            // 保护者已在本场景里的话立刻建线（绝大多数情况），否则等 Tick
            entry.Protector = AllyDamageShareRuntime.FindPlayerByPeerId(protectorPeerId);
            if (entry.Protector != null) entry.Line = DdLinkLine.Spawn(entry.Protector.transform, local.transform);
        }

        /// <summary>摘掉全部连线并清表（退世界 / 总开关关闭 / 本地死亡）。</summary>
        public static void ClearAll()
        {
            for (int i = 0; i < s_entries.Count; i++)
            {
                if (s_entries[i].Line != null) Object.Destroy(s_entries[i].Line.gameObject);
            }
            s_entries.Clear();
        }

        /// <summary>
        /// 每帧一次的生命期巡检（挂在 DouluoPlugin.Update）：摘掉到期 / 死亡 / PvP / 出半径 / 账本已断的线。
        /// <b>T6 首行早退</b>：没有登记时直接返回，不碰 GameObject / 材质 / Physics。
        /// </summary>
        public static void Tick()
        {
            if (s_entries.Count == 0) return;

            // 总开关关掉时不留残线：Tick 刻意挂在 CfgEnabled 早退**之前**，所以这里自己兜住
            if (DouluoPlugin.CfgEnabled != null && !DouluoPlugin.CfgEnabled.Value)
            {
                ClearAll();
                return;
            }

            Player local = Player.m_localPlayer;
            if (local == null || local.IsDead())
            {
                ClearAll();
                return;
            }

            float now = Time.time;
            for (int i = s_entries.Count - 1; i >= 0; i--)
            {
                LineEntry entry = s_entries[i];
                bool ledgerBound = entry.LedgerPeerId != 0L;

                if (ledgerBound)
                {
                    // 账本是唯一真源：记录不在（到期/被清）= 链接已断 ⇒ 线同帧摘掉，不自己算寿命
                    AllyDamageShareRuntime.LinkRecord record;
                    if (!AllyDamageShareRuntime.TryGetActiveLink(entry.LedgerPeerId, out record))
                    {
                        RemoveAt(i);
                        continue;
                    }
                    entry.ExpireAt = record.ExpireAt;
                    entry.RadiusMeters = record.RadiusMeters;
                    if (entry.Protector == null)
                    {
                        entry.Protector = AllyDamageShareRuntime.FindPlayerByPeerId(entry.LedgerPeerId);
                    }
                    if (entry.Protector == null) continue;   // 保护者还没进场景：账本还在，等下一帧
                }

                Player protector = entry.Protector;
                Player ally = ledgerBound ? local : entry.Ally;
                if (protector == null || ally == null)
                {
                    RemoveAt(i);
                    continue;
                }

                float distance = Vector3.Distance(protector.transform.position, ally.transform.position);
                if (!LinkLineRules.ShouldKeepLine(
                        protector.IsPVPEnabled(),
                        protector.IsDead(),
                        ally.IsPVPEnabled(),
                        ally.IsDead(),
                        distance,
                        entry.RadiusMeters,
                        now,
                        entry.ExpireAt))
                {
                    RemoveAt(i);
                    continue;
                }

                if (entry.Line == null) entry.Line = DdLinkLine.Spawn(protector.transform, ally.transform);
            }
        }

        private static void RemoveAt(int index)
        {
            LineEntry entry = s_entries[index];
            s_entries.RemoveAt(index);
            if (entry.Line != null) Object.Destroy(entry.Line.gameObject);
        }

        private static float NormalizeRadius(float radiusMeters)
        {
            if (float.IsNaN(radiusMeters) || float.IsInfinity(radiusMeters) || radiusMeters <= 0f)
            {
                return AllyDamageShareRules.DefaultRadiusMeters;
            }
            return radiusMeters;
        }
    }
}
