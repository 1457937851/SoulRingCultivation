using System;

namespace DouluoDalu
{
    // 武魂洗练纯规则：固定消耗木材×10 + 石头×10。
    // 洗练 v2（2026-12-17 尘拍板）：清技能（含 slot7 真身槽）+清魂环+随机换武魂+契合减半+洗练次数+1+等级钳 10；
    // 「已吸环不可洗练」门禁已解除（被吸环玩家正是目标用户），只读/未觉醒/材料不足仍拦。
    // 工单 06 起新增：三档觉醒奖池卡片规格、洗练材料实时对比、二次确认状态转移、
    // 「武魂降临结果卡」数据组装、祭坛悬停文案组装与离坛/阵亡自动关闭纯判定。
    // 这里不含任何 Unity / Inventory 调用，插件层只负责准备「当前状态快照」再把失败原因回显给玩家。
    public static class AwakenRerollRules
    {
        public const int RerollWoodCost = 10;
        public const int RerollStoneCost = 10;

        // 材料用 Valheim prefab 名（与 SoulState.CountPrefab 的比较口径一致，不是本地化后的 m_shared.m_name）
        public const string RerollWoodPrefab = "Wood";
        public const string RerollStonePrefab = "Stone";

        public const string CostTextZh = "木材×10 + 石头×10";

        public const string ReasonNotAwakenedZh = "尚未觉醒武魂，无需洗练（请先在" + AwakenAltarNaming.DisplayNameZh + "觉醒）";
        public const string ReasonReadOnlyZh = "只读保护模式：当前存档版本过高，无法洗练武魂，请先升级 Mod";
        public const string ReasonNoMaterialsZh = "材料不足：需要 木材×10 + 石头×10";

        // 离坛自动关闭的纯判定阈值：面板打开期间距离当前祭坛超过 6.0m 即自动收起
        public const float AutoCloseDistanceMeters = 6.0f;

        // 判定顺序 = 玩家能理解的优先级：只读保护 > 未觉醒 > 材料
        // 洗练 v2（2026-12-17 尘拍板）：「已吸环不可洗练」门禁解除（语义已变为「清环重开」，被吸环玩家正是目标用户）。
        // ringsAbsorbed / allowAfterRing 两参仅为保持与既有调用点（含禁改的 ConsoleCommands.dd_rerollcheck）的
        // 源码形状兼容而保留，本方法不再读取它们（cfg 键 `吸环后允许洗练` 保留绑定但已弃用）。
        public static bool CanReroll(
            bool isAwakened,
            bool isReadOnly,
            int ringsAbsorbed,
            bool allowAfterRing,
            int woodCount,
            int stoneCount,
            out string reasonZh)
        {
            reasonZh = "";
            if (isReadOnly)
            {
                reasonZh = ReasonReadOnlyZh;
                return false;
            }
            if (!isAwakened)
            {
                reasonZh = ReasonNotAwakenedZh;
                return false;
            }
            if (woodCount < RerollWoodCost || stoneCount < RerollStoneCost)
            {
                reasonZh = ReasonNoMaterialsZh;
                return false;
            }
            return true;
        }

        // 本次洗练的材料扣除清单（固定 10/10）
        public static string DescribeCostZh()
        {
            return string.Format("{0}×{1} + {2}×{3}", "木材", RerollWoodCost, "石头", RerollStoneCost);
        }

        // 面板文案用的中文材料名（保持与 CostTextZh 一致，避免两处硬编码漂移）
        public static string MaterialNameZh(string prefabName)
        {
            if (string.Equals(prefabName, RerollWoodPrefab, StringComparison.OrdinalIgnoreCase)) return "木材";
            if (string.Equals(prefabName, RerollStonePrefab, StringComparison.OrdinalIgnoreCase)) return "石头";
            return prefabName;
        }

        // ---------- 工单 06：洗练材料实时对比（需求 vs 当前背包持有） ----------

        /// <summary>
        /// 洗练材料对比纯判定：输入当前背包持有数量，输出是否足够、差额与可点状态。
        /// 负持有量按 0 钳制（调用方漏读背包时不会给出负数差额文案）。
        /// </summary>
        public static RerollMaterialCheck CompareMaterials(int woodCount, int stoneCount)
        {
            return new RerollMaterialCheck(woodCount, stoneCount);
        }

        /// <summary>洗练材料对比结果：IsEnough 即「材料轴」的可点状态（环数/只读门禁另由 CanReroll 判定）。</summary>
        public sealed class RerollMaterialCheck
        {
            public readonly int Wood;   // 当前背包持有
            public readonly int Stone;  // 当前背包持有

            public RerollMaterialCheck(int woodCount, int stoneCount)
            {
                Wood = Math.Max(0, woodCount);
                Stone = Math.Max(0, stoneCount);
            }

            public int WoodMissing { get { return Math.Max(0, RerollWoodCost - Wood); } }

            public int StoneMissing { get { return Math.Max(0, RerollStoneCost - Stone); } }

            public bool IsEnough { get { return Wood >= RerollWoodCost && Stone >= RerollStoneCost; } }

            /// <summary>实时对比行：木材 current/10、石头 current/10。</summary>
            public string CompareTextZh
            {
                get { return string.Format("木材 {0}/{1}、石头 {2}/{3}", Wood, RerollWoodCost, Stone, RerollStoneCost); }
            }

            /// <summary>不足时的差额文案（足够时为空串）。</summary>
            public string ShortageTextZh
            {
                get
                {
                    if (IsEnough) return "";
                    if (WoodMissing > 0 && StoneMissing > 0)
                        return string.Format("还差 木材×{0}、石头×{1}", WoodMissing, StoneMissing);
                    if (WoodMissing > 0) return string.Format("还差 木材×{0}", WoodMissing);
                    return string.Format("还差 石头×{0}", StoneMissing);
                }
            }
        }

        // ---------- 工单 06：二次确认状态转移（PendingRerollConfirm） ----------

        /// <summary>
        /// 洗练二次确认纯状态机：点【洗练】只进入挂起态（不扣料），
        /// 【取消】复位且零消耗，【确认】在门禁通过时提交（扣料由插件层在提交后执行），
        /// 门禁未过（如材料刚被挪走）则复位且不提交。
        /// </summary>
        public sealed class RerollConfirmFlow
        {
            public enum Stage
            {
                Idle,           // 未请求确认
                PendingConfirm, // 已请求，等待玩家点【确认洗练】/【取消】
                Committed       // 确认通过（插件层随后执行扣料与洗练；用 Reset 复位以便下次洗练）
            }

            public Stage Current { get; private set; }

            public bool IsPending { get { return Current == Stage.PendingConfirm; } }

            /// <summary>进入挂起确认态；已挂起或已提交时拒绝重复挂起。</summary>
            public bool RequestConfirm()
            {
                if (Current != Stage.Idle) return false;
                Current = Stage.PendingConfirm;
                return true;
            }

            /// <summary>取消确认：零消耗，状态复位。非挂起态时为空操作并返回 false。</summary>
            public bool Cancel()
            {
                if (Current != Stage.PendingConfirm) return false;
                Current = Stage.Idle;
                return true;
            }

            /// <summary>
            /// 确认：门禁通过才推进到 Committed（返回 true，由调用方执行扣料）；
            /// 门禁未过则复位到 Idle 且不提交（返回 false，未扣任何材料）。
            /// </summary>
            public bool Confirm(bool gatePassed)
            {
                if (Current != Stage.PendingConfirm) return false;
                if (!gatePassed)
                {
                    Current = Stage.Idle;
                    return false;
                }
                Current = Stage.Committed;
                return true;
            }

            /// <summary>任意阶段强制复位（面板关闭/换世界时使用）。</summary>
            public void Reset()
            {
                Current = Stage.Idle;
            }
        }

        // ---------- 工单 06：三档觉醒奖池卡片规格（准确反映奖池总数与外观档位规则） ----------

        /// <summary>一张觉醒奖池卡片的纯数据规格（标题/正文文案键含占位符，由面板用 L.F 填入真实池数）。</summary>
        public sealed class AwakenPoolCardSpec
        {
            public readonly string PoolId;       // random / beast / weapon
            public readonly string CategoryArg;  // 直传 SoulState.Awaken 的类别（三卡均直传，无拆分）
            public readonly int Total;           // 池内武魂总数
            public readonly int WeaponCount;     // 池内器武魂数
            public readonly int BeastCount;      // 池内兽武魂数
            public readonly int BossCount;       // 池内 Boss 武魂数
            public readonly string TitleKey;     // Localization 键（占位 {0}=Total）
            public readonly string BodyKey;      // Localization 键；占位符随卡片而异，面板按 PoolId 分派实参：
                                                 // random（awaken_pool_random_body）：{0}=Total {1}=器% {2}=兽% {3}=Boss%；
                                                 // beast（awaken_pool_beast_body）：{0}=Total；
                                                 // weapon（awaken_pool_weapon_body）：{0}=WeaponCount

            public AwakenPoolCardSpec(string poolId, string categoryArg, int total,
                int weaponCount, int beastCount, int bossCount, string titleKey, string bodyKey)
            {
                PoolId = poolId;
                CategoryArg = categoryArg;
                Total = total;
                WeaponCount = weaponCount;
                BeastCount = beastCount;
                BossCount = bossCount;
                TitleKey = titleKey;
                BodyKey = bodyKey;
            }
        }

        public static class AwakenPoolSpecs
        {
            // 池规模：器武魂 20 + 兽武魂 21 + Boss 武魂 8 = 全池 49
            // （wuhun.csv 在册 56；随机池按 M5-01 切片 3 剔除 B09/B12/B13/B21/B22/B24 共 6 只 + K11 加 B04 灵鹿
            //   ⇒ 共 7 只兽武魂，兽桶 28−7 = 21）
            public const int RandomPoolTotal = 49;
            public const int WeaponPoolTotal = 20;
            public const int BeastPoolTotal = 21;
            public const int BossPoolTotal = 8;

            // 随机全池觉醒的权重展示（与 WuhunData.Roll 的 6% / 53% 分界一致：器武魂 47% · 兽武魂 47% · Boss 6%）
            public const int RandomWeaponPct = 47;
            public const int RandomBeastPct = 47;
            public const int RandomBossPct = 6;

            // 器武魂外观档位规则：在武魂觉醒时一次性随机确定，此后不再随等级变化
            public const string WeaponTierNoteZh = "器武魂外观档位在武魂觉醒时一次性随机确定，此后不再随等级变化";

            public static readonly AwakenPoolCardSpec RandomPool = new AwakenPoolCardSpec(
                "random", "random", RandomPoolTotal, WeaponPoolTotal, BeastPoolTotal, BossPoolTotal,
                "awaken_pool_random_title", "awaken_pool_random_body");

            public static readonly AwakenPoolCardSpec BeastPool = new AwakenPoolCardSpec(
                "beast", "beast", BeastPoolTotal, 0, BeastPoolTotal, 0,
                "awaken_pool_beast_title", "awaken_pool_beast_body");

            public static readonly AwakenPoolCardSpec WeaponPool = new AwakenPoolCardSpec(
                "weapon", "weapon", WeaponPoolTotal, WeaponPoolTotal, 0, 0,
                "awaken_pool_weapon_title", "awaken_pool_weapon_body");

            /// <summary>面板展示顺序：随机全池 → 定向兽武魂 → 定向器武魂。</summary>
            public static readonly AwakenPoolCardSpec[] Cards = { RandomPool, BeastPool, WeaponPool };

            /// <summary>
            /// 把卡片规格的抽取索引直传为传给 SoulState.Awaken 的类别：三卡均直传自身 CategoryArg，
            /// 定向兽卡 CategoryArg="beast"（纯兽池 21，物理上不可能出 Boss）；随机卡由 WuhunData.Roll 内部
            /// 按 6/47/47 权重拆 Boss/器/兽，洗练走同一随机池，Boss 仅此两入口可达。
            /// </summary>
            public static string PickCategoryForPool(AwakenPoolCardSpec spec, int uniformIndex)
            {
                if (spec == null) return "random";
                return spec.CategoryArg;
            }
        }

        // ---------- 工单 06：「武魂降临结果卡」数据组装 ----------

        /// <summary>
        /// 觉醒/洗练成功后的结果卡纯数据：本命武魂名称、所属类别与固定外观档位名。
        /// 器武魂的外观档位（如「铁剑」）在觉醒/洗练时已一次性随机落定，卡面据此揭示；
        /// 兽武魂与 Boss 武魂外观即武魂本体，无额外档位说明。
        /// </summary>
        public sealed class AwakenResultCard
        {
            public readonly string SoulId;
            public readonly string SoulCategory;      // 规范化类别：weapon / beast / boss（空类别已按 CSV 回落）
            public readonly int ModelTier;            // 器武魂觉醒时一次性随机的模型档位
            public readonly string SoulName;          // 本命武魂名称（器武魂含档位名，如「铁剑」）
            public readonly string CategoryNameZh;    // 所属类别中文名
            public readonly string VisualTierNameZh;  // 固定外观档位名（器武魂=模型档位名；兽/Boss=武魂本体名）
            public readonly string TierNoteZh;        // 外观档位规则说明（非器武魂为空串）

            private AwakenResultCard(string soulId, string soulCategory, int modelTier,
                string soulName, string categoryNameZh, string visualTierNameZh, string tierNoteZh)
            {
                SoulId = soulId;
                SoulCategory = soulCategory;
                ModelTier = modelTier;
                SoulName = soulName;
                CategoryNameZh = categoryNameZh;
                VisualTierNameZh = visualTierNameZh;
                TierNoteZh = tierNoteZh;
            }

            /// <summary>组装结果卡；soulId 为空（尚未觉醒）返回 null。</summary>
            public static AwakenResultCard Build(string soulId, string category, int modelTier)
            {
                if (string.IsNullOrEmpty(soulId)) return null;

                string norm = string.IsNullOrEmpty(category) ? ResolveCategory(soulId) : category;
                bool isWeapon = norm == "weapon";

                string name = SoulModels.ResolveSoulName(soulId, norm, modelTier, "");
                string tierName = isWeapon
                    ? SoulModels.CurrentName(soulId, modelTier, name)
                    : name;
                string note = isWeapon ? AwakenPoolSpecs.WeaponTierNoteZh : "";

                return new AwakenResultCard(soulId, norm, modelTier, name,
                    L.SoulCategoryName(norm), tierName, note);
            }

            // 老存档可能只存了 SoulId 而类别为空：按 wuhun.csv 真源回落
            private static string ResolveCategory(string soulId)
            {
                var def = WuhunData.ById(soulId);
                return def != null && !string.IsNullOrEmpty(def.Category) ? def.Category : "";
            }
        }

        // ---------- 洗练 v2（2026-12-17 尘拍板）：二次确认正文 + 已觉醒悬停提示 ----------
        // 字面量 zh/en 双语（按 L.UseEnglish 取）；**不改 Localization.cs**——键数仍 509、本地化文件 md5 锚不动。
        // 确认正文必须逐项写明新后果 + 「不可撤销」（防误触不可逆操作）：
        // 随机换新武魂 / 全部魂环清空 / 全部魂技清空（含真身槽）/ 等级高于 10 钳回 10（低于 10 不变）/
        // 契合减半 / 正在真身会立即退出 / 消耗木材×10 + 石头×10。
        public const string ConfirmBodyV2Zh =
            "将消耗 木材×10 + 石头×10，不可撤销：\n" +
            "· 随机换新武魂、契合度减半、洗练次数 +1\n" +
            "· 清空全部魂环、全部魂技（含真身槽）、冷却\n" +
            "· 清空当前武魂的成长路线\n" +
            "· 等级高于 10 钳回 10（低于 10 不变）\n" +
            "· 正在武魂真身会立即退出";
        public const string ConfirmBodyV2En =
            "Costs Wood x10 + Stone x10, irreversible:\n" +
            "· New random soul; mastery halved; reroll count +1\n" +
            "· All rings, all skills (incl. true-body slot), cooldowns cleared\n" +
            "· Current soul's growth route cleared\n" +
            "· Level above 10 clamped to 10 (below 10 unchanged)\n" +
            "· Active true body ends immediately";

        public static string ConfirmBodyV2
        {
            get { return L.UseEnglish ? ConfirmBodyV2En : ConfirmBodyV2Zh; }
        }

        // 已觉醒态悬停文案的洗练 v2 后果提示（字面量，不新增 Localization 键 ⇒ 键数仍 509）。
        // 按尘 2026-12-17 08:1x 拍板：【清空武魂】按钮已删（洗练 v2 接管其语义），旧【清空武魂】提示不得再出现。
        public const string RerollV2HintZh = "· 洗练：随机换新武魂，清空全部魂环与魂技（含真身槽），清空当前武魂的成长路线，等级高于 10 钳回 10（不可撤销）";
        public const string RerollV2HintEn = "· Reroll: new random soul, wipes all rings & skills (incl. true-body slot), clears current soul's growth route, level above 10 clamped to 10 (irreversible)";

        // ---------- 工单 06：祭坛世界悬停文案组装（$KEY_Use 动态交互键占位） ----------

        /// <summary>
        /// 组装祭坛世界悬停文本：未觉醒时给出觉醒诱导；已觉醒时实时展示洗练材料对比，
        /// 不可洗练（只读 / 材料不足）时追加灰色阻塞原因，并附一行洗练 v2 后果提示。
        /// 洗练 v2 起已吸环不再阻塞（ringsAbsorbed / allowAfterRing 两参仅为与 AwakenAltar 调用形状兼容，不参与判定）。
        /// 返回文本内的 <c>$KEY_Use</c> 占位由插件层经
        /// <c>Localization.instance?.Localize(...)</c> 动态替换为原版绑定交互键（无实例时退化为 [E]）。
        /// </summary>
        public static string ComposeAltarHoverText(
            bool isAwakened,
            bool isReadOnly,
            int ringsAbsorbed,
            bool allowAfterRing,
            int woodCount,
            int stoneCount)
        {
            if (!isAwakened) return L.T("altar_hover_awaken");

            var check = CompareMaterials(woodCount, stoneCount);
            string reason;
            bool can = CanReroll(true, isReadOnly, ringsAbsorbed, allowAfterRing, woodCount, stoneCount, out reason);

            string text = L.F("altar_hover_reroll", check.Wood, check.Stone);
            if (!can) text += "\n<color=#8C939B>" + reason + "</color>";
            // 洗练 v2 后果提示（字面量 zh/en；【清空武魂】按钮已删，不得再提示旧按钮）
            text += "\n" + (L.UseEnglish ? RerollV2HintEn : RerollV2HintZh);
            return text;
        }

        // ---------- 工单 06：离坛/阵亡自动关闭纯判定 ----------

        /// <summary>
        /// 面板是否应自动关闭：没有有效祭坛坐标（hasAltar=false）、离坛超过 6.0m 或玩家阵亡。
        /// 边界语义：恰好 6.0m 不关，&gt; 6.0m 关。面板层仅在「从祭坛打开」时携带坐标调用距离判定。
        /// 三参形 = 正式游玩口径（debugAutoCloseDisabled 恒 false），行为与历史逐字一致。
        /// </summary>
        public static bool ShouldAutoClose(bool hasAltar, float distanceMeters, bool isDead)
        {
            return ShouldAutoClose(hasAltar, distanceMeters, isDead, false);
        }

        /// <summary>
        /// 带调试开关的自动关闭判定（<c>dd_awakenpanel</c> 专用，供离线/端内测试在任意位置长开面板）。
        /// <paramref name="debugAutoCloseDisabled"/>=true 时**只豁免「离坛/无坐标」这条世界位置门**：
        /// 无论 hasAltar 与距离如何都不关；但**阵亡仍然关**——死亡要收起 UI 是玩家安全底线，
        /// 测试开关不得把面板钉死在屏幕上。正式路径传 false，等价于三参形。
        /// </summary>
        public static bool ShouldAutoClose(bool hasAltar, float distanceMeters, bool isDead, bool debugAutoCloseDisabled)
        {
            if (debugAutoCloseDisabled) return isDead;
            return !hasAltar || distanceMeters > AutoCloseDistanceMeters || isDead;
        }
    }
}
