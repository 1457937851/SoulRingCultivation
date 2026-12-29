using System;
using System.Collections.Generic;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 选项3 兜底（读档暂存重放）的纯逻辑单测：入队 / 就绪判定 / 升阶 / 结算 / 防重复 / 冲突回落。
    /// 宿主（ItemLoadReplayPatch）只做「搬实参 + 调原版 + 打日志」，所有判定口径都在这套 Core 逻辑里，
    /// 因此这些用例就是重放行为的真源。owner 用 string 代替 Inventory（Core 不该认识 Unity 类型）。
    /// </summary>
    public sealed class ItemLoadReplayQueueTests
    {
        private static PendingItemLoad Item(int hash, int x = 0, int y = 0, int stack = 1, long crafter = 0L)
        {
            var item = new PendingItemLoad
            {
                PrefabHash = hash,
                Stack = stack,
                Durability = 100f,
                PosX = x,
                PosY = y,
                Quality = 1,
                Variant = 0,
                CrafterId = crafter,
                CrafterName = "Tester",
                WorldLevel = 0,
                PickedUp = true,
                Cheated = false,
                SkipValidPositionCheck = false
            };
            item.CustomData["dd_year"] = "100";
            return item;
        }

        [Fact]
        public void Whitelist_OnlyModOwnedHashesAreInterceptable()
        {
            var queue = new ItemLoadReplayQueue<string>();
            Assert.False(queue.IsKnownPrefab(421234967));

            Assert.True(queue.AllowHash(421234967));
            Assert.True(queue.IsKnownPrefab(421234967));
            Assert.Equal(1, queue.KnownHashCount);

            // 重复登记同一哈希不涨计数（白名单是集合语义）
            Assert.False(queue.AllowHash(421234967));
            Assert.Equal(1, queue.KnownHashCount);
            Assert.False(queue.IsKnownPrefab(1883370100));
        }

        [Fact]
        public void TryEnqueue_AcceptsOneEntryAndReportsDuplicateForSameSignature()
        {
            var queue = new ItemLoadReplayQueue<string>();
            queue.AllowHash(421234967);

            ItemLoadReplayQueue<string>.Entry entry;
            Assert.Equal(ItemReplayEnqueue.Enqueued, queue.TryEnqueue("backpack", Item(421234967, 3, 4), out entry));
            Assert.NotNull(entry);
            Assert.Equal(1, queue.PendingCount);

            // 同 owner + 同 prefab + 同格位 ... → 重复，不再入队（防重复入队）
            Assert.Equal(ItemReplayEnqueue.Duplicate, queue.TryEnqueue("backpack", Item(421234967, 3, 4), out entry));
            Assert.Equal(1, queue.PendingCount);

            // 不同格位 = 另一件物品 → 正常入队
            Assert.Equal(ItemReplayEnqueue.Enqueued, queue.TryEnqueue("backpack", Item(421234967, 3, 5), out entry));
            Assert.Equal(2, queue.PendingCount);

            // 不同 owner 的同一格位也是另一条（死者的墓碑背包等）
            Assert.Equal(ItemReplayEnqueue.Enqueued, queue.TryEnqueue("tombstone", Item(421234967, 3, 4), out entry));
            Assert.Equal(3, queue.PendingCount);
        }

        [Fact]
        public void TryEnqueue_RejectsNullOwnerAndItem()
        {
            var queue = new ItemLoadReplayQueue<string>();
            ItemLoadReplayQueue<string>.Entry entry;
            Assert.Equal(ItemReplayEnqueue.Invalid, queue.TryEnqueue(null, Item(1), out entry));
            Assert.Equal(ItemReplayEnqueue.Invalid, queue.TryEnqueue("backpack", null, out entry));
            Assert.Equal(0, queue.PendingCount);
        }

        [Fact]
        public void TryEnqueue_ReportsFullAtCapInsteadOfGrowingForever()
        {
            var queue = new ItemLoadReplayQueue<string>();
            ItemLoadReplayQueue<string>.Entry entry;
            for (int i = 0; i < ItemLoadReplayQueue<string>.MaxQueueSize; i++)
            {
                Assert.Equal(ItemReplayEnqueue.Enqueued, queue.TryEnqueue("backpack", Item(7, i, 0), out entry));
            }
            Assert.Equal(ItemLoadReplayQueue<string>.MaxQueueSize, queue.PendingCount);
            Assert.Equal(ItemReplayEnqueue.Full, queue.TryEnqueue("backpack", Item(7, 0, 999), out entry));
            Assert.Equal(ItemLoadReplayQueue<string>.MaxQueueSize, queue.PendingCount);
        }

        [Fact]
        public void CollectReady_OnlyReturnsEntriesWhosePrefabResolves()
        {
            var queue = new ItemLoadReplayQueue<string>();
            ItemLoadReplayQueue<string>.Entry entry;
            queue.TryEnqueue("backpack", Item(100, 0, 0), out entry);
            queue.TryEnqueue("backpack", Item(200, 0, 1), out entry);

            var none = queue.CollectReady(hash => false);
            Assert.Empty(none);
            Assert.Equal(2, queue.PendingCount);

            var one = queue.CollectReady(hash => hash == 200);
            Assert.Single(one);
            Assert.Equal(200, one[0].Item.PrefabHash);
            // 未就绪的条目原样留在队列里（不丢、不泄漏成重复）
            Assert.Equal(2, queue.PendingCount);

            var both = queue.CollectReady(hash => true);
            Assert.Equal(2, both.Count);
            Assert.Equal(100, both[0].Item.PrefabHash);  // 入队顺序
            Assert.Equal(200, both[1].Item.PrefabHash);

            Assert.Empty(queue.CollectReady(null));
        }

        [Fact]
        public void MarkSucceeded_And_MarkAbandoned_RemoveEntry()
        {
            var queue = new ItemLoadReplayQueue<string>();
            ItemLoadReplayQueue<string>.Entry a, b;
            queue.TryEnqueue("backpack", Item(100, 0, 0), out a);
            queue.TryEnqueue("backpack", Item(200, 0, 1), out b);

            Assert.True(queue.MarkSucceeded(a));
            Assert.Equal(1, queue.PendingCount);
            Assert.False(queue.MarkSucceeded(a));       // 幂等：已出队再结算返回 false
            Assert.True(queue.MarkAbandoned(b));
            Assert.Equal(0, queue.PendingCount);
            Assert.False(queue.MarkAbandoned(null));
        }

        [Fact]
        public void EscalateToAnyPosition_MovesStageOnceAndKeepsEntry()
        {
            var queue = new ItemLoadReplayQueue<string>();
            ItemLoadReplayQueue<string>.Entry entry;
            queue.TryEnqueue("backpack", Item(100, 2, 2), out entry);
            Assert.Equal(ItemReplayStage.ExactPosition, entry.Stage);
            Assert.Equal(0, entry.Attempts);

            queue.EscalateToAnyPosition(entry);
            Assert.Equal(ItemReplayStage.AnyPosition, entry.Stage);
            // 升阶不算失败尝试（原位被占不是重放的错）
            Assert.Equal(0, entry.Attempts);
            Assert.Equal(1, queue.PendingCount);
        }

        [Fact]
        public void MarkAttemptFailed_StopsAfterMaxAttemptsAndRemoves()
        {
            var queue = new ItemLoadReplayQueue<string>();
            ItemLoadReplayQueue<string>.Entry entry;
            queue.TryEnqueue("backpack", Item(100, 2, 2), out entry);

            // 第 1 次失败：原位态升阶 + 仍留在队列（还能用空位再试一次）
            Assert.True(queue.MarkAttemptFailed(entry));
            Assert.Equal(ItemReplayStage.AnyPosition, entry.Stage);
            Assert.Equal(1, entry.Attempts);
            Assert.Equal(1, queue.PendingCount);

            // 继续失败到上限：出队（宿主必须 LogError，队列不吞）
            int guard = 0;
            while (queue.MarkAttemptFailed(entry))
            {
                guard++;
                Assert.True(guard < 10, "MarkAttemptFailed 未在上限处收敛（可能无限重试）");
            }
            Assert.Equal(ItemLoadReplayQueue<string>.MaxAttemptsPerEntry, entry.Attempts);
            Assert.Equal(0, queue.PendingCount);
        }

        [Fact]
        public void DropWhere_RemovesEntriesOfVanishedOwners()
        {
            var queue = new ItemLoadReplayQueue<string>();
            ItemLoadReplayQueue<string>.Entry entry;
            PendingItemLoad a = Item(100, 0, 0); a.WorldEpoch = 3;
            PendingItemLoad b = Item(100, 0, 1); b.WorldEpoch = 2;
            PendingItemLoad c = Item(100, 0, 2); c.WorldEpoch = 3;
            queue.TryEnqueue("alive", a, out entry);
            queue.TryEnqueue("alive", b, out entry);
            queue.TryEnqueue("alive", c, out entry);
            Assert.Equal(3, queue.PendingCount);

            // 谓词同时拿到条目本体：宿主用它判「世界世代」（跨世代的条目必须清）
            int dropped = queue.DropWhere((owner, item) => owner != null && item != null && item.WorldEpoch == 3);
            Assert.Equal(1, dropped);
            Assert.Equal(2, queue.PendingCount);
            Assert.Equal(0, queue.DropWhere(null));
        }

        [Fact]
        public void DropWhere_RemovesOnlyEntriesRejectedByThePredicate()
        {
            var queue = new ItemLoadReplayQueue<string>();
            ItemLoadReplayQueue<string>.Entry entry;
            queue.TryEnqueue("alive", Item(100, 0, 0), out entry);
            queue.TryEnqueue("alive", Item(100, 0, 1), out entry);
            queue.TryEnqueue(null, Item(100, 0, 2), out entry);   // null owner 入队即被拒（Invalid）
            Assert.Equal(2, queue.PendingCount);

            Assert.Equal(1, queue.DropWhere((owner, item) => owner != null && item.PosY == 0));
            Assert.Equal(1, queue.PendingCount);
            Assert.Equal(0, queue.DropWhere(null));
        }

        [Fact]
        public void DeferForFullInventory_DoesNotConsumeAttemptsAndStaysQueued()
        {
            var queue = new ItemLoadReplayQueue<string>();
            ItemLoadReplayQueue<string>.Entry entry;
            queue.TryEnqueue("backpack", Item(100, 2, 2), out entry);
            queue.EscalateToAnyPosition(entry);

            // 第一次：要打日志（不静默），但不消耗尝试次数、不升阶、不出队
            Assert.True(queue.DeferForFullInventory(entry));
            Assert.Equal(1, entry.Deferrals);
            Assert.Equal(0, entry.Attempts);
            Assert.Equal(ItemReplayStage.AnyPosition, entry.Stage);
            Assert.Equal(1, queue.PendingCount);

            // 接下来 58 次安静（防 1Hz 刷屏），仍然留在队列
            for (int i = 0; i < 58; i++) Assert.False(queue.DeferForFullInventory(entry));
            Assert.Equal(59, entry.Deferrals);
            Assert.Equal(0, entry.Attempts);
            Assert.Equal(1, queue.PendingCount);

            // 第 60 次再报一次提醒
            Assert.True(queue.DeferForFullInventory(entry));
            Assert.Equal(60, entry.Deferrals);
            Assert.Equal(1, queue.PendingCount);
            Assert.False(queue.DeferForFullInventory(null));
        }

        [Fact]
        public void PendingItemLoad_DedupeKeySeparatesPositionStackAndCrafter()
        {
            Assert.NotEqual(Item(1, 0, 0).DedupeKey(), Item(1, 0, 1).DedupeKey());
            Assert.NotEqual(Item(1, 0, 0).DedupeKey(), Item(1, 0, 0, stack: 2).DedupeKey());
            Assert.NotEqual(Item(1, 0, 0).DedupeKey(), Item(1, 0, 0, crafter: 7L).DedupeKey());
            Assert.Equal(Item(1, 0, 0).DedupeKey(), Item(1, 0, 0).DedupeKey());
        }

        [Fact]
        public void PendingItemLoad_DedupeKeyAlsoSeparatesDurabilityEquippedCrafterNameAndCustomData()
        {
            // 「无位置入包路径」（pos 恒为 -1,-1）上同 prefab 同 stack 的两件不同物品
            // 不得被误判成 Duplicate 而丢件
            PendingItemLoad a = Item(1, -1, -1);
            PendingItemLoad b = Item(1, -1, -1);
            Assert.Equal(a.DedupeKey(), b.DedupeKey());

            b.Durability = a.Durability - 1f;
            Assert.NotEqual(a.DedupeKey(), b.DedupeKey());

            b = Item(1, -1, -1);
            b.Equipped = true;
            Assert.NotEqual(a.DedupeKey(), b.DedupeKey());

            b = Item(1, -1, -1);
            b.CrafterName = "someone_else";
            Assert.NotEqual(a.DedupeKey(), b.DedupeKey());

            b = Item(1, -1, -1);
            b.CustomData["dd_year"] = "101";
            Assert.NotEqual(a.DedupeKey(), b.DedupeKey());

            // customData 键顺序不影响键（排序后拼接）
            PendingItemLoad c = Item(1, -1, -1);
            c.CustomData.Clear();
            c.CustomData["b"] = "2";
            c.CustomData["a"] = "1";
            PendingItemLoad d = Item(1, -1, -1);
            d.CustomData.Clear();
            d.CustomData["a"] = "1";
            d.CustomData["b"] = "2";
            Assert.Equal(c.DedupeKey(), d.DedupeKey());
        }

        [Fact]
        public void PendingItemLoad_CopyForSlotKeepsEveryOtherArgumentAndDeepCopiesCustomData()
        {
            var original = Item(421234967, 3, 4, stack: 2, crafter: 99L);
            original.Equipped = true;
            original.WorldEpoch = 5;
            original.OwnerWasLocalPlayer = true;

            var moved = original.CopyForSlot(7, 8, true, false);

            Assert.Equal(7, moved.PosX);
            Assert.Equal(8, moved.PosY);
            Assert.True(moved.SkipValidPositionCheck);
            Assert.True(moved.Equipped);          // clearEquipped=false → 保留装备态
            Assert.Equal(5, moved.WorldEpoch);    // 世代号随副本走（否则重放判定会被弄脏）
            Assert.True(moved.OwnerWasLocalPlayer);

            Assert.Equal(original.PrefabHash, moved.PrefabHash);
            Assert.Equal(original.Stack, moved.Stack);
            Assert.Equal(original.Durability, moved.Durability);
            Assert.Equal(original.Quality, moved.Quality);
            Assert.Equal(original.Variant, moved.Variant);
            Assert.Equal(original.CrafterId, moved.CrafterId);
            Assert.Equal(original.CrafterName, moved.CrafterName);
            Assert.Equal(original.WorldLevel, moved.WorldLevel);
            Assert.Equal(original.PickedUp, moved.PickedUp);
            Assert.Equal(original.Cheated, moved.Cheated);
            Assert.Equal("100", moved.CustomData["dd_year"]);

            // 深拷贝：改副本不污染原件（重试多轮时同一字典被原版实例持有）
            moved.CustomData["dd_year"] = "999";
            Assert.Equal("100", original.CustomData["dd_year"]);
            Assert.NotSame(original.CustomData, moved.CustomData);
        }

        [Fact]
        public void PendingItemLoad_CopyForSlotClearsEquippedForFallbackSlot()
        {
            // 装备态物品被摆到普通格 → 必须清装备态，否则「装备着又在格子里」→ 装备加成双算
            var original = Item(421234967, 3, 4);
            original.Equipped = true;

            var moved = original.CopyForSlot(0, 0, false, true);
            Assert.False(moved.Equipped);
            Assert.True(original.Equipped);   // 原件不被修改
        }

        [Fact]
        public void FreeSlotRules_FindsFirstFreeTopFirst()
        {
            var occupied = new HashSet<string>(StringComparer.Ordinal) { "0,0", "1,0", "2,0" };

            GridSlot slot = FreeSlotRules.FindFirstFree(3, 2, (x, y) => occupied.Contains(x + "," + y));
            Assert.True(slot.Valid);
            Assert.Equal(0, slot.X);
            Assert.Equal(1, slot.Y);

            // bottom-first：与原版 FindEmptySlot(false) 同序（自下而上）
            GridSlot bottom = FreeSlotRules.FindFirstFree(3, 2, (x, y) => occupied.Contains(x + "," + y), false);
            Assert.True(bottom.Valid);
            Assert.Equal(0, bottom.X);
            Assert.Equal(1, bottom.Y);
        }

        [Fact]
        public void FreeSlotRules_ReturnsNoneWhenFullOrDimensionsInvalid()
        {
            GridSlot full = FreeSlotRules.FindFirstFree(2, 2, (x, y) => true);
            Assert.False(full.Valid);
            Assert.Equal(-1, full.X);
            Assert.Equal(-1, full.Y);

            Assert.False(FreeSlotRules.FindFirstFree(0, 4, (x, y) => false).Valid);
            Assert.False(FreeSlotRules.FindFirstFree(4, 0, (x, y) => false).Valid);
            Assert.False(FreeSlotRules.FindFirstFree(4, 4, null).Valid);
        }

        [Fact]
        public void FreeSlotRules_InBoundsMatchesVanillaCoordinates()
        {
            Assert.True(FreeSlotRules.InBounds(0, 0, 8, 4));
            Assert.True(FreeSlotRules.InBounds(7, 3, 8, 4));
            Assert.False(FreeSlotRules.InBounds(8, 0, 8, 4));
            Assert.False(FreeSlotRules.InBounds(0, 4, 8, 4));
            Assert.False(FreeSlotRules.InBounds(-1, 0, 8, 4));
            Assert.False(FreeSlotRules.InBounds(0, -1, 8, 4));
        }
    }
}
