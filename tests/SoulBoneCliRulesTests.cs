using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 魂骨 B 组纯 CLI 化（裁决书 R4）测试：三条 admin 命令的**值锁 + 接线锁 + 影子对照**。
    ///
    /// 分工：
    ///   · 值锁：<see cref="SoulBoneCliRules"/> 的参数解析 / 选择器 / 行拼装（纯函数，可离线穷举）——
    ///     输出即 runbook 判据面，逐字锁死字段序与全部 reason 枚举。
    ///   · 接线锁：宿主 <c>ConsoleCommands.DdBoneDrop / DdBonePick / DdBoneStore</c> 必须调**原版搬运 API 恰 1 处**
    ///     （Player.DropItem / ItemDrop.Interact / Inventory.MoveItemToThis），且禁别名 API（G27 教训：
    ///     直调 Pickup / 手工 AddItem+RemoveItem 两段与正路同形，只数一个字面挡不住）。
    ///   · 影子对照：选择器换一种写法的影子实现逐条比对 + 强制分歧断言（「多候选取最好」必分叉）。
    ///
    /// 测试局限（如实登记）：Unity 侧无法在 xUnit 里构造，端内行为由 W4 端内验收轮兑底；
    /// 本波验证 = 编译 + xUnit 值锁/源码锁 + 变异 M1–M7。
    /// </summary>
    public sealed class SoulBoneCliRulesTests
    {
        // ============================================================================================
        // 一、ParseSlot / ParseYear（F-3 部位必填 / F-4 年份严格正整数）
        // ============================================================================================

        [Theory]
        [InlineData("head", "head")]
        [InlineData("torso", "torso")]
        [InlineData("armL", "armL")]
        [InlineData("armR", "armR")]
        [InlineData("legL", "legL")]
        [InlineData("legR", "legR")]
        [InlineData(" head ", "head")]        // 去首尾空白后仍命中（控制台粘贴带空格很常见）
        public void ParseSlot_AcceptsTheSixSlotKeys(string raw, string expected)
        {
            Assert.Equal(expected, SoulBoneCliRules.ParseSlot(raw));
        }

        [Theory]
        [InlineData("Head")]                  // 大小写变体不接受（键是 camelCase，模糊匹配会静默搬错件）
        [InlineData("HEAD")]
        [InlineData("头骨")]                   // 中文部位名不接受（显示名与键是两套字面）
        [InlineData("arm L")]
        [InlineData("headx")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void ParseSlot_RejectsAnythingNotExactlyASlotKey(string raw)
        {
            Assert.Null(SoulBoneCliRules.ParseSlot(raw));
        }

        [Theory]
        [InlineData("1", 1)]
        [InlineData("15000", 15000)]
        [InlineData(" 20000 ", 20000)]
        [InlineData("100000", 100000)]
        public void ParseYear_AcceptsStrictPositiveIntegers(string raw, int expected)
        {
            int year;
            Assert.True(SoulBoneCliRules.ParseYear(raw, out year));
            Assert.Equal(expected, year);
        }

        [Theory]
        [InlineData("0")]                     // 0 不是合法年份（缺省语义只能由「参数位不存在」表达）
        [InlineData("-5")]
        [InlineData("+5")]                    // 显式拒绝带符号写法（逐字符只认 0-9）
        [InlineData("15000.0")]
        [InlineData("1e5")]
        [InlineData("abc")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        [InlineData("99999999999999")]         // 溢出 int ⇒ 失败，不静默截断
        public void ParseYear_RejectsEverythingElse(string raw)
        {
            int year = -1;
            Assert.False(SoulBoneCliRules.ParseYear(raw, out year));
            Assert.Equal(0, year);             // 失败必须把 out 归零（防宿主拿脏值过滤）
        }

        // ============================================================================================
        // 二、选择器：穷举真值表（slot+year；候选 ≠1 一律拒绝）
        // ============================================================================================

        /// <summary>真值表一行：候选集 + 过滤条件 + 期望结论 / 下标 / 命中条数。</summary>
        private sealed class SelectCase
        {
            public string Label;
            public List<KeyValuePair<string, int>> Candidates;
            public string Slot;
            public int Year;
            public SoulBoneCliRules.BoneSelectOutcome Expected;
            public int ExpectedIndex;
            public int ExpectedCount;
        }

        private static SelectCase Case(string label, KeyValuePair<string, int>[] candidates, string slot, int year,
            SoulBoneCliRules.BoneSelectOutcome expected, int expectedIndex, int expectedCount)
        {
            return new SelectCase
            {
                Label = label,
                Candidates = new List<KeyValuePair<string, int>>(candidates),
                Slot = slot,
                Year = year,
                Expected = expected,
                ExpectedIndex = expectedIndex,
                ExpectedCount = expectedCount,
            };
        }

        private static KeyValuePair<string, int> Pair(string slot, int year)
        {
            return new KeyValuePair<string, int>(slot, year);
        }

        private static SelectCase[] TruthTable()
        {
            return new[]
            {
                Case("空表", new KeyValuePair<string, int>[0], "head", 0,
                    SoulBoneCliRules.BoneSelectOutcome.NotFound, -1, 0),
                Case("单候选命中（无过滤）", new[] { Pair("head", 15000) }, "head", 0,
                    SoulBoneCliRules.BoneSelectOutcome.Ok, 0, 1),
                Case("年份过滤命中第二个", new[] { Pair("head", 20000), Pair("head", 100000) }, "head", 100000,
                    SoulBoneCliRules.BoneSelectOutcome.Ok, 1, 1),
                Case("年份过滤全部落空 ⇒ NotFound", new[] { Pair("head", 20000), Pair("head", 100000) }, "head", 15000,
                    SoulBoneCliRules.BoneSelectOutcome.NotFound, -1, 0),
                Case("同部位同年份 2 颗 ⇒ Ambiguous", new[] { Pair("head", 15000), Pair("head", 15000) }, "head", 15000,
                    SoulBoneCliRules.BoneSelectOutcome.Ambiguous, -1, 2),
                Case("只给部位多候选 ⇒ Ambiguous", new[] { Pair("head", 20000), Pair("head", 100000) }, "head", 0,
                    SoulBoneCliRules.BoneSelectOutcome.Ambiguous, -1, 2),
                Case("部位不匹配 ⇒ NotFound", new[] { Pair("legR", 15000) }, "head", 0,
                    SoulBoneCliRules.BoneSelectOutcome.NotFound, -1, 0),
                Case("year=0 不过滤（唯一项仍 Ok）", new[] { Pair("legR", 15000) }, "legR", 0,
                    SoulBoneCliRules.BoneSelectOutcome.Ok, 0, 1),
                Case("slot=null 不过滤部位", new[] { Pair("armL", 8000) }, null, 8000,
                    SoulBoneCliRules.BoneSelectOutcome.Ok, 0, 1),
                Case("slot=null + 跨部位同年份 ⇒ Ambiguous", new[] { Pair("armL", 8000), Pair("armR", 8000) }, null, 8000,
                    SoulBoneCliRules.BoneSelectOutcome.Ambiguous, -1, 2),
                Case("三颗同部位不同年份只命中一颗", new[] { Pair("head", 1000), Pair("head", 2000), Pair("head", 3000) }, "head", 2000,
                    SoulBoneCliRules.BoneSelectOutcome.Ok, 1, 1),
            };
        }

        [Fact]
        public void SelectBySlotYear_MatchesTheExhaustiveTruthTable()
        {
            foreach (SelectCase c in TruthTable())
            {
                int index;
                var outcome = SoulBoneCliRules.SelectBySlotYear(c.Candidates, c.Slot, c.Year, out index);
                Assert.True(c.Expected == outcome, c.Label + " 结论不符：期望 " + c.Expected + " 实际 " + outcome);
                Assert.True(c.ExpectedIndex == index, c.Label + " 下标不符：期望 " + c.ExpectedIndex + " 实际 " + index);
            }
        }

        [Fact]
        public void CountMatches_AgreesWithSelectOutcomeOnEveryRow()
        {
            foreach (SelectCase c in TruthTable())
            {
                int count = SoulBoneCliRules.CountMatches(c.Candidates, c.Slot, c.Year);
                Assert.True(c.ExpectedCount == count, c.Label + " 命中条数不符：期望 " + c.ExpectedCount + " 实际 " + count);

                int index;
                var outcome = SoulBoneCliRules.SelectBySlotYear(c.Candidates, c.Slot, c.Year, out index);
                // 两个出口必须同口径（否则「几个候选」与「选不选得中」会分叉）
                if (count == 0) Assert.Equal(SoulBoneCliRules.BoneSelectOutcome.NotFound, outcome);
                else if (count == 1) Assert.Equal(SoulBoneCliRules.BoneSelectOutcome.Ok, outcome);
                else Assert.Equal(SoulBoneCliRules.BoneSelectOutcome.Ambiguous, outcome);
            }
        }

        [Fact]
        public void Selector_NullCandidatesIsNotFoundAndZeroIndex()
        {
            int index = 7;
            Assert.Equal(SoulBoneCliRules.BoneSelectOutcome.NotFound,
                SoulBoneCliRules.SelectBySlotYear(null, "head", 0, out index));
            Assert.Equal(-1, index);
            Assert.Equal(0, SoulBoneCliRules.CountMatches(null, "head", 0));
        }

        [Fact]
        public void Selector_DoesNotSilentlyPickTheBestOfMany()
        {
            // dd_fusebone 的「隐式取最好」在丢地/搬箱里是错语义：两颗同部位同年份必须拒绝而不是搬走 list[0]。
            var candidates = new List<KeyValuePair<string, int>> { Pair("head", 15000), Pair("head", 15000) };
            int index;
            Assert.Equal(SoulBoneCliRules.BoneSelectOutcome.Ambiguous,
                SoulBoneCliRules.SelectBySlotYear(candidates, "head", 15000, out index));
            Assert.Equal(-1, index);
        }

        // ============================================================================================
        // 三、影子对照（选择器常驻影子 + 强制分歧）
        // ============================================================================================

        /// <summary>影子实现（不同写法：先建过滤表再数、靠 IndexOf 反查原下标），只在测试里存在。</summary>
        private static string ShadowSelect(IList<KeyValuePair<string, int>> candidates, string slot, int year, out int index)
        {
            index = -1;
            var filtered = new List<KeyValuePair<string, int>>();
            for (int i = 0; i < candidates.Count; i++)
            {
                if (!string.IsNullOrEmpty(slot) && !string.Equals(candidates[i].Key, slot, StringComparison.Ordinal)) continue;
                if (year > 0 && candidates[i].Value != year) continue;
                filtered.Add(candidates[i]);
            }
            if (filtered.Count == 0) return "NotFound";
            if (filtered.Count > 1) return "Ambiguous";
            index = candidates.IndexOf(filtered[0]);
            return "Ok";
        }

        /// <summary>错误影子：多候选时直接取第一颗（= dd_fusebone 的「取最好」语义，破坏性命令里是缺陷）。</summary>
        private static int ShadowTakeFirst(IList<KeyValuePair<string, int>> candidates, string slot, int year)
        {
            for (int i = 0; i < candidates.Count; i++)
            {
                if (!string.IsNullOrEmpty(slot) && !string.Equals(candidates[i].Key, slot, StringComparison.Ordinal)) continue;
                if (year > 0 && candidates[i].Value != year) continue;
                return i;
            }
            return -1;
        }

        [Fact]
        public void ShadowSelector_AgreesOnEveryTruthTableRow()
        {
            foreach (SelectCase c in TruthTable())
            {
                int index;
                var outcome = SoulBoneCliRules.SelectBySlotYear(c.Candidates, c.Slot, c.Year, out index);
                int shadowIndex;
                string shadow = ShadowSelect(c.Candidates, c.Slot, c.Year, out shadowIndex);
                Assert.True(outcome.ToString() == shadow, c.Label + " 影子结论分叉：" + outcome + " vs " + shadow);
                Assert.Equal(shadowIndex, index);
            }
        }

        [Fact]
        public void ShadowTakeFirst_DivergesExactlyOnTheAmbiguousCase()
        {
            // 强制分歧：这张表里唯一「影子取第一颗」与真身不同的行必须是 Ambiguous
            var candidates = new List<KeyValuePair<string, int>> { Pair("head", 15000), Pair("head", 15000) };
            int index;
            var outcome = SoulBoneCliRules.SelectBySlotYear(candidates, "head", 15000, out index);
            Assert.Equal(SoulBoneCliRules.BoneSelectOutcome.Ambiguous, outcome);
            Assert.Equal(0, ShadowTakeFirst(candidates, "head", 15000));
            Assert.NotEqual(ShadowTakeFirst(candidates, "head", 15000), index);   // -1 vs 0
        }

        // ============================================================================================
        // 四、dd_bonedrop 值锁
        // ============================================================================================

        private static IDictionary<string, string> BoneData(string slot, int year, string affix)
        {
            return new Dictionary<string, string>
            {
                { SoulSaveCodec.KeyBoneSlot, slot },
                { SoulSaveCodec.KeyBoneYear, year.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                { SoulSaveCodec.KeyBoneAffix, affix },
            };
        }

        [Fact]
        public void DropLine_SuccessHasFixedFieldOrder()
        {
            var fields = new SoulBoneCliRules.BoneDropFields
            {
                Slot = "head",
                Year = 15000,
                Stack = 1,
                PrefabName = "DdSoulBone",
                ItemName = "魂骨·头骨·15000年",
                CustomData = BoneData("head", 15000, "fire"),
                Ok = true,
                Dist = 1.234f,
            };
            Assert.Equal(
                "dd: bonedrop slot=head year=15000 n=1 prefab=DdSoulBone name=魂骨·头骨·15000年"
                + " {dd_bone=head dd_bone_affix=fire dd_bone_year=15000} ok=1 dist=1.23",
                SoulBoneCliRules.DropLine(fields));
        }

        [Fact]
        public void DropLine_DistIsNoneWhenScanFoundNothing()
        {
            var fields = new SoulBoneCliRules.BoneDropFields
            {
                Slot = "legR",
                Year = 8000,
                Stack = 3,
                PrefabName = "DdSoulBone",
                ItemName = "魂骨·右腿骨·8000年",
                CustomData = BoneData("legR", 8000, ""),
                Ok = true,
                Dist = float.NaN,          // F-1：丢后 6m 没扫到 ⇒ none（ok 不受影响）
            };
            string line = SoulBoneCliRules.DropLine(fields);
            Assert.EndsWith(" ok=1 dist=none", line);
            Assert.Contains(" n=3 ", line);
        }

        [Fact]
        public void DropLine_PrefabAndNameFallBackToNoneToken()
        {
            var fields = new SoulBoneCliRules.BoneDropFields
            {
                Slot = "torso",
                Year = 2000,
                Stack = 1,
                PrefabName = null,
                ItemName = null,
                CustomData = null,
                Ok = true,
                Dist = 0.5f,
            };
            Assert.Equal(
                "dd: bonedrop slot=torso year=2000 n=1 prefab=none name=none {} ok=1 dist=0.50",
                SoulBoneCliRules.DropLine(fields));
        }

        [Fact]
        public void DropLine_CustomDataKeysAreSortedOrdinal()
        {
            var data = new Dictionary<string, string>
            {
                { "dd_bone_year", "15000" },
                { "dd_bone", "head" },
                { "dd_bone_affix", "fire" },
            };
            var fields = new SoulBoneCliRules.BoneDropFields
            {
                Slot = "head",
                Year = 15000,
                Stack = 1,
                PrefabName = "DdSoulBone",
                ItemName = "n",
                CustomData = data,
                Ok = true,
                Dist = 0f,
            };
            Assert.Contains("{dd_bone=head dd_bone_affix=fire dd_bone_year=15000}", SoulBoneCliRules.DropLine(fields));
        }

        [Fact]
        public void DropLine_FailureBadSlot()
        {
            var fields = new SoulBoneCliRules.BoneDropFields { Slot = "头部", Dist = float.NaN };
            fields.Reason = SoulBoneCliRules.ReasonBadSlot;
            Assert.Equal("dd: bonedrop slot=头部 year=0 ok=0 reason=bad_slot", SoulBoneCliRules.DropLine(fields));
        }

        [Fact]
        public void DropLine_FailureBadYear()
        {
            var fields = new SoulBoneCliRules.BoneDropFields { Slot = "head", Dist = float.NaN };
            fields.Reason = SoulBoneCliRules.ReasonBadYear;
            Assert.Equal("dd: bonedrop slot=head year=0 ok=0 reason=bad_year", SoulBoneCliRules.DropLine(fields));
        }

        [Fact]
        public void DropLine_FailureNotInInventory()
        {
            var fields = new SoulBoneCliRules.BoneDropFields { Slot = "armR", Year = 15000, Dist = float.NaN };
            fields.Reason = SoulBoneCliRules.ReasonNotInInventory;
            Assert.Equal("dd: bonedrop slot=armR year=15000 ok=0 reason=not_in_inventory", SoulBoneCliRules.DropLine(fields));
        }

        [Fact]
        public void DropLine_FailureAmbiguousCarriesCandidateCount()
        {
            var fields = new SoulBoneCliRules.BoneDropFields { Slot = "head", Candidates = 2, Dist = float.NaN };
            fields.Reason = SoulBoneCliRules.ReasonAmbiguous;
            Assert.Equal("dd: bonedrop slot=head year=0 ok=0 reason=ambiguous candidates=2", SoulBoneCliRules.DropLine(fields));
        }

        [Fact]
        public void DropLine_FailureReasonsUseTheRegisteredTokens()
        {
            var fields = new SoulBoneCliRules.BoneDropFields { Slot = "head", Year = 15000, Dist = float.NaN };

            fields.Reason = SoulBoneCliRules.ReasonNoDropPrefab;
            Assert.EndsWith(" ok=0 reason=no_drop_prefab", SoulBoneCliRules.DropLine(fields));

            fields.Reason = SoulBoneCliRules.ReasonQuestItem;
            Assert.EndsWith(" ok=0 reason=quest_item", SoulBoneCliRules.DropLine(fields));

            fields.Reason = SoulBoneCliRules.ReasonDropFailed;
            Assert.EndsWith(" ok=0 reason=drop_failed", SoulBoneCliRules.DropLine(fields));
        }

        // ============================================================================================
        // 五、dd_bonepick 值锁（Tier-1 / Tier-2 两形态）
        // ============================================================================================

        [Fact]
        public void PickLineTier1_UsesAnyTokensWhenNoFilterGiven()
        {
            Assert.Equal(
                "dd: bonepick ok=0 reason=not_on_ground slot=any year=any maxDist=6.00",
                SoulBoneCliRules.PickLineTier1(null, 0, 6f, SoulBoneCliRules.ReasonNotOnGround));
        }

        [Fact]
        public void PickLineTier1_KeepsParsedFiltersOnArgumentFailures()
        {
            Assert.Equal(
                "dd: bonepick ok=0 reason=bad_dist slot=head year=15000 maxDist=6.00",
                SoulBoneCliRules.PickLineTier1("head", 15000, 6f, SoulBoneCliRules.ReasonBadDist));
            Assert.Equal(
                "dd: bonepick ok=0 reason=bad_slot slot=any year=15000 maxDist=6.00",
                SoulBoneCliRules.PickLineTier1(null, 15000, 6f, SoulBoneCliRules.ReasonBadSlot));
        }

        [Fact]
        public void PickLine_Tier2SuccessHasNoReasonSuffix()
        {
            var fields = new SoulBoneCliRules.BonePickFields
            {
                Slot = "head",
                Year = 15000,
                Dist = 1.5f,
                MaxDist = 6f,
                Icons = 1,
                CanPickup = true,
                BagSpace = true,
                Ret = true,
                Inbag = true,
                Ok = true,
                ItemName = "魂骨·头骨·15000年",
            };
            Assert.Equal(
                "dd: bonepick slot=head year=15000 dist=1.50 maxDist=6.00 intar=0 icons=1 canPickup=1 bagSpace=1"
                + " teleporting=0 ret=1 inbag=1 pending=0 ok=1 name=魂骨·头骨·15000年",
                SoulBoneCliRules.PickLine(fields));
        }

        [Fact]
        public void PickLine_Tier2PreRefusalKeepsRetInbagPendingZero()
        {
            var fields = new SoulBoneCliRules.BonePickFields
            {
                Slot = "legL",
                Year = 8000,
                Dist = 2.25f,
                MaxDist = 6f,
                Icons = 1,
                CanPickup = true,
                BagSpace = true,
                InTar = true,
                ItemName = "魂骨·左腿骨·8000年",
                Reason = SoulBoneCliRules.ReasonInTar,
            };
            Assert.Equal(
                "dd: bonepick slot=legL year=8000 dist=2.25 maxDist=6.00 intar=1 icons=1 canPickup=1 bagSpace=1"
                + " teleporting=0 ret=0 inbag=0 pending=0 ok=0 name=魂骨·左腿骨·8000年 reason=in_tar",
                SoulBoneCliRules.PickLine(fields));
        }

        [Fact]
        public void PickLine_Tier2PendingRetry()
        {
            var fields = new SoulBoneCliRules.BonePickFields
            {
                Slot = "head",
                Year = 15000,
                Dist = 0.8f,
                MaxDist = 6f,
                Icons = 1,
                CanPickup = false,          // 0.5s 出生延迟 / owner 未就绪 ⇒ 已排队重试
                BagSpace = true,
                Ret = true,
                Inbag = false,
                Pending = true,
                ItemName = "魂骨·头骨·15000年",
                Reason = SoulBoneCliRules.ReasonPendingRetry,
            };
            string line = SoulBoneCliRules.PickLine(fields);
            Assert.Contains(" canPickup=0 ", line);
            Assert.Contains(" pending=1 ok=0 ", line);
            Assert.EndsWith(" name=魂骨·头骨·15000年 reason=pending_retry", line);
        }

        [Fact]
        public void PickLine_Tier2NoRoomAndNoIconAndRefusedAreDistinctTokens()
        {
            var fields = new SoulBoneCliRules.BonePickFields
            {
                Slot = "head",
                Year = 15000,
                Dist = 1f,
                MaxDist = 6f,
                Icons = 2,
                CanPickup = true,
                BagSpace = false,           // 满包（原版弹 $msg_noroom）
                Ret = true,
                ItemName = "n",
                Reason = SoulBoneCliRules.ReasonNoRoomPick,
            };
            Assert.EndsWith(" reason=noroom", SoulBoneCliRules.PickLine(fields));

            fields.CanPickup = false;
            fields.BagSpace = true;
            fields.Icons = 0;
            fields.Reason = SoulBoneCliRules.ReasonNoIcon;
            Assert.Contains(" icons=0 ", SoulBoneCliRules.PickLine(fields));
            Assert.EndsWith(" reason=no_icon", SoulBoneCliRules.PickLine(fields));

            fields.Icons = 1;
            fields.CanPickup = true;
            fields.Teleporting = true;
            fields.Reason = SoulBoneCliRules.ReasonPickupRefused;
            Assert.Contains(" teleporting=1 ", SoulBoneCliRules.PickLine(fields));
            Assert.EndsWith(" reason=pickup_refused", SoulBoneCliRules.PickLine(fields));
        }

        // ============================================================================================
        // 六、dd_bonestore 值锁
        // ============================================================================================

        [Fact]
        public void StoreLine_SuccessHasFixedFieldOrder()
        {
            var fields = new SoulBoneCliRules.BoneStoreFields
            {
                Dir = "in",
                Slot = "legR",
                Year = 15000,
                BoxName = "箱子",
                BoxDist = 2.345f,
                BoxIdx = 0,
                Owner = true,
                ItemName = "魂骨·右腿骨·15000年",
                Stack = 1,
                CustomData = BoneData("legR", 15000, "iron"),
                IconNames = new List<string> { "dd_icon_bone_legR" },
                PrefabName = "DdSoulBone",
                Ok = true,
            };
            Assert.Equal(
                "dd: bonestore dir=in box=箱子 boxDist=2.35 boxIdx=0 owner=1 slot=legR year=15000"
                + " name=魂骨·右腿骨·15000年 x1 {dd_bone=legR dd_bone_affix=iron dd_bone_year=15000}"
                + " icon=dd_icon_bone_legR prefab=DdSoulBone ok=1",
                SoulBoneCliRules.StoreLine(fields));
        }

        [Fact]
        public void StoreLine_SuccessOutDirectionWithEmptyIconList()
        {
            var fields = new SoulBoneCliRules.BoneStoreFields
            {
                Dir = "out",
                Slot = "head",
                Year = 100000,
                BoxName = "宝箱",
                BoxDist = 7.5f,
                BoxIdx = 1,
                Owner = true,
                ItemName = "魂骨·头骨·100000年",
                Stack = 2,
                CustomData = BoneData("head", 100000, "frost"),
                IconNames = new List<string>(),
                PrefabName = null,
                Ok = true,
            };
            string line = SoulBoneCliRules.StoreLine(fields);
            Assert.StartsWith("dd: bonestore dir=out box=宝箱 boxDist=7.50 boxIdx=1 owner=1 slot=head year=100000", line);
            Assert.Contains(" x2 ", line);
            Assert.Contains(" icon=none prefab=none ok=1", line);
        }

        [Fact]
        public void StoreLine_FailureBadDir()
        {
            var fields = new SoulBoneCliRules.BoneStoreFields { Dir = "store", Slot = "head", BoxDist = float.NaN };
            fields.Reason = SoulBoneCliRules.ReasonBadDir;
            Assert.Equal("dd: bonestore dir=store slot=head year=0 ok=0 reason=bad_dir", SoulBoneCliRules.StoreLine(fields));
        }

        [Fact]
        public void StoreLine_FailureArgumentReasons()
        {
            var fields = new SoulBoneCliRules.BoneStoreFields { Dir = "in", Slot = "头部", BoxDist = float.NaN };

            fields.Reason = SoulBoneCliRules.ReasonBadSlot;
            Assert.EndsWith(" ok=0 reason=bad_slot", SoulBoneCliRules.StoreLine(fields));

            fields.Slot = "head";
            fields.Reason = SoulBoneCliRules.ReasonBadYear;
            Assert.EndsWith(" ok=0 reason=bad_year", SoulBoneCliRules.StoreLine(fields));

            fields.Reason = SoulBoneCliRules.ReasonBadIdx;
            Assert.EndsWith(" ok=0 reason=bad_idx", SoulBoneCliRules.StoreLine(fields));
        }

        [Fact]
        public void StoreLine_FailureBoxReasons()
        {
            var fields = new SoulBoneCliRules.BoneStoreFields { Dir = "in", Slot = "head", Year = 15000, BoxDist = float.NaN };

            fields.Reason = SoulBoneCliRules.ReasonNoBox;
            Assert.EndsWith(" ok=0 reason=no_box", SoulBoneCliRules.StoreLine(fields));

            fields.Reason = SoulBoneCliRules.ReasonNotOwner;
            Assert.EndsWith(" ok=0 reason=not_owner", SoulBoneCliRules.StoreLine(fields));
        }

        [Fact]
        public void StoreLine_FailureSelectionReasons()
        {
            var fields = new SoulBoneCliRules.BoneStoreFields { Dir = "in", Slot = "head", Year = 15000, BoxDist = float.NaN };

            fields.Reason = SoulBoneCliRules.ReasonNotInInventory;
            Assert.EndsWith(" ok=0 reason=not_in_inventory", SoulBoneCliRules.StoreLine(fields));

            fields.Reason = SoulBoneCliRules.ReasonNotInBox;
            Assert.EndsWith(" ok=0 reason=not_in_box", SoulBoneCliRules.StoreLine(fields));

            fields.Reason = SoulBoneCliRules.ReasonEquipped;
            Assert.EndsWith(" ok=0 reason=equipped", SoulBoneCliRules.StoreLine(fields));

            fields.Candidates = 2;
            fields.Reason = SoulBoneCliRules.ReasonAmbiguous;
            Assert.EndsWith(" ok=0 reason=ambiguous candidates=2", SoulBoneCliRules.StoreLine(fields));
        }

        [Fact]
        public void StoreLine_FailureTransferReasons()
        {
            var fields = new SoulBoneCliRules.BoneStoreFields { Dir = "in", Slot = "head", Year = 15000, BoxDist = float.NaN };

            fields.Reason = SoulBoneCliRules.ReasonStoreNoRoom;
            Assert.EndsWith(" ok=0 reason=no_room", SoulBoneCliRules.StoreLine(fields));

            fields.Reason = SoulBoneCliRules.ReasonBagFull;
            Assert.EndsWith(" ok=0 reason=bag_full", SoulBoneCliRules.StoreLine(fields));
        }

        [Fact]
        public void ReasonTokens_MatchTheDocumentedEnumExactly()
        {
            // reason= 只允许取这 22 个 token（新增语义必须先加常量 + 这里补断言，防宿主手写字符串漂移）
            Assert.Equal("bad_slot", SoulBoneCliRules.ReasonBadSlot);
            Assert.Equal("bad_year", SoulBoneCliRules.ReasonBadYear);
            Assert.Equal("bad_dist", SoulBoneCliRules.ReasonBadDist);
            Assert.Equal("bad_dir", SoulBoneCliRules.ReasonBadDir);
            Assert.Equal("bad_idx", SoulBoneCliRules.ReasonBadIdx);
            Assert.Equal("not_in_inventory", SoulBoneCliRules.ReasonNotInInventory);
            Assert.Equal("not_in_box", SoulBoneCliRules.ReasonNotInBox);
            Assert.Equal("ambiguous", SoulBoneCliRules.ReasonAmbiguous);
            Assert.Equal("no_drop_prefab", SoulBoneCliRules.ReasonNoDropPrefab);
            Assert.Equal("quest_item", SoulBoneCliRules.ReasonQuestItem);
            Assert.Equal("drop_failed", SoulBoneCliRules.ReasonDropFailed);
            Assert.Equal("not_on_ground", SoulBoneCliRules.ReasonNotOnGround);
            Assert.Equal("in_tar", SoulBoneCliRules.ReasonInTar);
            Assert.Equal("no_icon", SoulBoneCliRules.ReasonNoIcon);
            Assert.Equal("pending_retry", SoulBoneCliRules.ReasonPendingRetry);
            Assert.Equal("noroom", SoulBoneCliRules.ReasonNoRoomPick);
            Assert.Equal("pickup_refused", SoulBoneCliRules.ReasonPickupRefused);
            Assert.Equal("no_box", SoulBoneCliRules.ReasonNoBox);
            Assert.Equal("not_owner", SoulBoneCliRules.ReasonNotOwner);
            Assert.Equal("equipped", SoulBoneCliRules.ReasonEquipped);
            Assert.Equal("no_room", SoulBoneCliRules.ReasonStoreNoRoom);
            Assert.Equal("bag_full", SoulBoneCliRules.ReasonBagFull);
            // pick 侧 noroom 与 store 侧 no_room 是**两个** token（runbook 判据逐字不同，禁合并）
            Assert.NotEqual(SoulBoneCliRules.ReasonNoRoomPick, SoulBoneCliRules.ReasonStoreNoRoom);
        }

        // ============================================================================================
        // 七、接线锁（宿主三方法体：单一消费点 + 禁别名 + 走 Core 行拼装）
        // ============================================================================================

        private static string ConsoleSource()
        {
            return StripComments(ReadSource("src", "ConsoleCommands.cs"));
        }

        private static string Body(string signature)
        {
            return ExtractMethodBody(ConsoleSource(), signature);
        }

        private static string DropBody()
        {
            return Body("private static void DdBoneDrop(Terminal.ConsoleEventArgs args)");
        }

        private static string PickBody()
        {
            return Body("private static void DdBonePick(Terminal.ConsoleEventArgs args)");
        }

        private static string StoreBody()
        {
            return Body("private static void DdBoneStore(Terminal.ConsoleEventArgs args)");
        }

        [Fact]
        public void SourceLock_DropUsesSingleVanillaDropItemCallAndNoAlias()
        {
            string body = DropBody();
            // 唯一消费点：就是 UI 拖出丢地那一行
            Assert.Equal(1, CountOf(body, "p.DropItem("));
            Assert.Contains("p.DropItem(inv, it, it.m_stack)", body);
            // 拿物品列表必走产品单源选择器（不得自写 GetAllItems 过滤）
            Assert.Contains("SoulBone.InventoryBones(", body);
            // 禁平行实现 / 禁别名：手工移除、自造落地物、直接调 ItemDrop.DropItem
            Assert.DoesNotContain("ItemDrop.DropItem(", body);
            Assert.DoesNotContain("RemoveItem", body);
            Assert.DoesNotContain("RemoveOneItem", body);
            Assert.DoesNotContain("AddItem(", body);
            Assert.DoesNotContain("Instantiate", body);
            Assert.DoesNotContain("Destroy(", body);
            // F-1：dist 来自丢后扫描（新私有辅助），不是 DropItem 返回值
            Assert.Contains("NearestGroundBoneDistance(", body);
        }

        [Fact]
        public void SourceLock_DropScanFailureDegradesToDistNoneInsteadOfDropFailed()
        {
            // Spec N-1：6m 扫描跑在 DropItem 成功之后，只是只读补充信息 ⇒ 抛异常只能降级 dist=none，
            // 绝不允许它冒泡到命令体 catch 把既成事实 ok=1 翻成 reason=drop_failed（报假失败）。
            string scan = Body("private static float NearestGroundBoneDistance(Player p, string slot, int year, float radius)");
            Assert.Contains("catch (", scan);
            Assert.Contains("DouluoPlugin.Log", scan);       // Gate b：新 catch 不许静默
            Assert.Contains("return float.NaN;", scan);      // 降级值 = 扫描无果同形（DropLine 出 dist=none）
            Assert.DoesNotContain("Ok = false", scan);       // 扫描段无权改成败
            Assert.DoesNotContain("Reason", scan);           // 也不许自造 reason
            // 顺序锁：ok 置真发生在扫描之前 ⇒ 扫描异常只可能落在 dist 上
            string body = DropBody();
            int okAt = body.IndexOf("fields.Ok = true;", StringComparison.Ordinal);
            int scanAt = body.IndexOf("NearestGroundBoneDistance(", StringComparison.Ordinal);
            Assert.True(okAt >= 0, "dd_bonedrop 丢地成功必须显式置 fields.Ok = true");
            Assert.True(scanAt > okAt, "fields.Ok = true; 必须先于 6m 扫描");
            Assert.Equal(1, CountOf(body, "NearestGroundBoneDistance("));
        }

        [Fact]
        public void SourceLock_PickUsesSingleInteractCallAndBansConsumptionAliases()
        {
            string body = PickBody();
            Assert.Equal(1, CountOf(body, ".Interact("));
            Assert.Contains("best.Interact(p, false, true)", body);
            // 窄口径：只认魂骨（禁 prefab/名字泛匹配）
            Assert.Contains("SoulBone.IsBoneItem(", body);
            Assert.DoesNotContain("m_dropPrefab", body);
            // 禁别名消费点（G27 教训）：直调 Pickup / AddItem / RemoveOne 与正路同形，只数 Interact 挡不住
            Assert.DoesNotContain(".Pickup(", body);
            Assert.DoesNotContain("AddItem(", body);
            Assert.DoesNotContain("RemoveItem", body);
            Assert.DoesNotContain("RemoveOneItem", body);
            Assert.DoesNotContain("RemoveOne(", body);
            Assert.DoesNotContain("Destroy(", body);
            Assert.DoesNotContain("Instantiate", body);
        }

        [Fact]
        public void SourceLock_StoreUsesSingleMoveItemToThisAndNoManualTwoStep()
        {
            string body = StoreBody();
            Assert.Equal(1, CountOf(body, "MoveItemToThis("));
            Assert.Contains("dest.MoveItemToThis(src, it)", body);
            Assert.Contains("IsOwner()", body);
            // 判据必须走 ContainsItem 翻转（2 参重载返回 void，返回值不可信）
            Assert.Contains("dest.ContainsItem(it)", body);
            // 手工两段会绕过魂绑守卫 ⇒ 源码锁钉死
            Assert.DoesNotContain("AddItem(", body);
            Assert.DoesNotContain("RemoveItem", body);
            Assert.DoesNotContain("RemoveOneItem", body);
            Assert.DoesNotContain("Destroy(", body);
            Assert.DoesNotContain("Instantiate", body);
            Assert.DoesNotContain("Interact(", body);
            // 容器选择器复用窄口径（只认魂骨）
            Assert.Contains("SoulBone.IsBoneItem(", body);
        }

        [Fact]
        public void SourceLock_HostsDelegateParsingAndLineBuildingToCore()
        {
            string[] bodies = { DropBody(), PickBody(), StoreBody() };
            Assert.Contains("SoulBoneCliRules.ParseSlot(", bodies[0]);
            Assert.Contains("SoulBoneCliRules.ParseYear(", bodies[0]);
            Assert.Contains("SoulBoneCliRules.SelectBySlotYear(", bodies[0]);
            Assert.Contains("SoulBoneCliRules.DropLine(", bodies[0]);

            Assert.Contains("SoulBoneCliRules.ParseSlot(", bodies[1]);
            Assert.Contains("SoulBoneCliRules.ParseYear(", bodies[1]);
            Assert.Contains("SoulBoneCliRules.PickLineTier1(", bodies[1]);
            Assert.Contains("SoulBoneCliRules.PickLine(", bodies[1]);

            Assert.Contains("SoulBoneCliRules.ParseSlot(", bodies[2]);
            Assert.Contains("SoulBoneCliRules.ParseYear(", bodies[2]);
            Assert.Contains("SoulBoneCliRules.StoreLine(", bodies[2]);

            // 宿主禁自拼整行（否则值锁锁不到线上实际输出）。
            // 口径（Spec N-2）：只认命令前缀，不认字段尾巴——长字面（"dd: bonedrop slot="）漏 "dd: bonedrop ok=1" 这类自拼，
            // 前缀锁已覆盖全部字段组合；日志串是 dd_bonepick 下划线形，不误报；Core 行拼装在宿主方法体之外，不在扫描范围。
            Assert.DoesNotContain("dd: bonedrop", bodies[0]);
            Assert.DoesNotContain("dd: bonepick", bodies[1]);
            Assert.DoesNotContain("dd: bonestore", bodies[2]);
        }

        [Fact]
        public void SourceLock_ThreeCommandsAreRegisteredAsAdminCheat()
        {
            string console = ConsoleSource();
            Assert.Contains("RegisterAdminCheat(\"dd_bonedrop\"", console);
            Assert.Contains("RegisterAdminCheat(\"dd_bonepick\"", console);
            Assert.Contains("RegisterAdminCheat(\"dd_bonestore\"", console);
            Assert.DoesNotContain("RegisterReadOnly(\"dd_bonedrop\"", console);
            Assert.DoesNotContain("RegisterReadOnly(\"dd_bonepick\"", console);
            Assert.DoesNotContain("RegisterReadOnly(\"dd_bonestore\"", console);
        }

        [Fact]
        public void SourceLock_HostsStayInsideProbeNet()
        {
            // 探针网（沿 ProbeWaveATests 先例）：命令体禁配置 / ZDO / RPC / 本地化读写
            foreach (string body in new[] { DropBody(), PickBody(), StoreBody() })
            {
                Assert.DoesNotContain("DouluoPlugin.Cfg", body);
                Assert.DoesNotContain("GetZDO()", body);
                Assert.DoesNotContain("SendRPC", body);
                Assert.DoesNotContain("Localization", body);
            }
        }

        [Fact]
        public void SourceLock_EveryCatchInTheThreeMethodsLogs()
        {
            // Gate b 棘轮：ConsoleCommands 既有 silent 12>11 在案，本波零新增 silent ⇒ 每个 catch 必打日志（M7 验这道锁）
            AssertEveryCatchLogs(DropBody(), "dd_bonedrop");
            AssertEveryCatchLogs(PickBody(), "dd_bonepick");
            AssertEveryCatchLogs(StoreBody(), "dd_bonestore");
        }

        [Fact]
        public void SourceLock_CoreRulesFileHasZeroCatch()
        {
            // 新 Core 文件不在 catch 基线 ⇒ Gate b limit 0/0：纯函数无异常面，一个 catch 都不许有
            string core = StripComments(ReadSource("src", "Core", "SoulBoneCliRules.cs"));
            Assert.Equal(0, CountOf(core, "catch"));
            Assert.Contains("public static string DropLine(", core);
            Assert.Contains("public static string PickLine(", core);
            Assert.Contains("public static string PickLineTier1(", core);
            Assert.Contains("public static string StoreLine(", core);
        }

        [Fact]
        public void SourceLock_NewCodeAddsNoBoneNameLiteral()
        {
            // 「魂骨·」全仓唯一（BoneVisualRebuildTests:241-251）⇒ 新代码取 m_shared.m_name，不自拼名字
            Assert.Equal(0, CountOf(ReadSource("src", "Core", "SoulBoneCliRules.cs"), "\"魂骨·\""));
            string drop = DropBody();
            string pick = PickBody();
            string store = StoreBody();
            Assert.DoesNotContain("\"魂骨·\"", drop);
            Assert.DoesNotContain("\"魂骨·\"", pick);
            Assert.DoesNotContain("\"魂骨·\"", store);
        }

        // ============================================================================================
        // 八、helper
        // ============================================================================================

        private static void AssertEveryCatchLogs(string body, string label)
        {
            int at = 0;
            int n = 0;
            while ((at = body.IndexOf("catch (", at, StringComparison.Ordinal)) >= 0)
            {
                int open = body.IndexOf('{', at);
                Assert.True(open > at, label + " 的 catch 后没有块");
                int end = SourceLockKit.FindMatchingBrace(body, open);
                Assert.True(end > open, label + " 的 catch 块花括号不闭合");
                string block = body.Substring(open, end - open + 1);
                Assert.Contains("DouluoPlugin.Log", block);
                n++;
                at = end;
            }
            Assert.Equal(1, n);   // 每条命令恰 1 个 catch（多一个就得多一处日志并复核基线）
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
