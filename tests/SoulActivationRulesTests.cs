using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ADR-0007 施法激活门禁：4 类明确规则取代「背包里有 dd_soulbound 就放行」的旧口径。
    // B 片（激活门禁留包化）：②战斗器武魂 / W18 盾 / ③护甲武魂 的放行判据统一改为「背包有件」，
    // 四档分类名与拒绝文案键保持原样（Classify 一行未动），手持/穿戴字段不再参与判定。
    public sealed class SoulActivationRulesTests
    {
        private static SoulActivationInput Weapon(string soulId)
        {
            return new SoulActivationInput { SoulId = soulId, SoulCategory = "weapon", IsAwakened = true };
        }

        private static SoulActivationInput Beast(string soulId, string category = "beast")
        {
            return new SoulActivationInput { SoulId = soulId, SoulCategory = category, IsAwakened = true };
        }

        // ---------- 分类 ----------

        [Theory]
        [InlineData("B01", SoulActivationClass.BeastOrBossShift)]
        [InlineData("B28", SoulActivationClass.BeastOrBossShift)]
        [InlineData("S01", SoulActivationClass.BeastOrBossShift)]
        [InlineData("S08", SoulActivationClass.BeastOrBossShift)]
        [InlineData("W01", SoulActivationClass.HeldCombatWeapon)]
        [InlineData("W08", SoulActivationClass.HeldCombatWeapon)]
        [InlineData("W10", SoulActivationClass.HeldCombatWeapon)]
        [InlineData("W15", SoulActivationClass.HeldCombatWeapon)]   // 碎岩镐仍落在战斗器武魂档（B 片后判据 = 背包有件）
        [InlineData("W18", SoulActivationClass.HeldCombatWeapon)]
        [InlineData("W19", SoulActivationClass.HeldCombatWeapon)]
        [InlineData("W21", SoulActivationClass.HeldCombatWeapon)]
        [InlineData("W11", SoulActivationClass.WornSoulArmor)]
        [InlineData("W12", SoulActivationClass.WornSoulArmor)]
        [InlineData("W13", SoulActivationClass.WornSoulArmor)]
        [InlineData("W16", SoulActivationClass.InventoryUtility)]
        [InlineData("W17", SoulActivationClass.InventoryUtility)]
        [InlineData("W22", SoulActivationClass.InventoryUtility)]
        public void Classify_UsesTheFourDocumentedActivationClasses(string soulId, SoulActivationClass expected)
        {
            Assert.Equal(expected, SoulActivationRules.Classify(soulId, null));
        }

        [Theory]
        [InlineData("", "beast", SoulActivationClass.BeastOrBossShift)]
        [InlineData("", "boss", SoulActivationClass.BeastOrBossShift)]
        [InlineData("X99", "beast", SoulActivationClass.BeastOrBossShift)]
        [InlineData("X99", null, SoulActivationClass.HeldCombatWeapon)]
        [InlineData(null, null, SoulActivationClass.HeldCombatWeapon)]
        public void Classify_FallsBackToCategoryThenToHeldWeapon(string soulId, string category, SoulActivationClass expected)
        {
            Assert.Equal(expected, SoulActivationRules.Classify(soulId, category));
        }

        // ---------- ① 兽/Boss：必须处于附体或爪击窗口（本片未动） ----------

        [Theory]
        [InlineData("B01", "beast")]
        [InlineData("S08", "boss")]
        public void BeastAndBoss_RequireActiveShift(string soulId, string category)
        {
            var idle = Beast(soulId, category);
            idle.HasSoulboundInInventory = true;   // 背包里有魂兽道具也不行
            SoulActivationResult denied = SoulActivationRules.Evaluate(idle);
            Assert.False(denied.Allowed);
            Assert.Equal(SoulActivationClass.BeastOrBossShift, denied.Class);
            Assert.Equal("skill_need_beastform", denied.DenyReasonKey);

            var formed = Beast(soulId, category);
            formed.BeastFormActive = true;
            Assert.True(SoulActivationRules.Evaluate(formed).Allowed);

            var clawed = Beast(soulId, category);
            clawed.ClawsActive = true;
            Assert.True(SoulActivationRules.Evaluate(clawed).Allowed);
        }

        // ---------- ② 战斗器武魂：留包即可（手持与否不参与判定） ----------

        [Theory]
        [InlineData("W01")]
        [InlineData("W02")]
        [InlineData("W03")]
        [InlineData("W04")]
        [InlineData("W05")]
        [InlineData("W06")]
        [InlineData("W07")]
        [InlineData("W08")]
        [InlineData("W10")]
        [InlineData("W15")]
        [InlineData("W19")]
        [InlineData("W20")]
        [InlineData("W21")]
        public void CombatWeapons_AllowCastingWhileTheSoulboundWeaponRestsInTheBag(string soulId)
        {
            // 正例：件在背包、手里握着普通原版武器 —— B 片起放行
            var inBag = Weapon(soulId);
            inBag.HasSoulboundInInventory = true;
            inBag.IsHoldingSoulboundWeapon = false;
            SoulActivationResult allowed = SoulActivationRules.Evaluate(inBag);
            Assert.True(allowed.Allowed);
            Assert.Equal(SoulActivationClass.HeldCombatWeapon, allowed.Class);
            Assert.Equal("", allowed.DenyReasonKey);

            // 反例：连背包都不留 ⇒ 拒绝（档位与文案键照旧）
            var missing = Weapon(soulId);
            SoulActivationResult denied = SoulActivationRules.Evaluate(missing);
            Assert.False(denied.Allowed);
            Assert.Equal(SoulActivationClass.HeldCombatWeapon, denied.Class);
            Assert.Equal("skill_need_holdweapon", denied.DenyReasonKey);
        }

        [Fact]
        public void CombatWeapons_AllowHoldingAnOrdinaryWeaponWhileTheSoulboundOneRestsInBag()
        {
            // 手持普通原版武器 + 背包里有武魂武器 —— 旧口径必须拒绝，B 片起必须放行（片名的核心翻牌锁）
            var input = Weapon("W02");
            input.HasSoulboundInInventory = true;
            input.IsHoldingSoulboundWeapon = false;
            input.IsWearingSoulboundArmor = false;
            Assert.True(SoulActivationRules.Evaluate(input).Allowed);
        }

        [Fact]
        public void CombatWeapons_IgnoreTheHeldFlagWhenTheBagIsEmpty()
        {
            // 单判据锁：手持魂绑件却「背包无件」在真实游戏里不可达（手持件必在背包列表内），
            // 规则层只看背包字段 —— 防止有人日后把「手持」悄悄加回成并列判据。
            var input = Weapon("W02");
            input.IsHoldingSoulboundWeapon = true;
            SoulActivationResult denied = SoulActivationRules.Evaluate(input);
            Assert.False(denied.Allowed);
            Assert.Equal(SoulActivationClass.HeldCombatWeapon, denied.Class);
            Assert.Equal("skill_need_holdweapon", denied.DenyReasonKey);
        }

        // ---------- W18 盾：留包即可（原「盾位装备 || 手持」双判据并入背包判） ----------

        [Fact]
        public void ShieldSoul_AcceptsTheSoulboundItemInTheBag()
        {
            var inBag = Weapon("W18");
            inBag.HasSoulboundInInventory = true;
            Assert.True(SoulActivationRules.Evaluate(inBag).Allowed);

            // 盾装在盾位时件同样在背包列表里 ⇒ 判据照样命中（不再单独判 IsEquippedSoulboundShield）
            var equipped = Weapon("W18");
            equipped.IsEquippedSoulboundShield = true;
            equipped.HasSoulboundInInventory = true;
            Assert.True(SoulActivationRules.Evaluate(equipped).Allowed);

            // 连件都没有 ⇒ 拒绝
            var missing = Weapon("W18");
            SoulActivationResult denied = SoulActivationRules.Evaluate(missing);
            Assert.False(denied.Allowed);
            Assert.Equal(SoulActivationClass.HeldCombatWeapon, denied.Class);
            Assert.Equal("skill_need_holdweapon", denied.DenyReasonKey);
        }

        // ---------- ③ 护甲武魂：留包即可（拍板 C） ----------

        [Theory]
        [InlineData("W11")]
        [InlineData("W12")]
        [InlineData("W13")]
        public void ArmorSouls_AcceptTheSoulboundPieceInTheBag(string soulId)
        {
            // 拍板 C：甲不必穿上，留在背包即可施法（禁卸 / 禁顶替的装备纪律在 EquipDiscipline 侧，不在本门禁）
            var inBag = Weapon(soulId);
            inBag.HasSoulboundInInventory = true;
            inBag.IsWearingSoulboundArmor = false;
            SoulActivationResult allowed = SoulActivationRules.Evaluate(inBag);
            Assert.True(allowed.Allowed);
            Assert.Equal(SoulActivationClass.WornSoulArmor, allowed.Class);
            Assert.Equal("", allowed.DenyReasonKey);

            // 穿戴态（件同时在背包里）照旧放行
            var worn = Weapon(soulId);
            worn.IsWearingSoulboundArmor = true;
            worn.HasSoulboundInInventory = true;
            Assert.True(SoulActivationRules.Evaluate(worn).Allowed);

            // 空包 ⇒ 拒绝；档位与拒绝键沿用（skill_need_weararmor 未改，改键会牵连 UI 与探针）
            var missing = Weapon(soulId);
            missing.IsHoldingSoulboundWeapon = true;   // 手持别的武器也救不了
            SoulActivationResult denied = SoulActivationRules.Evaluate(missing);
            Assert.False(denied.Allowed);
            Assert.Equal(SoulActivationClass.WornSoulArmor, denied.Class);
            Assert.Equal("skill_need_weararmor", denied.DenyReasonKey);
        }

        // ---------- ④ 器具/食物：留包即可，且允许切常规武器（本片未动） ----------

        [Theory]
        [InlineData("W16")]
        [InlineData("W17")]
        [InlineData("W22")]
        public void InventoryUtilitySouls_CastFromTheBagEvenWhileHoldingAnOrdinaryWeapon(string soulId)
        {
            var stashed = Weapon(soulId);
            stashed.HasSoulboundInInventory = true;
            stashed.IsHoldingSoulboundWeapon = false;   // 切普通武器
            Assert.True(SoulActivationRules.Evaluate(stashed).Allowed);

            var missing = Weapon(soulId);
            missing.IsHoldingSoulboundWeapon = true;    // 手里拿着别的东西也不算数
            SoulActivationResult denied = SoulActivationRules.Evaluate(missing);
            Assert.False(denied.Allowed);
            Assert.Equal(SoulActivationClass.InventoryUtility, denied.Class);
            Assert.Equal("skill_need_soul", denied.DenyReasonKey);
        }

        // ---------- 未觉醒 / 脏输入 ----------

        [Theory]
        [InlineData("W01")]
        [InlineData("W11")]
        [InlineData("W17")]
        [InlineData("B01")]
        public void NotAwakened_IsAlwaysDeniedButStillReportsItsClass(string soulId)
        {
            var input = Weapon(soulId);
            input.IsAwakened = false;
            input.IsHoldingSoulboundWeapon = true;
            input.IsWearingSoulboundArmor = true;
            input.HasSoulboundInInventory = true;
            input.BeastFormActive = true;
            input.ClawsActive = true;

            SoulActivationResult denied = SoulActivationRules.Evaluate(input);
            Assert.False(denied.Allowed);
            Assert.Equal("skill_need_soul", denied.DenyReasonKey);
            Assert.Equal(SoulActivationRules.Classify(soulId, "weapon"), denied.Class);
        }

        [Fact]
        public void NullInput_IsDeniedWithoutThrowing()
        {
            SoulActivationResult denied = SoulActivationRules.Evaluate(null);
            Assert.False(denied.Allowed);
            Assert.Equal("skill_need_soul", denied.DenyReasonKey);
        }

        [Fact]
        public void AllowedResult_CarriesAnEmptyDenyReason()
        {
            var input = Weapon("W01");
            input.HasSoulboundInInventory = true;
            SoulActivationResult ok = SoulActivationRules.Evaluate(input);
            Assert.True(ok.Allowed);
            Assert.Equal("", ok.DenyReasonKey);
        }

        [Fact]
        public void IsAllowed_IsAShortcutForTheResultFlag()
        {
            var input = Weapon("W01");
            Assert.False(SoulActivationRules.IsAllowed(input));
            input.HasSoulboundInInventory = true;
            Assert.True(SoulActivationRules.IsAllowed(input));
        }
    }
}
