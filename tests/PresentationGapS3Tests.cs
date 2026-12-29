using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 表现表修复波 · S3「31 条缺口补齐」的数据内容锁（3 例）
    //
    // 背景（规格 `presentation-fix-spec.md` §0 第 2 条 / §8-S3，尘裁决 D5「31 条全补」）：
    //   内置库 515 条的 id ∩ 旧表现表 1009 行 = 0；剥掉末尾变体字母后可覆盖 484 条，
    //   剩 **31 条**（W01/02/03 槽 10-12 的 12 条 + W19/20/21 槽 10-12 与 W16 槽 10 的 13 条 + `SHARED_*` 6 条）
    //   在任何键形态下都查不到表现行 ⇒ 它们的动作/预设**只能**来自 def 自身。
    //   本片把这 31 条的 def 侧表现值补齐（`anim_spec` 全 31 条、`vfx_preset` 仅 `SHARED_*` 6 条）。
    //
    // 为什么必须有这三条锁（不是「测试覆盖率」而是「这一片会怎样静默出错」）：
    //   ① 漏改一条 ⇒ 全量 xUnit 只有 F6 黄码登记簿可能抖，而 `anim_spec` 空串**不进任何 lint**；
    //   ② `anim_spec` 映射写错（赋能写成 gpower、选点写成 swing_sledge）⇒ 动作照样能播，只是播错，
    //      任何「非空/可解析/在动作基线内」的门都绿；
    //   ③ `SHARED_*` 预设写错（`seal` ↔ `support` 互换）⇒ 观感错一整族，同样零红。
    //   三条锁分别钉：覆盖率（谁漏了）、按投送形态的取值（写错了）、共享哨兵的精确四元组（写串了）。
    //
    // 与既有门的分工（不重复断言）：
    //   · 动作名是否在 Animator 基线内 → `SkillBaselineGateTests.Builtin_IdShapeAndCrossCheck` ⑤；
    //   · 单条 lint 零红 / 黄码登记 → 同文件 F2 / F6；整库编译 → F5；
    //   · 本文件只断言「这 31 条今天长什么样」+「覆盖率的唯一定义式」。
    // ============================================================================================
    public sealed class PresentationGapS3Tests
    {
        // ------------------------------------------------------------------------------------------
        // 缺口名单（31 条）—— 逐条登记而不是现算：现算只能证明「今天算出来是这些」，
        // 登记下来才能证明「作者认定要补的就是这些」。现算结果与登记名单必须相等（见 L3 第一段）。
        // 分组来源：W01/02/03 槽 10-12（12）+ W19/20/21 槽 10-12（12）+ W16 槽 10（1）+ SHARED_*（6）。
        // ------------------------------------------------------------------------------------------
        private static readonly string[] Gap31Ids =
        {
            // ---- W01/W02/W03 槽 10-12（附魔/太虚）----
            "W01_A10a", "W01_A10b", "W01_A11a", "W01_A11b", "W01_A12a", "W01_A12b",
            "W02_A10a", "W02_A10b",
            "W03_A10a", "W03_A10b", "W03_A11a", "W03_A11b",
            // ---- W19/W20/W21 槽 10-12（本片施工时已达标，锁的是「不许退化」）----
            "W19_A10a", "W19_A10b", "W19_A11a", "W19_A11b", "W19_A12a", "W19_A12b",
            "W20_A10a", "W20_A10b",
            "W21_A10a", "W21_A10b", "W21_A11a", "W21_A11b",
            // ---- W16 槽 10（世界钩子「修复」，同属第 13 条 W 缺口）----
            "W16_A10a",
            // ---- 共享哨兵 6 条 ----
            "SHARED_BLINK", "SHARED_WARCRY", "SHARED_HASTE", "SHARED_CASTLE", "SHARED_CLEANSE", "SHARED_TAUNT"
        };

        // `SHARED_*` 六条的**精确四元组**（尘裁决 D5 + 预设取值：WARCRY→seal / HASTE→support /
        // CASTLE→shield / CLEANSE→heal / TAUNT→cone）。
        //
        // 【表现层归零波 · def 侧补完 2026-12-07】四条 `anim_spec` 由 `swing_sledge` / `gpower` → `none`：
        // 这四条是零伤害的功能/buff 团队技，播「双手重击 / 大锤」会在攻击帧派发真实 Attack
        // （按技能键施放却白挥一刀）⇒ 尘判定归零。预设 / 色 / 缩放三格仍是原裁决 D5 的值，一格未动
        // （本片只动 anim 面，四元组依旧逐字段全等，不断言任何一格为“允许任意值”）。
        //
        // 【动作分类波 2026-12-07】anim 列按七类表全量重算（判定只看 delivery + targeting，不看有没有伤害）：
        //   BLINK  `dodge;dash:8`  → `emote_challenge;seg:0,0.5`（dash_move + self ⇒ 自我强化）
        //   HASTE  `none`          → `emote_challenge;seg:0,0.5`（instant + self ⇒ 自我强化）
        //   CASTLE `dodge;dash:12` → `none`（dash_move 不参与分类，按 targeting：allies_radius ⇒ none）
        //   WARCRY / CLEANSE / TAUNT 仍为 `none`（enemy_circle_self / allies_radius ⇒ none），值不变。
        //
        // 【两类补漏 2026-12-07】BLINK 再翻一档：`emote_challenge;seg:0,0.5` → **`dodge`**（dash_move 已单独成档；
        // 它是 self 且非 allies_radius ⇒ 落 dodge）。CASTLE 不动（dash_move + allies_radius 是那 2 条豁免，恒 none）。
        // 三格预设/色/缩放依旧逐字段全等。
        private static readonly Dictionary<string, string[]> SharedLocked = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            //                          anim_spec                    vfx_preset  vfx_color   vfx_scale(字符串化)
            { "SHARED_BLINK",  new[] { "dodge",                    "dash",    "#FFFFFF", "1"    } },
            { "SHARED_WARCRY", new[] { "none",                    "seal",    "",        "1"    } },
            { "SHARED_HASTE",  new[] { "emote_challenge;seg:0,0.5", "support", "",        "1"    } },
            // 批 A（C 波数据 sketch 落库，2026-12-07）：SHARED_CASTLE 由 instant+self 改 dash_move+allies_radius；
            // 动作列按七类表重算后为 none（dash_move 本身不进分类分支，落 targeting=allies_radius ⇒ none）；
            // 预设三元组（shield / 空色 / 1.0）仍是原裁决 D5 的值，一格未动。
            { "SHARED_CASTLE", new[] { "none",                    "shield",  "",        "1"    } },
            { "SHARED_CLEANSE",new[] { "none",                    "heal",    "",        "1"    } },
            { "SHARED_TAUNT",  new[] { "none",                    "cone",    "",        "1"    } }
        };

        /// <summary>
        /// ~~表现层归零波 · def 侧补完（2026-12-07）：缺口集里被钉成显式 <c>none</c> 的 5 条。~~
        /// <para>
        /// 【动作分类波 2026-12-07：本特例集**已退役**】七类动作表（<see cref="ExpectedAnimByShape"/>）现在对**全库 506 条 active**
        /// 逐条给出期望值，包括原先挂在这张表里的 5 条 —— 它们的新值全部由判据自己推出，不再需要逐条开特例：
        /// W16_A10a（instant + world_terrain ⇒ <c>staff_summon</c>）、SHARED_HASTE（instant + self ⇒ <c>emote_challenge;seg:0,0.5</c>）、
        /// SHARED_WARCRY / SHARED_CLEANSE / SHARED_TAUNT（instant + enemy_circle_self / allies_radius ⇒ <c>none</c>）。
        /// 退役不是放宽：特例消失后这 5 条与另 26 条走**同一条**判据，且判据本身从「31 条缺口」扩到「506 条全量」。
        /// </para>
        /// </summary>

        // ============================================================================================
        // L1：`anim_spec` 覆盖率 —— 【2026-12-24 器武魂音效批翻面】缺口已由 19 条表现行闭合
        // ============================================================================================
        // 旧口径（S3 时代）：31 条 active 查不到表现行，所以要求它们必须从 def 拿到动作。
        // 新口径（器武魂音效批）：13 条 W 槽 10~12/槽 10（基行）+ 6 条 SHARED_* 已补表现行 ⇒ 无行 active 恒 0 条；
        // 同时保留负控，并把「历史上 31 条缺口 id 现在都能查到行」逐条锁住（防数据回退成无行）。
        [Fact]
        public void NoRowSkill_AlwaysHasAnimSpec()
        {
            // 负控（防空转）：判据必须能把一条空 anim_spec 的 active 认成「未覆盖」。
            Assert.False(AnimSpecFilled(new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "dd_s3_probe_empty", AnimSpec = "" }),
                "负控失效：判据把空 anim_spec 的 active 也认成已覆盖，本用例什么都没证明");
            Assert.True(AnimSpecFilled(new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "dd_s3_probe_none", AnimSpec = "none" }),
                "负控失效：判据不认显式 none —— 本片 10 条赋能技用的正是 none，会假红");

            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            HashSet<string> rowIds = LoadPresentationRowIds();
            var noRow = new List<string>();
            for (var i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def.Kind != SkillDefKind.Active) continue; // 9 条 W22_P* 无表现字段（被动不进本口径）
                if (rowIds.Contains(def.SkillId) || rowIds.Contains(StripVariantSuffix(def.SkillId))) continue;
                noRow.Add(def.SkillId);
            }

            // 【2026-12-24 器武魂音效批】31 条缺口由 19 条表现行闭合 ⇒ 无行 active 恒 0 条（旧值 31）。
            Assert.True(noRow.Count == 0,
                "器武魂音效批后仍存在查不到表现行的 active 技能（应为 0 条）：" + string.Join(" / ", noRow.ToArray()));

            // 历史上 31 条缺口 id 逐条复核：现在必须能查到表现行（W 变体 → 剥后缀基行；SHARED_* → 直查）。
            var uncovered = new List<string>();
            for (var i = 0; i < Gap31Ids.Length; i++)
            {
                string id = Gap31Ids[i];
                if (!rowIds.Contains(id) && !rowIds.Contains(StripVariantSuffix(id))) uncovered.Add(id);
            }
            Assert.True(uncovered.Count == 0,
                "历史 31 条缺口 id 仍有未覆盖：" + string.Join(" / ", uncovered.ToArray()));
        }

        // ============================================================================================
        // L2：`vfx_preset` 值域 + `SHARED_*` 六条精确四元组
        // ============================================================================================
        // 两段：
        //   ① 值域：全库每条 `vfx_preset` 非空时必须命中 `PresentationResourceCatalog.VfxPresetNames`（24 名）。
        //      批 B · 件 4 销账：`support` 已尾插进候选表（S3 时期它是靠本用例的显式豁免放行的兜底暗名），
        //      本波按当时的承诺删掉豁免分支——值域判定不再对任何名字开口。
        //   ② 六条共享哨兵的 anim/preset/color/scale 逐字段相等（写串一格就红）。
        [Fact]
        public void SharedSentinel_VfxPreset_ValueDomain_Locked()
        {
            // 负控：值域判据必须能拒一个不存在的预设名。
            Assert.True(FirstUnknownPreset(new[] { "dd_s3_bogus_preset" }) == "dd_s3_bogus_preset",
                "负控失效：值域判据把不存在的预设名也认了");
            Assert.Null(FirstUnknownPreset(new[] { "seal", "support", "dash", "rain" }));
            // 批 B · 件 4：support 已进候选表 ⇒ 豁免删除后仍应被认出（沿用旧用例的提示语，改成正向断言）
            Assert.True(PresentationResourceCatalog.IsKnownVfxPreset("support"),
                "support 必须在 VfxPresetNames 里（全库 61 条表现行用它，S3 挂账已销）");

            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            var byId = IndexById(defs);

            // ① 全库值域
            var presets = new List<string>();
            for (var i = 0; i < defs.Count; i++) presets.Add(defs[i].VfxPreset ?? "");
            string bad = FirstUnknownPreset(presets);
            Assert.Null(bad);

            // ② 六条精确四元组
            foreach (KeyValuePair<string, string[]> kv in SharedLocked)
            {
                SkillDefV3 def;
                Assert.True(byId.TryGetValue(kv.Key, out def), "内置库找不到共享哨兵：" + kv.Key);
                Assert.Equal(kv.Value[0], def.AnimSpec ?? "");
                Assert.Equal(kv.Value[1], def.VfxPreset ?? "");
                Assert.Equal(kv.Value[2], def.VfxColor ?? "");
                Assert.Equal(kv.Value[3], def.VfxScale.ToString("0.###", CultureInfo.InvariantCulture));
                // 共享哨兵的 id 形态（`SHARED_` 前缀）与「现在必须有表现行」由 L3 覆盖，此处不重复。
            }
        }

        // ============================================================================================
        // L3：缺口集恒等于这 31 条（现已闭合）+ 动作按动作分类表取值
        // ============================================================================================
        // 【2026-12-24 器武魂音效批】31 条已各自拿到表现行（13 条 W 基行 + 6 条 SHARED_*），
        // 旧断言「它们确实没有表现行」按新口径翻转成「它们确实都有表现行，且命中基 ID 集合 == 19」。
        // 动作分类表本身（只看 delivery + targeting）与 def 侧 anim_spec 一字未动：仍对全库 578 条 active 逐条全等。
        // 判据（尘 2026-12-07 拍板的动作分类表，两类补漏后共 11 档；只看 delivery + targeting，不看有无伤害、不看载荷类型；
        // 自上而下命中即停）：
        //  1 delivery=empower           → none                     （赋能：强化自身，无动作）
        //  2 delivery=reactive_window     → block:0.8;swing_longsword1（格挡反击：先摆格挡 0.8s 再真挥一剑）
        //  3 delivery=dash_move（allies_radius 除外）→ dodge      （位移：原版翻滚，不带 dash:）
        //  4 targeting=enemy_circle_point → emote_point            （远程选点）
        //  5 targeting=enemy_circle_self  → none                     （自我范围）
        //  6 targeting=allies_radius      → none                     （友方范围：圆心是自己，并入自我范围）
        //  7 targeting=enemy_line         → emote_thumbsup           （吐息：唯一的前方直线类型）
        //  8 targeting=enemy_front_single → emote_point            （单体选择）
        //  9 targeting=world_terrain      → staff_summon           （地形选点）
        //  10 targeting=self               → emote_challenge;seg:0,0.5（自我强化，只播前半截）
        //  11 其它/空                    → none                     （兜底）
        // 为何两类必须排在 targeting 分支之前：它们各自 4 条 / 15 条全是 self 或 enemy_*_point，
        // 若按 targeting 先判会掉进 10 / 4 / 8 号档（旧值正是 emote_challenge / emote_point）。
        // 规则自证：本函数同时对**全库 578 条 active** 逐条全等（④ 段），不是只为这 31 条定制的同义反复。
        [Fact]
        public void Gap31_NoPresentationRow_AndAnimFollowsShape()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            var byId = IndexById(defs);
            HashSet<string> rowIds = LoadPresentationRowIds();

            // ① 现算的缺口集（直查 + 剥变体后缀两种命法都 miss）必须为空：旧值 = 登记的 31 条
            // [规格同步 · 2026-12-25 条件型被动扩充批] v4-only 条件被动（480 条，四表 CSV 红线冻结、无表现行）单独归账：
            // 判定 = Passive 且剥后缀基 id 不在 CSV 被动表主键里 ⇒ 允许无表现行（运行期回落 def 缺省/静音），单独锁 480 条。
            var derived = new List<string>();
            var v4OnlyPassives = new List<string>();
            var csvPassiveIds = LoadPassiveCsvIds();
            for (var i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (rowIds.Contains(def.SkillId) || rowIds.Contains(StripVariantSuffix(def.SkillId))) continue;
                if (def.Kind == SkillDefKind.Passive && !csvPassiveIds.Contains(StripVariantSuffix(def.SkillId)))
                {
                    v4OnlyPassives.Add(def.SkillId);
                    continue;
                }
                derived.Add(def.SkillId);
            }
            derived.Sort(StringComparer.Ordinal);
            Assert.True(derived.Count == 0,
                "器武魂音效批后不应再有查不到表现行的 v4 定义（旧缺口 31 条）：" + string.Join(" / ", derived.ToArray()));
            Assert.Equal(480, v4OnlyPassives.Count);   // 新增条件被动 480 条（v4-only）无表现行
            Assert.Equal(31, Gap31Ids.Length);

            // ② 名单内每一条现在都必须能查到表现行；命中的基行集合必须精确 == 19 个基 ID（防空集/防多接）
            var expectedBases = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < Gap31Ids.Length; i++)
            {
                string id = Gap31Ids[i];
                string stripped = StripVariantSuffix(id);
                bool direct = rowIds.Contains(id);
                bool viaStrip = rowIds.Contains(stripped);
                Assert.True(direct || viaStrip, id + " 在表现表里仍查不到行（器武魂音效批未闭合）");
                expectedBases.Add(direct ? id : stripped);
            }
            Assert.Equal(19, expectedBases.Count);
            foreach (string b in expectedBases)
            {
                Assert.True(rowIds.Contains(b), "应命中的表现基行不在表内：" + b);
            }

            // ③ 按形态取值（动作分类波后：31 条全部由七类表推出，无任何逐条特例）
            for (var i = 0; i < Gap31Ids.Length; i++)
            {
                SkillDefV3 def;
                Assert.True(byId.TryGetValue(Gap31Ids[i], out def), "内置库找不到缺口条目：" + Gap31Ids[i]);
                Assert.Equal(ExpectedAnimByShape(def), def.AnimSpec ?? "");
            }

            // ④ 规则自证（动作分类波：判据对全库 506 条 active 逐条全等，不再只证 31 条）
            var gaps = new HashSet<string>(Gap31Ids, StringComparer.Ordinal);
            var byAnim = new Dictionary<string, int>(StringComparer.Ordinal);
            var active = 0;
            var passiveWithAnim = new List<string>();
            for (var i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                string anim = def.AnimSpec ?? "";
                if (def.Kind != SkillDefKind.Active)
                {
                    // 被动 504 条不在七类表范围内：一条都不得写动作（写了 = 本波越界改被动）
                    if (!string.IsNullOrEmpty(anim)) passiveWithAnim.Add(def.SkillId + "(\"" + anim + "\")");
                    continue;
                }
                active++;
                // 全量全等：任何一条 active 偏离七类表即红（含缺口 31 条，含原先开特例的 5 条）
                Assert.Equal(ExpectedAnimByShape(def), anim);
                int n;
                byAnim.TryGetValue(anim, out n);
                byAnim[anim] = n + 1;
            }
            Assert.Equal(578, active);    // S 系 72 条落库后：506 + 72
            Assert.True(passiveWithAnim.Count == 0,
                "被动定义不得写 anim_spec（本波只动 active 506 条）：" + string.Join(" / ", passiveWithAnim.ToArray()));

            // 动作字面量的条数锁（判据里每个非 none 档 + none 档）：与
            // PresentationResolveRulesTests.Golden_ActionDistribution_NoDrift（320/762）同源、不同切面。
            // 【两类补漏 2026-12-07：206/71 → 190/68，新增 dodge 15 / block 4】
            //   emote_challenge 206 → 190：−4（reactive_window 全转 block）−12（dash_move+self 转 dodge）
            //   emote_point     71 → 68：−3（dash_move + enemy_circle_point / enemy_front_single 转 dodge）
            // 非 none 合计仍是 320（旧值 4 条 challenge + 15 条 challenge/point 只是换档，没有一条从 none 翻上来）。
            // 【数据级缺口清零批 2026-12-08：challenge 190 → 189，none 258 → 259，唯一的位移 = W05_A05a 缴械
            //   由 `instant + self` 改 `empower`（开关承载真减速载荷）⇒ 七类动作表把它归到 empower = none 档。
            //   非 none 合计 320 → 319（动作分类表推出来的，不是拍脑袋调数）。】
            // 【小机制片 A 2026-12-08：challenge 189 → 190，none 259 → 258，唯一的位移 = W08_A02a 连弩
            //   由 `empower`（占位）改 `instant + self`（真间隔豁免 buff）⇒ 七类动作表把它从 none 档挪进 self 档。
            //   非 none 合计 319 → 320（同样是动作分类表推出来的）。】
            // 非 none 六档合计 = 320（与金标闸 hasAction 同值）；全量合计 = 578
            // 【元素转换片 2026-12-08（P0-3）：challenge 189 → **203**，none 259 → **245**，非 none 319 → **333**】
            // 唯一位移 = 14 条元素技（W04_A09b/d、W05_A09b/d、W01_A10a/b、W02_A09a/b、W02_A10a/b、W03_A10a/b、
            // W03_A11a/b）由 empower 改 instant（`targeting` 一直是 self）⇒ 按七类表从 none 档翻到
            // `emote_challenge;seg:0,0.5` 档，**数据侧 anim_spec 同步改成该字面量**（不然本用例 ③/④ 会红：
            // 七类表对全库 active 逐条全等，不许留「无行 + none」的特例）。
            // 动作表本身一字未改（仍是「只看 targeting + delivery」），所以这是数据跟着判据走，不是判据放宽。
            // 非 none 六档合计 = 333（与金标闸 hasAction 同值）；全量合计 = 578
            // 【合并 2026-12-08：A(+1 challenge) + 元素转换(+14 challenge) 叠加 ⇒ challenge 189 → **204**，none 259 → **244**，非 none 319 → **334**。】
            Assert.Equal(204, CountOf(byAnim, "emote_challenge;seg:0,0.5"));   // self 204（含原特例 SHARED_HASTE）
            Assert.Equal(68, CountOf(byAnim, "emote_point"));                  // 远程选点 62 + 单体 6（实测 targeting 分解）
            Assert.Equal(36, CountOf(byAnim, "emote_thumbsup"));               // 吐息（enemy_line）
            Assert.Equal(7, CountOf(byAnim, "staff_summon"));                  // 地形（含原特例 W16_A10a）
            Assert.Equal(244, CountOf(byAnim, "none"));                        // 赋能 140 + 自我范围 52 + 友方范围 52（实测，含 W05_A05a；连弩与 14 条元素技离开本档）
            Assert.Equal(15, CountOf(byAnim, "dodge"));                        // 位移（dash_move 去掉 2 条 allies_radius）
            Assert.Equal(4, CountOf(byAnim, "block:0.8;swing_longsword1"));    // 格挡反击（reactive_window）
            // 非 none 六档合计 = 334（与金标闸 hasAction 同值）；全量合计 = 578
            Assert.Equal(334, 204 + 68 + 36 + 7 + 15 + 4);
            Assert.Equal(578, 204 + 68 + 36 + 7 + 15 + 4 + 244);
            // 归零残留判据：动作分类表里再无 `dodge;dash:*`（旧 S3「同投送形态同一动作」口径的唯一残影）。
            // 两类补漏写的是**裸 `dodge`**（无 dash:），与本判据不冲突；本条继续兜住旧口径回湖。
            foreach (KeyValuePair<string, int> kv in byAnim)
            {
                Assert.False(kv.Key.StartsWith("dodge;dash:", StringComparison.Ordinal),
                    "active 仍有 dodge;dash:* 动作（动作分类表不产这个值）：" + kv.Key);
            }
            // 缺口 31 条必须在上述全量循环里被覆盖到（防空转）
            Assert.Equal(31, gaps.Count);
        }

        private static int CountOf(Dictionary<string, int> map, string key)
        {
            int n;
            return map.TryGetValue(key, out n) ? n : 0;
        }

        // ============================================================================================
        // 判据 / 读取（全部单源：文件名取 CoreTableCatalog，解析取 SkillBaselineFile）
        // ============================================================================================

        /// <summary>S3 的「已覆盖」定义式：非空且可被动作解析器认出形状（显式 none 也算已覆盖）。</summary>
        private static bool AnimSpecFilled(SkillDefV3 def)
        {
            if (def == null) return false;
            string anim = (def.AnimSpec ?? "").Trim();
            if (anim.Length == 0) return false;
            DdActionSpec spec = SkillActionParser.Parse(anim);
            return spec.HasAny; // none → ExplicitNone → HasAny=true（「明确不播」是作者意图，算已覆盖）
        }

        /// <summary>
        /// 七类动作表的唯一判据：投送 / 目标形态 → 动作字面量。**顺序敏感**（自上而下命中即停）。
        /// 尘 2026-12-07 拍板：只看 targeting + delivery，不看有无伤害、不看载荷类型。
        /// <para>
        /// 为何赋能必须排第一：赋能技的 targeting 一律是 self，若先判 targeting 会掉进
        /// <c>emote_challenge;seg:0,0.5</c> 分支（而运行时 <c>SkillPrimitiveRunner.PlayPresentation</c> 的
        /// <c>empowerNoAnim</c> 本就整段跳过动画，写 none 才与运行时一致）。
        /// 【两类补漏 2026-12-07：<c>dash_move</c> 已进入分类】旧口径「dash_move 不进分类、动作按 targeting 走」
        /// 漏了位移本身该有的动作：15 条位移技原先拿的是 targeting 档的 <c>emote_challenge</c> / <c>emote_point</c>
        /// （站桩摆姿态，位移过程零动作）。现单独成档 ⇒ <c>dodge</c>；仍保留 SHARED_CASTLE / W18_A08a
        /// 这两条 <c>dash_move + allies_radius</c> 走 none（闪现到队友旁 / 换位不需要动作）。
        /// </para>
        /// </summary>
        /// <summary>v4 的「友军范围」语义载体：target_params.creature_filter=friendly。</summary>
        private static bool HasFriendlyFilter(SkillDefV3 def)
        {
            if (def.TargetParams == null) return false;
            string filter;
            return def.TargetParams.TryGetValue("creature_filter", out filter)
                && string.Equals(filter, "friendly", StringComparison.Ordinal);
        }

        private static string ExpectedAnimByShape(SkillDefV3 def)
        {
            if (def.Delivery == SkillDelivery.Empower) return "none";
            // 格挡反击：block:0.8 只 SetBool("blocking") 摆姿态（无减伤/无判定），随后 swing_longsword1 触一次真实挥击。
            // 片 B6-a（乙案）：受击不再占投送枚举槽 —— 载体 Kind 变成作者载体（本库 4 行全是 instant），
            // 受击语义住在 delivery_params.reactive_window=="1"（与 DeliveryPlan.IsReactive 同口径：
            // legacy 枚举 ReactiveWindow 或 修饰键字面 "1"）。数据里的 anim_spec 一字未动 ⇒ 判据必须同样认修饰键。
            if (IsReactiveShape(def)) return "block:0.8;swing_longsword1";
            // 位移：裸 dodge（原版翻滚），**不带 dash:** —— 位移由投送层负责，写 dash: 会叠加第二段位移。
            // allies_radius 两条（W18_A08a 援护 / SHARED_CASTLE 王车易位）不开动作：闪现到队友旁 / 与队友换位无动作语义，
            // 故此处只排除、不吞掉它们 —— 它们继续走下面的 allies_radius ⇒ none 分支。
            // 片 4a-2 搬库：v4 把「友军范围」重定义为 enemy_circle_self + target_params.creature_filter=friendly
            // ⇒ 排除判据要认**语义**（friendly 过滤）而不只是旧 wire 值 allies_radius，否则两条友军位移
            // （W18_A08a 援护 / SHARED_CASTLE 王车易位）会掉进 dodge 档，与数据里的 none 打架。
            bool allyDash = def.Delivery == SkillDelivery.DashMove
                && (def.Targeting == SkillTargeting.AlliesRadius || HasFriendlyFilter(def));
            if (def.Delivery == SkillDelivery.DashMove && !allyDash) return "dodge";
            if (def.Targeting == SkillTargeting.EnemyCirclePoint) return "emote_point";
            if (def.Targeting == SkillTargeting.EnemyCircleSelf) return "none";
            if (def.Targeting == SkillTargeting.AlliesRadius) return "none";
            if (def.Targeting == SkillTargeting.EnemyLine) return "emote_thumbsup";
            if (def.Targeting == SkillTargeting.EnemyFrontSingle) return "emote_point";
            if (def.Targeting == SkillTargeting.WorldTerrain) return "staff_summon";
            if (def.Targeting == SkillTargeting.Self) return "emote_challenge;seg:0,0.5";
            return "none"; // 兜底：其它 / 空
        }

        /// <summary>
        /// 受击判别（只供本测试的形态表使用）：legacy 载体枚举 **或** `delivery_params.reactive_window == "1"`。
        /// 与 `DeliveryPlan.IsReactive` 同一口径（flag 族只认字面 "1"，写 "true" 会静默读假）。
        /// </summary>
        private static bool IsReactiveShape(SkillDefV3 def)
        {
            if (def.Delivery == SkillDelivery.ReactiveWindow) return true;
            string raw;
            return def.DeliveryParams != null
                   && def.DeliveryParams.TryGetValue(SkillReactiveRules.ReactiveWindowParamKey, out raw)
                   && string.Equals(raw == null ? null : raw.Trim(), "1", StringComparison.Ordinal);
        }

        /// <summary>值域判据：空串合法（=未选，走推断）；否则必须命中候选表全部 24 名（不再对任何名字开豁免）。</summary>
        private static string FirstUnknownPreset(IReadOnlyList<string> presets)
        {
            for (var i = 0; i < presets.Count; i++)
            {
                string p = (presets[i] ?? "").Trim();
                if (p.Length == 0) continue;
                if (!PresentationResourceCatalog.IsKnownVfxPreset(p)) return p;
            }
            return null;
        }

        /// <summary>
        /// 剥末尾变体字母（`W01_A01a` → `W01_A01`；`SHARED_BLINK` / 大写结尾不动）。
        /// ⚠ 这是**测试侧**的缺口集推导口径（规格 §0 第 2 条）。S2 会把生产实现的单一真源收口到
        /// `SkillIdFormat.PresentationKeyCandidates`；届时本测试应改调该 API 并删掉本方法（避免第二份判据）。
        /// </summary>
        private static string StripVariantSuffix(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            return Regex.Replace(id, "[a-z]+$", "");
        }

        private static Dictionary<string, SkillDefV3> IndexById(IReadOnlyList<SkillDefV3> defs)
        {
            var map = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);
            for (var i = 0; i < defs.Count; i++)
            {
                if (!map.ContainsKey(defs[i].SkillId)) map[defs[i].SkillId] = defs[i];
            }
            return map;
        }

        /// <summary>表现表行 id 集合（文件名取 CoreTableCatalog 真源，第一列 `skill_id`）。</summary>
        private static HashSet<string> LoadPresentationRowIds()
        {
            string path = Path.Combine(RepoRoot(), "data", "skill_presentation.csv");
            Assert.True(File.Exists(path), "找不到表现表：" + path);
            string text = File.ReadAllText(path, new UTF8Encoding(false));
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0) continue;
                int bar = line.IndexOf('|');
                if (bar <= 0) continue;
                string id = line.Substring(0, bar).Trim();
                if (id.Length == 0 || string.Equals(id, "skill_id", StringComparison.Ordinal)) continue;
                ids.Add(id);
            }
            Assert.Equal(1028, ids.Count); // 四表不变量：表现表 1028 行（505 主动 + 504 被动 + 19 条 v4-only 主动基行）
            return ids;
        }

        /// <summary>被动表主键集合（第一列 skill_id；2026-12-25 条件型被动扩充批：用来识别 v4-only 被动）。</summary>
        private static HashSet<string> LoadPassiveCsvIds()
        {
            string path = Path.Combine(RepoRoot(), "data", "passive_skill_defs.csv");
            Assert.True(File.Exists(path), "找不到被动表：" + path);
            string text = File.ReadAllText(path, new UTF8Encoding(false));
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0) continue;
                int bar = line.IndexOf('|');
                if (bar <= 0) continue;
                string id = line.Substring(0, bar).Trim();
                if (id.Length == 0 || string.Equals(id, "skill_id", StringComparison.Ordinal)) continue;
                ids.Add(id);
            }
            Assert.Equal(504, ids.Count);
            return ids;
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "随包内置技能库必须可整份载入，实际 status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            Assert.Equal(1562, result.Defs.Count);   // [2026-12-25 条件型被动扩充批] 1082 → 1562（+480 条 v4-only 条件被动）
            return result.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
