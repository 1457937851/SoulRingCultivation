using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // M5-03 切片 S1：真身（兽/Boss）输入映射真源表（纯 Core 零 Unity）。
    //
    // 权威 = m5-03-recon.md §D（逐兽 CSV 行提案）+ m5-proposal-tables.md §P3-final / §P4（S08 补）
    //        + 工单 issue 03 监工拍板 11 条。
    //
    // 口径：
    // - 左键普攻 / 右键重击 → 本兽现有 active_skill_defs.csv 行（普攻 CD 0.9s / 重击 3.0s，拍板 2）。
    // - 槽 1-6 怪物技 → 复用对应技能行（**运行时 CD/口径 = 该行的 cd**，不在本表硬编码镜像；
    //   魂耗 = MonsterSpiritFree=true 一律不耗魂力，拍板 2）。
    // - **兽段 id 口径（兽落库前置片）**：兽技唯一授来源已迁到内置库（文件名唯一真源 = CoreTableCatalog.BuiltinLibraryFiles），
    //   id = `Bxx_Ayya`），旧 CSV 行 `Bxx_Ayy` 由 `SkillBaselineRetirementRules` 运行时退役；故本表兽段
    //   一律写**带 a 后缀**的内置库 id（含 B04 槽2 的借用 id）。写回无后缀旧 id = 指向「已退役、无计划」的
    //   空靶（真身按不出来），由 `TrueBodyInputRulesTests.BuildMaps_BeastSkillIds_AllCarryLibrarySuffix` 锁死。
    //   Boss 段（S 系）与 W10_A03 豁免**不动**：S 系仍走 CSV、S04 借用链按豁免保留。
    // - 缺口位（召唤/分裂/挑飞/树根/冰吐息等无 CSV 载体）→ SkillId = null（归 M5-04/后续，拍板 1/8），
    //   意图动作中文名只留注释、不入数据。
    // - 降级近似 → IsApproximate = true，判定规则 = recon §D 单元格里**显式写「近似」**的项；
    //   其余「=X」括注（如 logthrow / 链跳=霜爆 / 线形投射=弓射）视为直接命中，不算近似。
    // - 硬约束（拍板 10）：怪物动作中文名一律不进 CSV anim_spec / docs §三（白名单门禁），只留本 Core 表。
    //
    // 远端可见性（拍板 9）本单不做 RPC，遗留并入 M7-05 DdSkillCastVisual。

    /// <summary>单条真身输入绑定：一个槽位（左/右/1-6）→ 现有 active 行主键 + 动作中文名 + 近似标记 + 可空机制键。</summary>
    public readonly struct TrueBodyInputBinding
    {
        public TrueBodyInputBinding(string skillId, string actionName, bool isApproximate)
            : this(skillId, actionName, isApproximate, null)
        {
        }

        public TrueBodyInputBinding(string skillId, string actionName, bool isApproximate, string mechanicKey)
        {
            SkillId = skillId;            // 缺口位 = null（召唤/分裂/挑飞等无 CSV 载体）
            ActionName = actionName ?? ""; // 动作中文名（只留 Core 表，拍板 10）
            IsApproximate = isApproximate; // 降级近似（语义非精确匹配，仍指向可复用 CSV 行）
            MechanicKey = mechanicKey;     // 可空：指向 BossMechanicRules 机制键（M5-04 S4 映射接入）
        }

        public string SkillId { get; }
        public string ActionName { get; }
        public bool IsApproximate { get; }
        public string MechanicKey { get; }

        /// <summary>缺口位（无 CSV 载体）：SkillId 为空即"无此动作"，SlotSkill 返回 null。</summary>
        public bool IsGap => string.IsNullOrEmpty(SkillId);

        /// <summary>机制位：挂有 BossMechanicRules 机制键（S4 映射接入后，缺口位可经此走 BossMechanicRuntime）。</summary>
        public bool IsMechanic => !string.IsNullOrEmpty(MechanicKey);
    }

    /// <summary>单兽真身输入映射：左/右/槽 1-6 各一条绑定。</summary>
    public sealed class TrueBodyInputMap
    {
        public TrueBodyInputMap(string soulId, TrueBodyInputBinding left, TrueBodyInputBinding right, TrueBodyInputBinding[] slots)
        {
            SoulId = soulId ?? "";
            Left = left;
            Right = right;
            Slots = slots ?? Array.Empty<TrueBodyInputBinding>();
        }

        public string SoulId { get; }
        public TrueBodyInputBinding Left { get; }
        public TrueBodyInputBinding Right { get; }

        /// <summary>槽 1-6 的绑定（index 0 = 槽 1）；缺口位元素为缺口绑定（SkillId=null）。</summary>
        public TrueBodyInputBinding[] Slots { get; }

        /// <summary>取槽 slot（1-6）的 CSV 技能绑定；缺口位 / 机制位 / 越界返回 null（M5-04 S4 起机制位也从旧 SlotSkill 视角隐藏）。</summary>
        public TrueBodyInputBinding? Slot(int slot)
        {
            if (slot < 1 || slot > Slots.Length) return null;
            var b = Slots[slot - 1];
            return (b.IsGap || b.IsMechanic) ? (TrueBodyInputBinding?)null : b;
        }
    }

    public static class TrueBodyInputRules
    {
        // ---------- 数值定档（m5-03-recon.md §D/§F + 监工拍板 2/6） ----------
        public const int MonsterSlotCount = 6;          // 槽 1-6（S06 蜂后用到槽 1-5，S04 龙母用到槽 4「龙吼」；其余武魂最多用到 1-3，槽 6 恒空）
        public const float ActionCdLeftSeconds = 0.9f;  // 普攻（左键）运行时 CD（拍板 2）
        public const float ActionCdHeavySeconds = 3.0f; // 重击（右键）运行时 CD（拍板 2）
        public const bool MonsterSpiritFree = true;     // 怪物技不耗魂力（拍板 2）
        public const float GlideFallSpeedMps = 2.2f;    // 滑翔垂直钳制（拍板 6）
        public const float GlideMaxHoriz = 8f;          // 滑翔水平上限（拍板 6）

        // ---------- 有翼集合 / 可飞集合（唯一出厂真源） ----------
        // 口径 = 「有翼部件 ∪ 原版飞行模型」全集：尘 2026-12-02 拍板从 4 只扩到 7 只
        // （原有 B05 霜龙 / B26 灰烬之鹫 / S04 冰霜龙母 / S07 青焰龙王，新增 B13 夜蝠 / B16 邪蛛探索者 / B20 壁虱后）；
        // **尘 2026-12-03 再拍板移除 S07 青焰龙王 ⇒ 现 6 只**：Fader 模型只有一侧翅膀（飞起来像单翼扑腾），
        // 机动性改走「陨石天降」传送技（波次 m8-s07-meteor）。移除是**全失去**——自由飞行 + 滑翔 + 真身滑翔
        // 摔伤 -50% 一起没有，不保留半套；要恢复必须重新拍板。
        // **派生而非复制**：滑翔白名单（TrueBodyTraversal.ShouldGlide）、真身滑翔摔伤 -50%（SkillSystem.TrueBody）
        // 与飞行准入（下面 CanFly）全部从这一份集合派生，全仓禁止第二份硬编码（M8 飞行波简报 §10.8）。
        // 不能用 weakness_profile 推导（M5-03 §F3）：S07 青焰龙王数据是法伤、曾按翼龙纳入（2026-12-03 已因单侧翅膀移除，
        // 见上）；S04 冰霜龙母的 growth 标的就是「Boss 飞行」。
        //
        // 逐只依据：
        // - B05 / B26 / S04：附体套件有翼部件（FormKitCatalog.cs:284 / :487 / :545 均含 KitShape.Wing）且原版模型会飞
        //   （德雷克 drake_whelp / Volture / Moder）。**S07 Fader 套件同样有翼部件（FormKitCatalog.cs:578），但模型只有
        //   一侧翅膀**，尘 2026-12-03 拍板移除（见上）。
        // - B13 夜蝠：套件双大蝠翼（FormKitCatalog.cs:361，Key `winged_bat`）；**它同时在随机池黑名单里**——
        //   `src/Core/WuhunData.cs:215-218` 的 `s_randomPoolExcluded` 把 B13 连同 B09/B12/B21/B22/B24 排除在
        //   「随机觉醒 / 洗练 / 旧 W14 迁移」三条入口之外。所以本集合含 B13 只对**老存档已抽到者**生效，新档玩家
        //   拿不到这只武魂；这是有意保留（旧设计表里 B13 本就写「真身飞行」），不是漏配，也**不要**为它动黑名单。
        // - B20 壁虱后：套件双大翅（FormKitCatalog.cs:430，Key `insect_queen`），原版 Gjall 会飞。
        // - B16 邪蛛探索者（原版 Seeker，会飞 / 悬停）是**特例**：本项目 `PhantomRules` 把 B16 归
        //   `BodyPlan.Quadruped`（src/Core/PhantomRules.cs:156，六足大型昆虫、水平身躯越肩扑击感同四足），
        //   且附体套件无翼部件（FormKitCatalog.cs:390 = 三复眼 + 侧足刺 + 腹螫针）。本集合仍按尘 2026-12-02 拍板
        //   以「原版会飞模型」纳入。两处口径不同的原因：PhantomRules 是**体型 / 虚影锚点分类**（决定贴地高度与
        //   虚影挂点），本集合是**可飞能力**；改 PhantomRules 会连带影响全部 B16 的虚影锚点与碰撞观感，影响面远大于
        //   飞行，故按拍板「B16 只进可飞集合，PhantomRules 分类保持 Quadruped 不动」。
        // - **不加入**：S06 蜂后（套件有双巨翼，FormKitCatalog.cs:567；原版 SeekerQueen 也会飞）与 B12 血蚊
        //   （套件有双速振翅，FormKitCatalog.cs:352）——尘 2026-12-02 拍板明确去掉，拍板只给结论未给理由；
        //   要加回必须重新拍板，别按「有翼就该能飞」自行补。
        private static readonly HashSet<string> s_wingedSouls = new HashSet<string>(StringComparer.Ordinal)
        {
            "B05", "B13", "B16", "B20", "B26", "S04"
        };

        public static IReadOnlyCollection<string> WingedSouls => s_wingedSouls;

        public static bool IsWinged(string soulId)
        {
            return soulId != null && s_wingedSouls.Contains(soulId);
        }

        // ---------- 可飞集合（M8 真身飞行波片 1；可飞范围沿用上表同一份 6 只） ----------
        // 可飞范围 = 上面的 s_wingedSouls（现 6 只；S07 青焰龙王 2026-12-03 移除，见该表注释的逐只依据与
        // B13/B16 特例说明）。
        // **派生而非复制**：全仓只有 s_wingedSouls 一份出厂常量，这里只做转发，禁止第二份硬编码（简报 §10.8）。
        // 将来若要分化（例如新增「能飞不能滑翔」的兽），TrueBodyFlightTests.CanFly_MatchesIsWingedOnEverySoulId
        // 会先红，提醒先改设计再改代码 —— 这条测试就是分化时的刹车。
        public static bool CanFly(string soulId)
        {
            return IsWinged(soulId);
        }

        // ---------- 滑翔（M5-03 切片 S4，拍板 6） ----------
        // 触发 A：真身起跳后空中自动进入滑翔。门槛纯函数 ShouldGlide 供 xUnit 锁 + DdGlideController 运行时消费；
        // trueActive = BeastMorph.TrueActive（严格真身门槛，与 M5-02 局部缓降互斥，02 侧留 02）。
        public const float GlideFallThresholdMps = 0.5f;    // 下落判定阈值（vel.y < -0.5 才进入滑翔）
        public const float GlideHorizAccelMps2 = 10f;       // 水平加速度（沿 m_moveDir，无输入取 transform.forward）
        public const float GlideLandDebounceSeconds = 0.5f; // 落地卸下防抖

        /// <summary>滑翔门槛纯函数：真身克隆在挂 && 飞行兽 && 非游泳 && 非落地 && 下落中 && 非翻滚。</summary>
        public static bool ShouldGlide(bool trueActive, bool winged, bool swimming, bool onGround,
            float velY, bool inDodge)
        {
            if (!trueActive || !winged || swimming || onGround || inDodge) return false;
            return velY < -GlideFallThresholdMps;
        }

        // ---------- 映射表（30 兽 = §P1-final 去黑名单 22 兽 + 8 Boss） ----------

        private static readonly Dictionary<string, TrueBodyInputMap> s_maps = BuildMaps();

        /// <summary>已登记真身输入映射的武魂 id 集合（30 个）。</summary>
        public static IReadOnlyCollection<string> MappedSouls => s_maps.Keys;

        public static TrueBodyInputMap MappingFor(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return null;
            TrueBodyInputMap map;
            return s_maps.TryGetValue(soulId, out map) ? map : null;
        }

        public static TrueBodyInputBinding? LeftSkill(string soulId)
        {
            var map = MappingFor(soulId);
            return map == null ? (TrueBodyInputBinding?)null : map.Left;
        }

        public static TrueBodyInputBinding? RightSkill(string soulId)
        {
            var map = MappingFor(soulId);
            return map == null ? (TrueBodyInputBinding?)null : map.Right;
        }

        /// <summary>取槽 slot（1-6）的怪物技绑定；缺口位（召唤/分裂/挑飞等）/机制位返回 null。</summary>
        public static TrueBodyInputBinding? SlotSkill(string soulId, int slot)
        {
            var map = MappingFor(soulId);
            return map == null ? (TrueBodyInputBinding?)null : map.Slot(slot);
        }

        /// <summary>
        /// 取槽 slot（1-6）的原始绑定（含缺口位与机制位，SkillId 与 MechanicKey 至少其一非空）。
        /// 供 CastMonsterSkill 分流：先看 MechanicKey（走 BossMechanicRuntime），再看 SkillId（走 CSV）。
        /// 越界 / 未映射返回 null。
        /// </summary>
        public static TrueBodyInputBinding? SlotBinding(string soulId, int slot)
        {
            var map = MappingFor(soulId);
            if (map == null) return null;
            if (slot < 1 || slot > map.Slots.Length) return null;
            return map.Slots[slot - 1];
        }

        /// <summary>取槽 slot（1-6）的机制键；非机制位 / 越界 / 未映射返回 null（M5-04 S4 映射接入）。</summary>
        public static string SlotMechanicKey(string soulId, int slot)
        {
            var b = SlotBinding(soulId, slot);
            return (b != null && b.Value.IsMechanic) ? b.Value.MechanicKey : null;
        }

        // ---------- 表构造 ----------

        private static TrueBodyInputBinding B(string id, string name, bool approx = false)
            => new TrueBodyInputBinding(id, name, approx);

        private static TrueBodyInputBinding Gap()
            => new TrueBodyInputBinding(null, "", false);

        // 机制位（M5-04 S4 映射接入）：SkillId 可空（Summon/Zone 无需借用）；Volley 借 borrowSkillId 提供落点伤害计划。
        // approx = 借用行语义降级近似；M9 Boss 追平波 P0-1 后 Boss 段机制位已无 approx 用例（S05 火焰光束/S08 冰吐息均已精确），参数保留供兽段与未来降级用。
        private static TrueBodyInputBinding M(string mechanicKey, string name, string borrowSkillId = null, bool approx = false)
            => new TrueBodyInputBinding(borrowSkillId, name, approx, mechanicKey);

        // ---------- S 系落库波（2026-12-07）：真身槽改绑登记表 ----------
        // 为什么需要：新库九槽的 #1（攻击触发）与 #7（流血触发）是 `delivery=empower`，而 empower 账本键 =
        // **本地玩家 instance id**（`CombatPatches` 命中钩子只认 `hit.GetAttacker() == Player.m_localPlayer`）
        // ⇒ 真身（怪物克隆）侧施放只扣 CD、不产生效果。故四个原撞位改绑到本 Boss 的非 empower 槽，
        // 但**真身叫法保留旧语义**（「雷角冲撞」仍是那个冲撞，不因新库槽名叫「赤鹿震踏」而改名）。
        // 两份名字各自在自己的场域都是对的，但没有一处可机读登记就会变成「注释说不一致、测试无处可查」
        // （与 `FrozenKingSkillRules.TrueBodyActionOverride` 同款口径；禁在测试里手写第二份中文名）。
        // 键 = `武魂|新 SkillId`，值 = 真身动作显示名。
        private static readonly Dictionary<string, string> s_sBossReassignedActionNames =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "S01|S01_A02a", "雷角冲撞" },   // 原 `S01_A01`（新库 #1 赤鹿雷袭 empower）→ #2 赤鹿震踏
                { "S02|S02_A02a", "森林领域" },   // 原 `S02_A07`（新库 #7 古树碎骨 empower）→ #2 古树震踏
                { "S05|S05_A08a", "灼烧" },       // 原 `S05_A07`（新库 #7 亚格碎骨 empower）→ #8 亚格焰息
                { "S07|S07_A08a", "青焰吐息" },   // 原 `S07_A01`（新库 #1 龙王焰袭 empower）→ #8 龙王焰息
            };

        /// <summary>
        /// 取某 (武魂, 技能行) 因 <b>避开 empower 而改绑</b> 后保留的真身动作显示名；未登记返回 null。
        /// 与 <see cref="FrozenKingSkillRules.TrueBodyActionOverride"/> 互补（那个管「真身叫法 ≠ CSV 行名」的历史特例，
        /// 本表只管 S 系落库波的四个改绑位），互锁用例：
        /// <c>TrueBodyInputRulesTests.BuildMaps_SBossSlots_NeverBindEmpowerRows</c>。
        /// </summary>
        public static string SBossReassignedActionName(string soulId, string skillId)
        {
            if (string.IsNullOrEmpty(soulId) || string.IsNullOrEmpty(skillId)) return null;
            string name;
            return s_sBossReassignedActionNames.TryGetValue(soulId + "|" + skillId, out name) ? name : null;
        }

        private static Dictionary<string, TrueBodyInputMap> BuildMaps()
        {
            var m = new Dictionary<string, TrueBodyInputMap>(StringComparer.Ordinal);

            void Put(string soul, TrueBodyInputBinding l, TrueBodyInputBinding r,
                TrueBodyInputBinding s1, TrueBodyInputBinding s2, TrueBodyInputBinding s3)
            {
                m[soul] = new TrueBodyInputMap(soul, l, r,
                    new[] { s1, s2, s3, Gap(), Gap(), Gap() });
            }

            // 槽 4 重载（m14 S04 片 1）：S04 冰霜龙母补上原版 dragon_taunt 咆哮（原版 6 招里最后一条缺口）。
            // 为什么另起一个名字而不是重载 Put：局部函数不允许重载（CS0111/CS0128）；
            // 另一条路是把前一个 Put 改成 6 参，但那会让其余 29 只的 30 行映射全部动一遍（噪声大、审察面大），
            // Put4 只让真正用到槽 4 的那一行显式写出来。
            void Put4(string soul, TrueBodyInputBinding l, TrueBodyInputBinding r,
                TrueBodyInputBinding s1, TrueBodyInputBinding s2, TrueBodyInputBinding s3, TrueBodyInputBinding s4)
            {
                m[soul] = new TrueBodyInputMap(soul, l, r,
                    new[] { s1, s2, s3, s4, Gap(), Gap() });
            }

            // 槽 1-6 全量重载（m14-s06-queen 新增）：只有蜂后 S06 用到槽 4/5（原版 7 招太多，三槽放不下）。
            // 为何不把旧 Put 改成 6 参：其余 29 只的映射行一个字不改（零回归），新增能力只在需要的 Boss 上开。
            // 缺省 null ⇒ 槽位仍是缺口位（与旧 Put 逐字节等价）。
            void Put6(string soul, TrueBodyInputBinding l, TrueBodyInputBinding r,
                TrueBodyInputBinding s1, TrueBodyInputBinding s2, TrueBodyInputBinding s3,
                TrueBodyInputBinding? s4 = null, TrueBodyInputBinding? s5 = null, TrueBodyInputBinding? s6 = null)
            {
                m[soul] = new TrueBodyInputMap(soul, l, r,
                    new[]
                    {
                        s1, s2, s3,
                        s4 ?? Gap(), s5 ?? Gap(), s6 ?? Gap()
                    });
            }

            // --- 兽 22（§P1-final 去无映射黑名单 B09/B12/B13/B21/B22/B24；K11 把 B04 加进随机池黑名单但真身映射仍保留 ⇒ 映射兽仍 22 只） ---

            // B01 疾风狼（全命中）
            Put("B01", B("B01_A01a", "撕咬"), B("B01_A04a", "旋风爪"),
                B("B01_A06a", "嚎叫"), B("B01_A03a", "疾风突袭"), B("B01_A02a", "群狼幻扑"));

            // B02 大地熊（缺口：槽2 冲撞、槽3 咆哮回血）
            Put("B02", B("B02_A04a", "熊掌重击"), B("B02_A07a", "咆哮"),
                B("B02_A08a", "碾压"), Gap(), Gap());

            // B03 獠牙野猪（槽2 震地 = 尘暴近似）
            Put("B03", B("B03_A07a", "猪突"), B("B03_A01a", "冲锋"),
                B("B03_A02a", "獠牙挑"), B("B03_A08a", "震地", approx: true), Gap());

            // B04 灵鹿（槽2 原「角挑」机制位已按 P8 甲（B8）废弃 ⇒ Gap；K11 把 B04 加入随机池黑名单但真身映射仍保留）
            Put("B04", B("B04_A03a", "迅捷"), B("B04_A01a", "鹿角冲撞"),
                B("B04_A07a", "跳跃"), Gap(), Gap());

            // B05 霜龙（缺口：槽1 冰球连；翼）
            Put("B05", B("B05_A04a", "冰霜斩"), B("B05_A01a", "龙息"),
                Gap(), B("B05_A03a", "龙翼俯冲"), B("B05_A07a", "寒霜领域"));

            // B06 深海蛇（右键 群蛇毒喷 = 尾扫近似）
            Put("B06", B("B06_A01a", "毒牙"), B("B06_A07a", "群蛇毒喷", approx: true),
                B("B06_A04a", "水遁"), B("B06_A02a", "蛇缠"), Gap());

            // B07 铁背牦牛（无缺口）
            Put("B07", B("B07_A07a", "铁背震慑"), B("B07_A01a", "践踏"),
                B("B07_A04a", "战吼"), B("B07_A02a", "铁背冲撞"), Gap());

            // B08 山岳巨魔（槽3 山崩 = 横扫近似）
            Put("B08", B("B08_A02a", "巨魔重击"), B("B08_A01a", "投石"),
                B("B08_A03a", "震地"), B("B08_A07a", "抓取"), B("B08_A08a", "山崩", approx: true));

            // B10 白骨（无缺口）
            Put("B10", B("B10_A01a", "骨刺"), B("B10_A08a", "骨爆"),
                B("B10_A02a", "骨墙"), B("B10_A09a", "灵魂火"), Gap());

            // B11 石魔哥伦（无缺口）
            Put("B11", B("B11_A02a", "岩石拳"), B("B11_A01a", "地震"),
                B("B11_A04a", "投石"), B("B11_A08a", "山崩"), Gap());

            // B14 怨灵（无缺口）
            Put("B14", B("B14_A01a", "冰霜斩"), B("B14_A08a", "怨灵穿魂"),
                B("B14_A04a", "灵魂吸取"), B("B14_A02a", "幽影短闪"), B("B14_A03a", "恐惧"));

            // B15 剧毒史莱姆（槽2 原「分裂」机制位已按 P8 甲（B8）废弃 ⇒ Gap）
            Put("B15", B("B15_A01a", "毒液喷"), B("B15_A05a", "毒云"),
                B("B15_A02a", "酸液分裂弹"), Gap(), Gap());

            // B16 邪蛛探索者（槽2 地脉伏袭 = 起飞 dash 近似）
            Put("B16", B("B16_A02a", "毒刺"), B("B16_A03a", "壁行疾走"),
                B("B16_A04a", "八蛛矛"), B("B16_A09a", "地脉伏袭", approx: true), B("B16_A06a", "缚丝蛛网"));

            // B17 冰霜巨魔（无缺口）
            Put("B17", B("B17_A01a", "冰霜重击"), B("B17_A04a", "投冰"),
                B("B17_A02a", "冰震"), B("B17_A09a", "寒域"), Gap());

            // B18 芬里（槽3 寒血追嗅 = 狂怒近似）
            Put("B18", B("B18_A04a", "霜狼旋爪"), B("B18_A01a", "霜牙撕咬"),
                B("B18_A06a", "寒嗥长啸"), B("B18_A02a", "霜牙幻影"), B("B18_A09a", "寒血追嗅", approx: true));

            // B19 灰烬刚鬣（右键 灰烬震地 = 尾扫近似）
            Put("B19", B("B19_A01a", "灰烬冲锋"), B("B19_A08a", "灰烬震地", approx: true),
                B("B19_A03a", "熔岩践踏"), B("B19_A07a", "刚鬣连突"), Gap());

            // B20 壁虱后（槽1 原「投虱」机制位已按 P8 甲（B8）废弃 ⇒ Gap）
            Put("B20", B("B20_A01a", "酸液喷涌"), B("B20_A02a", "酸囊爆裂"),
                Gap(), B("B20_A05a", "酸毒云团"), Gap());

            // B23 骨骺蛟龙（无缺口）
            Put("B23", B("B23_A01a", "骨毒獠牙"), B("B23_A06a", "腐酸喷吐"),
                B("B23_A07a", "骨毒翻涌"), B("B23_A03a", "腐骨毒雾"), Gap());

            // B25 恶骨（槽2 骸震炎爆 = 亡灵咆哮近似）
            Put("B25", B("B25_A01a", "骨爪锁喉"), B("B25_A07a", "亡熊咆哮"),
                B("B25_A04a", "恶骨重击"), B("B25_A02a", "骸震炎爆", approx: true), Gap());

            // B26 灰烬之鹫（左键 燃翼横扫 = 啄近似；翼）
            Put("B26", B("B26_A06a", "燃翼横扫", approx: true), B("B26_A02a", "焚羽俯冲"),
                B("B26_A04a", "灰羽炎击"), B("B26_A01a", "灰烬尖啸"), Gap());

            // B27 灰巨人（槽1 原「树根」机制位已按 P8 甲（B8）废弃 ⇒ Gap）
            Put("B27", B("B27_A02a", "灰岩重拳"), B("B27_A01a", "灰岩震裂"),
                Gap(), B("B27_A08a", "灰岩崩落"), Gap());

            // B28 灰烬僵尸（无缺口）
            Put("B28", B("B28_A01a", "灰烬骨刺"), B("B28_A03a", "灰烬骸刺"),
                B("B28_A02a", "灰烬骨垣"), B("B28_A08a", "灰烬爆裂"), Gap());

            // --- Boss 8 ---
            //
            // 【S 系落库波 2026-12-07】S01–S08 的 72 条主动技已以 `Sxx_A0ya` 形态进内置库（1010 → 1082 条），
            // CSV 旧行（无 a 后缀）由 `SkillBaselineRetirementRules.RetiredWuhunIds` 整批退役 ⇒ 本段所有 id
            // **必须同步到带 a 后缀的内置库 id**，否则真身槽的 `TryGetPlan` 会落到已退役的 CSV id 上（施放时
            // 「伤害载体未解析」）。显示名 / approx / Gap / 机制键一概不动（真身叫法不随新库槽名变）。
            //
            // **避开 #1/#7 两条 empower 技**（唯一内容改动）：新库九槽里 #1（攻击触发）与 #7（流血触发）是
            // `delivery=empower`，而 empower 账本键 = **本地玩家 instance id**（`CombatPatches` 命中钩子只认
            // `hit.GetAttacker() == Player.m_localPlayer`）⇒ 怪物侧施放只扣 CD 不产生效果。故四个原撞位改绑
            // 到本 Boss 的非 empower 槽（明细见 `s_sBossReassignedActionNames` 与下方逐行注释）。
            //
            // 借用（M 的第三个参数）另有两条硬约束：**不得借 empower 行**（无 payloads 块，借了个空）、
            // **不得借纯增益行**（#3/#5/#6/#9 的 payloads 只有 apply_buff，没有 damage ⇒ 机制档拿不到伤害）。
            // 新库可用作伤害载体的只有 #2 / #4 / #8；本段统一取 **#8 元素吐息**（唯一保留 Boss 元素类型的
            // damage 行，机制伤害不至变物理），无元素 Boss（S02）与穿刺借用（S06）取 **#2 震踏**。

            // S01 赤血灵鹿（槽1 = 雷电齐射 战场级 Volley）
            //   左键：`S01_A01` 雷角冲撞 → **`S01_A02a`**（#2 赤鹿震踏，近身范围伤害；#1 赤鹿雷袭是 empower，避开）
            //   槽1 借：`S01_A09`（新库 #9 是野性光环，只有 apply_buff 无伤害）→ **`S01_A08a`**（#8 赤鹿雷息，lightning 伤害）
            Put("S01", B("S01_A02a", "雷角冲撞"), B("S01_A04a", "雷鹿奔袭"),
                M("S01_volley", "雷电齐射", "S01_A08a"), B("S01_A09a", "雷域"), Gap());

            // S02 古树长老（右键 = 根须地刺 Obstacle；槽1 = 召根 Summon；槽3 = 根刺投射 Volley 借 S06 穿刺行
            //   穿刺伤害计划；m12 原版载体直放：gdking_root_projectile 25 连发 + 散布，借行只消费 damage
            //   块（delivery/targeting 被载体取代），见 RootBarrageRules）
            //   槽2：`S02_A07` 森林领域 → **`S02_A02a`**（#2 古树震踏，范围伤害 + 减速；#7 古树碎骨是 empower，避开）
            Put("S02", B("S02_A06a", "缠绕"), M("S02_obstacle", "根须地刺"),
                M("S02_summon", "召根"), B("S02_A02a", "森林领域"), M("S02_volley", "根刺投射", "S06_A02a"));

            // S03 邪骨恶灵（m14 原版对齐）：
            //   右键 毒雾 = 原版 `bonemass_aoe` 载体直放（借 `S03_A02a` 只消费 damage 块，毒类型；CD 28s 沿用该行 cd 列，
            //     见 VanillaAoeCloudRules）；原借 `S03_A02` 在新库是 #2 邪骨震踏（**blunt 物理**）⇒ 会与「毒雾」
            //     名实不符 ⇒ 改借 **`S03_A08a`**（#8 邪骨蚀息，poison，新库唯一保留毒类型的 damage 行）；
            //   槽1 召软泥 = 真单位 Blob + 伴生毒域（m9 口径不动）；
            //   槽2 骷髅骨潮 → **骷髅混合召**（原版 throw→bonemass_spawn = Skeleton/Blob 逐只随机混召，逐只走真单位）；
            //     CSV 行 S03_A04 仍保留为普通形态魂技（本波零 CSV 改动）。
            Put("S03", B("S03_A03a", "骨刺"), M("S03_aoe", "毒雾", "S03_A08a"),
                M("S03_summon", "召软泥"), M("S03_mixsummon", "骷髅混合召"), Gap());

            // S04 冰霜龙母（槽1 = 冰晶弹幕 Volley 借 `W10_A03` 冰锥 空中扇射 frost 投射；槽3 = 冰锥 Obstacle；翼，Flight 被动装配）
            //   `W10_A03` **保持原样**：本波退役 S 系后它是全表唯一留池行（`ExemptSkillIds`），新库 72 条无「空中扇射
            //   弹幕」可替载体（见 `SkillBaselineRetirementRules.ExemptSkillIds` 注释）。
            // m14 片 1：槽4 = 龙吼（原版 dragon_taunt 咆哮：无伤害、零视觉，只有 sfx_dragon_scream + 动画；
            //   机制键 S04_roar 挂既有 Shake 载体、不震屏，演出由 BossRoarRules/BossRoarRuntime 承担）。
            Put4("S04", B("S04_A06a", "翼击"), B("S04_A04a", "冰龙吐息"),
                M("S04_volley", "冰晶弹幕", "W10_A03"), B("S04_A08a", "霜翼俯冲"), M("S04_obstacle", "冰锥"),
                M(BossRoarRules.DragonRoarKey, "龙吼"));

            // S05 亚格鲁斯（槽1 = 火焰新星 Nova，m14 原版 aoe_nova 载体直放，借伤害计划；
            //   槽2 = 陨石新星 Obstacle；槽3 = 火焰光束 Volley；m11 原版载体直放：projectile_beam 20 连发等值拆分，
            //   见 VanillaBeamRules）
            //   右键：`S05_A07` 灼烧 → **`S05_A08a`**（#8 亚格焰息，fire；#7 亚格碎骨是 empower，避开）
            //   槽1 借：`S05_A06` → **`S05_A08a`**（新库 #6 亚格嗜血只有 apply_buff lifesteal，无伤害块）
            //   槽3 借：`S05_A04` → **`S05_A08a`**（新库 #4 亚格咆哮 damage scale 只有 0.4，且非 fire 专行）
            //   三处借用统一 = 新库唯一 fire damage 行（本 Boss 是火系，机制伤害类型不得漂成物理）。
            Put("S05", B("S05_A02a", "火焰重击"), B("S05_A08a", "灼烧"),
                M("S05_nova", "火焰新星", "S05_A08a"), M("S05_obstacle", "陨石新星"), M("S05_volley", "火焰光束", "S05_A08a"));

            // S06 蜂后（槽1 俯冲 = 冲锋位移；槽2 = 召虫 Summon，伴生酸域 Zone；
            //   m14-s06-queen 补三招原版对齐：槽3 闪烁（复用 dash_move + destination_mode=to_aim_point 的传送链，
            //   不新造位移数学）／槽4 穿刺地面（自身 146.62°/4.5m 扇形 + fx_QueenPierceGround 直放）／
            //   槽5 酸液弹幕（原版 SeekerQueen_projectile_spit 20 连发直放，实例剥 m_spawnOnHit））
            //   借用关系：穿刺与酸液都借**纯穿刺 damage 计划**作伤害载体（无 debuff / 无 dot，借用行的
            //   delivery/targeting 被各自实现取代）；闪烁是**纯位移零载荷**，不借计划（M 不写 borrowSkillId），
            //   否则会借一份用不到的伤害计划、还会被误认为会打伤害。
            //   【S 系落库波】借行 `S06_A03` → **`S06_A02a`**：新库 #3 是蜂后觉醒（纯 apply_buff，无伤害块），
            //   #2 蜂后震踏才是 pierce 伤害（与「精神冲击」同穿刺类型）。
            Put6("S06", B("S06_A02a", "毒刺"), B("S06_A06a", "麻痹"),
                B("S06_A08a", "俯冲"), M("S06_summon", "召虫"), M(QueenSkillRules.TeleportMechanicKey, QueenSkillRules.TeleportActionName),
                M(QueenSkillRules.PierceMechanicKey, QueenSkillRules.PierceActionName, QueenSkillRules.PierceBorrowSkillId),
                M(QueenSkillRules.SpitMechanicKey, QueenSkillRules.SpitActionName, QueenSkillRules.SpitBorrowSkillId));

            // S07 青焰龙王（槽1 = 陨石雨 Obstacle；槽3 = 「陨石天降」传送机制，m8-s07-meteor 片 4；
            //   2026-12-03 已移出可飞集合 ⇒ 无 Flight 被动装配）
            // 槽3 此前是**空位**（Gap）⇒ 填上机制位不挤占任何 CSV 行：槽2 龙尾扫留在原位。
            // 借用 S07 伤害载体只为了让落地 AoE 拿到一张 enemy_circle_point 计划作载体
            // （真身怪物技一律不落 CSV，无法给陨石单开一行）——借用行的 dmg_scale 就是落地伤害口径，
            // 与 S07_obstacle 陨石雨砸伤借同一行（BossMechanicRules.MeteorProfileFor），两处同源。
            //   右键：`S07_A01` 青焰吐息 → **`S07_A08a`**（#8 龙王焰息，fire 线形吐息；#1 龙王焰袭是 empower，避开）
            //   槽3 借：`S07_A02`（新库 #2 龙王震踏是 slash 物理）→ **`S07_A08a`**（#8 fire，保火焰砸伤类型）
            Put("S07", B("S07_A04a", "青焰斩"), B("S07_A08a", "青焰吐息"),
                M("S07_obstacle", "陨石雨"), B("S07_A09a", "龙尾扫"), M("S07_meteor", "陨石天降", "S07_A08a"));

            // S08 冰霜之王（m16 S08 立项，FrozenKing_p3 满配 8 招原版对齐；尘四裁决在案）：
            //   左键 锁链砸击（走 CSV 计划 `S08_A02a` 冰拳的 damage 块：1 跳）+ 原版砸击命中演出；
            //   右键 双横扫（机制位 PierceArea 扇形 90°/10m，clip 2 跳；CD 3s = 重击节奏）；
            //   槽1 锁链旋风（自身球形 r8.5，2 跳）/ 槽2 冰刺雨（Volley，路线 B 自管撒布 20 发）/
            //   槽3 召触手（Summon，真单位 Tendril×9）/ 槽4 拳震（球形 r8.5，3 跳）/
            //   槽5 锁链乱舞（锥 80°/5m，4 跳）/ 槽6 锁链冲撞（锥 70°/10m，1 跳）。
            // **CSV 行 `S08_A01..A09` 一字不改**（仍是常态魂技真源，本波只改绑真身槽）——
            // 借用关系：只消费借用行的 damage 块，delivery/targeting 被各机制档取代。
            // 【S 系落库波】六个借用常量逐条：
            //   旋风 `S08_A08` → `S08_A08a`（#8 霜王冰息 frost，原样加 a；#8 是 frost damage 行）
            //   双横扫 / 乱舞 `S08_A01` → **`S08_A08a`**（#1 霜王冰袭是 empower，避开；乱舞/双横扫常量均 A08a）
            //   拳震 `S08_A07` → **`S08_A02a`**（#7 霜王碎骨是 empower，避开）
            //   冰刺雨 `S08_A06` → **`S08_A08a`**（#6 霜王嗜血只有 apply_buff，无伤害块）
            //   冲撞 / 左键 `S08_A02` → `S08_A02a`（#2 霜王震踏，原样加 a）
            Put6("S08", B(FrozenKingSkillRules.ChainSlamSkillId, FrozenKingSkillRules.ChainSlamActionName),
                M(FrozenKingSkillRules.SweepMechanicKey, FrozenKingSkillRules.SweepActionName, FrozenKingSkillRules.SweepBorrowSkillId),
                M(FrozenKingSkillRules.WhirlMechanicKey, FrozenKingSkillRules.WhirlActionName, FrozenKingSkillRules.WhirlBorrowSkillId),
                M(FrozenKingSkillRules.SpikeRainMechanicKey, FrozenKingSkillRules.SpikeRainActionName, FrozenKingSkillRules.SpikeBorrowSkillId),
                M(FrozenKingSkillRules.SummonTendrilMechanicKey, FrozenKingSkillRules.SummonTendrilActionName),
                M(FrozenKingSkillRules.PunchMechanicKey, FrozenKingSkillRules.PunchActionName, FrozenKingSkillRules.PunchBorrowSkillId),
                M(FrozenKingSkillRules.FlurryMechanicKey, FrozenKingSkillRules.FlurryActionName, FrozenKingSkillRules.FlurryBorrowSkillId),
                M(FrozenKingSkillRules.RushMechanicKey, FrozenKingSkillRules.RushActionName, FrozenKingSkillRules.RushBorrowSkillId));

            return m;
        }
    }
}
