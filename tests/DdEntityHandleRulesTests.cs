using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// G36（13 单范围 6）实体句柄账本 Core 纯逻辑 xUnit：
    ///  线格式往返 / 账本语义（seq 确定性、注销幂等、上限淘汰、Prune）/
    ///  二次操作七判据 / 二次操作窗口 / 冻结规则 / 时间源锁。
    /// 契约：.scratch/m8-custom-soul-skill-platform/g36-entity-handle-authority-design.md §8.1。
    /// </summary>
    public sealed class DdEntityHandleRulesTests
    {
        // ---------------- 工具 ----------------

        private static DdEntityRecord MakeRecord(long ownerUid, string skillId, DdEntityKind kind,
            float spawnAt, float expireAt, DdEntityOpMask ops)
        {
            return new DdEntityRecord
            {
                OwnerUid = ownerUid,
                CasterActorId = 1,
                SkillId = skillId,
                Kind = kind,
                Pos = new DdVec3(0f, 0f, 0f),
                Radius = 0f,
                SpawnAt = spawnAt,
                ExpireAt = expireAt,
                Ops = ops
            };
        }

        // ============================================================================================
        // 1. 线格式往返（与 ddcastvis1 / ddcleanse1 同族：头不认 = 整包丢弃，不猜不回落）
        // ============================================================================================

        [Fact]
        public void Codec_RoundtripExactAndClamped()
        {
            Assert.Equal("ddeh1\t123\t7", DdEntityHandleCodec.Serialize(123L, 7));
            Assert.True(DdEntityHandleCodec.TryParse("ddeh1\t123\t7", out long uid, out int seq, out string err));
            Assert.Equal(123L, uid);
            Assert.Equal(7, seq);
            Assert.Null(err);
            // 复合句柄唯一性：不同 uid / 不同 seq 各是不同句柄
            Assert.NotEqual(DdEntityHandleCodec.Serialize(123L, 7), DdEntityHandleCodec.Serialize(124L, 7));
            Assert.NotEqual(DdEntityHandleCodec.Serialize(123L, 7), DdEntityHandleCodec.Serialize(123L, 8));
            // 序列化钳制：负 uid → 0，seq < 1 → 1
            Assert.Equal("ddeh1\t0\t1", DdEntityHandleCodec.Serialize(-5L, 0));
        }

        [Fact]
        public void Codec_RejectsMalformed()
        {
            Assert.False(DdEntityHandleCodec.TryParse("", out _, out _, out string e0));
            Assert.Contains("为空", e0);

            Assert.False(DdEntityHandleCodec.TryParse("ddcastvis1\t1\t2", out _, out _, out string e1));
            Assert.Contains("版本", e1);

            Assert.False(DdEntityHandleCodec.TryParse("ddeh1\t1", out _, out _, out string e2));
            Assert.Contains("段数", e2);

            Assert.False(DdEntityHandleCodec.TryParse("ddeh1\t1\t2\t3", out _, out _, out string e3));
            Assert.Contains("段数", e3);

            Assert.False(DdEntityHandleCodec.TryParse("ddeh1\t-1\t2", out _, out _, out string e4));
            Assert.Contains("owner", e4);

            Assert.False(DdEntityHandleCodec.TryParse("ddeh1\t1\t0", out _, out _, out string e5));
            Assert.Contains("seq", e5);

            Assert.False(DdEntityHandleCodec.TryParse("ddeh1\txyz\t2", out _, out _, out string e6));
            Assert.Contains("owner", e6);

            string overlong = "ddeh1\t" + new string('9', 300) + "\t1";
            Assert.False(DdEntityHandleCodec.TryParse(overlong, out _, out _, out string e7));
            Assert.Contains("超长", e7);
        }

        // ============================================================================================
        // 2. 账本：seq 每 owner 独立递增、注销幂等
        // ============================================================================================

        [Fact]
        public void Ledger_SeqDeterministicPerOwner_UnregisterIdempotent()
        {
            var ledger = new DdEntityLedger();
            int h1 = ledger.Register(MakeRecord(1L, "a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.All), out var ev);
            int h2 = ledger.Register(MakeRecord(1L, "a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.All), out ev);
            int h3 = ledger.Register(MakeRecord(2L, "a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.All), out ev);

            Assert.Empty(ev);
            Assert.True(ledger.TryGet(h1, out DdEntityRecord r1));
            Assert.True(ledger.TryGet(h2, out DdEntityRecord r2));
            Assert.True(ledger.TryGet(h3, out DdEntityRecord r3));
            Assert.Equal(1, r1.Seq);   // 同 owner 递增
            Assert.Equal(2, r2.Seq);
            Assert.Equal(1, r3.Seq);   // 每 owner 独立起号
            Assert.NotEqual(h1, h2);   // 句柄全局唯一

            Assert.True(ledger.Unregister(h1));
            Assert.False(ledger.Unregister(h1));   // 幂等
            Assert.False(ledger.TryGet(h1, out _));
            Assert.Equal(2, ledger.Count);

            // 重新登记同 owner：seq 继续递增（3，不复用已注销的 1 号 seq 之外的编号）
            int h4 = ledger.Register(MakeRecord(1L, "a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.All), out ev);
            Assert.True(ledger.TryGet(h4, out DdEntityRecord r4));
            Assert.Equal(3, r4.Seq);
        }

        // ============================================================================================
        // 3. 上限淘汰（不静默：淘汰句柄必须上报）
        // ============================================================================================

        [Fact]
        public void Ledger_PerOwnerKindCapEvictsOldestAndReports()
        {
            var ledger = new DdEntityLedger();
            int first = 0;
            for (int i = 0; i < DdEntityLedger.MaxPerOwnerKind; i++)
            {
                int h = ledger.Register(MakeRecord(2L, "a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.All), out var ev);
                Assert.Empty(ev);
                if (i == 0) first = h;
            }
            int extra = ledger.Register(MakeRecord(2L, "a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.All), out var ev9);
            Assert.Single(ev9);
            Assert.Equal(first, ev9[0]);           // 淘汰该 (owner,kind) 最老
            Assert.Equal(DdEntityLedger.MaxPerOwnerKind, ledger.Count);
            Assert.False(ledger.TryGet(first, out _));
            Assert.True(ledger.TryGet(extra, out _));
        }

        [Fact]
        public void Ledger_PerOwnerCapEvictsOldestOfOwner()
        {
            var ledger = new DdEntityLedger();
            int firstZone = 0;
            int firstTrap = 0;
            for (int i = 0; i < DdEntityLedger.MaxPerOwnerKind; i++)
            {
                int hz = ledger.Register(MakeRecord(1L, "a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.All), out var evz);
                Assert.Empty(evz);
                if (i == 0) firstZone = hz;
            }
            for (int i = 0; i < DdEntityLedger.MaxPerOwnerKind; i++)
            {
                int ht = ledger.Register(MakeRecord(1L, "a", DdEntityKind.Trap, 0f, 100f, DdEntityOpMask.All), out var evt);
                Assert.Empty(evt);
                if (i == 0) firstTrap = ht;
            }
            // 第 17 条：先触发每 owner 上限（淘汰 owner 最老 = 第一个 Zone），
            // 随后该 (owner,Trap) 超 8 → 再淘汰最老 Trap（级联直到三道上限全部满足）
            ledger.Register(MakeRecord(1L, "a", DdEntityKind.Trap, 0f, 100f, DdEntityOpMask.All), out var ev17);
            Assert.Equal(2, ev17.Count);
            Assert.Equal(firstZone, ev17[0]);
            Assert.Equal(firstTrap, ev17[1]);
            Assert.Equal(2 * DdEntityLedger.MaxPerOwnerKind - 1, ledger.Count);   // 7Z + 8T
            Assert.Equal(DdEntityLedger.MaxPerOwnerKind - 1, ledger.CountByOwner(1L, DdEntityKind.Zone));
            Assert.Equal(DdEntityLedger.MaxPerOwnerKind, ledger.CountByOwner(1L, DdEntityKind.Trap));
        }

        [Fact]
        public void Ledger_GlobalCapEvictsOldestOverall()
        {
            var ledger = new DdEntityLedger();
            // 4 个 owner × 各 8 Zone + 8 Trap = 64 条（三道上限全部恰好满足）
            int firstHandle = 0;
            for (int owner = 1; owner <= 4; owner++)
            {
                for (int k = 0; k < DdEntityLedger.MaxPerOwnerKind; k++)
                {
                    int hz = ledger.Register(MakeRecord(owner, "a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.All), out var evz);
                    Assert.Empty(evz);
                    if (firstHandle == 0) firstHandle = hz;
                }
                for (int k = 0; k < DdEntityLedger.MaxPerOwnerKind; k++)
                {
                    int ht = ledger.Register(MakeRecord(owner, "a", DdEntityKind.Trap, 0f, 100f, DdEntityOpMask.All), out var evt);
                    Assert.Empty(evt);
                }
            }
            Assert.Equal(DdEntityLedger.MaxEntries, ledger.Count);
            // 第 65 条：全局上限触发，淘汰全局最老
            int h65 = ledger.Register(MakeRecord(5L, "a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.All), out var ev65);
            Assert.Single(ev65);
            Assert.Equal(firstHandle, ev65[0]);
            Assert.Equal(DdEntityLedger.MaxEntries, ledger.Count);
            Assert.True(ledger.TryGet(h65, out _));
        }

        // ============================================================================================
        // 4. Prune（容器口径：now > ExpireAt；同帧重复 Prune 幂等）
        // ============================================================================================

        [Fact]
        public void Ledger_PruneExpired_Idempotent()
        {
            var ledger = new DdEntityLedger();
            int h = ledger.Register(MakeRecord(1L, "a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.All), out _);
            ledger.Prune(50f);
            Assert.Equal(1, ledger.Count);
            Assert.True(ledger.TryGet(h, out _));
            ledger.Prune(100f);   // 恰好到期不算过期（FieldSlotRegistry 口径 now > ExpireAt）
            Assert.Equal(1, ledger.Count);
            ledger.Prune(100.1f);
            Assert.Equal(0, ledger.Count);
            Assert.False(ledger.TryGet(h, out _));
            ledger.Prune(200f);   // 幂等
            Assert.Equal(0, ledger.Count);
        }

        // ============================================================================================
        // 5. Evaluate 七判据 + 越权否决
        // ============================================================================================

        [Fact]
        public void OpRules_EachVerdictPath()
        {
            DdEntityRecord ok = MakeRecord(10L, "skill_a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.Detonate);

            // Allowed：owner/技能/存活/距离全部合规
            Assert.Equal(DdEntityOpVerdict.Allowed,
                DdEntityOpRules.Evaluate(ok, 10L, "skill_a", DdEntityOp.Detonate, 5f, 3f, true));
            // UnknownHandle：记录不存在
            Assert.Equal(DdEntityOpVerdict.UnknownHandle,
                DdEntityOpRules.Evaluate(null, 10L, "skill_a", DdEntityOp.Detonate, 5f, 3f, true));
            // NotSupported：掩码不含 Relocate（陷阱不能迁移）
            Assert.Equal(DdEntityOpVerdict.NotSupported,
                DdEntityOpRules.Evaluate(ok, 10L, "skill_a", DdEntityOp.Relocate, 5f, 3f, true));
            // Expired：实体已死（被打掉/已销毁）
            Assert.Equal(DdEntityOpVerdict.Expired,
                DdEntityOpRules.Evaluate(ok, 10L, "skill_a", DdEntityOp.Detonate, 5f, 3f, false));
            // Expired：自然到期
            Assert.Equal(DdEntityOpVerdict.Expired,
                DdEntityOpRules.Evaluate(ok, 10L, "skill_a", DdEntityOp.Detonate, 101f, 3f, true));
            // NotOwner：非放置者
            Assert.Equal(DdEntityOpVerdict.NotOwner,
                DdEntityOpRules.Evaluate(ok, 99L, "skill_a", DdEntityOp.Detonate, 5f, 3f, true));
            // SkillMismatch：A 技能不能引爆 B 技能的实体
            Assert.Equal(DdEntityOpVerdict.SkillMismatch,
                DdEntityOpRules.Evaluate(ok, 10L, "skill_b", DdEntityOp.Detonate, 5f, 3f, true));
            // Suspended：>64m 已挂起（冻结优先于距离，见 DdEntityOpRules 头注释）
            Assert.Equal(DdEntityOpVerdict.Suspended,
                DdEntityOpRules.Evaluate(ok, 10L, "skill_a", DdEntityOp.Detonate, 5f, 65f, true));
            // OutOfRange：30~64m 未冻结但超操作半径
            Assert.Equal(DdEntityOpVerdict.OutOfRange,
                DdEntityOpRules.Evaluate(ok, 10L, "skill_a", DdEntityOp.Detonate, 5f, 31f, true));
        }

        [Fact]
        public void OpRules_NotOwnerAlwaysRejected_EvenIfEverythingElseMatches()
        {
            DdEntityRecord ok = MakeRecord(10L, "skill_a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.All);
            // 技能匹配、掩码匹配、存活、到期时间充足、距离 0：唯一不符的是 owner ⇒ 必须 NotOwner
            Assert.Equal(DdEntityOpVerdict.NotOwner,
                DdEntityOpRules.Evaluate(ok, 7L, "skill_a", DdEntityOp.Detonate, 5f, 0f, true));
            // 技能 id 大小写不同也不算技能不符（OrdinalIgnoreCase，与计划注册表同口径）
            Assert.Equal(DdEntityOpVerdict.Allowed,
                DdEntityOpRules.Evaluate(ok, 10L, "SKILL_A", DdEntityOp.Recall, 5f, 0f, true));
        }

        // ============================================================================================
        // 7. 二次操作窗口（4.999s 命中 / 5.001s 不命中；最近放置优先；技能/owner 门）
        // ============================================================================================

        [Fact]
        public void RecastRules_WindowBoundary()
        {
            var one = new List<DdEntityRecord>
            {
                MakeRecord(1L, "a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.Detonate)
            };
            Assert.NotNull(DdEntityRecastRules.TryResolveRecastTarget(one, 1L, "a", 4.999f, 5f));
            Assert.Null(DdEntityRecastRules.TryResolveRecastTarget(one, 1L, "a", 5.001f, 5f));
        }

        [Fact]
        public void RecastRules_PicksMostRecent_AndGatesSkillOwner()
        {
            var two = new List<DdEntityRecord>
            {
                MakeRecord(1L, "a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.Detonate),
                MakeRecord(1L, "a", DdEntityKind.Zone, 3f, 100f, DdEntityOpMask.Detonate)
            };
            DdEntityRecord hit = DdEntityRecastRules.TryResolveRecastTarget(two, 1L, "a", 5f, 5f);
            Assert.NotNull(hit);
            Assert.Equal(3f, hit.SpawnAt);   // 取最近放置

            // 技能 id 不同 ⇒ 不命中
            Assert.Null(DdEntityRecastRules.TryResolveRecastTarget(two, 1L, "b", 5f, 5f));
            // owner 不同 ⇒ 不命中
            Assert.Null(DdEntityRecastRules.TryResolveRecastTarget(two, 2L, "a", 5f, 5f));
        }

        // ============================================================================================
        // 8. 冻结规则（63.9 false / 64.1 true；施法者死亡；到期优先于挂起由宿主 Update 顺序承担，此处锁纯函数）
        // ============================================================================================

        [Fact]
        public void Lifecycle_SuspendAndDespawn()
        {
            Assert.False(DdEntityLifecycleRules.ShouldSuspend(63.9f));
            Assert.True(DdEntityLifecycleRules.ShouldSuspend(64.1f));

            Assert.True(DdEntityLifecycleRules.ShouldDespawn(5f, 10f, true));    // 施法者死亡 ⇒ 销毁
            Assert.True(DdEntityLifecycleRules.ShouldDespawn(10.1f, 10f, false)); // 到期 ⇒ 销毁
            Assert.False(DdEntityLifecycleRules.ShouldDespawn(9.9f, 10f, false)); // 未到期存活
            Assert.False(DdEntityLifecycleRules.ShouldDespawn(5f, 10f, false));
        }

        // ============================================================================================
        // 9. 时间源锁：账本/规则源码不含 NetNow（网络口径禁用，提案 §2.3 不变量 3）+ Core 纯净性
        // ============================================================================================

        [Fact]
        public void CoreLedger_NoNetNowTimeSource_AndCorePurity()
        {
            string core = ReadSource("src/Core/DdEntityHandleCore.cs");
            Assert.DoesNotContain("NetNow", core);
            Assert.DoesNotContain("UnityEngine", core);
            // Core 纯净性锁：禁 ZDO 类型/调用形态（裸词 ZDO 出现在「零 ZDO」说明注释里不构成使用）
            Assert.DoesNotContain("ZDOID", core);
            Assert.DoesNotContain("ZNetView", core);
            Assert.DoesNotContain("zdo.", core);
            Assert.DoesNotContain("InvokeRoutedRPC", core);
        }

        // ============================================================================================
        // 10. CountByOwner 与 Snapshot 一致（14 单消费口径）
        // ============================================================================================

        [Fact]
        public void Ledger_CountByOwnerMatchesSnapshot()
        {
            var ledger = new DdEntityLedger();
            ledger.Register(MakeRecord(1L, "a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.All), out _);
            ledger.Register(MakeRecord(1L, "a", DdEntityKind.Trap, 0f, 100f, DdEntityOpMask.All), out _);
            ledger.Register(MakeRecord(2L, "a", DdEntityKind.Zone, 0f, 100f, DdEntityOpMask.All), out _);

            Assert.Equal(1, ledger.CountByOwner(1L, DdEntityKind.Zone));
            Assert.Equal(1, ledger.CountByOwner(1L, DdEntityKind.Trap));
            Assert.Equal(0, ledger.CountByOwner(1L, DdEntityKind.Summon));
            Assert.Equal(1, ledger.CountByOwner(2L, DdEntityKind.Zone));

            IReadOnlyList<DdEntityRecordView> snap = ledger.Snapshot();
            Assert.Equal(ledger.Count, snap.Count);
            Assert.Equal(3, snap.Count);
            for (int i = 0; i < snap.Count; i++)
            {
                DdEntityRecordView v = snap[i];
                Assert.True(ledger.TryGet(v.Handle, out DdEntityRecord r));
                Assert.Equal(v.Seq, r.Seq);
                Assert.Equal(v.OwnerUid, r.OwnerUid);
                Assert.Equal(v.Kind, r.Kind);
            }
        }

        // ---------------- 工具 ----------------

        private static string ReadSource(params string[] relativeParts)
        {
            string relative = string.Join("/", relativeParts);
            string path = Path.Combine(RepoRoot(), relative.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
