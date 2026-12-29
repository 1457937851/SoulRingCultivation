using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 真身攻击模板改造 P1 · Core 纯逻辑锁定（规格 `.scratch/truebody-v1/attack-template-spec.md`）。
    // 覆盖：AttackType 镜像 / 有效招判定（含 range=0 的 Area 反例）/ 动画名展开（chain 优先、随机后缀、夹取）/
    //       按键映射边界（招数不足、越界、空表、8 招全满）/ 适用范围门（22 兽 true、8 Boss 与 6 黑名单兽 false）/
    //       武器池来源集合判定（六档叠加：default/shield/weapon/armor/sets/items，全空才回落 unarmed）。
    public sealed class MonsterAttackTemplateRulesTests
    {
        // ---------- 辅助 ----------

        /// <summary>造一条模板（默认 = 近战横扫的常见形态，链段/随机默认 0）。</summary>
        private static MonsterAttackTemplate Atk(string anim, float range = 2f, float height = 0.6f,
            float angle = 90f, float rayWidth = 0f, bool isProjectile = false,
            int attackType = MonsterAttackKind.Horizontal, int chain = 0, int rand = 0,
            string weapon = "w", int index = 0)
        {
            return new MonsterAttackTemplate(weapon, index, anim, range, height, angle, rayWidth,
                isProjectile, attackType, chain, rand);
        }

        private static MonsterAttackTemplate[] Pool(params string[] animations)
        {
            var list = new MonsterAttackTemplate[animations.Length];
            for (int i = 0; i < animations.Length; i++)
                list[i] = Atk(animations[i], weapon: "w" + i, index: i);
            return list;
        }

        private static IReadOnlyList<string> Candidates(MonsterAttackTemplate t)
        {
            return MonsterAttackTemplateRules.ExpandAnimationCandidates(in t);
        }

        // ---------- ① AttackType 镜像（反编译 Attack.cs:28-36 真实顺序） ----------

        /// <summary>
        /// 枚举值与反编译**逐个对齐**：原版顺序是 Horizontal/Vertical/Projectile/None/Area/TriggerProjectile，
        /// 派单草稿里的 "0=None 1=Horizontal 2=Vertical 3=Area 4=Projectile" 是误记（已按"以反编译枚举为准"纠正）。
        /// 这条测试是防未来有人凭直觉重排的锚。
        /// </summary>
        [Fact]
        public void AttackKind_MatchesDecompiledEnumOrder()
        {
            Assert.Equal(0, MonsterAttackKind.Horizontal);
            Assert.Equal(1, MonsterAttackKind.Vertical);
            Assert.Equal(2, MonsterAttackKind.Projectile);
            Assert.Equal(3, MonsterAttackKind.None);
            Assert.Equal(4, MonsterAttackKind.Area);
            Assert.Equal(5, MonsterAttackKind.TriggerProjectile);
        }

        /// <summary>只有 2 号（Projectile）算"发射投射物"；5 号 TriggerProjectile 在原版零消费，不参与。</summary>
        [Theory]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(2, true)]
        [InlineData(3, false)]
        [InlineData(4, false)]
        [InlineData(5, false)]
        [InlineData(99, false)]
        public void AttackKind_IsProjectileKind_OnlyKindTwo(int kind, bool expected)
        {
            Assert.Equal(expected, MonsterAttackKind.IsProjectileKind(kind));
        }

        [Theory]
        [InlineData(0, "horizontal")]
        [InlineData(1, "vertical")]
        [InlineData(2, "projectile")]
        [InlineData(3, "none")]
        [InlineData(4, "area")]
        [InlineData(5, "trigger_projectile")]
        [InlineData(9, "type:9")]
        public void AttackKind_ToWire_ReadableNames(int kind, string expected)
        {
            Assert.Equal(expected, MonsterAttackKind.ToWire(kind));
        }

        // ---------- ② 有效招判定 ----------

        /// <summary>实测四条真招的动画名全部可用（Troll punch / Wolf attack1 / Deathsquito sting / gd_king stomp）。</summary>
        [Theory]
        [InlineData("punch")]
        [InlineData("attack1")]
        [InlineData("attack3")]
        [InlineData("sting")]
        [InlineData("stomp")]
        [InlineData("groundslam")]
        [InlineData("throw")]
        public void IsUsableAttack_RealAnimationNames_True(string anim)
        {
            Assert.True(MonsterAttackTemplateRules.IsUsableAttack(anim));
        }

        /// <summary>
        /// 空的动画名就是"副手未配置"的那份默认值形态（实测所有怪的 `m_secondaryAttack.anim` 都是空串）。
        /// 本判据比原版更严一格：原版只挡空串（`Attack.cs:358` 的 `== ""`），纯空白在原版能过，
        /// 但空白名永远不是真 clip ⇒ Core 层直接判死，宿主连 trigger 都不用试。
        /// </summary>
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("   ")]
        [InlineData("\t")]
        public void IsUsableAttack_EmptyOrWhitespace_False(string anim)
        {
            Assert.False(MonsterAttackTemplateRules.IsUsableAttack(anim));
        }

        /// <summary>构造归一化：null → 空串、两侧空白裁掉；结构体版判据与字符串版同口径。</summary>
        [Fact]
        public void IsUsable_ConstructorNormalizesNullAndWhitespace()
        {
            var nul = Atk(null);
            Assert.Equal(string.Empty, nul.AnimationBase);
            Assert.False(MonsterAttackTemplateRules.IsUsable(in nul));

            var padded = Atk("  punch  ");
            Assert.Equal("punch", padded.AnimationBase);
            Assert.True(MonsterAttackTemplateRules.IsUsable(in padded));
        }

        /// <summary>
        /// **反例锁定（最重要的一条）**：FrozenKing 的 `punch_aoe` 是 `range=0` 但 `rayWidth=8.5` 的 Area 招。
        /// Area 走 `OverlapSphere(origin, rayWidth)`（Attack.cs:1063），range 只决定球心前移多远 ⇒
        /// range=0 完全正常，**绝不能**把 `range &lt;= 0` 当无效判据（否则 FrozenKing 会凭空少招）。
        /// </summary>
        [Fact]
        public void IsUsable_AreaAttackWithZeroRangeButThickRay_True()
        {
            var aoe = Atk("punch_aoe", range: 0f, height: 1f, angle: 360f, rayWidth: 8.5f,
                attackType: MonsterAttackKind.Area);

            Assert.True(MonsterAttackTemplateRules.IsUsable(in aoe));
            Assert.Equal(0f, aoe.Range);        // 几何数值不被归一化改写
            Assert.Equal(8.5f, aoe.RayWidth);
        }

        /// <summary>
        /// `rayWidth=0` = 原版**细线分支**（`Attack.cs:1273` 只有 `&gt; 0` 才升级为 SphereCast），
        /// 不是坏数据；range=0 同理。⇒ 细线近战同样算有效招。
        /// </summary>
        [Fact]
        public void IsUsable_ThinLineMeleeWithZeroGeometry_True()
        {
            var thin = Atk("attack1", range: 0f, height: 0f, angle: 0f, rayWidth: 0f);

            Assert.True(MonsterAttackTemplateRules.IsUsable(in thin));
        }

        /// <summary>
        /// 唯一"病态组合"（kind=Projectile 但无投射物 prefab）**刻意不吞**：原版 `Attack.cs:955` 直接
        /// `Instantiate(attackProjectile, …)` 且无空守卫，属原版 prefab 不该出现的组合。判据放行 + 如实留痕，
        /// 比在准入处静默少一招更容易端内追查（P2 应按 IsProjectile 打警告）。
        /// </summary>
        [Fact]
        public void IsUsable_ProjectileKindWithoutPrefab_StillUsableButFlaggedFalse()
        {
            var broken = Atk("shoot", attackType: MonsterAttackKind.Projectile, isProjectile: false);

            Assert.True(MonsterAttackTemplateRules.IsUsable(in broken));
            Assert.False(broken.IsProjectile);
        }

        // ---------- ③ 动画名展开 ----------

        /// <summary>普通招（chain=0/rand=0）：候选只有原名，不加任何后缀。</summary>
        [Fact]
        public void ExpandAnimationCandidates_NoChainNoRandom_SingleBaseName()
        {
            var t = Atk("attack");

            Assert.Equal(1, MonsterAttackTemplateRules.AnimationVariantCount(in t));
            Assert.Equal(new[] { "attack" }, Candidates(t));
        }

        /// <summary>gd_king stomp（rand=2）：两个候选 = 原名 + "0" / 原名 + "1"（原版 Random.Range(0,2)）。</summary>
        [Fact]
        public void ExpandAnimationCandidates_RandomTwo_AppendsSuffixFromZero()
        {
            var t = Atk("stomp", rand: 2);

            Assert.Equal(2, MonsterAttackTemplateRules.AnimationVariantCount(in t));
            Assert.Equal(new[] { "stomp0", "stomp1" }, Candidates(t));
        }

        /// <summary>rand=1 等价于"唯一变体"，原版 `&gt;= 2` 才加后缀 ⇒ 不加（与 rand=0 同形）。</summary>
        [Fact]
        public void ExpandAnimationCandidates_RandomOne_NoSuffix()
        {
            Assert.Equal(new[] { "sting" }, Candidates(Atk("sting", rand: 1)));
        }

        /// <summary>
        /// 连段招（chainLevels&gt;1）只展开第 0 层：原版靠 previousAttack + 0.2s 时间窗推进层数（:413-421），
        /// 本改造"一次按键 = 一次独立出招"没有跨按键阶梯 ⇒ 恒取第 0 层才是第一击的忠实复刻。
        /// </summary>
        [Fact]
        public void ExpandAnimationCandidates_ChainLevelsTwo_OnlyLevelZero()
        {
            var t = Atk("punch", chain: 2);

            Assert.Equal(1, MonsterAttackTemplateRules.AnimationVariantCount(in t));
            Assert.Equal(new[] { "punch0" }, Candidates(t));
        }

        /// <summary>连段与随机同时配：**连段优先**（原版 :411 的 if 在 :423 的 else-if 之前）。</summary>
        [Fact]
        public void ExpandAnimationCandidates_ChainBeatsRandom_VanillaOrder()
        {
            var t = Atk("swing", chain: 2, rand: 3);

            Assert.Equal(new[] { "swing0" }, Candidates(t));
        }

        /// <summary>无效招（无动画名）⇒ 候选为空列表（`Count == 0` ⇔ IsUsable 为假）。</summary>
        [Fact]
        public void ExpandAnimationCandidates_Unusable_EmptyList()
        {
            var t = Atk("");

            Assert.Equal(0, MonsterAttackTemplateRules.AnimationVariantCount(in t));
            Assert.Empty(Candidates(t));
        }

        /// <summary>候选列表与逐下标取值**同一口径**（宿主热路径走 Count+At，不会与列表分叉）。</summary>
        [Fact]
        public void ExpandAnimationCandidates_MatchesExpandAnimationAt()
        {
            var t = Atk("attack", rand: 3);
            var list = Candidates(t);

            Assert.Equal(3, list.Count);
            for (int i = 0; i < list.Count; i++)
                Assert.Equal(list[i], MonsterAttackTemplateRules.ExpandAnimationAt(in t, i));
        }

        /// <summary>
        /// 越界**夹取**不抛（Core 零异常）：负下标 → 第 0 个，超上界 → 末个变体。
        /// 宿主随机源写错时表现为"固定播同一档"，日志可见，而不是把战斗热路径打断。
        /// </summary>
        [Theory]
        [InlineData(-1, "stomp0")]
        [InlineData(0, "stomp0")]
        [InlineData(1, "stomp1")]
        [InlineData(2, "stomp1")]
        [InlineData(99, "stomp1")]
        public void ExpandAnimationAt_ClampsOutOfRangeIndex(int variantIndex, string expected)
        {
            var t = Atk("stomp", rand: 2);

            Assert.Equal(expected, MonsterAttackTemplateRules.ExpandAnimationAt(in t, variantIndex));
        }

        /// <summary>无随机变体的招忽略 variantIndex（宿主不必特判"是不是随机招"）。</summary>
        [Fact]
        public void ExpandAnimationAt_NonRandom_IgnoresVariantIndex()
        {
            var t = Atk("attack");

            Assert.Equal("attack", MonsterAttackTemplateRules.ExpandAnimationAt(in t, 0));
            Assert.Equal("attack", MonsterAttackTemplateRules.ExpandAnimationAt(in t, 5));
        }

        /// <summary>无效招返回空串（不返回 null：宿主打 trigger 前无需再判空）。</summary>
        [Fact]
        public void ExpandAnimationAt_Unusable_EmptyString()
        {
            var t = Atk("");

            Assert.Equal(string.Empty, MonsterAttackTemplateRules.ExpandAnimationAt(in t, 0));
        }

        // ---------- ④ 按键映射 ----------

        /// <summary>Troll（3 招 punch/groundslam/throw）：左键=0、右键=1、槽 1=2，槽 2-6 留空。</summary>
        [Fact]
        public void ResolveForSlot_TrollThreeAttacks_MapsLeftRightAndSlotOne()
        {
            var pool = Pool("punch", "groundslam", "throw");

            Assert.Equal("punch", MonsterAttackTemplateRules.ResolveForSlot(pool, 0).Value.AnimationBase);
            Assert.Equal("groundslam", MonsterAttackTemplateRules.ResolveForSlot(pool, 1).Value.AnimationBase);
            Assert.Equal("throw", MonsterAttackTemplateRules.ResolveForSlot(pool, 2).Value.AnimationBase);

            for (int slot = 3; slot < MonsterAttackTemplateRules.MaxSlotCount; slot++)
                Assert.False(MonsterAttackTemplateRules.ResolveForSlot(pool, slot).HasValue, "槽 " + (slot - 1) + " 应为空");
        }

        /// <summary>Deathsquito（1 招 sting）：只有左键有招，右键与 6 个槽全空。</summary>
        [Fact]
        public void ResolveForSlot_SingleAttack_OnlyLeftButtonBound()
        {
            var pool = Pool("sting");

            Assert.Equal("sting", MonsterAttackTemplateRules.ResolveForSlot(pool, 0).Value.AnimationBase);
            for (int slot = 1; slot < MonsterAttackTemplateRules.MaxSlotCount; slot++)
                Assert.False(MonsterAttackTemplateRules.ResolveForSlot(pool, slot).HasValue);
        }

        /// <summary>
        /// FrozenKing_p3（8 招）：8 个按键槽（左/右 + 槽 1-6）恰好占满下标 0..7；
        /// BA2 · MaxSlotCount=12 后 8..11 为轮播池余量下标，对 8 招池必须落空。
        /// </summary>
        [Fact]
        public void ResolveForSlot_EightAttacks_BindsEverySlot()
        {
            var pool = Pool("slam", "a1", "a2", "a3", "a4", "a5", "a6", "whirl");
            int keyedSlots = TrueBodyInputRules.MonsterSlotCount + 2; // 左键 + 右键 + 槽 1-6 = 8
            Assert.Equal(8, keyedSlots);
            Assert.Equal(12, MonsterAttackTemplateRules.MaxSlotCount);

            for (int slot = 0; slot < keyedSlots; slot++)
            {
                Assert.True(MonsterAttackTemplateRules.ResolveForSlot(pool, slot).HasValue);
                Assert.Equal(slot, MonsterAttackTemplateRules.ResolveForSlot(pool, slot).Value.Index);
            }
            Assert.Equal("whirl", MonsterAttackTemplateRules.ResolveForSlot(pool, 7).Value.AnimationBase);
            for (int slot = keyedSlots; slot < MonsterAttackTemplateRules.MaxSlotCount; slot++)
                Assert.False(MonsterAttackTemplateRules.ResolveForSlot(pool, slot).HasValue, "余量槽 " + slot + " 应为空");
        }

        /// <summary>槽总容量锁（BA2 · T-B02）：MaxSlotCount=12，治理后最大 Boss 池 7 条留余量。</summary>
        [Fact]
        public void MaxSlotCount_IsTwelve_HeadroomAfterPoolGovernance()
        {
            Assert.Equal(12, MonsterAttackTemplateRules.MaxSlotCount);
            // 按键槽仍为 8（左键+右键+槽 1-6）⇒ 8..11 是轮播池余量下标
            Assert.Equal(8, TrueBodyInputRules.MonsterSlotCount + 2);
            Assert.Equal(4, MonsterAttackTemplateRules.MaxSlotCount - (TrueBodyInputRules.MonsterSlotCount + 2));
        }

        /// <summary>
        /// 越界槽号（&lt;0 / &gt;= MaxSlotCount=12）与超出池长的下标恒 null，不夹取：越界 = 调用方算错。
        /// （8 = MaxSlotCount 内但超出本池 3 招 ⇒ 仍 null；12 = 真越界边界。）
        /// </summary>
        [Theory]
        [InlineData(-1)]
        [InlineData(-100)]
        [InlineData(8)]
        [InlineData(12)]   // = MaxSlotCount（写字面量：避免 MaxSlotCount 变异成 8 时与本行 InlineData(8) 重复触发 xUnit1025）
        [InlineData(100)]
        public void ResolveForSlot_SlotIndexOutOfRange_Null(int slot)
        {
            var pool = Pool("punch", "groundslam", "throw");

            Assert.False(MonsterAttackTemplateRules.ResolveForSlot(pool, slot).HasValue);
        }

        /// <summary>空仓/null 列表 ⇒ 恒 null（宿主不必先判空）。</summary>
        [Fact]
        public void ResolveForSlot_NullOrEmptyPool_Null()
        {
            Assert.False(MonsterAttackTemplateRules.ResolveForSlot(null, 0).HasValue);
            Assert.False(MonsterAttackTemplateRules.ResolveForSlot(new MonsterAttackTemplate[0], 0).HasValue);
        }

        /// <summary>映射是**按下标恒等**、不重排：返回值就是池里那一条（Index/武器名原样带出）。</summary>
        [Fact]
        public void ResolveForSlot_KeepsPoolOrderAndMetadata()
        {
            var pool = Pool("punch", "groundslam", "throw");

            var picked = MonsterAttackTemplateRules.ResolveForSlot(pool, 2).Value;

            Assert.Equal(2, picked.Index);
            Assert.Equal("w2", picked.SourceName);
            Assert.Equal("throw", picked.AnimationBase);
        }

        // ---------- ⑤ 适用范围门 ----------

        /// <summary>22 只在册兽全部 true（名单 = 规格 §范围边界原文，B01-B28 去 6 只随机池黑名单）。</summary>
        [Theory]
        [InlineData("B01")] [InlineData("B02")] [InlineData("B03")] [InlineData("B04")]
        [InlineData("B05")] [InlineData("B06")] [InlineData("B07")] [InlineData("B08")]
        [InlineData("B10")] [InlineData("B11")] [InlineData("B14")] [InlineData("B15")]
        [InlineData("B16")] [InlineData("B17")] [InlineData("B18")] [InlineData("B19")]
        [InlineData("B20")] [InlineData("B23")] [InlineData("B25")] [InlineData("B26")]
        [InlineData("B27")] [InlineData("B28")]
        public void AppliesTo_MappedBeasts_True(string soulId)
        {
            Assert.True(MonsterAttackTemplateRules.AppliesTo(soulId));
        }

        /// <summary>8 个 Boss 恒 true（BA5 · K-B1 推翻 2026-12-07 旧拍板：Boss 真身左键轮播原生招＋保留独特招占槽键）。</summary>
        [Theory]
        [InlineData("S01")] [InlineData("S02")] [InlineData("S03")] [InlineData("S04")]
        [InlineData("S05")] [InlineData("S06")] [InlineData("S07")] [InlineData("S08")]
        public void AppliesTo_Bosses_True(string soulId)
        {
            Assert.True(MonsterAttackTemplateRules.AppliesTo(soulId));
        }

        /// <summary>
        /// 6 只随机池黑名单兽（B09/B12/B13/B21/B22/B24）**没有真身输入映射** ⇒ false。
        /// 它们今天真身按键本来就不响应；放行会让"适用范围"与"真身输入是否激活"两套口径分叉。
        /// </summary>
        [Theory]
        [InlineData("B09")] [InlineData("B12")] [InlineData("B13")]
        [InlineData("B21")] [InlineData("B22")] [InlineData("B24")]
        public void AppliesTo_BlacklistedBeasts_False(string soulId)
        {
            Assert.False(MonsterAttackTemplateRules.AppliesTo(soulId));
        }

        /// <summary>器武魂 / 辅助武魂 / 空值 / 小写 id / 未知 B 前缀一律 false（魂 id 大小写敏感，不做兜底）。</summary>
        [Theory]
        [InlineData("W01")]
        [InlineData("W07")]
        [InlineData("W19")]
        [InlineData("W22")]
        [InlineData("b01")]
        [InlineData("BXX")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void AppliesTo_NonBeastOrUnknown_False(string soulId)
        {
            Assert.False(MonsterAttackTemplateRules.AppliesTo(soulId));
        }

        /// <summary>
        /// **漂移绊线**：AppliesTo 的 true 集合必须恰好等于 `TrueBodyInputRules` 映射里的兽段（22 只）。
        /// 映射表按规格 §六 会在 P4 退役——退役时本测试会红/编译不过，逼交接方把这 22 只搬进
        /// `AppliesTo` 的显式清单（否则 `MappingFor` 恒 null ⇒ 判据整片失效、真身悄悄退回数据表技能）。
        /// </summary>
        [Fact]
        public void AppliesTo_TrueExactlyForMappedBeastSouls()
        {
            var beasts = new List<string>();
            foreach (string soul in TrueBodyInputRules.MappedSouls)
            {
                if (soul != null && soul.StartsWith("B", System.StringComparison.Ordinal))
                    beasts.Add(soul);
            }

            Assert.Equal(22, beasts.Count);
            for (int i = 0; i < beasts.Count; i++)
                Assert.True(MonsterAttackTemplateRules.AppliesTo(beasts[i]), beasts[i] + " 应在改造范围内");
        }

        // ---------- ⑥ 武器池来源集合判定（六档叠加，2026-12-07 修正） ----------

        /// <summary>
        /// 单档真值表：任一档单独非空 ⇒ 只返回该档。
        /// 旧实现（择一）只能表达三档；本表把七处字段逐一定义，防止“新加一档忘了接入”。
        /// </summary>
        [Theory]
        [InlineData(WeaponPoolTier.DefaultItems, WeaponPoolSource.DefaultItems)]
        [InlineData(WeaponPoolTier.RandomShield, WeaponPoolSource.RandomShield)]
        [InlineData(WeaponPoolTier.RandomWeapon, WeaponPoolSource.RandomWeapon)]   // B10 骷髅的形状
        [InlineData(WeaponPoolTier.RandomArmor, WeaponPoolSource.RandomArmor)]
        [InlineData(WeaponPoolTier.RandomSets, WeaponPoolSource.RandomSet)]
        [InlineData(WeaponPoolTier.RandomItems, WeaponPoolSource.RandomItem)]
        [InlineData(WeaponPoolTier.UnarmedWeapon, WeaponPoolSource.UnarmedWeapon)]
        public void ResolvePoolSources_SingleTier_MapsToItsOwnSource(WeaponPoolTier tier, WeaponPoolSource expected)
        {
            Assert.Equal(new[] { expected }, MonsterAttackTemplateRules.ResolvePoolSources(tier));
        }

        /// <summary>
        /// **堆叠而非择一**（本波核心回归）：`defaultItems` 非空不得吞掉随机档，`randomWeapon` 非空不得
        /// 因“没走优先链”而丢掉。顺序逐字对照原版 `GiveDefaultItems`（`Humanoid.cs:183-250`）。
        /// </summary>
        [Fact]
        public void ResolvePoolSources_SixTiersStackInVanillaOrder()
        {
            const WeaponPoolTier all = WeaponPoolTier.DefaultItems | WeaponPoolTier.RandomShield
                | WeaponPoolTier.RandomWeapon | WeaponPoolTier.RandomArmor
                | WeaponPoolTier.RandomSets | WeaponPoolTier.RandomItems | WeaponPoolTier.UnarmedWeapon;

            Assert.Equal(new[]
            {
                WeaponPoolSource.DefaultItems,
                WeaponPoolSource.RandomShield,
                WeaponPoolSource.RandomWeapon,
                WeaponPoolSource.RandomArmor,
                WeaponPoolSource.RandomSet,
                WeaponPoolSource.RandomItem,
            }, MonsterAttackTemplateRules.ResolvePoolSources(all));
        }

        /// <summary>
        /// B10 骷髅回归钉：只有 `randomWeapon` 非空（旧实现三档全空 ⇒ 读成“武器池为空”）。
        /// 这条同时锁住「不得回到按优先级早退」。
        /// </summary>
        [Fact]
        public void ResolvePoolSources_RandomWeaponOnly_IsNotEmptyLikeTheOldPriorityChain()
        {
            var sources = MonsterAttackTemplateRules.ResolvePoolSources(WeaponPoolTier.RandomWeapon);

            Assert.Single(sources);
            Assert.Equal(WeaponPoolSource.RandomWeapon, sources[0]);
        }

        /// <summary>多档叠加的各种组合（老三项 + 新的三项任意混搭都不得互相吞掉）。</summary>
        [Fact]
        public void ResolvePoolSources_CombinationsKeepEveryPresentTier()
        {
            Assert.Equal(new[] { WeaponPoolSource.DefaultItems, WeaponPoolSource.RandomWeapon },
                MonsterAttackTemplateRules.ResolvePoolSources(
                    WeaponPoolTier.DefaultItems | WeaponPoolTier.RandomWeapon));

            Assert.Equal(new[] { WeaponPoolSource.RandomWeapon, WeaponPoolSource.RandomArmor, WeaponPoolSource.RandomItem },
                MonsterAttackTemplateRules.ResolvePoolSources(
                    WeaponPoolTier.RandomItems | WeaponPoolTier.RandomArmor | WeaponPoolTier.RandomWeapon));

            Assert.Equal(new[] { WeaponPoolSource.RandomShield, WeaponPoolSource.RandomSet },
                MonsterAttackTemplateRules.ResolvePoolSources(
                    WeaponPoolTier.RandomSets | WeaponPoolTier.RandomShield));

            // 六档里只差 unarmed：unarmed 仍不得出现（它不是 GiveDefaultItems 的一部分）
            Assert.Equal(6, MonsterAttackTemplateRules.ResolvePoolSources(
                WeaponPoolTier.DefaultItems | WeaponPoolTier.RandomShield | WeaponPoolTier.RandomWeapon
                | WeaponPoolTier.RandomArmor | WeaponPoolTier.RandomSets | WeaponPoolTier.RandomItems
                | WeaponPoolTier.UnarmedWeapon).Count);
        }

        /// <summary>
        /// unarmed 只当兜底：七处全空且 `m_unarmedWeapon` 非空 ⇒ 只有它；连它也没 ⇒ 空列表
        /// （空列表 = 读完确实没来源，与“有 unarmed 但无有效招”是两件事，不得混成同一回退）。
        /// </summary>
        [Fact]
        public void ResolvePoolSources_UnarmedOnlyWhenEveryOtherTierIsEmpty()
        {
            Assert.Equal(new[] { WeaponPoolSource.UnarmedWeapon },
                MonsterAttackTemplateRules.ResolvePoolSources(WeaponPoolTier.UnarmedWeapon));

            Assert.Empty(MonsterAttackTemplateRules.ResolvePoolSources(WeaponPoolTier.None));

            // 只要有任何一档在，unarmed 就不许出现（不许多给一件“隐形武器”去占槽位）
            Assert.Equal(new[] { WeaponPoolSource.DefaultItems },
                MonsterAttackTemplateRules.ResolvePoolSources(
                    WeaponPoolTier.DefaultItems | WeaponPoolTier.UnarmedWeapon));
            Assert.Equal(new[] { WeaponPoolSource.RandomItem },
                MonsterAttackTemplateRules.ResolvePoolSources(
                    WeaponPoolTier.RandomItems | WeaponPoolTier.UnarmedWeapon));
        }

        /// <summary>位标志本身的自卫：None 必须为 0、七个位互不重叠且合起来恰 127（防复制粘贴错位）。</summary>
        [Fact]
        public void WeaponPoolTier_BitsAreDistinct()
        {
            WeaponPoolTier[] all =
            {
                WeaponPoolTier.DefaultItems, WeaponPoolTier.RandomShield, WeaponPoolTier.RandomWeapon,
                WeaponPoolTier.RandomArmor, WeaponPoolTier.RandomSets, WeaponPoolTier.RandomItems,
                WeaponPoolTier.UnarmedWeapon,
            };

            Assert.Equal(0, (int)WeaponPoolTier.None);
            int union = 0;
            var seen = new HashSet<int>();
            foreach (WeaponPoolTier tier in all)
            {
                Assert.True(seen.Add((int)tier), "位重复：" + tier);
                union |= (int)tier;
            }
            Assert.Equal(127, union);
        }

        /// <summary>wire 名用于端内日志回显（`source=` 单值改为 `sources=` 列表后的可读面）。</summary>
        [Fact]
        public void DescribeSources_WireNamesAndJoin()
        {
            Assert.Equal("-", MonsterAttackTemplateRules.DescribeSources(null));
            Assert.Equal("-", MonsterAttackTemplateRules.DescribeSources(new WeaponPoolSource[0]));
            Assert.Equal("default", MonsterAttackTemplateRules.ToWire(WeaponPoolSource.DefaultItems));
            Assert.Equal("weapon", MonsterAttackTemplateRules.ToWire(WeaponPoolSource.RandomWeapon));
            Assert.Equal("shield", MonsterAttackTemplateRules.ToWire(WeaponPoolSource.RandomShield));
            Assert.Equal("armor", MonsterAttackTemplateRules.ToWire(WeaponPoolSource.RandomArmor));
            Assert.Equal("set", MonsterAttackTemplateRules.ToWire(WeaponPoolSource.RandomSet));
            Assert.Equal("items", MonsterAttackTemplateRules.ToWire(WeaponPoolSource.RandomItem));
            Assert.Equal("unarmed", MonsterAttackTemplateRules.ToWire(WeaponPoolSource.UnarmedWeapon));

            Assert.Equal("default+weapon+set", MonsterAttackTemplateRules.DescribeSources(
                new[] { WeaponPoolSource.DefaultItems, WeaponPoolSource.RandomWeapon, WeaponPoolSource.RandomSet }));
        }

        // ---------- ⑦ 日志形态 ----------

        /// <summary>ToString 供 P2 端内日志直接打印：招名/kind/几何/投射物标记都要在。</summary>
        [Fact]
        public void ToString_CarriesFieldFacts()
        {
            var t = Atk("punch_aoe", range: 0f, rayWidth: 8.5f, attackType: MonsterAttackKind.Area,
                weapon: "Troll_weapon", index: 2);

            string text = t.ToString();

            Assert.Contains("Troll_weapon#2", text);
            Assert.Contains("anim=punch_aoe", text);
            Assert.Contains("kind=area", text);
            Assert.Contains("w=8.5", text);
            Assert.Contains("proj=0", text);
        }

        /// <summary>构造对负数层数/序号做 0 归一化（prefab 脏数据不传播），几何数值原样保留。</summary>
        [Fact]
        public void Constructor_ClampsNegativeCountersOnly()
        {
            var t = Atk("punch", range: -1f, index: -5, chain: -2, rand: -3);

            Assert.Equal(0, t.Index);
            Assert.Equal(0, t.ChainLevels);
            Assert.Equal(0, t.RandomAnimations);
            Assert.Equal(-1f, t.Range);   // 几何数值不动：病态要如实留痕
        }
    }
}
