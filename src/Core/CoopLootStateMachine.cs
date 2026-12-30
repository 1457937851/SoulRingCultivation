using System;

namespace DouluoDalu
{
    public enum RingPackageAction
    {
        None,
        UseStorageDevice,
        UseBottle
    }

    public readonly struct RingPackageDecision
    {
        public RingPackageDecision(bool allowed, RingPackageAction action, string messageZh)
        {
            Allowed = allowed;
            Action = action;
            MessageZh = messageZh ?? "";
        }

        public bool Allowed { get; }
        public RingPackageAction Action { get; }
        public string MessageZh { get; }
    }

    // 世界唯一魂环掉落物状态机：30s 归属保护 + 放弃 + 吸收占用互斥锁 + 占用期间暂停 120s 消散及打断宽限
    public sealed class CoopLootStateMachine
    {
        public long OwnerPeerId { get; set; }
        public string OwnerName { get; set; } = "";
        public float SpawnTime { get; private set; }
        public float ProtectSeconds { get; set; } = 30f;
        public float DespawnSeconds { get; set; } = 120f;
        public float InterruptGraceSeconds { get; set; } = 5f;
        public bool IsAbandoned { get; set; }
        public long OccupiedByPeerId { get; private set; }
        public string OccupiedByName { get; private set; } = "";

        public float ElapsedGroundSeconds { get; private set; }
        private float _lastTickTime;

        public CoopLootStateMachine(long ownerPeerId, string ownerName, float spawnTime, float protectSeconds = 30f, float despawnSeconds = 120f)
        {
            OwnerPeerId = ownerPeerId;
            OwnerName = ownerName ?? "";
            SpawnTime = spawnTime;
            _lastTickTime = spawnTime;
            ProtectSeconds = Math.Max(0f, protectSeconds);
            DespawnSeconds = Math.Max(1f, despawnSeconds);
        }

        public void SyncExternalState(
            long ownerPeerId,
            string ownerName,
            float spawnTime,
            bool isAbandoned,
            long occupiedByPeerId,
            string occupiedByName,
            float elapsedGroundSeconds,
            float now)
        {
            OwnerPeerId = ownerPeerId;
            OwnerName = ownerName ?? "";
            SpawnTime = spawnTime;
            IsAbandoned = isAbandoned;
            OccupiedByPeerId = occupiedByPeerId;
            OccupiedByName = occupiedByName ?? "";
            ElapsedGroundSeconds = Math.Max(0f, elapsedGroundSeconds);
            _lastTickTime = now;
        }

        public void Advance(float now)
        {
            if (now <= _lastTickTime)
            {
                _lastTickTime = now;
                return;
            }
            float dt = now - _lastTickTime;
            _lastTickTime = now;
            if (OccupiedByPeerId == 0L)
            {
                ElapsedGroundSeconds += dt;
            }
        }

        public bool IsProtectedFor(long actorPeerId, float now)
        {
            if (IsAbandoned || OwnerPeerId == 0L || actorPeerId == OwnerPeerId) return false;
            return (now - SpawnTime) < ProtectSeconds;
        }

        public float ProtectionRemainingSeconds(float now)
        {
            if (IsAbandoned || OwnerPeerId == 0L) return 0f;
            return Math.Max(0f, ProtectSeconds - (now - SpawnTime));
        }

        public bool CanInteract(long actorPeerId, float now, out string blockReasonZh)
        {
            Advance(now);
            if (OccupiedByPeerId != 0L && OccupiedByPeerId != actorPeerId)
            {
                string who = string.IsNullOrEmpty(OccupiedByName) ? "队友" : OccupiedByName;
                blockReasonZh = $"该魂环正被 {who} 吸收占用中";
                return false;
            }
            if (IsProtectedFor(actorPeerId, now))
            {
                float rem = ProtectionRemainingSeconds(now);
                string owner = string.IsNullOrEmpty(OwnerName) ? "归属者" : OwnerName;
                blockReasonZh = $"魂环归属保护中（归属：{owner}，剩余 {Math.Ceiling(rem):0} 秒）";
                return false;
            }
            blockReasonZh = "";
            return true;
        }

        public bool TryAbandonOwnership(long actorPeerId)
        {
            if (IsAbandoned || OwnerPeerId == 0L || actorPeerId != OwnerPeerId) return false;
            IsAbandoned = true;
            return true;
        }

        public bool TryBeginOccupy(long actorPeerId, string actorName, float now, out string failReasonZh)
        {
            if (!CanInteract(actorPeerId, now, out failReasonZh)) return false;
            if (actorPeerId == 0L)
            {
                failReasonZh = "无效的交互身份";
                return false;
            }
            OccupiedByPeerId = actorPeerId;
            OccupiedByName = actorName ?? "";
            return true;
        }

        public void ReleaseOccupy(long actorPeerId, float now)
        {
            Advance(now);
            if (OccupiedByPeerId == 0L) return;
            if (actorPeerId != 0L && OccupiedByPeerId != actorPeerId) return;
            OccupiedByPeerId = 0L;
            OccupiedByName = "";

            float grace = Math.Max(0f, InterruptGraceSeconds);
            float remaining = DespawnSeconds - ElapsedGroundSeconds;
            if (remaining < grace)
            {
                ElapsedGroundSeconds = Math.Max(0f, DespawnSeconds - grace);
            }
        }

        public bool ShouldDespawn(float now)
        {
            Advance(now);
            if (OccupiedByPeerId != 0L) return false;
            return ElapsedGroundSeconds >= DespawnSeconds;
        }
    }

    // 聚环瓶 / 储环器封装优先级与魂骨三段掉率（万年 / 十万年 / 魂兽王，取最大档非叠加）纯规则
    public static class RingContainerRules
    {
        // 魂兽王词缀数区间：政策值（设计稿「3–4 词缀精英」），**不是档位边界**——
        // 年份档位一律消费 MonsterScalingRules.RingTierIndex，禁在本类另写 10000/100000 字面量。
        public const int BeastKingMinAffixes = 3;
        public const int BeastKingMaxAffixes = 4;

        public static RingPackageDecision EvaluatePackage(
            bool hasStorageDevice,
            int bottleCount,
            bool hasInventorySlot,
            bool canInteractLoot,
            string lootBlockReasonZh)
        {
            if (!canInteractLoot)
            {
                return new RingPackageDecision(false, RingPackageAction.None, lootBlockReasonZh);
            }
            if (!hasStorageDevice && bottleCount <= 0)
            {
                return new RingPackageDecision(false, RingPackageAction.None, "地上魂环不可裸手拾取：请按 H 原地吸收，或携带聚环瓶/储环器按 E 封装");
            }
            if (!hasInventorySlot)
            {
                return new RingPackageDecision(false, RingPackageAction.None, "背包空间不足，无法封装魂环（未消耗容器）");
            }
            if (hasStorageDevice)
            {
                return new RingPackageDecision(true, RingPackageAction.UseStorageDevice, "");
            }
            return new RingPackageDecision(true, RingPackageAction.UseBottle, "");
        }

        // 魂骨三段掉率判据（设计稿「万年+ 怪 3%、十万年必掉、魂兽王（3–4 词缀精英）10%」）：
        //   万年档   tier >= 3（≥10000）       rate10k       默认 0.03
        //   十万年档 tier >= 4（≥100000）      rate100k      默认 1.00（必掉）
        //   魂兽王档 elite 且 3..4 词缀       rateBeastKing 默认 0.10（无年份门槛，可掉早期魂骨）
        // 多档命中**取最大适用档，非叠加**（十万年怪同时命中万年/十万年两档 ⇒ max(0.03,1.00)=1.00；
        // 服主自定义出非单调值时同样取 max，不静默改成互斥）。三率一律钳 [0,1]，比较沿用旧代码的含等号 <=。
        // 三率出厂默认（唯一真源）：cfg 绑定默认值、宿主 null 回退、NaN/±Inf 回落**同源派生**，
        // 禁在其它地方再写 0.03/1.0/0.10 字面量（年份 issue03① 拍板：非有限值回落该档出厂默认）。
        //
        // lateBiome = true（灰烬之地 / 极北之地，2026-12-30 尘拍板）：**覆盖上面全部年份档** ——
        //   普通怪 ⇒ rate10k（默认 3%）；精英 ⇒ rate100k（默认 100%）；词缀数/年份均不再参与。
        //   两率同样过 SanitizeDropRate + Math.Clamp，并沿用含等号 <=。
        public const float BoneDropRate10kDefault = 0.03f;
        public const float BoneDropRate100kDefault = 1.0f;
        public const float BoneDropRateBeastKingDefault = 0.10f;

        // 晚生态（灰烬之地 / 极北之地）键名（与 DdMonsterInfo.BiomeKey / MonsterYear.BiomeKey 同字面）：
        // 2026-12-30 尘拍板：这两个生态的魂骨掉率不再看年份档 —— 普通怪 3%、精英 100%。
        public const string LateBiomeAshlands = "Ashlands";
        public const string LateBiomeDeepNorth = "DeepNorth";

        /// <summary>
        /// 是否晚生态（灰烬之地 Ashlands / 极北之地 DeepNorth）。宿主传 <c>info.BiomeKey</c>；
        /// null / 空 / 其它生态 / 大小写不符一律 false（只认两生态的精确表键，不猜）。
        /// </summary>
        public static bool IsLateBiomeKey(string biomeKey)
        {
            if (string.IsNullOrEmpty(biomeKey)) return false;
            return string.Equals(biomeKey, LateBiomeAshlands, StringComparison.Ordinal)
                || string.Equals(biomeKey, LateBiomeDeepNorth, StringComparison.Ordinal);
        }

        /// <summary>
        /// 掉率叠白（纯函数，<see cref="SummonYearRules.SanitizeDivisor"/> 先例）：NaN/±Inf 回落该档出厂默认；
        /// 有限值**原样返回**（越界仍由调用点的 <c>Math.Clamp</c> 负责——洗白与钳位两种职责分开，
        /// 故有限值路径与旧实现逐位一致）。
        /// ±Inf 口径交叉引用（合入后找茬 C2）：先例 <see cref="SummonYearRules.SanitizeDivisor"/> 对 ±Inf **直通**（其入参源 Affix.SpeedMultiplier 值域恒 [0.85,1.2] 无 Inf 通道，引入前须拍板）；本函数对 ±Inf 回落默认（cfg 可直写非有限值）。两同族函数口径差异是刻意的，不是不一致 bug。
        /// </summary>
        public static float SanitizeDropRate(float rate, float fallback)
        {
            return float.IsNaN(rate) || float.IsInfinity(rate) ? fallback : rate;
        }

        public static bool ShouldDropBone(int monsterYear, bool elite, int affixCount, float roll01,
            float rate10k = BoneDropRate10kDefault, float rate100k = BoneDropRate100kDefault,
            float rateBeastKing = BoneDropRateBeastKingDefault, bool lateBiome = false)
        {
            // 晚生态（灰烬之地 / 极北之地，2026-12-30 尘拍板）：覆盖年份档 —— 
            //   普通怪 = rate10k（默认 3%，不再按「十万年+必掉」）；精英 = rate100k（默认 100%）。
            // 两档共享三位出厂默认常量（禁另写 0.03/1.0 字面量），同样洗白非有限值并钳 [0,1]；
            // 普通怪与精英互斥（精英就是 100%，不再看词缀/年份），仍沿用含等号 <=。
            if (lateBiome)
            {
                float lateRate = elite
                    ? Math.Clamp(SanitizeDropRate(rate100k, BoneDropRate100kDefault), 0f, 1f)
                    : Math.Clamp(SanitizeDropRate(rate10k, BoneDropRate10kDefault), 0f, 1f);
                return roll01 <= lateRate;
            }

            int tier = MonsterScalingRules.RingTierIndex(monsterYear);
            bool hasCandidate = false;
            float best = 0f;

            if (tier >= 3)
            {
                best = Math.Clamp(SanitizeDropRate(rate10k, BoneDropRate10kDefault), 0f, 1f);
                hasCandidate = true;
            }
            if (tier >= 4)
            {
                float rate = Math.Clamp(SanitizeDropRate(rate100k, BoneDropRate100kDefault), 0f, 1f);
                if (!hasCandidate || rate > best) best = rate;
                hasCandidate = true;
            }
            if (elite && affixCount >= BeastKingMinAffixes && affixCount <= BeastKingMaxAffixes)
            {
                float rate = Math.Clamp(SanitizeDropRate(rateBeastKing, BoneDropRateBeastKingDefault), 0f, 1f);
                if (!hasCandidate || rate > best) best = rate;
                hasCandidate = true;
            }

            // <10000 且非魂兽王 ⇒ 无适用档，永不掉（9999 也掉不了）
            if (!hasCandidate) return false;
            return roll01 <= best;
        }
    }
}
