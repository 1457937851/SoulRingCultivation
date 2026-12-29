using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// R1c（C21 + D3 残余）：**落种/必需键/切主枚举不静默删键** 三部曲的 xUnit 契约。
    ///
    /// 背景（98b 复核）：编辑器最直接差评源是「我填的键怎么没了」——
    ///  1. `SkillForgeEditing.RebuildParamDictFor` 切主枚举时只保留种子集内的键，其余静默删除；
    ///     targeting 2 键（max_targets/offset）与 delivery 8 键（delay/charges/trigger_on_enter/
    ///     splash_radius/pierce/follow_caster/drain_per_sec/引导态 count）全部没有种子；
    ///     （退役批·R4a：`spread_deg` 键已随 CSV 改写真删，本清单 9 → 8。）
    ///     （退役批·R2b：原清单里的别名键 `traversal_mode` 已整条退役，故 10 → 9。）
    ///  2. `AddPayload` 建空块、`SetPayloadKind` 只补语义六键，**必需键**（duration/radius/resource/stat/flag/ratio）
    ///     一个都不补 ⇒ 新建的效果块让整条技能编译失败，而 lint 一句提示都没有。
    ///
    /// 本文件锁五件事：
    ///  ① 11 键 + 必需键的种子存在且值 = 旧行为缺省（逐键证据写在生产代码注释里）；
    ///  ② 用户已写的键切主枚举不再静默消失（别名策略退役批·R2b 已删，现为「种子 ∪ 保留键」两族）；
    ///  ③ 新建/切 kind 的 payload 自带必需键，且这些种子能过语法层校验（落种与校验不打架）；
    ///  ④ lint「payload 必需键缺失」报红（反断言：删掉 key 才红，补上就绿）；
    ///  ⑤ 基线零变化：种子只影响编辑器字典，505 行基线定义与 14 个模板的 lint/编译结论不变。
    /// </summary>
    public sealed class SkillForgeSeedRequiredKeysTests
    {
        private const string ActiveFile = "active_skill_defs.csv";

        /// <summary>7 键：本单要求补种/补保留的 D3 残余键（逐键逐策略断言，漏一个就红）。</summary>
        /// <remarks>退役批·R2b：别名键 `traversal_mode` 已整条退役（语法白名单摘除）；
        /// 退役批·R3a：不使用 pile 的 `max_targets` / `offset` 两键机制已删；
        /// 退役批·R4c：`pattern` / `follow_caster` 标已废弃且**写侧不再落种**（照 `inverse_target_scale` 先例，
        /// 只摘种不删白名单）⇒ 它们不需要「种子/保留」归属策略，移出本表；反向锁见
        /// <see cref="R4c_DeprecatedKeys_AreNeverSeeded_ByDefaultsOrTemplates"/>。</remarks>
        private static readonly string[] s_residualSeven =
        {
            "delay", "charges", "trigger_on_enter",                       // delivery
            "splash_radius", "pierce", "drain_per_sec",
            "count",                                                         // 引导态
        };

        // ============================================================================================
        // ① D3 残余 12 键：种子 / 保留键逐键口径
        // ============================================================================================

        [Fact]
        public void D3_SevenKeys_EachHasSeedOrCarryOverPolicy()
        {
            // 11 键必须逐键有明确归属：要么进种子（SeedParamDefaults），要么进保留键（SeedCarryOverKeys，
            // 「旧行为缺省 0 但校验拒 0」那一类）。没有归属 = 切主枚举时静默删 = 差评源。
            // （退役批·R2b：原第 12 键别名 `traversal_mode` 随别名机制退役，不再需要归属策略。）
            foreach (string key in s_residualSeven)
            {
                bool hasPolicy =
                    TargetingCovers("allies_radius", key) ||
                    TargetingCovers("enemy_line", key) ||
                    TargetingCovers("enemy_front_single", key) ||
                    DeliveryCovers("persistent_zone", key) ||
                    DeliveryCovers("projectile", key) ||
                    DeliveryCovers("channel_hold", key);
                Assert.True(hasPolicy, "7 键里的「" + key + "」既没有种子也没有保留键策略（切主枚举会被静默删）");
            }
        }

        [Fact]
        public void D3_Targeting_HasNoRetiredPileKeys()
        {
            // 退役批 R3a：不使用 pile 的 target 键（max_targets/offset/inner_radius/hover_unit/max_height_diff）
            // 机制已删 ⇒ 既不落种、也不进保留键，任何瞄准形态的候选面都不含它们。
            string[] retired = { "max_targets", "offset", "inner_radius", "hover_unit", "max_height_diff" };
            foreach (string wire in new[] { "allies_radius", "enemy_front_single", "enemy_cone", "enemy_circle_self", "enemy_circle_point", "enemy_line", "world_terrain" })
            {
                var seeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Targeting, wire);
                var carry = SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Targeting, wire);
                foreach (string key in retired)
                {
                    Assert.False(seeds.ContainsKey(key), wire + " 不该为已退役键 " + key + " 落种");
                    Assert.DoesNotContain(key, carry);
                }
            }
            // self：不接受任何参数（校验要求空字典）
            Assert.Empty(SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Targeting, "self"));
        }

        [Fact]
        public void D3_Delivery_SeedsChargesOneOnEveryParamShape()
        {
            foreach (string wire in new[] { "projectile", "chain_jump", "dash_move", "persistent_zone", "channel_hold", "reactive_window" })
            {
                var seeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, wire);
                // charges：整数键 min 1；运行时 `Charges > 0 ? Charges : 1` ⇒ 落 1 = 旧行为（docs/参数契约.md §8.3）
                Assert.Equal("1", seeds["charges"]);
            }
            // instant / empower：校验要求空字典 ⇒ 一个键都不许写
            Assert.Empty(SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "instant"));
            Assert.Empty(SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "empower"));
            Assert.Empty(SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Delivery, "instant"));
        }

        [Fact]
        public void D3_Delivery_ShapeExclusiveFlagsSeedOff()
        {
            var projectile = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "projectile");
            Assert.Equal("0", projectile["pierce"]);            // 0 = 不穿透 = 旧行为（IsFlagOn 缺省关）

            var zone = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "persistent_zone");
            Assert.Equal("0", zone["trigger_on_enter"]);        // 0 = 进不去不触发 = 旧行为
            // 区域跟随恢复批（zone-follow，2026-12-20）：`follow_caster` 已恢复现役（meta 行「跟随施法者」），
            // 落种策略同 toggle_origin = 默认关不落种（开才写 "1"）⇒ 断言不变。
            Assert.False(zone.ContainsKey(ZoneFollowRules.ParamKey), "新建 persistent_zone 默认关：不许落 follow_caster 种");
        }

        [Fact]
        public void R4c_DeprecatedKeys_AreNeverSeeded_ByDefaultsOrTemplates()
        {
            // legacy 退役批·R4c（乙：留口标已废弃）：三个投送域留口键运行期零消费（机制已随 R3a/R3b/4c-1 整删），
            // 写进定义只报黄 `legacy_key_deprecated`。写侧照 `inverse_target_scale` 先例**摘种不删白名单**
            // （白名单是冻结件历史字节能编译的前提，R4c M3 证过：摘 pattern 白名单 ⇒ 冻结件 5 行编译红）。
            // 本锁钉「出厂不再自带它们」：种子、保留键、可添加候选、模板种子四条路都不许再落，且模板 lint 零黄。
            // 区域跟随恢复批（zone-follow）：`follow_caster` 已恢复现役，从废弃留口清单摘除；仍不落种（默认关）。
            string[] retired =
            {
                RetiredLegacyDeliveryKeys.Pattern, RetiredLegacyDeliveryKeys.InverseTargetScale
            };

            foreach (string wire in SkillV2Enums.DeliveryNames)
            {
                var seeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, wire);
                var carry = SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Delivery, wire);
                var candidates = SkillForgeEditing.SeedParamKeys(SkillForgeCardKind.Delivery, wire);
                foreach (string key in retired)
                {
                    Assert.False(seeds.ContainsKey(key), wire + " 的种子不该再带已废弃键 " + key);
                    Assert.DoesNotContain(key, carry);
                    Assert.DoesNotContain(key, candidates);
                }
            }

            // 模板种子（原型 14 + 模块 3）同口径；并跑一遍 lint 确证「新建/套模板不再出厂黄」
            var templates = new List<SkillTemplate>(SkillDefV3TemplateSeeds.BuildArchetypes());
            templates.AddRange(SkillDefV3TemplateSeeds.BuildModuleTemplates());
            Assert.NotEmpty(templates);
            foreach (var template in templates)
            {
                SkillDefV3 def = template.Definition;
                if (def == null) continue;
                foreach (string key in retired)
                {
                    Assert.False(def.DeliveryParams != null && def.DeliveryParams.ContainsKey(key),
                        template.Id + " 的模板种子不该再落已废弃键 " + key);
                }
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                    i => i.Code == SkillDefV3Lint.YLegacyKeyDeprecated);
            }
        }

        [Fact]
        public void D3_Delivery_ChannelHoldCountIsCarryOverNotSeed()
        {
            // 28 单 C36（F3 方案 A）改口径：引导态 count **不再落种**。
            // 它不是形态级消费（读 count 的钩子有哪些 = SkillParamRules.IsDeliveryCountConsumedBy
            // 一处单源，此处不抄名单；通用 DdPrimitiveChannel 全文件不读 Delivery.Count），
            // 旧种子 count=12 会让每张新建引导卡都带一个「只有配钩子才有用」的键，lint 黄随之出厂。
            // 现口径：玩家写过就留（保留键）、没写不补，要配读 count 的钩子时自行添加（列表见 docs §5）；运行时缺省不变（未写 = 上限 12 把）。
            var seeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "channel_hold");
            Assert.False(seeds.ContainsKey("count"), "新建 channel_hold 不许出厂自带 count");
            Assert.Contains("count", SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Delivery, "channel_hold"));
            // 保留键不能落种，但必须能被手动添加（SeedParamKeys = 种子键 ∪ 保留键）
            Assert.Contains("count", SkillForgeEditing.SeedParamKeys(SkillForgeCardKind.Delivery, "channel_hold"));
            // 运行时缺省单源不变：没写 count ⇒ 齐射走 OrbitVolleyRules.MaxVolleyCount
            Assert.Equal(OrbitVolleyRules.MaxVolleyCount, OrbitVolleyRules.ClampVolleyCount(OrbitVolleyRules.MaxVolleyCount));
        }

        [Fact]
        public void D3_UnsetZeroKeys_AreCarryOverNotSeeds_BecauseZeroIsIllegal()
        {
            // 这四个键的旧行为缺省是 0，但语法层把它们归进「正数键」（min > 0），落 0 会红 ⇒ 只能保留、不能落种。
            var projectileSeeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "projectile");
            var projectileCarry = SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Delivery, "projectile");
            Assert.Contains("delay", projectileCarry);
            Assert.Contains("splash_radius", projectileCarry);
            Assert.False(projectileSeeds.ContainsKey("delay"));
            Assert.False(projectileSeeds.ContainsKey("splash_radius"));

            var zoneCarry = SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Delivery, "persistent_zone");
            Assert.Contains("delay", zoneCarry);
            Assert.Contains("drain_per_sec", zoneCarry);
            Assert.False(SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "persistent_zone").ContainsKey("drain_per_sec"));

            // 形态归属锁：splash_radius 只在 projectile 保留，drain_per_sec 只在 persistent_zone
            Assert.DoesNotContain("splash_radius", zoneCarry);
            Assert.DoesNotContain("drain_per_sec", projectileCarry);

            // 「0 非法」是客观事实，不是我们猜的（这也解释了为什么不能像 hit_radius=0 那样直接落 0 哨兵）
            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile, "speed=25;delay=0", out _, out _));
            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.PersistentZone, "duration=5;drain_per_sec=0", out _, out _));
        }

        [Fact]
        public void D3_TraversalMode_IsAliasNotSeed()
        {
            // 模块组装化批 B4 翻面：规范键 mode **不再对 dash_move 落种**。
            // 旧种子 `mode=shadow_dash` 是「dash_move ≡ special_traversal」时代的产物；B4 起形态成了投送卡
            // 「自身位移」子层里的独立下拉（effect.dash.form，缺省 none = 纯位移），再落 mode 就等于
            // 给每张新建位移卡默默加上「幽影闪袭」（0.45s 无敌 + 穿怪）。mode 改为**保留键**：
            // 玩家写过就留、也能在添加行里手动加，但面板不替他选。
            Assert.False(SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "dash_move")
                .ContainsKey(TraversalRules.ModeParamKey));
            Assert.Contains(TraversalRules.ModeParamKey,
                SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Delivery, "dash_move"));
            // 退役批·R2b：别名 `traversal_mode` 已整条退役（白名单摘除 / SeedAliasCanonicalKey 删除），
            // 原「别名永不落种 + 别名→规范键映射」三条断言随机制一起退出；这里只留翻面负锁。
            const string RetiredAliasKey = "traversal_mode";
            foreach (string wire in new[] { "dash_move", "projectile", "persistent_zone", "channel_hold" })
            {
                Assert.False(SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, wire).ContainsKey(RetiredAliasKey), wire);
            }
            Assert.DoesNotContain(RetiredAliasKey, SkillParamRules.DeliveryParamKeys);
        }

        [Fact]
        public void D3_CarryOverKeysAreAddableFromAddRowCandidates()
        {
            // 保留键不能落种，但必须能被手动添加（SeedParamKeys = 种子键 ∪ 保留键），
            // 否则这些键在面板上既不会自带、也加不进来 —— 等于对玩家不存在。
            var projectile = SkillForgeEditing.SeedParamKeys(SkillForgeCardKind.Delivery, "projectile");
            Assert.Contains("delay", projectile);
            Assert.Contains("splash_radius", projectile);
            Assert.Contains("pierce", projectile);

            var zone = SkillForgeEditing.SeedParamKeys(SkillForgeCardKind.Delivery, "persistent_zone");
            Assert.Contains("delay", zone);
            Assert.Contains("drain_per_sec", zone);
            Assert.DoesNotContain("splash_radius", zone);   // 形态归属：projectile 专属键不进 zone 候选

            var aiming = SkillForgeEditing.SeedParamKeys(SkillForgeCardKind.Targeting, "enemy_cone");
            // 退役批 R3a：max_targets / offset 机制已删 ⇒ 连候选都不是（加了会被语法层拒）
            Assert.DoesNotContain("max_targets", aiming);
            Assert.DoesNotContain("offset", aiming);
            Assert.Contains("angle", aiming);

            // self 不接受任何参数 ⇒ 候选也为空（下拉里别给出会被校验拒的键）
            Assert.Empty(SkillForgeEditing.SeedParamKeys(SkillForgeCardKind.Targeting, "self"));
        }

        [Fact]
        public void R1cR4_CarryOverKeys_NoParamsDecision_SingleSourcePerShape()
        {
            // 收敛前：SeedCarryOverKeys 自己手写一份「投送 instant/empower/none + 瞄准 self/none」清单，
            // ShapeAcceptsNoParams 又写一份 —— 同语义两处各写 = 「改一边漏一边」的断环（G1 那类 bug 的温床）。
            // 本测试同时钉两层：①逐形态行为表（5 键归属不变）②源码锁（no-params 判定只剩一处）。
            foreach (string wire in SkillV2Enums.DeliveryNames)
            {
                var carry = SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Delivery, wire);
                bool noParams = wire == "instant" || wire == "empower" || wire == "none";
                if (noParams)
                {
                    // 校验要求空字典 ⇒ 一个键都不许保留（否则 lint 绿但编译失败）
                    Assert.Empty(carry);
                    continue;
                }
                // melee-qi：swing_launch 的 delivery_params 是**封闭四键集**（SkillSwingLaunchRules.ParamKeys）
                // ⇒ 保留键面同样为空：保留键会进「添加行候选」，给出一个会被语法层拒的键（delay）
                // = 玩家加得进、存不了（落种-校验打架的镜像坑）。
                if (wire == "swing_launch")
                {
                    Assert.Empty(carry);
                    continue;
                }
                Assert.Contains("delay", carry);
                Assert.Equal(wire == "projectile", carry.Contains("splash_radius"));
                Assert.Equal(wire == "persistent_zone", carry.Contains("drain_per_sec"));
                // 28 单 C36：count 的保留归属只属 channel_hold（其它形态不保留——它们要么自己落种/必需，
                // 要么根本不读；多保留一个键就是多重一条待聊黄的来源）
                Assert.Equal(wire == "channel_hold", carry.Contains("count"));
                Assert.DoesNotContain("max_targets", carry);
            }
            // 退役批 R3a：瞄准侧唯一的保留键 max_targets 已删 ⇒ 所有形态保留键面恒空
            foreach (string wire in SkillV2Enums.TargetingNames)
            {
                Assert.Empty(SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Targeting, wire));
            }
            // 无形态信息（空串/null/坏枚举）：投送侧不保留任何键；瞄准侧坏枚举仍旧保留 max_targets（=收敛前行为）
            Assert.Empty(SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Delivery, ""));
            Assert.Empty(SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Delivery, null));
            Assert.Empty(SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Delivery, "no_such_shape"));
            Assert.Empty(SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Targeting, ""));
            Assert.Empty(SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Targeting, null));
            Assert.Empty(SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Targeting, "no_such_shape"));
            // 非瞄准/投送卡种：没有保留键面
            Assert.Empty(SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Payload, "damage"));
            Assert.Empty(SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Handler, "valheim_world_hook"));

            // 源码锁：「本形态不接受任何参数」的**形态清单**只允许存在一份。
            // 【W11-W18 落库波裁决 ② 2026-12-07】清单已下沉到 `SkillParamRules.AcceptsNoDeliveryParams`
            // （语法层 + lint + 编辑器三处共用），因此本文件（编辑器）**不许再出现** instant/empower 字面量；
            // `none` 语义不同（投送阶段缺失，另一条错因）仍在编辑器侧单列 1 处。
            string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillForgeEditing.cs"));
            Assert.Equal(0, CountOf(src, "SkillDelivery.Instant"));
            Assert.Equal(0, CountOf(src, "SkillDelivery.Empower"));
            Assert.Equal(1, CountOf(src, "SkillDelivery.None"));
            Assert.Equal(1, CountOf(src, "SkillTargeting.None"));
            Assert.Contains("SkillParamRules.AcceptsNoDeliveryParams", src);
            // 同一张清单在真源处也只有一份（SkillV2Enums 的谓词定义）
            string enums = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillV2Enums.cs"));
            Assert.Equal(1, CountOf(enums, "public static bool AcceptsNoDeliveryParams("));
            // 单源入口：定义 1 处 + 调用 ≥ 2 处（SeedCarryOverKeys / RebuildParamDictFor）
            Assert.True(CountOf(src, "ShapeAcceptsNoParams") >= 3,
                "ShapeAcceptsNoParams 出现次数 < 3，疑似又各写了一份 no-params 清单");
        }

        [Fact]
        public void R1cR4_RetiredAliasNeverInAddRowCandidates_CanonicalModeIs()
        {
            // 退役批·R2b：别名 `traversal_mode` 已从语法白名单摘除 ⇒ 它连「可添加键」都不是了；
            // 规范键 mode 才是面板可添加键。负锁防后人把退役别名又塞回候选（写上去 = 未知键红）。
            const string RetiredAliasKey = "traversal_mode";
            foreach (string wire in SkillV2Enums.DeliveryNames)
            {
                Assert.DoesNotContain(RetiredAliasKey,
                    SkillForgeEditing.SeedParamKeys(SkillForgeCardKind.Delivery, wire));
            }
            Assert.Contains(TraversalRules.ModeParamKey,
                SkillForgeEditing.SeedParamKeys(SkillForgeCardKind.Delivery, "dash_move"));
        }

        [Fact]
        public void D3_Seeds_NeverFightValidation()
        {
            // 落种义务的反面：不许落校验不接受的默认值（能把定义直接写红的种子 = 比不落更糟）。
            // R2-0/F6：旧版在这里为 multi_hit 手工注入 count=3（旧种子缺必需键的绕行），于是「种子永不与校验打架」
            // 这句承诺在唯一会失败的形态上被绕过了。现已改为**正向锁**：每个形态都拿「纯种子」（不注入任何键）
            // 同时过语法解析与语法校验——种子必须自己就完整到能编译。
            foreach (string wire in SkillV2Enums.DeliveryNames)
            {
                SkillDelivery shape;
                if (!SkillV2Enums.TryParseDelivery(wire, out shape)) continue;
                var seeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, wire);
                if (seeds.Count == 0) continue;   // instant / empower / none：不接受任何投送参数

                var raw = new List<string>();
                foreach (var pair in seeds) raw.Add(pair.Key + "=" + pair.Value);
                string joined = string.Join(";", raw);

                // 语法解析（含空串哨兵 prefab=）
                Assert.True(SkillParamRules.TryParseDeliveryParams(shape, joined, out _, out string parseError),
                    wire + " 种子编译失败：" + parseError);

                // 语法校验（= 必需键齐备，运行时能加载）
                var dict = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var pair in seeds) dict[pair.Key] = pair.Value;
                Assert.True(SkillParamRules.TryValidateDeliveryParams(shape,
                    SkillParamMap.FromDictionary(dict, ""), out string validateError),
                    wire + " 种子过不了校验：" + validateError);
            }

            foreach (string wire in new[] { "allies_radius", "enemy_front_single", "enemy_cone", "enemy_circle_self", "enemy_circle_point", "enemy_line", "world_terrain" })
            {
                var seeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Targeting, wire);
                var raw = new List<string>();
                foreach (var pair in seeds) raw.Add(pair.Key + "=" + pair.Value);
                Assert.True(SkillParamRules.TryParseTargetParams(
                    ParseTargeting(wire), string.Join(";", raw), out _, out string error), wire + " 种子编译失败：" + error);
            }
        }

        // ============================================================================================
        // ② 切主枚举不静默删键（含别名策略）
        // ============================================================================================

        [Fact]
        public void Rebuild_DropsRetiredTargetKeys_AcrossTargetingSwitch()
        {
            // 退役批 R3a：max_targets 机制已删（语法白名单摘除）⇒ 旧档里残留的该键在切主枚举时必须清掉，
            // 否则带着它会「lint 绿但编译失败」（未知参数键）。
            var def = new SkillDefV3 { Delivery = SkillDelivery.Instant };
            def.TargetParams["range"] = "20";
            def.TargetParams["max_targets"] = "3";     // 旧档残留

            Assert.True(SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Targeting, "enemy_circle_self"));
            Assert.False(def.TargetParams.ContainsKey("max_targets"));
            Assert.False(def.TargetParams.ContainsKey("range"));  // 新形态不消费的键仍然清（切换的本意）
        }

        [Fact]
        public void Rebuild_KeepsUserWrittenZeroIsUnsetKeys_OnTheirOwnShape()
        {
            // projectile 自己重切：delay / splash_radius 是玩家填的，必须原样留下
            // （R4a：原清单里的 spread_deg 已真删，故此处只剩两枚保留键。）
            var def = new SkillDefV3 { Delivery = SkillDelivery.Projectile };
            def.DeliveryParams["speed"] = "25";
            def.DeliveryParams["delay"] = "0.5";
            def.DeliveryParams["splash_radius"] = "2";
            SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "projectile");
            Assert.Equal("0.5", def.DeliveryParams["delay"]);
            Assert.Equal("2", def.DeliveryParams["splash_radius"]);

            // persistent_zone：delay + drain_per_sec 留下
            var zone = new SkillDefV3 { Delivery = SkillDelivery.PersistentZone };
            zone.DeliveryParams["drain_per_sec"] = "1.5";
            zone.DeliveryParams["delay"] = "0.2";
            SkillForgeEditing.RebuildParamDictFor(zone, SkillForgeCardKind.Delivery, "persistent_zone");
            Assert.Equal("1.5", zone.DeliveryParams["drain_per_sec"]);
            Assert.Equal("0.2", zone.DeliveryParams["delay"]);
        }

        [Fact]
        public void Rebuild_StillDropsKeysTheNewShapeRejects()
        {
            // 保留键只在「新形态仍然接受」时保留：splash_radius 是 projectile 专属，切到 persistent_zone 必须清
            // （R4a：原现场键 spread_deg 已真删，改用同族 projectile 专属键 splash_radius 取证。）
            var def = new SkillDefV3 { Delivery = SkillDelivery.Projectile };
            def.DeliveryParams["splash_radius"] = "2";
            def.DeliveryParams["speed"] = "25";
            SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "persistent_zone");
            Assert.False(def.DeliveryParams.ContainsKey("splash_radius"));

            // 切到 self（不接受任何瞄准参数）时 max_targets 也必须清
            var aim = new SkillDefV3 { Delivery = SkillDelivery.Instant };
            aim.TargetParams["max_targets"] = "3";
            SkillForgeEditing.RebuildParamDictFor(aim, SkillForgeCardKind.Targeting, "self");
            Assert.Empty(aim.TargetParams);
        }

        // 退役批·R2b：原两测「别名存活且抑制规范键种子」「规范键与别名双写都留」整段删除——
        // 被测机制（SeedAliasCanonicalKey + suppressedSeeds）随别名键 `traversal_mode` 一起退役，命题无对象。

        // ---- R1c-r3/G1：新形态在语法层不接受任何参数时必须清空字典（原以「别名不删」为唯一例外，
        //      退役批·R2b 删掉别名机制后，本组改用**保留键 + 历史未知键**作现场，覆盖不变） ----

        [Fact]
        public void G1_StrayKeys_RemovedWhenSwitchToInstant_AndResultIsCompilable()
        {
            // 现场：玩家写过 mode/distance（保留键）+ 历史未知键，随后把投送切到 instant（要求空字典）。
            // 修复前的病灶是「某类键被『永不删』留下」⇒ lint 一片绿、编译却失败、运行时整条技能消失。
            const string RetiredAliasKey = "traversal_mode";
            var def = ValidActive();
            def.Delivery = SkillDelivery.DashMove;
            def.DeliveryParams["mode"] = "shadow_dash";
            def.DeliveryParams["distance"] = "12";
            def.DeliveryParams[RetiredAliasKey] = "portal";

            Assert.True(SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "instant"));
            Assert.Empty(def.DeliveryParams); // 一个都不许残留

            def.Delivery = SkillDelivery.Instant;
            Assert.True(SkillParamRules.TryValidateDeliveryParams(SkillDelivery.Instant, MapOf(def.DeliveryParams), out string error), error);
            Assert.True(SkillDefV3Lint.LintSingle(def).CanSave); // lint 与编译一致：能存 ⇔ 能编译
        }

        [Fact]
        public void G1_StrayKeys_RemovedWhenSwitchToEmpower_AndTargetingSelf()
        {
            // empower 同样要求空字典（其语法分支缺失归 R2 记债，不在本轮）：一个键都不许残留
            const string RetiredAliasKey = "traversal_mode";
            var def = ValidActive();
            def.Delivery = SkillDelivery.DashMove;
            def.DeliveryParams["mode"] = "portal";
            def.DeliveryParams[RetiredAliasKey] = "portal";
            SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "empower");
            Assert.Empty(def.DeliveryParams);

            // 瞄准 self（不接受任何瞄准参数）同口径：历史未知键 + radius 一并清空，且结果可编译
            var aim = ValidActive();
            aim.TargetParams[RetiredAliasKey] = "portal";
            aim.TargetParams["radius"] = "3";
            SkillForgeEditing.RebuildParamDictFor(aim, SkillForgeCardKind.Targeting, "self");
            Assert.Empty(aim.TargetParams);
            Assert.True(SkillParamRules.TryValidateTargetParams(SkillTargeting.Self, MapOf(aim.TargetParams), out string aimError), aimError);
        }

        [Fact]
        public void G1_ModeSurvives_WhenShapeAcceptsParams()
        {
            // 反向锁：不能为修 G1 把「保留键不删」整个拆掉——切到仍接受参数的形态必须原样保留玩家写的保留键。
            // （退役批·R2b：原现场是别名键；R4a：原现场用的 spread_deg 已真删 ⇒ 改用 projectile 的保留键 splash_radius。）
            var def = ValidActive();
            def.Delivery = SkillDelivery.DashMove;
            def.DeliveryParams["splash_radius"] = "2";
            SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "projectile");
            Assert.Equal("2", def.DeliveryParams["splash_radius"]);
            Assert.True(SkillParamRules.TryValidateDeliveryParams(SkillDelivery.Projectile, MapOf(def.DeliveryParams), out string error), error);
        }

        [Fact]
        public void G1_OldBugShape_IsNowRedAtLint()
        {
            // 【W11-W18 落库波裁决 ② 翻牌 2026-12-07】本条原为「反断言」：把修复前的产物（instant + 残留键）
            // 摆出来，证明 lint 说「可以保存」而语法层说「编译不过」= 典型的「看着能存、进去就没」。
            // 裁决 ② 补上红码 `delivery_params_rejected_by_shape` 后，这个缺口已被填：
            // lint 现在与语法层同结论（红），因此本用例反向锁「缺口不再回来」。
            // 退役批·R2b：现场键改用已退役的别名 `traversal_mode`（旧用户库最可能出现的历史残留键）。
            const string RetiredAliasKey = "traversal_mode";
            var bug = ValidActive();
            bug.Delivery = SkillDelivery.Instant;
            bug.DeliveryParams[RetiredAliasKey] = "portal";

            var report = SkillDefV3Lint.LintSingle(bug);
            Assert.False(report.CanSave);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RDeliveryParamsRejectedByShape
                && i.Field == "delivery_params" && i.Severity == SkillDefLintSeverity.Red);

            Assert.False(SkillParamRules.TryValidateDeliveryParams(SkillDelivery.Instant, MapOf(bug.DeliveryParams), out string error));
            Assert.Contains("不接受参数", error);

            // 同一定义过一次重建即自愈（面板切换走的就是这条路）
            Assert.True(SkillForgeEditing.RebuildParamDictFor(bug, SkillForgeCardKind.Delivery, "instant"));
            Assert.Empty(bug.DeliveryParams);
        }

        [Fact]
        public void Rebuild_KeepsPayloadParamsUntouched()
        {
            // 回归锁：RebuildParamDictFor 只碰 target/delivery 两字典，payload 参数（含新建时的必需键种子）不受影响
            var def = new SkillDefV3 { Delivery = SkillDelivery.Projectile };
            SkillForgeEditing.AddPayload(def, SkillPayloadKind.Dot);
            def.Payloads[0].Params["duration"] = "7";
            SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "projectile");
            Assert.Equal("7", def.Payloads[0].Params["duration"]);
        }

        // ============================================================================================
        // ③ C21：新建 / 切换 kind 的 payload 自带必需键，且能过语法层
        // ============================================================================================

        [Theory]
        [InlineData(SkillPayloadKind.Dot, "duration", "5")]
        [InlineData(SkillPayloadKind.BreakTerrain, "radius", "6")]
        [InlineData(SkillPayloadKind.HealResource, "resource", "hp")]
        [InlineData(SkillPayloadKind.ApplyBuff, "stat", "damage_pct")]
        [InlineData(SkillPayloadKind.ApplyDebuff, "stat", "slow")]
        [InlineData(SkillPayloadKind.SetCooldownOrFlag, "flag", "set_cd")]
        [InlineData(SkillPayloadKind.AllyDamageShare, "ratio", "0.3")]
        public void AddPayload_SeedsRequiredKeyPerKind(SkillPayloadKind kind, string key, string expected)
        {
            var def = new SkillDefV3();
            Assert.True(SkillForgeEditing.AddPayload(def, kind));
            Assert.Equal(expected, def.Payloads[0].Params[key]);

            // 落种值必须能过语法层（禁发明数值的另一面：也不许发明非法值）
            var spec = new SkillPayloadSpec(kind, MapOf(def.Payloads[0].Params), "");
            Assert.True(SkillParamRules.TryValidatePayload(spec, out string error), kind + " 种子非法：" + error);
        }

        [Theory]
        [InlineData(SkillPayloadKind.Damage)]
        [InlineData(SkillPayloadKind.Cleanse)]
        [InlineData(SkillPayloadKind.Summon)]
        public void AddPayload_KindsWithoutRequiredKeys_StayEmpty(SkillPayloadKind kind)
        {
            var def = new SkillDefV3();
            Assert.True(SkillForgeEditing.AddPayload(def, kind));
            Assert.Empty(def.Payloads[0].Params);   // 无必需键的 kind 不许凭空塞键（塞了就是「写了没人调」）
        }

        [Fact]
        public void SetPayloadKind_SeedsRequiredKeyOfNewKind()
        {
            var def = new SkillDefV3();
            SkillForgeEditing.AddPayload(def, SkillPayloadKind.Damage);

            Assert.True(SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.Dot));
            Assert.Equal("5", def.Payloads[0].Params["duration"]);

            // 玩家在 dot 块里改过的 duration + 填的 interval。选 interval 当「切 kind 必清」样例的理由：
            // AllyDamageShare 的 per-kind 放行集 = {ratio, radius, duration}（SkillV2Enums.AllowedPayloadKeys），
            // interval 不在其中 → 切过去必清；而 duration 自 M8-R1b（C14）起已被放行（AllyDamageShareRuntime
            // 的「delivery.Duration 优先 → payload.Duration 兜底」第二段），不能再当必清样例。
            def.Payloads[0].Params["duration"] = "9";
            def.Payloads[0].Params["interval"] = "0.8";

            Assert.True(SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.AllyDamageShare));
            Assert.Equal("0.3", def.Payloads[0].Params["ratio"]);
            Assert.False(def.Payloads[0].Params.ContainsKey("interval"));   // 新 kind 不消费的旧键已被清

            // 反向锁（R1b 口径）：duration 是新 kind 消费的键 → 旧值原样保留，不得被清也不得被种子覆盖
            Assert.True(def.Payloads[0].Params.ContainsKey("duration"));
            Assert.Equal("9", def.Payloads[0].Params["duration"]);

            var spec = new SkillPayloadSpec(SkillPayloadKind.AllyDamageShare, MapOf(def.Payloads[0].Params), "");
            Assert.True(SkillParamRules.TryValidatePayload(spec, out string error), error);
        }

        [Fact]
        public void SetPayloadKind_DoesNotOverwriteUserRequiredKey()
        {
            var def = new SkillDefV3();
            SkillForgeEditing.AddPayload(def, SkillPayloadKind.Dot);
            def.Payloads[0].Params["duration"] = "12";     // 玩家改过
            SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.Dot);
            Assert.Equal("12", def.Payloads[0].Params["duration"]);
        }

        // ============================================================================================
        // ④ lint：payload 必需键缺失 = 红（反断言：删掉才红）
        // ============================================================================================

        [Fact]
        public void Lint_MissingRequiredKey_Red_WithHumanSuggestion()
        {
            var def = ValidActive();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot });
            def.Payloads[0].Params["scale"] = "1";        // 有倍率但没 duration

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.False(report.CanSave);
            var issue = Single(report, SkillDefV3Lint.RPayloadRequiredKeyMissing);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Equal("payloads[0].params.duration", issue.Field);   // fix 批 4 · D-09 伴修：issue.Field 带具体键
            // 人话 + 建议值（不是解析器腔）
            Assert.Contains("缺少必需参数", issue.Message);
            Assert.Contains("duration", issue.Message);
            Assert.Contains("duration=5", issue.Suggestion);

            // 反断言：补上就绿（同一份定义只差这一个键）
            def.Payloads[0].Params["duration"] = "5";
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RPayloadRequiredKeyMissing);
        }

        [Fact]
        public void Lint_EmptyRequiredValue_AlsoRed()
        {
            var def = ValidActive();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.BreakTerrain });
            def.Payloads[0].Params["radius"] = "  ";      // 写了空白 = 没写
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RPayloadRequiredKeyMissing);
        }

        [Fact]
        public void Lint_EveryKindReportsItsOwnRequiredKeys_OneRedPerKey()
        {
            foreach (SkillPayloadKind kind in Enum.GetValues(typeof(SkillPayloadKind)))
            {
                var required = PayloadRequiredKeys.ForKind(kind);
                var def = ValidActive();
                def.Payloads.Add(new SkillDefPayloadV3 { Kind = kind });
                var issues = SkillDefV3Lint.LintSingle(def).Issues
                    .Where(i => i.Code == SkillDefV3Lint.RPayloadRequiredKeyMissing).ToList();
                Assert.Equal(required.Count, issues.Count);
            }
        }

        [Fact]
        public void RequiredKeyTable_MatchesRuntimeValidator_Behaviorally()
        {
            // 双向锁之一（行为锁）：表里每个键，缺了语法层必拒；全补上必过。
            // 片 4a-2：必需键从「每 kind 至多一枚」扩到「可多枚」（execute 两枚均必需）——
            // 所以先按本表凑齐**全部**必需键验通过，再逐键摘一枚验「缺哪枚就报哪枚」。
            foreach (SkillPayloadKind kind in Enum.GetValues(typeof(SkillPayloadKind)))
            {
                var required = PayloadRequiredKeys.ForKind(kind);
                if (required.Count == 0) continue;

                var all = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int i = 0; i < required.Count; i++) all[required[i].Key] = required[i].DefaultValue;

                Assert.True(SkillParamRules.TryValidatePayload(new SkillPayloadSpec(kind, MapOf(all), ""), out string okError),
                    kind + " 种子被拒：" + okError);

                for (int i = 0; i < required.Count; i++)
                {
                    PayloadRequiredParam r = required[i];
                    var missing = new Dictionary<string, string>(all, StringComparer.Ordinal);
                    missing.Remove(r.Key);
                    Assert.False(SkillParamRules.TryValidatePayload(new SkillPayloadSpec(kind, MapOf(missing), ""), out string missError),
                        kind + " 缺 " + r.Key + " 应被拒");
                    Assert.Contains("缺少必需参数", missError);
                    Assert.Contains(r.Key, missError);
                }
            }
        }

        [Fact]
        public void RequiredKeyTable_MatchesRuntimeValidator_Source()
        {
            // 双向锁之二（源码锁）：直接读 SkillParamRules.TryValidatePayload 的 per-kind switch，
            // 逐 kind 比对必需键集合。这样「表」与「语法层真源」任一边改动都会立刻红——
            // 本表因此不是第二份手工名单，而是那张 switch 的可枚举视图。
            var fromSource = ParseRequiredKeysFromRuntimeSource();
            foreach (SkillPayloadKind kind in Enum.GetValues(typeof(SkillPayloadKind)))
            {
                var expected = fromSource.ContainsKey(kind) ? fromSource[kind] : new List<string>();
                var actual = PayloadRequiredKeys.ForKind(kind).Select(r => r.Key).ToList();
                Assert.Equal(expected.OrderBy(k => k, StringComparer.Ordinal).ToArray(),
                             actual.OrderBy(k => k, StringComparer.Ordinal).ToArray());
            }
        }

        // ============================================================================================
        // ⑤ 基线零变化：种子只影响编辑器字典，既有定义/模板的 lint 与编译结论不变
        // ============================================================================================

        [Fact]
        public void Baseline_505Rows_NoRequiredKeyRed()
        {
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);
            foreach (var row in rows)
            {
                SkillDefV3 def = SkillDefV3Migrator.FromActiveRowV2(row);
                var report = SkillDefV3Lint.LintSingle(def);
                Assert.DoesNotContain(report.Issues,
                    i => i.Code == SkillDefV3Lint.RPayloadRequiredKeyMissing);
                Assert.True(report.CanSave, row.SkillId);
            }
        }

        [Fact]
        public void Templates_Archetypes_NoRequiredKeyRed_AndPayloadsValid()
        {
            var archetypes = SkillDefV3TemplateSeeds.BuildArchetypes();
            Assert.NotEmpty(archetypes);
            foreach (var template in archetypes)
            {
                var def = template.Definition;
                if (def == null) continue;
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                    i => i.Code == SkillDefV3Lint.RPayloadRequiredKeyMissing);
                if (def.Payloads == null) continue;
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    var p = def.Payloads[i];
                    if (p == null || p.Params == null) continue;
                    Assert.True(SkillParamRules.TryValidatePayload(
                        new SkillPayloadSpec(p.Kind, MapOf(p.Params), ""), out string error),
                        template.Id + " 的效果块" + i + " 编译失败：" + error);
                }
            }
        }

        [Fact]
        public void Seeds_AreEditorOnly_NoRuntimeConsumer()
        {
            // 「种子只影响编辑器字典」的机读锁：除 SkillForgeEditing 自己外，src/ 里没有别处调 SeedParamDefaults
            // （否则种子就会改运行时/编译产物，基线零变化这条承诺立刻失效）。
            string srcRoot = Path.Combine(RepoRoot(), "src");
            var offenders = new List<string>();
            foreach (string path in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string rel = path.Substring(RepoRoot().Length + 1).Replace('\\', '/');
                if (rel == "src/Core/SkillForgeEditing.cs") continue;
                string text = File.ReadAllText(path);
                if (text.Contains("SeedParamDefaults(") || text.Contains("SeedCarryOverKeys(")) offenders.Add(rel);
            }
            Assert.Empty(offenders);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static bool DeliveryCovers(string deliveryWire, string key)
        {
            return KindCovers(SkillForgeCardKind.Delivery, deliveryWire, key);
        }

        private static bool TargetingCovers(string targetingWire, string key)
        {
            return KindCovers(SkillForgeCardKind.Targeting, targetingWire, key);
        }

        private static bool KindCovers(SkillForgeCardKind kind, string enumWire, string key)
        {
            if (SkillForgeEditing.SeedParamDefaults(kind, enumWire).ContainsKey(key)) return true;
            return SkillForgeEditing.SeedCarryOverKeys(kind, enumWire).Contains(key);
        }

        private static SkillTargeting ParseTargeting(string wire)
        {
            SkillTargeting t;
            Assert.True(SkillV2Enums.TryParseTargeting(wire, out t), wire);
            return t;
        }

        private static SkillDefLintIssue Single(SkillDefLintReport report, string code)
        {
            var hits = report.Issues.Where(i => i.Code == code).ToList();
            Assert.Single(hits);
            return hits[0];
        }

        private static SkillParamMap MapOf(Dictionary<string, string> dict)
        {
            return SkillParamMap.FromDictionary(new Dictionary<string, string>(dict, StringComparer.Ordinal), "");
        }

        private static SkillDefV3 ValidActive()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                // C 平衡批 C3：零代价压力红门（RZeroCostNoPressure）要求主动定义至少一项代价 ⇒ 探针统一给 CD 5
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f,
                SkillId = "CUST_R1C",
                WuhunId = "W01",
                School = "强攻",
                Name = "种键",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
                MinRing = 1,
                FixedRing = 0
            };
        }

        /// <summary>从 SkillParamRules.TryValidatePayload 的 per-kind switch 里抽出「kind → 必需键」（源码锁）。</summary>
        private static Dictionary<SkillPayloadKind, List<string>> ParseRequiredKeysFromRuntimeSource()
        {
            string path = Path.Combine(RepoRoot(), "src", "Core", "SkillV2Enums.cs");
            Assert.True(File.Exists(path), "找不到 SkillV2Enums.cs：" + path);
            string[] lines = new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).Split('\n');

            int start = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains("public static bool TryValidatePayload")) { start = i; break; }
            }
            Assert.True(start >= 0, "SkillV2Enums 里找不到 TryValidatePayload");

            int switchAt = -1;
            for (int i = start; i < lines.Length; i++)
            {
                if (lines[i].Contains("switch (spec.Kind)")) { switchAt = i; break; }
                if (lines[i].Contains("private static bool")) break;
            }
            Assert.True(switchAt >= 0, "TryValidatePayload 里找不到 switch (spec.Kind)");

            var result = new Dictionary<SkillPayloadKind, List<string>>();
            // 片 4a-2：必需键可多枚（execute = hp_threshold + multiplier）⇒ 归属改为「当前 case 组」
            // 而不是「仅下一行」：组在遇到下一个 case/default 时切换，组内所有 RequireKey 行都记进该组。
            // 这是原口径（每 kind 至多一枚）的严格扩展，不放松任何既有断言。
            var currentGroup = new List<SkillPayloadKind>();
            bool lastLineWasCase = false;
            for (int i = switchAt + 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.StartsWith("}", StringComparison.Ordinal)) break;   // switch 结束

                if (line.StartsWith("case SkillPayloadKind.", StringComparison.Ordinal))
                {
                    string name = line.Substring("case SkillPayloadKind.".Length).TrimEnd(':', ' ', '{', '}');
                    SkillPayloadKind kind;
                    if (!Enum.TryParse(name, out kind)) continue;
                    // stacked case（连续两行 case，共享一段体）归同一组；中间夹了其它语句就换组。
                    if (!lastLineWasCase) currentGroup.Clear();
                    currentGroup.Add(kind);
                    if (!result.ContainsKey(kind)) result[kind] = new List<string>();
                    lastLineWasCase = true;
                    continue;
                }
                if (line.StartsWith("default:", StringComparison.Ordinal)) { currentGroup.Clear(); lastLineWasCase = false; continue; }

                lastLineWasCase = false;
                string requiredKey = ExtractRequireArg(line);
                if (requiredKey == null) continue;
                for (int p = 0; p < currentGroup.Count; p++) result[currentGroup[p]].Add(requiredKey);
            }
            return result;
        }

        /// <summary>从 `RequireKey(spec.Params, "duration", ctx, out error)` 这类行里取键名；非此类行返回 null。</summary>
        private static string ExtractRequireArg(string line)
        {
            string[] markers = { "RequireKey(spec.Params, \"", "RequireSymbol(spec.Params, \"" };
            for (int m = 0; m < markers.Length; m++)
            {
                int at = line.IndexOf(markers[m], StringComparison.Ordinal);
                if (at < 0) continue;
                at += markers[m].Length;
                int end = line.IndexOf('"', at);
                if (end > at) return line.Substring(at, end - at);
            }
            return null;
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            string path = Path.Combine(RepoRoot(), "data", ActiveFile);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(text, ActiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        /// <summary>不重叠计数（源码锁用：同一字面量出现次数）。</summary>
        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }
    }
}
