using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ================================================================================================
    // M4 工单 04 切片 C：原生属性页（挂 _viewAttributes，对照 charsheet-target.png 风格）。
    // 结构（由上至下）：
    //   1) 顶行：左侧「Lv.N · 称号」+ 武魂副标，右侧 3 簇核心摘要（魂环 / 魂骨 / 契合度）；
    //   2) 水平金线分隔（NativeDivider）；
    //   3) 5 张核心主卡一行均分（生命值 / 魂力值 / 体力值 / 攻速加成 / 冷却缩减）；
    //   4) 3 张次级防御/战斗卡一行均分（总护甲 / 全抗性+最高单系上限 / 伤害加成+格挡）；
    //   5) 区块标题「抗性（当前总值 / 上限）」+ 4×2 八系抗性卡阵（CharSheetLayoutRules.ResistCardWidth 算宽）+ 上限说明行
    //      （2026-12-30：八系卡数值显示未封顶合计（含全抗同层相加），卡阵下方一行「※ 抗性上限 X%：超过的部分不生效。」）
    //   6) 「伤害 | 防御 | 其他」3 等分原生子页签（NativeTab）；
    //   7) 滚动明细区（深暗底 #15181A + 顶金线 + 7px 金色滑块 FrameHi，动态行复用，零销毁重建泄漏）。
    // 硬约束：全部数值经 CharStatsViewModel 聚合（与战斗管道/工单 07 同源）；零新增空/静默 catch；
    //   TMP 零警告（enableAutoSizing=false + textWrappingMode）；F11 抗性全名与 0.0% / 60% 完整保留。
    // ================================================================================================
    public sealed class CraftingTabStatsView
    {
        private RectTransform _root;
        private TMP_Text _levelTitleLabel;
        private TMP_Text _subTitleLabel;
        private readonly TMP_Text[] _clusterValues = new TMP_Text[3];
        private readonly TMP_Text[] _clusterLabels = new TMP_Text[3];
        private readonly NativeStatCard[] _primaryCards = new NativeStatCard[5];
        private readonly NativeStatCard[] _secondaryCards = new NativeStatCard[3];
        private TMP_Text _resistTitleLabel;
        private TMP_Text _resistCapNoteLabel;
        private readonly NativeResistCard[] _resistCards = new NativeResistCard[8];

        private readonly Button[] _detailTabBtns = new Button[3];
        private readonly TMP_Text[] _detailTabLabels = new TMP_Text[3];
        private CharDetailTab _activeDetailTab = CharDetailTab.Damage;

        private ScrollRect _detailScroll;
        private RectTransform _detailContent;
        private readonly List<NativeDetailRow> _detailRows = new List<NativeDetailRow>();
        private float _rowHeight = 24f;
        private int _rowFontSize = 11;
        private int _rowNoteFontSize = 9;
        private CharStatsViewModel _lastVm;

        /// <summary>在 _viewAttributes 容器下构建原生属性页骨架。</summary>
        public void Build(RectTransform view, float panelWidth)
        {
            if (view == null) return;
            _root = view;
            _detailRows.Clear();

            float w = Mathf.Max(220f, view.rect.width);
            float h = Mathf.Max(360f, view.rect.height);
            float s = CharSheetLayoutRules.ScaleFromWidth(panelWidth);

            const float padX = 12f;
            float innerW = Mathf.Max(180f, w - padX * 2f);

            // 1) 顶行：左侧等级称号 + 副标，右侧 3 簇核心摘要
            int titleFont = Mathf.RoundToInt(Mathf.Clamp(14f * s, 11f, 16f));
            int subFont = Mathf.RoundToInt(Mathf.Clamp(10f * s, 8f, 11f));
            float leftHeaderW = CharSheetLayoutRules.HeaderLeftWidth(innerW);
            _levelTitleLabel = CreateSingleLineText(view, "LevelTitle", new Vector2(padX, 5f),
                new Vector2(leftHeaderW, 20f), titleFont, DdUiKit.NativePaletteLegacy.Num, TextAnchor.MiddleLeft, TextOverflowModes.Overflow);
            _subTitleLabel = CreateSingleLineText(view, "SubTitle", new Vector2(padX, 25f),
                new Vector2(leftHeaderW, 14f), subFont, DdUiKit.NativePaletteLegacy.Accent, TextAnchor.MiddleLeft, TextOverflowModes.Overflow);

            float clusterAreaX = padX + leftHeaderW + 8f;
            float clusterAreaW = Mathf.Max(90f, innerW - leftHeaderW - 8f);
            const float clusterGap = 6f;
            float clusterW = CharSheetLayoutRules.StatCardWidth(clusterAreaW, clusterGap, 3);
            int clusterValFont = Mathf.RoundToInt(Mathf.Clamp(13f * s, 11f, 15f));
            int clusterLblFont = Mathf.RoundToInt(Mathf.Clamp(10f * s, 8f, 11f));
            for (int i = 0; i < 3; i++)
            {
                float cx = clusterAreaX + i * (clusterW + clusterGap);
                _clusterValues[i] = CreateSingleLineText(view, "ClusterVal" + i, new Vector2(cx, 4f),
                    new Vector2(clusterW, 19f), clusterValFont, DdUiKit.NativePaletteLegacy.Num, TextAnchor.MiddleCenter, TextOverflowModes.Overflow);
                _clusterLabels[i] = CreateSingleLineText(view, "ClusterLbl" + i, new Vector2(cx, 23f),
                    new Vector2(clusterW, 15f), clusterLblFont, DdUiKit.NativePaletteLegacy.Accent, TextAnchor.MiddleCenter, TextOverflowModes.Overflow);
            }

            // 2) 水平金线分隔
            DdUiKit.NativeDivider(view, "StatsDividerTop", new Vector2(padX, 43f), innerW, DdUiKit.UiSkinPalette.Legacy);

            // 3) 5 张主数值卡一行均分
            const float gap5 = 6f;
            float card5W = CharSheetLayoutRules.StatCardWidth(innerW, gap5, 5);
            const float card5Y = 49f;
            const float card5H = 44f;
            int pValFont = Mathf.RoundToInt(Mathf.Clamp(12f * s, 10f, 14f));
            int pTitFont = Mathf.RoundToInt(Mathf.Clamp(10f * s, 8f, 11f));
            for (int i = 0; i < 5; i++)
            {
                float x = padX + i * (card5W + gap5);
                _primaryCards[i] = NativeStatCard.CreatePrimary(view, "PrimaryCard" + i,
                    new Vector2(x, card5Y), new Vector2(card5W, card5H), pValFont, pTitFont);
            }

            // 4) 3 张次级防御/战斗卡一行均分
            //    2026-12-30：高 64→60（腾 4px 给卡阵下方新增的抗性上限说明行；次级卡内部三层仍完整不叠）
            const float gap3 = 8f;
            float card3W = CharSheetLayoutRules.StatCardWidth(innerW, gap3, 3);
            const float card3Y = 99f;
            const float card3H = 60f;
            int sValFont = Mathf.RoundToInt(Mathf.Clamp(16f * s, 13f, 18f));
            int sTitFont = Mathf.RoundToInt(Mathf.Clamp(11f * s, 9f, 12f));
            int sNoteFont = Mathf.RoundToInt(Mathf.Clamp(9f * s, 8f, 10f));
            for (int i = 0; i < 3; i++)
            {
                float x = padX + i * (card3W + gap3);
                _secondaryCards[i] = NativeStatCard.CreateSecondary(view, "SecondaryCard" + i,
                    new Vector2(x, card3Y), new Vector2(card3W, card3H), sValFont, sTitFont, sNoteFont);
            }

            // 5) 抗性区块标题 + 4×2 八系抗性卡阵 + 上限说明行
            //    垂直摆位全走 CharSheetLayoutRules 单源（防说明行与卡阵/子页签挤叠，见 ResistNoteBottomY ≤ ResistDetailTabY）
            int secFont = Mathf.RoundToInt(Mathf.Clamp(12f * s, 10f, 13f));
            _resistTitleLabel = CreateSingleLineText(view, "ResistSectionTitle", new Vector2(padX, CharSheetLayoutRules.ResistTitleY),
                new Vector2(innerW, 18f), secFont, DdUiKit.NativePaletteLegacy.Accent, TextAnchor.MiddleLeft, TextOverflowModes.Overflow);
            if (_resistTitleLabel != null) _resistTitleLabel.text = L.T("char_sec_resist");

            const float gapR = 6f;
            float resW = CharSheetLayoutRules.ResistCardWidth(innerW, gapR, 4);
            float resY0 = CharSheetLayoutRules.ResistCardsTopY;
            float resH = CharSheetLayoutRules.ResistCardHeight;
            float resRowGap = CharSheetLayoutRules.ResistRowGap;
            int rTagFont = Mathf.RoundToInt(Mathf.Clamp(10f * s, 8f, 11f));
            int rValFont = Mathf.RoundToInt(Mathf.Clamp(13f * s, 11f, 15f));
            int rBotFont = Mathf.RoundToInt(Mathf.Clamp(9.5f * s, 8f, 11f));
            for (int i = 0; i < 8; i++)
            {
                int col = i % 4;
                int row = i / 4;
                float rx = padX + col * (resW + gapR);
                float ry = resY0 + row * (resH + resRowGap);
                _resistCards[i] = NativeResistCard.Create(view, "ResistCard" + i,
                    new Vector2(rx, ry), new Vector2(resW, resH), rTagFont, rValFont, rBotFont);
            }

            // 5.1) 卡阵下方上限说明行（「※ 抗性上限 X%：超过的部分不生效。」；X 随武魂 60 / 70 动态）
            //      样式照样图 .scratch/mp-bone-passive-ui/mockup-resist-2-overcap.png 的脚注小字（暖灰 DimText、左对齐；盒高 18 保 TMP 渲染）
            int noteFont = Mathf.RoundToInt(Mathf.Clamp(9f * s, 8f, 10f));
            _resistCapNoteLabel = CreateSingleLineText(view, "ResistCapNote",
                new Vector2(padX, CharSheetLayoutRules.ResistNoteTopY),
                new Vector2(innerW, CharSheetLayoutRules.ResistNoteHeight), noteFont,
                DdUiKit.NativePaletteLegacy.DimText, TextAnchor.MiddleLeft, TextOverflowModes.Ellipsis);
            if (_resistCapNoteLabel != null) _resistCapNoteLabel.text = "";

            // 6) 「伤害 | 防御 | 其他」3 等分原生子页签（注意 NativeTab 的 pos.y 采用向下正值）
            const float gapTab = 6f;
            float tabW = CharSheetLayoutRules.StatCardWidth(innerW, gapTab, 3);
            float tabY = CharSheetLayoutRules.ResistDetailTabY;
            const float tabH = 28f;
            int tabFont = Mathf.RoundToInt(Mathf.Clamp(12f * s, 10f, 13f));
            for (int i = 0; i < 3; i++)
            {
                CharDetailTab tab = (CharDetailTab)i;
                float tx = padX + i * (tabW + gapTab);
                TMP_Text lbl;
                var btn = DdUiKit.NativeTab(view, "DetailTab" + i, DetailTabLabel(tab),
                    new Vector2(tx, tabY), new Vector2(tabW, tabH), tabFont, out lbl,
                    DdUiKit.NativePaletteLegacy.TabGlassIdle, DdUiKit.NativePaletteLegacy.TabGlassActive,
                    DdUiKit.UiSkinPalette.Legacy);
                btn.navigation = new Navigation { mode = Navigation.Mode.None };
                btn.onClick.AddListener(delegate { OnDetailTabClicked(tab); });
                _detailTabBtns[i] = btn;
                _detailTabLabels[i] = lbl;
            }
            UpdateDetailTabVisuals();

            // 7) 滚动明细区（深暗底 #15181A + 顶金线 + 7px 金色滑块 FrameHi）
            float detailY = CharSheetLayoutRules.DetailTopY;
            float detailH = CharSheetLayoutRules.DetailAreaHeight(h);
            _rowHeight = Mathf.Clamp(23f * s, 20f, 26f);
            _rowFontSize = Mathf.RoundToInt(Mathf.Clamp(11f * s, 9f, 12f));
            _rowNoteFontSize = Mathf.RoundToInt(Mathf.Clamp(9f * s, 8f, 10f));
            BuildDetailScrollArea(view, new Vector2(padX, detailY), new Vector2(innerW, detailH));
        }

        private void BuildDetailScrollArea(Transform parent, Vector2 pos, Vector2 size)
        {
            RectTransform content;
            _detailScroll = DdUiKit.NativeScrollBox(parent, "DetailScrollBox", pos, size, 2f, 4f, 6f, out content,
                DdUiKit.NativePaletteLegacy.ScrollGlassFill, false, DdUiKit.UiSkinPalette.Legacy);
            _detailContent = content;
        }

        /// <summary>采集当前本地玩家全量真实数据并刷新整页视图。</summary>
        public void Refresh()
        {
            if (_root == null) return;
            try
            {
                var p = Player.m_localPlayer;
                if (p == null) return;
                var soul = SoulState.Ensure(p);
                var input = CollectInput(p, soul);
                _lastVm = CharStatsViewModel.Build(input);
                ApplyViewModel(_lastVm);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] stats view refresh failed: " + e.Message);
            }
        }

        private void OnDetailTabClicked(CharDetailTab tab)
        {
            if (_activeDetailTab == tab) return;
            _activeDetailTab = tab;
            UpdateDetailTabVisuals();
            if (_lastVm != null)
            {
                ApplyDetails(_lastVm.DetailsFor(_activeDetailTab));
            }
            else
            {
                Refresh();
            }
            if (_detailScroll != null) _detailScroll.verticalNormalizedPosition = 1f;
        }

        private void UpdateDetailTabVisuals()
        {
            for (int i = 0; i < 3; i++)
            {
                CharDetailTab tab = (CharDetailTab)i;
                bool active = _activeDetailTab == tab;
                if (_detailTabBtns[i] != null) _detailTabBtns[i].interactable = !active;
                if (_detailTabLabels[i] != null)
                {
                    _detailTabLabels[i].text = DetailTabLabel(tab);
                    _detailTabLabels[i].color = DdUiKit.K(active
                        ? DdUiKit.NativePaletteLegacy.TabActiveText
                        : DdUiKit.NativePaletteLegacy.TabIdleText);
                }
            }
        }

        private void ApplyViewModel(CharStatsViewModel vm)
        {
            if (vm == null) return;
            if (_levelTitleLabel != null) _levelTitleLabel.text = vm.LevelTitleLine;
            if (_subTitleLabel != null) _subTitleLabel.text = vm.SubTitleLine;

            for (int i = 0; i < 3 && i < vm.HeaderClusters.Length; i++)
            {
                if (_clusterValues[i] != null) _clusterValues[i].text = vm.HeaderClusters[i].ValueText;
                if (_clusterLabels[i] != null) _clusterLabels[i].text = vm.HeaderClusters[i].Label;
            }

            for (int i = 0; i < 5 && i < vm.PrimaryCards.Length; i++)
            {
                if (_primaryCards[i] != null)
                    _primaryCards[i].SetData(vm.PrimaryCards[i].ValueText, vm.PrimaryCards[i].Label);
            }

            for (int i = 0; i < 3 && i < vm.SecondaryCards.Length; i++)
            {
                if (_secondaryCards[i] != null)
                    _secondaryCards[i].SetData(vm.SecondaryCards[i].ValueText, vm.SecondaryCards[i].Label, vm.SecondaryCards[i].NoteText);
            }

            if (_resistTitleLabel != null) _resistTitleLabel.text = vm.ResistSectionTitle;
            if (_resistCapNoteLabel != null) _resistCapNoteLabel.text = vm.ResistCapNote ?? "";
            for (int i = 0; i < 8 && i < vm.ResistCards.Length; i++)
            {
                var r = vm.ResistCards[i];
                if (_resistCards[i] != null) _resistCards[i].SetData(r.ShortTag, r.CurrentText, r.Name, r.CapText);
            }

            UpdateDetailTabVisuals();
            ApplyDetails(vm.DetailsFor(_activeDetailTab));
        }

        private void ApplyDetails(IReadOnlyList<CharStatDetailItem> rows)
        {
            if (_detailContent == null || rows == null) return;
            while (_detailRows.Count < rows.Count)
            {
                _detailRows.Add(NativeDetailRow.Create(_detailContent, "DetailRow" + _detailRows.Count,
                    _rowHeight, _rowFontSize, _rowNoteFontSize));
            }
            for (int i = 0; i < _detailRows.Count; i++)
            {
                var row = _detailRows[i];
                if (row == null) continue;
                if (i < rows.Count)
                {
                    row.SetVisible(true);
                    var d = rows[i];
                    row.SetData(d.Label, d.Value, d.Note, (i % 2) == 1);
                }
                else
                {
                    row.SetVisible(false);
                }
            }
        }

        private static CharStatsInput CollectInput(Player p, SoulState soul)
        {
            var caps = DdBuffs.CurrentCaps(p, soul);
            var profile = CombatDefenseProfiles.BuildLocalPlayerDefenseProfile(p, soul);
            // 属性页八系抗性卡显示「未封顶合计」（2026-12-30 尘拍板：全抗并入八系、同层相加、统一上限）：
            // 账本各通道改读**未封顶**（DdBuffs.Get 会按抗性帽钳到 60/70）——先相加，再由页面与上限对照展示。
            // 战斗侧消费仍是 CombatPipeline 的封顶口径（同源不同「是否封顶」）。
            float physStatus = DdBuffs.GetUncapped(soul, StatusStat.PhysResPct);
            float elemStatus = DdBuffs.GetUncapped(soul, StatusStat.ElemResPct);
            // 全抗（魂骨 + 账本被动/状态），同层加到八系每一系
            float resAllRaw = profile.PassiveOrBoneResAllPct + DdBuffs.GetUncapped(soul, StatusStat.ResAllPct);
            // 被动单源化（记债①）：旧 (v2 ? 0f : soul.Passive*) 门控恒为 0，已随镜像字段删除；
            // 被动加成统一由下方 DdBuffs.Get / GetUncapped 全来源合成读账本。

            var seMan = p.GetSEMan();
            float hpRegenMult = 1f;
            if (seMan != null) seMan.ModifyHealthRegen(ref hpRegenMult);
            float stamRegenMult = 1f;
            if (seMan != null) seMan.ModifyStaminaRegen(ref stamRegenMult);

            var inv = p.GetInventory();
            float totalWeight = inv != null ? inv.GetTotalWeight() : 0f;

            float statusDmg = DdBuffs.Get(soul, StatusStat.DamagePct);
            float totalDmg = soul.DamageBonusPct + DdBuffs.Get(soul, StatusStat.DamagePct);

            float soulWeaponDmg, equippedWeaponDmg;
            ReadWeaponDamages(p, out soulWeaponDmg, out equippedWeaponDmg);

            return new CharStatsInput
            {
                Level = soul.Level,
                LevelCap = soul.LevelCap,
                Title = SoulState.Title(soul.Level),
                SoulName = soul.IsAwakened ? soul.SoulName : L.T("hud_notAwakened"),
                IsAwakened = soul.IsAwakened,
                RingsAbsorbed = soul.RingsAbsorbed,
                BonesEquipped = SoulBone.Parse(soul.Bones).Count,
                MasteryPct = soul.Mastery,
                Exp = soul.Exp,
                ExpNeed = SoulState.Need(soul.Level),
                AbsorbCapWithBonus = soul.AbsorbCapWithBonus,
                PhysiqueBonusPct = soul.PhysiqueBonus * 100f,
                TrueBodyHintText = CharSheetRules.HintText(
                    soul.Level,
                    Time.time < soul.TrueBodyUntil,
                    Time.time < soul.TrueBodyReady,
                    soul.TrueBodyUntil - Time.time,
                    soul.TrueBodyReady - Time.time),

                Hp = p.GetHealth(),
                HpMax = p.GetMaxHealth(),
                Spirit = soul.Spirit,
                SpiritMax = soul.SpiritMax,
                RingOverflowSpiritFlat = soul.RingOverflowSpiritFlat,
                SpiritRegenPerSecond = soul.SpiritRegenPerSecond,
                Stamina = p.GetStamina(),
                StaminaMax = p.GetMaxStamina(),
                StaminaMaxFlatBonus = DdBuffs.Get(soul, StatusStat.StaminaMax),
                ShieldHp = DdBuffs.Get(soul, StatusStat.ShieldHP),
                ShieldMaxCap = caps.ShieldMaxCap,

                HpRegenPct = DdBuffs.Get(soul, StatusStat.HpRegenPct),
                HpRegenFlat = DdBuffs.Get(soul, StatusStat.HpRegen),
                HpRegenMult = hpRegenMult,
                SpiritRegenPct = DdBuffs.Get(soul, StatusStat.SpiritRegenPct),
                SpiritRegenFlat = DdBuffs.Get(soul, StatusStat.SpiritRegen),
                StaminaRegenPct = DdBuffs.Get(soul, StatusStat.StaminaRegen),
                StaminaRegenMult = stamRegenMult,
                StaminaCostPct = DdBuffs.Get(soul, StatusStat.StaminaCostPct),

                TotalDamagePct = totalDmg,
                AffixDmgPct = soul.AffixDmgPct,
                BoneDmgPct = soul.BoneDmgPct,
                StatusDmgPct = statusDmg,
                NextAttackPct = DdBuffs.Get(soul, StatusStat.NextAttackPct),
                SoulWeaponDamage = soulWeaponDmg,
                EquippedWeaponDamage = equippedWeaponDmg,
                AtkSpeedPct = DdBuffs.Get(soul, StatusStat.AttackSpeedPct),
                AtkSpeedCapPct = caps.AttackSpeedCapPct,
                CritChancePct = DdBuffs.Get(soul, StatusStat.CritChancePct),
                CritChanceCapPct = caps.CritChanceCapPct,
                CritDamagePct = DdBuffs.Get(soul, StatusStat.CritDamagePct),
                CdrPct = DdBuffs.Get(soul, StatusStat.CooldownPct),
                LifestealPct = soul.BoneLifesteal * 100f + DdBuffs.Get(soul, StatusStat.LifestealPct),
                StaggerPct = DdBuffs.Get(soul, StatusStat.StaggerPct),
                KnockbackPct = DdBuffs.Get(soul, StatusStat.KnockbackPct),
                BoneFireFlat = soul.BoneFireFlat,
                BoneFrostFlat = soul.BoneFrostFlat,
                BoneLightningFlat = soul.BoneLightningFlat,
                BonePoisonFlat = soul.BonePoisonFlat,

                BodyArmor = p.GetBodyArmor(),
                ArmorFlat = DdBuffs.Get(soul, StatusStat.ArmorFlat),
                ArmorPct = DdBuffs.Get(soul, StatusStat.ArmorPct),
                BlockValueFlat = DdBuffs.Get(soul, StatusStat.BlockValueFlat),
                BlockReducePct = DdBuffs.Get(soul, StatusStat.BlockReducePct),
                FallDmgReducePct = DdBuffs.Get(soul, StatusStat.FallDmgReducePct),
                AffixHpPct = soul.AffixHpPct,
                BoneHpPct = soul.BoneHpPct,
                StatusMaxHpPct = DdBuffs.Get(soul, StatusStat.MaxHpPct),
                StatusMaxHpFlat = DdBuffs.Get(soul, StatusStat.MaxHpFlat),
                ResAllPct = profile.PassiveOrBoneResAllPct + DdBuffs.Get(soul, StatusStat.ResAllPct),
                PhysStatusResPct = physStatus,
                ElemStatusResPct = elemStatus,
                // 八系每系 = 单系通道（魂环词缀）+ 物理/元素通道 + 单系状态 + 全抗，均为未封顶相加（同层）
                Resists = new ResistTotals
                {
                    Blunt = profile.ResBluntPct + physStatus + resAllRaw,
                    Slash = profile.ResSlashPct + physStatus + resAllRaw,
                    Pierce = profile.ResPiercePct + physStatus + resAllRaw,
                    Chop = profile.ResChopPct + physStatus + resAllRaw,
                    Fire = profile.ResFirePct + elemStatus + DdBuffs.GetUncapped(soul, StatusStat.FireResPct) + resAllRaw,
                    Frost = profile.ResFrostPct + elemStatus + DdBuffs.GetUncapped(soul, StatusStat.FrostResPct) + resAllRaw,
                    Lightning = profile.ResLightningPct + elemStatus + DdBuffs.GetUncapped(soul, StatusStat.LightningResPct) + resAllRaw,
                    Poison = profile.ResPoisonPct + elemStatus + DdBuffs.GetUncapped(soul, StatusStat.PoisonResPct) + resAllRaw,
                },
                ResistCapPct = profile.ResistCapPct,

                BoneMovePct = soul.BoneMovePct,
                StatusMovePct = DdBuffs.Get(soul, StatusStat.MoveSpeedPct),
                MoveSpeedPct = soul.BoneMovePct + DdBuffs.Get(soul, StatusStat.MoveSpeedPct),
                SwimSpeedPct = DdBuffs.Get(soul, StatusStat.SwimSpeedPct),
                CarryWeight = totalWeight,
                MaxCarryWeight = p.GetMaxCarryWeight(),
                CarryWeightBonus = DdBuffs.Get(soul, StatusStat.CarryWeight),
                AffinityGainPct = DdBuffs.Get(soul, StatusStat.AffinityGainPct),
            };
        }

        // 背包采样缓冲（复用，避免每次刷新面板都新分配一个 List）
        private static readonly List<PanelWeaponSample> s_panelWeaponSamples = new List<PanelWeaponSample>(64);

        // G 片（cast-gate 规格 §5-3）：武魂武器面板伤害改**按背包读**。
        //
        // 旧口径的错：只看 `GetCurrentWeapon()` 是不是魂绑件 ⇒ 留包即可之后，玩家换手普通铁剑（合法且常态）
        // 面板立刻显示「武魂武器面板伤害 0 / 未手持武魂武器」，而武魂加成照旧全额生效（生效条件已是「背包有件」），
        // 玩家会以为武魂掉了。
        //
        // 新口径：① 手持总面板（含普通武器/兽爪）口径不变，仍读 `GetCurrentWeapon`；
        //         ② 武魂武器面板伤害 = 背包里「dd_soulbound + 手持类型」那件的总伤害 —— 选源单源在
        //            Core `WeaponPanelDamageRules.SelectSoulWeaponDamage`（护甲/盾不进、多件取最高、无件 ⇒ 0）；
        //         ③ 兜底顺序：背包扫不到（异常 / 旧档件不在包里）⇒ 手上恰好是魂绑件就用它的读数，再不行才是 0。
        private static void ReadWeaponDamages(Player p, out float soulWeaponDmg, out float equippedWeaponDmg)
        {
            soulWeaponDmg = 0f;
            equippedWeaponDmg = 0f;
            if (p == null) return;

            // ① 手持武器总面板（普通武器 / 兽爪 / 魂绑件都算）：旧口径逐字保留
            var w = p.GetCurrentWeapon();
            if (w != null && w.m_shared != null)
            {
                equippedWeaponDmg = w.m_shared.m_damages.GetTotalDamage();
            }

            // ② 武魂武器面板伤害：背包优先（魂绑 + 手持类型，判定两要素各走既有单源）
            try
            {
                var inv = p.GetInventory();
                var items = inv != null ? inv.GetAllItems() : null;
                if (items != null)
                {
                    s_panelWeaponSamples.Clear();
                    for (int i = 0; i < items.Count; i++)
                    {
                        var it = items[i];
                        if (it == null || it.m_shared == null) continue;
                        s_panelWeaponSamples.Add(new PanelWeaponSample
                        {
                            TotalDamage = it.m_shared.m_damages.GetTotalDamage(),
                            Soulbound = SkillSystem.IsSoulboundItem(it),
                            HandType = EquipDisciplineRules.IsHeldWeaponType((int)it.m_shared.m_itemType),
                        });
                    }
                    soulWeaponDmg = WeaponPanelDamageRules.SelectSoulWeaponDamage(s_panelWeaponSamples);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] read inventory weapon damage failed: " + e.Message);
            }

            // ③ 兜底：背包里找不到却正拿在手上（理论不该发生，防旧档/异常态显示成 0）
            if (soulWeaponDmg <= 0f && w != null && w.m_shared != null && SkillSystem.IsSoulboundItem(w))
            {
                soulWeaponDmg = equippedWeaponDmg;
            }
        }

        private static TMP_Text CreateSingleLineText(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            int fontSize,
            Color color,
            TextAnchor align,
            TextOverflowModes overflow)
        {
            var tmp = DdUiKit.NativeText(parent, name, pos, size, fontSize, color, align, false);
            if (tmp != null)
            {
                tmp.enableAutoSizing = false;
                tmp.textWrappingMode = TextWrappingModes.NoWrap;
                tmp.overflowMode = overflow;
            }
            return tmp;
        }

        // ---------- dd_uiprobe 元素级只读访问器（B3；D 区 stats.detailtab{i} 三页签） ----------
        // 契约同 CraftingTabHost：返回当前字段原始引用（伪 null 原样返回，分类归 B6a），禁缓存、禁写任何状态。
        // 族 0 基 0..2（与 CharDetailTab 三值对齐）；选中态只由宿主既有逻辑写入，探针只读。

        /// <summary>dd_uiprobe 元素级访问器：stats.detailtab{i}（0 基，i ∈ [0, 3)）；未知 key/越界 ⇒ null。</summary>
        public Button ProbeElement(string key)
        {
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (!indexed || family != "stats.detailtab") return null;
            if (ReferenceEquals(_detailTabBtns, null) || index < 0 || index >= _detailTabBtns.Length) return null;
            return _detailTabBtns[index];
        }

        /// <summary>dd_uiprobe 元素级访问器：属性页无「无 Button 元素」⇒ 恒 null（该键集不存在）。</summary>
        public RectTransform ProbeElementRect(string key)
        {
            return null;
        }

        // ---------- dd_uiprobe 桥 B2（波 2）：详情子页签真源（只读，零缓存、零写） ----------

        /// <summary>dd_uiprobe 真源：属性页当前详情子页签（CharDetailTab 0..2，与 stats.detailtab{i} 0 基完全对齐）。
        /// 只读 _activeDetailTab（宿主既有逻辑唯一写入）；禁缓存、禁写。</summary>
        public int ProbeActiveDetailTab { get { return (int)_activeDetailTab; } }

        private static string DetailTabLabel(CharDetailTab tab)
        {
            switch (tab)
            {
                case CharDetailTab.Defense: return L.UseEnglish ? "Defense" : "防御";
                case CharDetailTab.Other: return L.UseEnglish ? "Other" : "其他";
                default: return L.UseEnglish ? "Damage" : "伤害";
            }
        }
    }
}
