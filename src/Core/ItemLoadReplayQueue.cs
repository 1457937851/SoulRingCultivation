using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    /// <summary>
    /// 读档暂存重放（选项 3 兜底）的纯逻辑半边：一条被拦下的「入包请求」原样保存的原版实参。
    /// 原版 <c>Inventory.AddItem(int prefabHash, …)</c> 在 <c>ObjectDB.GetItemPrefab(hash)==null</c> 时
    /// 直接 <c>return false</c> 丢弃条目（不保留孤儿），故被拦下的这一次调用的每个实参都要留住，
    /// 等 prefab 哈希可解析后原样重放。字段与实参一一对应，不做任何语义加工。
    /// </summary>
    public sealed class PendingItemLoad
    {
        public int PrefabHash;
        public int Stack;
        public float Durability;
        public int PosX;
        public int PosY;
        public bool Equipped;
        public int Quality;
        public int Variant;
        public long CrafterId;
        public string CrafterName = "";
        public Dictionary<string, string> CustomData = new Dictionary<string, string>(StringComparer.Ordinal);
        public int WorldLevel;
        public bool PickedUp;
        public bool Cheated;
        public bool SkipValidPositionCheck;

        /// <summary>
        /// 入队时所处的世界世代（宿主在退世界时+1）。跨世代 = owner 背包已随旧世界卸载，
        /// 必须当失效条目清掉（否则会重放进孤儿背包并假成功）。0 = 宿主从未切过世界。
        /// </summary>
        public int WorldEpoch;

        /// <summary>
        /// 入队时该背包是否就是本地玩家背包。玩家退世界/换角都会换一个全新 Inventory 实例，
        /// 而 Inventory 是普通 C# 类（销毁后引用不变 null），因此重放前必须靠「实例身份”判活。
        /// </summary>
        public bool OwnerWasLocalPlayer;

        /// <summary>
        /// 去重键：同一个背包里「同 prefab / 同格位 / 同堆量 / 同耐久 / 同装备态 / 同品质变体 /
        /// 同制作者且同 customData」的入包请求只可能来自同一条存档条目被重复送入。
        /// 早期版本漏了 durability/equipped/crafterName/customData，会把「无位置入包路径」上
        /// 同 prefab 同 stack 的两件不同物品误判成 Duplicate 而丢件。
        /// </summary>
        public string DedupeKey()
        {
            var sb = new StringBuilder(96);
            sb.Append(PrefabHash).Append('/');
            sb.Append(PosX).Append(',').Append(PosY).Append('/');
            sb.Append(Stack).Append('/');
            sb.Append(Durability.ToString("F3", CultureInfo.InvariantCulture)).Append('/');
            sb.Append(Equipped ? '1' : '0').Append('/');
            sb.Append(Quality).Append('/').Append(Variant).Append('/');
            sb.Append(CrafterId).Append('/').Append(CrafterName ?? "").Append('/');
            sb.Append(WorldLevel).Append('/');
            sb.Append(CustomDataSignature());
            return sb.ToString();
        }

        /// <summary>customData 的稳定签名（键排序后拼接），保证同一内容得同一键。</summary>
        private string CustomDataSignature()
        {
            if (CustomData == null || CustomData.Count == 0) return "";
            var keys = new List<string>(CustomData.Keys);
            keys.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder();
            for (int i = 0; i < keys.Count; i++)
            {
                sb.Append(keys[i]).Append('=').Append(CustomData[keys[i]]).Append(';');
            }
            return sb.ToString();
        }

        /// <summary>
        /// 冲突回落态：换成宿主算出来的空闲格位（其余实参一字不改，只允许清装备态）。
        /// clearEquipped：装备态物品被摆到普通格时必须置 false，否则同一个背包里会出现「装备着却又在格子里」
        /// 的条目，装备加成会被双算。
        /// </summary>
        public PendingItemLoad CopyForSlot(int x, int y, bool skipValidPositionCheck, bool clearEquipped)
        {
            var copy = new PendingItemLoad
            {
                PrefabHash = PrefabHash,
                Stack = Stack,
                Durability = Durability,
                PosX = x,
                PosY = y,
                Equipped = clearEquipped ? false : Equipped,
                Quality = Quality,
                Variant = Variant,
                CrafterId = CrafterId,
                CrafterName = CrafterName,
                CustomData = new Dictionary<string, string>(StringComparer.Ordinal),
                WorldLevel = WorldLevel,
                PickedUp = PickedUp,
                Cheated = Cheated,
                SkipValidPositionCheck = skipValidPositionCheck,
                WorldEpoch = WorldEpoch,
                OwnerWasLocalPlayer = OwnerWasLocalPlayer
            };
            if (CustomData != null)
            {
                foreach (KeyValuePair<string, string> kv in CustomData) copy.CustomData[kv.Key] = kv.Value;
            }
            return copy;
        }
    }

    /// <summary>重放尝试阶段：先按存档原位，原位被占/非法时升阶到「任意空位」。</summary>
    public enum ItemReplayStage
    {
        ExactPosition = 0,
        AnyPosition = 1
    }

    public enum ItemReplayEnqueue
    {
        Enqueued = 0,
        Duplicate = 1,
        Full = 2,
        Invalid = 3
    }

    /// <summary>
    /// 读档暂存重放队列（纯逻辑，无 Unity 依赖，可单测）：入队 / 就绪判定 / 升阶 / 结算 / 清理。
    /// 宿主（<c>ItemLoadReplayPatch</c>）只负责：判定要不要拦、把实参搬进 <see cref="PendingItemLoad"/>、
    /// 真去调原版方法、失败时打日志。所有「该不该再试 / 试到第几次就放弃」的口径都在这里。
    /// </summary>
    public sealed class ItemLoadReplayQueue<TOwner>
    {
        /// <summary>队列上限：防 prefab 永远注册不上时无限堆内存（超出即按满处理，宿主打 LogError）。</summary>
        public const int MaxQueueSize = 256;

        /// <summary>同一条目最多尝试次数：原位一次 + 空位回落一次 + 一次余量，之后放弃并报错。</summary>
        public const int MaxAttemptsPerEntry = 3;

        public sealed class Entry
        {
            internal Entry(TOwner owner, PendingItemLoad item)
            {
                Owner = owner;
                Item = item;
                Stage = ItemReplayStage.ExactPosition;
                Attempts = 0;
                Key = item != null ? item.DedupeKey() : "";
            }

            public TOwner Owner { get; private set; }
            public PendingItemLoad Item { get; private set; }
            public ItemReplayStage Stage { get; internal set; }
            public int Attempts { get; internal set; }
            public int Deferrals { get; internal set; }
            public string Key { get; private set; }
        }

        private readonly List<Entry> _entries = new List<Entry>();
        private readonly HashSet<int> _knownHashes = new HashSet<int>();

        public int PendingCount { get { return _entries.Count; } }

        public int KnownHashCount { get { return _knownHashes.Count; } }

        /// <summary>登记「本 mod 自己的物品哈希」白名单：只有这些哈希缺失才拦，别家缺失照原版丢弃（不抢原版语义）。</summary>
        public bool AllowHash(int prefabHash)
        {
            return _knownHashes.Add(prefabHash);
        }

        public bool IsKnownPrefab(int prefabHash)
        {
            return _knownHashes.Contains(prefabHash);
        }

        public IReadOnlyList<Entry> Entries { get { return _entries; } }

        /// <summary>入队。同 owner + 同去重键的未结算条目已存在时返回 Duplicate（防重复入队）。</summary>
        public ItemReplayEnqueue TryEnqueue(TOwner owner, PendingItemLoad item, out Entry entry)
        {
            entry = null;
            if (owner == null || item == null) return ItemReplayEnqueue.Invalid;

            string key = item.DedupeKey();
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry e = _entries[i];
                if (e == null || e.Key != key) continue;
                if (ReferenceEquals(e.Owner, owner) || Equals(e.Owner, owner))
                {
                    entry = e;
                    return ItemReplayEnqueue.Duplicate;
                }
            }

            if (_entries.Count >= MaxQueueSize) return ItemReplayEnqueue.Full;

            entry = new Entry(owner, item);
            _entries.Add(entry);
            return ItemReplayEnqueue.Enqueued;
        }

        /// <summary>就绪判定：只挑出「prefab 哈希此刻已可解析」的条目（按入队顺序）。未就绪的原样留在队列里。</summary>
        public List<Entry> CollectReady(Func<int, bool> prefabReady)
        {
            var ready = new List<Entry>();
            if (prefabReady == null) return ready;
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry e = _entries[i];
                if (e == null || e.Item == null) continue;
                if (prefabReady(e.Item.PrefabHash)) ready.Add(e);
            }
            return ready;
        }

        /// <summary>原位不可用（格位被占 / 越界）→ 直接升阶到「任意空位」，不算一次失败尝试。</summary>
        public void EscalateToAnyPosition(Entry entry)
        {
            if (entry == null) return;
            if (entry.Stage == ItemReplayStage.ExactPosition) entry.Stage = ItemReplayStage.AnyPosition;
        }

        /// <summary>重放成功 → 出队。</summary>
        public bool MarkSucceeded(Entry entry)
        {
            if (entry == null) return false;
            return _entries.Remove(entry);
        }

        /// <summary>放弃（宿主已 LogError）→ 出队，杜绝泄漏成幽灵条目。</summary>
        public bool MarkAbandoned(Entry entry)
        {
            if (entry == null) return false;
            return _entries.Remove(entry);
        }

        /// <summary>
        /// 一次尝试失败：计数 +1、原位态升阶到任意空位；达到 <see cref="MaxAttemptsPerEntry"/> 即放弃出队。
        /// 返回 true = 还在队列里（还能再试），false = 已放弃（宿主必须打 LogError，不许静默吞）。
        /// </summary>
        public bool MarkAttemptFailed(Entry entry)
        {
            if (entry == null) return false;
            entry.Attempts = entry.Attempts + 1;
            if (entry.Stage == ItemReplayStage.ExactPosition) entry.Stage = ItemReplayStage.AnyPosition;
            if (entry.Attempts >= MaxAttemptsPerEntry)
            {
                _entries.Remove(entry);
                return false;
            }
            return _entries.Contains(entry);
        }

        /// <summary>
        /// 满格延缓：背包满（24/24 常见）是「暂时不可行」而不是「不可恢复」，因此
        /// **不消耗**尝试次数、条目留在队列等玩家腾格（受 <see cref="MaxQueueSize"/> 约束）。
        /// 返回 true = 本次应当打日志（首次 + 每 60 次一次，防 1Hz 刷屏，但绝不静默）。
        /// </summary>
        public bool DeferForFullInventory(Entry entry)
        {
            if (entry == null) return false;
            entry.Deferrals = entry.Deferrals + 1;
            return entry.Deferrals == 1 || entry.Deferrals % 60 == 0;
        }

        /// <summary>清掉 owner 不可用的条目（跨世界 / 已卸载背包），返回清掉的条数。谓词同时拿到条目本体，便于宿主判世界世代。</summary>
        public int DropWhere(Func<TOwner, PendingItemLoad, bool> keepEntry)
        {
            if (keepEntry == null) return 0;
            int dropped = 0;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                Entry e = _entries[i];
                if (e == null) { _entries.RemoveAt(i); dropped++; continue; }
                if (!keepEntry(e.Owner, e.Item)) { _entries.RemoveAt(i); dropped++; }
            }
            return dropped;
        }

        public void Clear()
        {
            _entries.Clear();
        }
    }

    /// <summary>格位（纯数据，宿主再翻成 Vector2i）。</summary>
    public struct GridSlot
    {
        public int X;
        public int Y;
        public bool Valid;

        public static GridSlot None()
        {
            return new GridSlot { X = -1, Y = -1, Valid = false };
        }
    }

    /// <summary>
    /// 原位冲突回落的纯逻辑：按与原版 <c>Inventory.FindEmptySlot</c> 同序（自上而下、自左而右）
    /// 找第一个空格位。原版 <c>AddItem(int prefabHash, …)</c> 的 pos 为 (-1,-1) 时不会自动找空位
    /// （x&lt;0 直接 return false），所以回落位置必须由宿主显式算出来。
    /// </summary>
    public static class FreeSlotRules
    {
        public static GridSlot FindFirstFree(int width, int height, Func<int, int, bool> occupied, bool topFirst = true)
        {
            if (width <= 0 || height <= 0 || occupied == null) return GridSlot.None();
            if (topFirst)
            {
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        if (!occupied(x, y)) return new GridSlot { X = x, Y = y, Valid = true };
                    }
                }
            }
            else
            {
                for (int y = height - 1; y >= 0; y--)
                {
                    for (int x = 0; x < width; x++)
                    {
                        if (!occupied(x, y)) return new GridSlot { X = x, Y = y, Valid = true };
                    }
                }
            }
            return GridSlot.None();
        }

        public static bool InBounds(int x, int y, int width, int height)
        {
            return x >= 0 && y >= 0 && x < width && y < height;
        }
    }
}
