using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // G36（13 单范围 6）实体句柄权威 · Core 纯逻辑层（零 Unity / 零 BepInEx / 零 ZDO，可 xUnit 直测）
    //
    // 设计契约：.scratch/m8-custom-soul-skill-platform/g36-entity-handle-authority-design.md
    // 权威层级：**本机 owner 权威 L1 + 单源判定**。服务器授权层（L2）只冻结线格式与裁决枚举、
    // 不接任何 RPC——实体不同步（零 ZDO），服务器看不见实体，接 RPC = 假校验（提案 §2.1）。
    // 诚实措辞（提案 §2.1 硬要求）：本层是「实体句柄账本（本机 owner 权威，服务器授权层预留）」，
    // 任何文案/注释不得写成「服务器权威实体」。
    //
    // 结构：
    //   * 复合句柄 (ownerUid, seq)：线格式 `ddeh1\t<uid>\t<seq>`（与 ddcastvis1/ddcleanse1 同族）；
    //   * DdEntityLedger：底层复用 FieldSlotRegistry<DdEntityRecord>（容器/注销/Prune 单一实现），
    //     账本另管 seq 按 owner 分配 + 三道上限淘汰（MaxEntries/每 owner/每 (owner,kind)）；
    //   * DdEntityOpRules / DdEntityRecastRules / DdEntityLifecycleRules：三组纯判定（单源，禁止各处自写）；
    //   * DdEntityHandleCodec：线格式编解码（头不认 = 整包丢弃，不猜不回落）。
    // ============================================================================================

    /// <summary>账本收纳的实体类别（本片只纳本地实体：域/陷阱/召唤/投射物；骨墙/障碍不进，提案 §2.5）。</summary>
    public enum DdEntityKind
    {
        Zone = 0,
        Trap = 1,
        Summon = 2,
        Projectile = 3
    }

    /// <summary>二次操作类型（引爆/收回/迁移）。</summary>
    public enum DdEntityOp
    {
        Detonate = 0,
        Recall = 1,
        Relocate = 2
    }

    /// <summary>二次操作裁决（冻结枚举，L2 服务器裁决层复用同一套值域）。</summary>
    public enum DdEntityOpVerdict
    {
        Allowed = 0,
        NotOwner = 1,
        UnknownHandle = 2,
        Expired = 3,
        KindMismatch = 4,
        SkillMismatch = 5,
        OutOfRange = 6,
        CapReached = 7,
        NotSupported = 8,
        Suspended = 9
    }

    /// <summary>二次操作目标范围（09 片做「参数 → 枚举」映射；缺省 Primary）。</summary>
    public enum DdEntityOpScope
    {
        Primary = 0,
        NearestAim = 1,
        All = 2
    }

    /// <summary>实体支持的操作掩码（账本记录与 IEntityOpTarget 共用；Register 时取交集）。</summary>
    [Flags]
    public enum DdEntityOpMask
    {
        None = 0,
        Detonate = 1,
        Recall = 2,
        Relocate = 4,
        All = Detonate | Recall | Relocate
    }

    /// <summary>
    /// 实体账本记录（Core 纯数据）：注册瞬间全部定格。
    /// <see cref="Seq"/> 由账本按 owner 单调分配（复合句柄第二段）；OwnerUid 注册时定格、
    /// 之后绝不重算（玩家 ZDO owner 会变，重算会导致「同一实体前后认两个主」，提案 §2.2）。
    /// </summary>
    public sealed class DdEntityRecord
    {
        public long OwnerUid;
        public int Seq;
        public int CasterActorId;
        public string SkillId = "";
        public DdEntityKind Kind;
        public DdVec3 Pos;
        public float Radius;
        public float SpawnAt;
        public float ExpireAt;
        public DdEntityOpMask Ops;
    }

    /// <summary>账本只读快照行（探针 / 14 单配额消费用；与账本内部条目一一对应）。</summary>
    public readonly struct DdEntityRecordView
    {
        public readonly int Handle;
        public readonly long OwnerUid;
        public readonly int Seq;
        public readonly int CasterActorId;
        public readonly string SkillId;
        public readonly DdEntityKind Kind;
        public readonly DdVec3 Pos;
        public readonly float Radius;
        public readonly float SpawnAt;
        public readonly float ExpireAt;
        public readonly DdEntityOpMask Ops;

        public DdEntityRecordView(int handle, DdEntityRecord r)
        {
            Handle = handle;
            OwnerUid = r.OwnerUid;
            Seq = r.Seq;
            CasterActorId = r.CasterActorId;
            SkillId = r.SkillId;
            Kind = r.Kind;
            Pos = r.Pos;
            Radius = r.Radius;
            SpawnAt = r.SpawnAt;
            ExpireAt = r.ExpireAt;
            Ops = r.Ops;
        }
    }

    /// <summary>
    /// 实体句柄账本（Core 纯逻辑）：实例存续与 seq 分配的唯一真源。
    /// 底层复用 <see cref="FieldSlotRegistry{T}"/>（容器/注销/Prune 单一实现，不另写第二套 prune）；
    /// 账本自管的只有「seq 按 owner 分配」与「上限淘汰」，所有写操作最终都落在容器上，避免双账本漂移（提案 R1）。
    ///
    /// 五条不变量（提案 §2.3 验收标准）：
    ///   1. 单一写入口：全仓只有 DdEntityHandleRuntime 调用本账本写方法（xUnit 源码锁）；
    ///   2. 登销成对：实体在自己 OnDestroy 反注销自己的句柄；
    ///   3. 时间单源：只用 Time.time（宿主持有），禁用网络时钟口径（会引入 ±延迟的不一致）；
    ///   4. 硬上限安全阀：MaxEntries=64 / 每 owner 16 / 每 (owner,kind) 8，超限淘汰最老并上报句柄
    ///      （清账本 ≠ 销毁对象——被淘汰实体继续走自然生命周期，只是不再可二次操作）；
    ///   5. 清账本 ≠ 销毁对象：ResetOnExitWorld 只清账本；Recall 只销毁对象（对象 OnDestroy 反注销）。
    /// </summary>
    public sealed class DdEntityLedger
    {
        /// <summary>全局条目硬上限（安全阀，不是玩法配额——配额归 14 单，本片只给 CountByOwner）。</summary>
        public const int MaxEntries = 64;

        /// <summary>每 owner 条目硬上限。</summary>
        public const int MaxPerOwner = 16;

        /// <summary>每 (owner, kind) 条目硬上限。</summary>
        public const int MaxPerOwnerKind = 8;

        private sealed class Entry
        {
            public int Handle;
            public DdEntityRecord Record;
        }

        // 「任何 owner / 任何 kind」哨兵（ownerUid 注册时钳 ≥0，kind 枚举 ≥0，哨兵不会撞真实值）
        private const long AnyOwner = long.MinValue;
        private const DdEntityKind AnyKind = (DdEntityKind)(-1);

        private readonly FieldSlotRegistry<DdEntityRecord> _slots = new FieldSlotRegistry<DdEntityRecord>();
        private readonly List<Entry> _entries = new List<Entry>();
        private readonly Dictionary<long, int> _nextSeqByOwner = new Dictionary<long, int>();
        private static readonly int[] s_noEviction = new int[0];

        /// <summary>当前存活条目数。</summary>
        public int Count { get { return _entries.Count; } }

        /// <summary>存活记录（按注册顺序；调用方只读，判定一律走 Rules 纯函数）。</summary>
        public IReadOnlyList<DdEntityRecord> LiveRecords { get { return _slots.Items; } }

        /// <summary>
        /// 登记：分配 seq、入容器、执行上限淘汰。返回句柄（&gt;0；record 为 null 返回 0）；
        /// <paramref name="evictedHandles"/> 报告本次淘汰的句柄（空表 = 无淘汰，绝不静默丢）。
        /// </summary>
        public int Register(DdEntityRecord record, out IReadOnlyList<int> evictedHandles)
        {
            evictedHandles = s_noEviction;
            if (record == null) return 0;
            long owner = record.OwnerUid < 0 ? 0 : record.OwnerUid;
            record.OwnerUid = owner;
            record.Seq = NextSeq(owner);
            int handle = _slots.Register(record, record.ExpireAt);
            if (handle == 0) return 0;
            _entries.Add(new Entry { Handle = handle, Record = record });
            List<int> evicted = EnforceCaps();
            if (evicted.Count > 0) evictedHandles = evicted;
            return handle;
        }

        /// <summary>按句柄精确注销；不存在/已注销返回 false（幂等，不抛）。</summary>
        public bool Unregister(int handle)
        {
            if (handle <= 0) return false;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Handle != handle) continue;
                _entries.RemoveAt(i);
                return _slots.Unregister(handle);
            }
            return false;
        }

        /// <summary>按句柄取记录；不存在返回 false。</summary>
        public bool TryGet(int handle, out DdEntityRecord record)
        {
            record = _slots.Get(handle);
            return record != null;
        }

        /// <summary>按记录引用反查句柄（二次操作选中目标后取执行句柄）。</summary>
        public bool TryGetHandle(DdEntityRecord record, out int handle)
        {
            handle = 0;
            if (record == null) return false;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (ReferenceEquals(_entries[i].Record, record))
                {
                    handle = _entries[i].Handle;
                    return true;
                }
            }
            return false;
        }

        /// <summary>清过期条目（容器口径：now &gt; ExpireAt；同帧重复 Prune 幂等）。</summary>
        public void Prune(float now)
        {
            _slots.Prune(now, null);
            // 容器不报告淘汰句柄：用引用集合对账本侧条目做一次对齐（记录对象唯一持有，引用比对安全）
            var survivors = new HashSet<DdEntityRecord>();
            IReadOnlyList<DdEntityRecord> items = _slots.Items;
            for (int i = 0; i < items.Count; i++) survivors.Add(items[i]);
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (!survivors.Contains(_entries[i].Record)) _entries.RemoveAt(i);
            }
        }

        /// <summary>某 owner 某 kind 的存活条目数（14 单配额消费/探针；只读，不做配额裁决）。</summary>
        public int CountByOwner(long ownerUid, DdEntityKind kind)
        {
            int n = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                DdEntityRecord r = _entries[i].Record;
                if (r.OwnerUid == ownerUid && r.Kind == kind) n++;
            }
            return n;
        }

        /// <summary>只读快照（含句柄，与 Count 一致）。</summary>
        public IReadOnlyList<DdEntityRecordView> Snapshot()
        {
            var list = new List<DdEntityRecordView>(_entries.Count);
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry e = _entries[i];
                list.Add(new DdEntityRecordView(e.Handle, e.Record));
            }
            return list;
        }

        /// <summary>清空（退出世界/重生；对象随场景卸载消亡，账本只清自己——清账本 ≠ 销毁对象）。</summary>
        public void Clear()
        {
            _slots.Clear();
            _entries.Clear();
            _nextSeqByOwner.Clear();
        }

        // ---------- seq 分配（每 owner 单调 1..int.MaxValue；回绕时跳过存活 seq，防同 owner 撞号） ----------

        private int NextSeq(long ownerUid)
        {
            int seq;
            if (!_nextSeqByOwner.TryGetValue(ownerUid, out seq)) seq = 0;
            int guard = 0;
            do
            {
                seq = (seq == int.MaxValue) ? 1 : seq + 1;
                guard++;
            } while (HasLiveSeq(ownerUid, seq) && guard < 1024);
            _nextSeqByOwner[ownerUid] = seq;
            return seq;
        }

        private bool HasLiveSeq(long ownerUid, int seq)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                DdEntityRecord r = _entries[i].Record;
                if (r.OwnerUid == ownerUid && r.Seq == seq) return true;
            }
            return false;
        }

        // ---------- 上限淘汰（全局 → 每 owner → 每 (owner,kind)；淘汰组内「登记最老」，不静默） ----------

        private List<int> EnforceCaps()
        {
            var evicted = new List<int>();

            while (_entries.Count > MaxEntries) EvictOldest(evicted, AnyOwner, AnyKind);

            bool changed;
            do
            {
                changed = false;
                for (int i = 0; i < _entries.Count; i++)
                {
                    long o = _entries[i].Record.OwnerUid;
                    if (CountOf(o, AnyKind) > MaxPerOwner)
                    {
                        EvictOldest(evicted, o, AnyKind);
                        changed = true;
                        break;
                    }
                }
            } while (changed);

            do
            {
                changed = false;
                for (int i = 0; i < _entries.Count; i++)
                {
                    long o = _entries[i].Record.OwnerUid;
                    DdEntityKind k = _entries[i].Record.Kind;
                    if (CountOf(o, k) > MaxPerOwnerKind)
                    {
                        EvictOldest(evicted, o, k);
                        changed = true;
                        break;
                    }
                }
            } while (changed);

            return evicted;
        }

        private void EvictOldest(List<int> evicted, long ownerFilter, DdEntityKind kindFilter)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry e = _entries[i];
                if (ownerFilter != AnyOwner && e.Record.OwnerUid != ownerFilter) continue;
                if (kindFilter != AnyKind && e.Record.Kind != kindFilter) continue;
                _entries.RemoveAt(i);
                _slots.Unregister(e.Handle);
                evicted.Add(e.Handle);
                return;
            }
        }

        private int CountOf(long ownerUid, DdEntityKind kindFilter)
        {
            int n = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                DdEntityRecord r = _entries[i].Record;
                if (r.OwnerUid != ownerUid) continue;
                if (kindFilter != AnyKind && r.Kind != kindFilter) continue;
                n++;
            }
            return n;
        }
    }

    /// <summary>
    /// 实体句柄线格式编解码（Core 纯函数）：<c>ddeh1\t&lt;ownerUid&gt;\t&lt;seq&gt;</c>。
    /// 与 ddcastvis1 / ddcleanse1 同族：版本头不认 = 整包丢弃，不猜、不回落。
    /// ownerUid：long 十进制（钳 ≥0）；seq：int（1..int.MaxValue，0 = 非法）。
    /// 冻结给将来 L2 服务器裁决层的线格式：本片零 RPC，句柄不落盘、不跨端、不进 ZDO。
    /// </summary>
    public static class DdEntityHandleCodec
    {
        /// <summary>线格式版本头。</summary>
        public const string Header = "ddeh1";

        /// <summary>整串长度上限（防脏输入撑爆解析）。</summary>
        public const int MaxWireLength = 256;

        private const char FieldSeparator = '\t';

        public static string Serialize(long ownerUid, int seq)
        {
            long uid = ownerUid < 0 ? 0 : ownerUid;
            int s = seq < 1 ? 1 : seq;
            var sb = new StringBuilder(48);
            sb.Append(Header).Append(FieldSeparator)
              .Append(uid.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(s.ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>
        /// 解析：空串 / 超长 / 段数不对 / 版本头不认 / uid 不合法或 &lt;0 / seq 不合法或 &lt;1 ⇒ false + 中文 error。
        /// </summary>
        public static bool TryParse(string text, out long ownerUid, out int seq, out string error)
        {
            ownerUid = 0;
            seq = 0;
            error = null;
            if (string.IsNullOrEmpty(text))
            {
                error = "实体句柄为空";
                return false;
            }
            if (text.Length > MaxWireLength)
            {
                error = "实体句柄超长（上限 " + MaxWireLength.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            string[] parts = text.Split(FieldSeparator);
            if (parts.Length != 3)
            {
                error = "实体句柄段数不合法（期望 3 段，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            if (!string.Equals(parts[0], Header, StringComparison.Ordinal))
            {
                error = "实体句柄版本不识别：" + parts[0];
                return false;
            }
            if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out ownerUid) || ownerUid < 0)
            {
                error = "实体句柄 owner 不合法：" + parts[1];
                return false;
            }
            if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out seq) || seq < 1)
            {
                error = "实体句柄 seq 不合法：" + parts[2];
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// 二次操作裁决单源（提案 §2.4）。判据顺序固定、先命中先返回：
    /// 未知句柄 → 不支持 → 已过期/已死 → 非 owner → 技能不匹配 → 冻结中 → 超操作距离 → 放行。
    ///
    /// 实施说明（对提案 §2.4 判据表的一处顺序修正，已如实记录）：提案把「距离(30m)」排在
    /// 「冻结(64m)」之前，但冻结半径 64m 恒大于操作距离 30m，按提案顺序 Suspended 永远不可达
    /// （死码），与提案 §8.1-5「每个拒绝码各一例」自相矛盾。故本实现**冻结优先于距离**：
    /// 30~64m = 太远但未冻结 ⇒ OutOfRange；&gt;64m = 已挂起 ⇒ Suspended（更贴近实体真实状态）。
    /// 两者都拒操作，裁决结果不受影响，只是拒绝原因更准确。
    /// </summary>
    public static class DdEntityOpRules
    {
        /// <summary>二次操作最大水平距离（提案 30m；防「隔着半张地图引爆」）。</summary>
        public const float MaxOpDistanceMeters = 30f;

        /// <summary>
        /// 判据纯函数：所有输入为纯值（宿主层负责把实体活值换算成 distanceMeters / entityAlive），
        /// 全仓判定口径单源于此，禁止任何调用方自写 owner/距离/技能比对。
        /// </summary>
        public static DdEntityOpVerdict Evaluate(DdEntityRecord record, long requesterUid, string requesterSkillId,
            DdEntityOp op, float now, float distanceMeters, bool entityAlive)
        {
            if (record == null) return DdEntityOpVerdict.UnknownHandle;
            if ((record.Ops & MaskOf(op)) == 0) return DdEntityOpVerdict.NotSupported;
            if (!entityAlive || now >= record.ExpireAt) return DdEntityOpVerdict.Expired;
            if (requesterUid != record.OwnerUid) return DdEntityOpVerdict.NotOwner;
            if (!string.Equals(requesterSkillId ?? "", record.SkillId ?? "", StringComparison.OrdinalIgnoreCase))
            {
                return DdEntityOpVerdict.SkillMismatch;
            }
            if (DdEntityLifecycleRules.ShouldSuspend(distanceMeters)) return DdEntityOpVerdict.Suspended;
            if (float.IsNaN(distanceMeters) || distanceMeters > MaxOpDistanceMeters)
            {
                return DdEntityOpVerdict.OutOfRange;
            }
            return DdEntityOpVerdict.Allowed;
        }

        private static DdEntityOpMask MaskOf(DdEntityOp op)
        {
            switch (op)
            {
                case DdEntityOp.Detonate: return DdEntityOpMask.Detonate;
                case DdEntityOp.Recall: return DdEntityOpMask.Recall;
                default: return DdEntityOpMask.Relocate;
            }
        }
    }

    /// <summary>
    /// 二次操作目标选择（提案 §2.4 备注 + §5.1 scope）：只认「窗口内、同 owner、同技能、未到期」的实体。
    /// 同技能多实体取「最近放置」（Primary 缺省语义）；NearestAim 取离瞄准点最近；All 全选（09 片按需开放）。
    /// </summary>
    public static class DdEntityRecastRules
    {
        /// <summary>二次操作窗口缺省 5s（op_window 参数键归 09 参数面，本片零参数面，用常量冻结）。</summary>
        public const float DefaultWindowSeconds = 5f;

        /// <summary>窗口资格：同 owner、同技能（OrdinalIgnoreCase，与计划注册表同口径）、未到期、放置时刻在窗口内（含边界）。</summary>
        public static bool IsEligible(DdEntityRecord record, long ownerUid, string skillId, float now, float windowSeconds)
        {
            if (record == null) return false;
            if (record.OwnerUid != ownerUid) return false;
            if (!string.Equals(skillId ?? "", record.SkillId ?? "", StringComparison.OrdinalIgnoreCase)) return false;
            if (now >= record.ExpireAt) return false;
            return (now - record.SpawnAt) <= windowSeconds;
        }

        /// <summary>Primary：窗口内最近放置的一个；无命中返回 null。</summary>
        public static DdEntityRecord TryResolveRecastTarget(IReadOnlyList<DdEntityRecord> records, long ownerUid,
            string skillId, float now, float windowSeconds)
        {
            DdEntityRecord best = null;
            for (int i = 0; i < records.Count; i++)
            {
                DdEntityRecord r = records[i];
                if (!IsEligible(r, ownerUid, skillId, now, windowSeconds)) continue;
                if (best == null || r.SpawnAt > best.SpawnAt) best = r;
            }
            return best;
        }

        /// <summary>NearestAim：窗口内离瞄准点最近的一个（按注册位置快照 Pos；无命中返回 null）。</summary>
        public static DdEntityRecord TryResolveNearestTarget(IReadOnlyList<DdEntityRecord> records, long ownerUid,
            string skillId, float now, float windowSeconds, DdVec3 aimPoint)
        {
            DdEntityRecord best = null;
            float bestDist = float.PositiveInfinity;
            for (int i = 0; i < records.Count; i++)
            {
                DdEntityRecord r = records[i];
                if (!IsEligible(r, ownerUid, skillId, now, windowSeconds)) continue;
                float d = DdVec3.HorizontalDistance(aimPoint, r.Pos);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = r;
                }
            }
            return best;
        }
    }

    /// <summary>
    /// 实体存续/冻结判定单源（提案 §4.2「冻结三硬口径」，修 R2 走远仍扣魂缺陷）：
    ///   * ShouldDespawn（优先级最高）：施法者死亡 / 到期 ⇒ 销毁；
    ///   * ShouldSuspend：施法者离实体水平距离 &gt; SuspendRadiusMeters（64m ≈ 一个 Valheim 区块边长）⇒ 挂起。
    ///     挂起期禁结算载荷、禁 drain、禁视觉环；TTL 照常走（宿主 Update 每帧仍先判 ShouldDespawn，防「走远就永生」）；
    ///     挂起期不接受二次操作（DdEntityOpRules 判 Suspended）。
    /// 换区语义由 64m 阈值覆盖：跨过区块边界必然超 64m（区块边长即 64m），无需单独 zone id 判定。
    /// </summary>
    public static class DdEntityLifecycleRules
    {
        /// <summary>挂起半径（提案 64m）。</summary>
        public const float SuspendRadiusMeters = 64f;

        /// <summary>是否该销毁：施法者死亡或已到期（NaN 视为未知时间，不销毁）。</summary>
        public static bool ShouldDespawn(float now, float expireAt, bool casterDead)
        {
            if (casterDead) return true;
            if (float.IsNaN(now) || float.IsNaN(expireAt)) return false;
            return now >= expireAt;
        }

        /// <summary>是否该挂起：水平距离超过挂起半径（NaN 不挂起）。</summary>
        public static bool ShouldSuspend(float distanceMeters)
        {
            if (float.IsNaN(distanceMeters)) return false;
            return distanceMeters > SuspendRadiusMeters;
        }

        /// <summary>
        /// 开关关闭 ⇒ 该技名下的持续域是否应**整体解散**（小机制片 A / 缺口 G14 的判据单源）。
        ///
        /// <para><b>为什么需要这条判据</b>：`delivery=persistent_zone` + `toggle` 的技能（W03_A08a / W21_A08a
        /// 范围冲击）在「开启」那一发里生成域实体，而域只认自己那条 `duration` 的到期，**不知道开关已被关掉** ⇒
        /// 玩家关掉开关后域仍打满剩余秒数（关闭语义不完整）。域的自然生命周期（到期 / 施法者死亡 / drain 尽）
        /// 已有 `ShouldDespawn` 管，本判据只管「开关态已退」这一条外部信号。</para>
        ///
        /// <para><b>为什么两个条件都必须有</b>：只按 skillId 比会误杀「同一玩家身上别的技（或队友）的域」；
        /// 只按施法者比会误杀「同一玩家同时开着的另一个开关技的域」。⇒ 施法者 instance id 相同 **且**
        /// 技能 id 相同（与计划注册表同口径 `OrdinalIgnoreCase`）才是本技的域。</para>
        /// </summary>
        public static bool ShouldRecallOnToggleOff(int zoneCasterId, string zoneSkillId, int casterId, string toggleSkillId)
        {
            if (zoneCasterId != casterId) return false;
            if (string.IsNullOrEmpty(zoneSkillId) || string.IsNullOrEmpty(toggleSkillId)) return false;
            return string.Equals(zoneSkillId, toggleSkillId, StringComparison.OrdinalIgnoreCase);
        }
    }
}
