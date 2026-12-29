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
    /// M8-R4-b 补片 xUnit（C28 武器 prefab 白名单 + `weapon_prefab` 键四链 / C29 模板随 07 接线更新）。
    ///
    /// 锁六件事：
    ///  ① **值域单源**：白名单 78 条全部派生自 `SoulWeaponTiers` × `SoulModels`（不另抄一份名字），
    ///     逐条可写入形式可反查回原版精确名；护甲/工具/盾/酒杯/弹道件不得混进来；
    ///  ② **四链闭环**：白名单登记（DeliveryParamKeys + 符号键族）→ 解析（`SkillProjectileExtras.Parse`）→
    ///     消费（源码锁：投射物分支 + 引导飞剑分支 + 武魂兜底走目录）→ 种子/UI（落种空串 + 真下拉 + 中文别名）；
    ///  ③ **缺省 = 旧行为**：`weapon_prefab` 空串/缺失 ⇒ 参数包 `IsDefault`、手/武魂兜底链路不变；
    ///  ④ **坏值必红**：白名单外的取值在语法层/lint 都是红（人话 + 建议值），且不会拿脏值去 GetPrefab；
    ///  ⑤ **C29**：`weapon_meteor` 真陨石形态（projectile + fall + spawn_height + weapon_prefab + count）、
    ///     `sky_weapon_drop` 用上 `prefab`/`fall`/`spawn_height`，两者降型 TryCompile 全过；
    ///  ⑥ **不越界**：不碰 CSV/指纹（模板只是「起点」，505 基线零变化）。
    /// </summary>
    public sealed class SkillWeaponPrefabTests
    {
        private const string Key = "weapon_prefab";

        // ============================================================================================
        // ① 白名单值域单源（派生自既有两张已锁表 + 原版资产清单取证）
        // ============================================================================================

        [Fact]
        public void Catalog_IsDerivedFromSoulTables_EntryByEntry()
        {
            // 收录族 = 12 个器武魂武器族（顺序即下拉顺序）；逐族逐档与 SoulWeaponTiers / SoulModels 对齐
            string[] families = { "W01", "W02", "W03", "W04", "W05", "W06", "W07", "W08", "W10", "W19", "W20", "W21" };
            int expected = 0;
            for (int i = 0; i < families.Length; i++) expected += SoulWeaponTiers.WeaponFor(families[i]).Length;
            Assert.Equal(expected, SkillVanillaWeaponCatalog.Count);
            Assert.Equal(78, SkillVanillaWeaponCatalog.Count);

            int cursor = 0;
            for (int f = 0; f < families.Length; f++)
            {
                string soulId = families[f];
                string[] prefabs = SoulWeaponTiers.WeaponFor(soulId);
                string[] aliases = SoulModels.Names(soulId);
                for (int i = 0; i < prefabs.Length; i++)
                {
                    SkillVanillaWeaponEntry e = SkillVanillaWeaponCatalog.Entries[cursor++];
                    Assert.Equal(prefabs[i], e.Prefab);
                    Assert.Equal(aliases[i], e.Alias);
                    Assert.Equal(soulId, e.SoulId);
                    Assert.Equal(SkillVanillaWeaponCatalog.AliasOf(e.Prefab), e.Alias);
                }
            }
            Assert.Equal(cursor, SkillVanillaWeaponCatalog.Count);
        }

        [Fact]
        public void Catalog_EveryEntry_IsWhitelistedWithEvidencePath()
        {
            for (int i = 0; i < SkillVanillaWeaponCatalog.Entries.Count; i++)
            {
                SkillVanillaWeaponEntry e = SkillVanillaWeaponCatalog.Entries[i];
                Assert.True(SkillVanillaWeaponCatalog.IsWhitelisted(e.Prefab), e.Prefab + " 不在白名单内");
                // 取证路径单源：资产目录 + 精确名（禁猜名的凭据落盘在条目里）
                Assert.Equal("Assets/GameElements/Items/weapons/" + e.Prefab + ".prefab", e.Source);
                Assert.Equal(e.Source, SkillVanillaWeaponCatalog.SourceOf(e.Prefab));
                Assert.False(string.IsNullOrEmpty(e.Alias), e.Prefab + " 缺中文别名");
                Assert.False(string.IsNullOrEmpty(e.Category), e.Prefab + " 缺武器族中文名");
                // 可写入形式必须能反查回原版精确名（大小写/下划线不敏感）
                string writable = SkillVanillaWeaponCatalog.WritableOf(e.Prefab);
                Assert.True(SkillParamSyntax.IsIdentifier(writable), e.Prefab + " 的可写入形式不是小写标识符：" + writable);
                string back;
                Assert.True(SkillVanillaWeaponCatalog.TryNormalize(writable, out back), writable + " 反查失败");
                Assert.Equal(e.Prefab, back);
            }
        }

        [Fact]
        public void Catalog_ExcludesNonWeaponFamilies()
        {
            // 护甲 / 工具 / 盾 / 酒杯 / 弹道件 / 精英变体：都不该进「武器造型」值域
            foreach (string name in new[] { "HelmetIron", "ArmorIronChest", "ArmorIronLegs", "PickaxeIron", "Hammer", "Cultivator", "ShieldWood", "ShieldBlackmetal", "Tankard", "ArrowIron", "BoltIron", "BombLava", "SwordCheat", "SwordGoldUncooked", "SwordGold_FrostFire" })
            {
                Assert.False(SkillVanillaWeaponCatalog.IsWhitelisted(name), name + " 不该在白名单内");
                string ignored;
                Assert.False(SkillVanillaWeaponCatalog.TryNormalize(name, out ignored), name + " 不该被归一化命中");
            }
        }

        [Fact]
        public void Catalog_WritableForm_IsSnakeLowercase_AndAcronymsStayTogether()
        {
            Assert.Equal("sword_iron", SkillVanillaWeaponCatalog.WritableOf("SwordIron"));
            Assert.Equal("axe_black_metal", SkillVanillaWeaponCatalog.WritableOf("AxeBlackMetal"));
            Assert.Equal("th_sword_krom", SkillVanillaWeaponCatalog.WritableOf("THSwordKrom"));
            Assert.Equal("crossbow_arbalest", SkillVanillaWeaponCatalog.WritableOf("CrossbowArbalest"));
            Assert.Equal("sledge_stagbreaker", SkillVanillaWeaponCatalog.WritableOf("SledgeStagbreaker"));
            // 不在白名单 → 空串（不编造）
            Assert.Equal("", SkillVanillaWeaponCatalog.WritableOf("NotAWeapon"));

            // 下拉选项：首项 = 未设空串，其余全为可写入形式且互不重复
            IReadOnlyList<string> options = SkillVanillaWeaponCatalog.ParamOptions;
            Assert.Equal(SkillVanillaWeaponCatalog.Count + 1, options.Count);
            Assert.Equal("", options[0]);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 1; i < options.Count; i++)
            {
                Assert.True(SkillParamSyntax.IsIdentifier(options[i]), options[i] + " 不是可写入形式");
                Assert.True(seen.Add(options[i]), "下拉选项重复：" + options[i]);
            }
        }

        [Fact]
        public void Catalog_TryNormalize_AcceptsThreeInputFormsAndAlias()
        {
            string name;
            // 可写入形式 / 原版精确名 / 抹平下划线写法 / 中文别名 —— 四种都收敛到同一个精确名
            Assert.True(SkillVanillaWeaponCatalog.TryNormalize("sword_iron", out name));
            Assert.Equal("SwordIron", name);
            Assert.True(SkillVanillaWeaponCatalog.TryNormalize("SwordIron", out name));
            Assert.Equal("SwordIron", name);
            Assert.True(SkillVanillaWeaponCatalog.TryNormalize("swordiron", out name));
            Assert.Equal("SwordIron", name);
            Assert.True(SkillVanillaWeaponCatalog.TryNormalize("  铁剑  ", out name));
            Assert.Equal("SwordIron", name);

            Assert.False(SkillVanillaWeaponCatalog.TryNormalize("", out name));
            Assert.False(SkillVanillaWeaponCatalog.TryNormalize(null, out name));
            Assert.False(SkillVanillaWeaponCatalog.TryNormalize("excalibur", out name));
        }

        [Fact]
        public void Catalog_FallbackPreference_StaysInsideWhitelist()
        {
            // 武魂兜底候选（手里没武器时的模型偏好顺序）必须全在白名单内 ——
            // 历史实现把四组名字硬编码在 SkillProjectiles，其中两个是白名单外的死字面量：
            //   W01 `SwordBlackMetal`（原版真名 SwordBlackmetal，GetPrefab 走稳定哈希区分大小写 ⇒ 永远取不到）
            //   W06 `KnifeIron`（原版没有这把刀）⇒ 历史行为等价于「从第二项开始」，本表照此剔除。
            foreach (string soulId in new[] { "W01", "W02", "W03", "W04", "W05", "W06", "W07", "", null })
            {
                IReadOnlyList<string> order = SkillVanillaWeaponCatalog.FallbackPreferenceFor(soulId);
                Assert.NotEmpty(order);
                for (int i = 0; i < order.Count; i++)
                {
                    Assert.True(SkillVanillaWeaponCatalog.IsWhitelisted(order[i]),
                        "兜底候选不在白名单：" + order[i] + "（soul=" + soulId + "）");
                }
            }
            // 历史口径逐条等价：W02 首项仍是黑金属斧、W06 首项仍是黑金属匕首、未知武魂仍从剑系起
            Assert.Equal("AxeBlackMetal", SkillVanillaWeaponCatalog.FallbackPreferenceFor("W02")[0]);
            Assert.Equal("KnifeBlackMetal", SkillVanillaWeaponCatalog.FallbackPreferenceFor("W06")[0]);
            Assert.DoesNotContain("KnifeIron", SkillVanillaWeaponCatalog.FallbackPreferenceFor("W06").ToList());
            Assert.Equal("SwordIron", SkillVanillaWeaponCatalog.FallbackPreferenceFor("W01")[0]);
            Assert.Equal("SwordIron", SkillVanillaWeaponCatalog.FallbackPreferenceFor("")[0]);
            Assert.True(SkillVanillaWeaponCatalog.IsWhitelisted(SkillVanillaWeaponCatalog.LastResortPrefab));
        }

        // ============================================================================================
        // ②-a 链：白名单登记（键族四口径互斥 + SelfCheck）
        // ============================================================================================

        [Fact]
        public void Chain_Registration_IsSymbolicDeliveryKey_AndNotNumericFlagEnum()
        {
            Assert.Contains(Key, SkillParamRules.DeliveryParamKeys);
            Assert.True(SkillParamRules.IsSymbolicDeliveryKey(Key));
            Assert.False(SkillParamRules.IsNumericParamKey(Key));
            Assert.False(SkillParamRules.IsFlagParamKey(Key));
            Assert.False(SkillParamRules.IsEnumParamKey(Key));
            Assert.True(SkillParamRules.AllowsEmptyValueAsUnset(Key));

            // 两个符号键各自的值域互不串门：prefab 名不是武器名，武器名也不是投射物名
            Assert.False(SkillParamRules.IsSymbolicDeliveryKey("weapon_prefabx"));
            Assert.False(SkillVanillaWeaponCatalog.IsWhitelisted(SkillVanillaProjectileCatalog.Entries[0].Prefab));
            Assert.False(SkillVanillaProjectileCatalog.IsWhitelisted("SwordIron"));

            // 四口径互斥自检 + 符号键均已登记（SelfCheck 空 = 通过）
            Assert.Empty(SkillParamRules.SelfCheck());
        }

        [Fact]
        public void Chain_Registration_ShapeOwnershipPairWithWeaponScale()
        {
            // 消费形态与 weapon_scale 同一对：projectile（天降武器/武器陨石）+ channel_hold（引导飞剑）
            Assert.True(SkillParamRules.IsDeliveryKeyConsumedByShape(SkillDelivery.Projectile, Key));
            Assert.True(SkillParamRules.IsDeliveryKeyConsumedByShape(SkillDelivery.ChannelHold, Key));
            foreach (SkillDelivery d in new[] { SkillDelivery.PersistentZone, SkillDelivery.DashMove, SkillDelivery.ChainJump, SkillDelivery.Instant })
            {
                Assert.False(SkillParamRules.IsDeliveryKeyConsumedByShape(d, Key), d + " 不消费 " + Key);
            }
            // 与 weapon_scale 判据逐形态一致（同一分支，不另建表）
            foreach (SkillDelivery d in Enum.GetValues(typeof(SkillDelivery)))
            {
                Assert.Equal(SkillParamRules.IsDeliveryKeyConsumedByShape(d, "weapon_scale"),
                    SkillParamRules.IsDeliveryKeyConsumedByShape(d, Key));
            }
            // 人话归属也复用同一句（形态标签单源 SkillForgeFieldLabels）
            string label = SkillParamRules.DeliveryKeyConsumedShapeLabel(Key);
            Assert.Equal(SkillParamRules.DeliveryKeyConsumedShapeLabel("weapon_scale"), label);
            Assert.False(string.IsNullOrEmpty(label));
        }

        // ============================================================================================
        // ②-b 链：解析（语法层 + 运行期参数包同口径）
        // ============================================================================================

        [Fact]
        public void Chain_Parse_AcceptsWritableWhitelistedValue()
        {
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25;weapon_prefab=sword_iron", out map, out error));
            Assert.Null(error);
            Assert.Equal("sword_iron", map.GetRaw(Key));

            SkillProjectileExtras e = SkillProjectileExtras.Parse("speed=25;weapon_prefab=sword_iron");
            Assert.True(e.HasWeaponPrefab);
            Assert.Equal("SwordIron", e.WeaponPrefab);   // 运行期还原成 Unity 精确名
            Assert.Equal("sword_iron", e.WeaponPrefabRaw);
            Assert.False(e.HasRejectedWeaponPrefab);
            Assert.False(e.IsDefault);
            Assert.Equal(Key, SkillProjectileExtras.KeyWeaponPrefab);
        }

        [Fact]
        public void Chain_Parse_EmptyValueMeansUnset_OldBehavior()
        {
            // 编辑器落种写 `weapon_prefab=`（空 = 未设）：语法层不得报「缺少取值」，运行期与缺省态等价
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25;weapon_prefab=", out map, out error));
            Assert.Null(error);

            SkillProjectileExtras e = SkillProjectileExtras.Parse("speed=25;weapon_prefab=");
            Assert.False(e.HasWeaponPrefab);
            Assert.False(e.HasRejectedWeaponPrefab);   // 空值不是坏值（不刷日志）
            Assert.True(e.IsDefault);

            // 完全没写这个键：同样缺省（505 基线 0 命中该键）
            Assert.True(SkillProjectileExtras.Parse("speed=25;pattern=linear;count=1").IsDefault);
        }

        [Fact]
        public void Chain_Parse_UppercaseFormRejectedWithWritableSuggestion()
        {
            string symError;
            string symHint;
            Assert.False(SkillParamRules.TryParseSymbolicDeliveryValue(Key, "SwordIron", out symError, out symHint));
            Assert.Contains("全小写", symError);
            Assert.Contains("原版武器造型", symError);
            Assert.Contains("sword_iron", symHint);

            // 中文别名同样被拒（但建议值给出可写入形式）
            Assert.False(SkillParamRules.TryParseSymbolicDeliveryValue(Key, "铁剑", out symError, out symHint));
            Assert.Contains("sword_iron", symHint);
        }

        [Fact]
        public void Chain_Parse_UnknownOrOutOfWhitelistRejectedWithHumanText()
        {
            string symError;
            string symHint;
            // 自造名
            Assert.False(SkillParamRules.TryParseSymbolicDeliveryValue(Key, "my_own_sword", out symError, out symHint));
            Assert.Contains("不在原版武器白名单内", symError);
            Assert.Contains("78", symHint);            // 建议文案里带条目数（单源 ExamplesHint）

            // 真实存在但**不在**武器值域里的原版名（盾）：同样拒（值域 = 78 条，不是「原版存在的都行」）
            Assert.False(SkillParamRules.TryParseSymbolicDeliveryValue(Key, "shield_wood", out symError, out symHint));
            Assert.Contains("不在原版武器白名单内", symError);

            // 语法层同口径（整键不可写）
            SkillParamMap map;
            string error;
            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25;weapon_prefab=shield_wood", out map, out error));
            Assert.NotNull(error);

            // 运行期宽容解析：坏值不生效、但原始输入留着供日志（不静默、不崩）
            SkillProjectileExtras e = SkillProjectileExtras.Parse("speed=25;weapon_prefab=shield_wood");
            Assert.False(e.HasWeaponPrefab);
            Assert.True(e.HasRejectedWeaponPrefab);
            Assert.Equal("shield_wood", e.WeaponPrefabRaw);
        }

        // ============================================================================================
        // ②-c 链：lint 红（值域外取值拦截，可存性 CanSave=false）
        // ============================================================================================

        [Fact]
        public void Chain_Lint_RejectsOutOfWhitelistValue()
        {
            SkillDefV3 def = ProjectileDef("shield_wood");
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            var hits = report.Issues.Where(i => i.Code == SkillDefV3Lint.RParamValueSymbol).ToList();
            Assert.Single(hits);
            Assert.Equal(SkillDefLintSeverity.Red, hits[0].Severity);
            Assert.Contains("不在原版武器白名单内", hits[0].Message);
            Assert.Contains("从原版武器造型下拉", hits[0].Suggestion);
            Assert.False(report.CanSave);
        }

        [Fact]
        public void Chain_Lint_AcceptsWhitelistedValue_NoRed()
        {
            SkillDefV3 def = ProjectileDef("sword_iron");
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            Assert.True(report.RedCount == 0, "白名单内的 weapon_prefab 不该有红");
        }

        [Fact]
        public void Chain_Lint_YellowOnNonConsumingShape()
        {
            // 写在 persistent_zone 上：语法合法但没人消费 ⇒ 黄字（判据单源 IsDeliveryKeyConsumedByShape）
            SkillDefV3 def = ProjectileDef("sword_iron");
            def.Delivery = SkillDelivery.PersistentZone;
            def.DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "duration", "6" }, { "tick_interval", "1" }, { "radius", "5" }, { Key, "sword_iron" }
            };
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape);
            Assert.True(report.CanSave);   // 黄可存
        }

        // ============================================================================================
        // ②-d 链：消费（源码锁——Unity 侧运行时不可单测，改用结构锁钉断环）
        // ============================================================================================

        [Fact]
        public void Chain_Consume_ProjectileBranchAttachesWeaponVisual_WithSingleRootScale()
        {
            string components = ReadSource("src", "SkillPrimitiveComponents.cs");
            string builder = ReadSource("src", "SkillProjectileVisualBuilder.cs");

            // 投射物侧：没选投射物造型时走武器造型（同一条「根节点只缩一次」路径）
            // 随动记录（联机表现 C · Wave 2 批 B）：造型段抽到单源 SkillProjectileVisualBuilder（本地/远端共用）。
            Assert.Contains("if (!vanillaVisual && !string.IsNullOrEmpty(spec.WeaponPrefab))", builder);
            Assert.Contains("SkillProjectiles.AttachVanillaWeaponVisual(root.transform, spec.WeaponPrefab, spec.Color)", builder);
            // 根节点缩放仍只有一处（weapon_prefab 不得另起一套倍率，防平方倍率）
            Assert.Equal(1, CountOccurrences(builder,
                "root.transform.localScale = Vector3.one * SkillProjectileExtras.ResolveWeaponScale(spec.WeaponScale)"));

            // 被拒值只叫一次日志（两个符号键同口径，不各写一套 warn 逻辑；去重键带键名不互相消音）
            Assert.Contains("WarnRejectedOnce(extras.HasRejectedWeaponPrefab, extras.WeaponPrefabRaw, SkillVanillaWeaponCatalog.ParamKey,", components);
        }

        [Fact]
        public void Chain_Consume_WeaponVisualHelperKeepsProjectileContract()
        {
            string projectiles = ReadSource("src", "SkillProjectiles.cs");
            string weaponBody = ExtractMethodBody(projectiles, "public static bool AttachVanillaWeaponVisual");
            // 与投射物造型同一契约：白名单判定 + 共用挂载（不设缩放、不碰材质回收以外的图）
            Assert.Contains("SkillVanillaWeaponCatalog.IsWhitelisted", weaponBody);
            Assert.Contains("AttachWhitelistedVisual", weaponBody);
            Assert.DoesNotContain("localScale", weaponBody);
            Assert.DoesNotContain("ResolveWeaponScale", weaponBody);

            // 两张白名单共用同一段挂载实现（同语义两处各写 = 断环根因）
            string shared = ExtractMethodBody(projectiles, "private static bool AttachWhitelistedVisual");
            Assert.Contains("VanillaVisualHolderName", shared);   // 材质回收点单源（DdPrimitiveProjectile.OnDestroy）
            Assert.DoesNotContain("ResolveWeaponScale", shared);
        }

        [Fact]
        public void Chain_Consume_ChannelHoldSwordVolleyHonorsWeaponPrefab()
        {
            string projectiles = ReadSource("src", "SkillProjectiles.cs");
            // 引导飞剑（channel_hold）与 weapon_scale 同一次解析缓存，一起喂给 CreateSwordVisual
            Assert.Contains("_weaponPrefab = extras.WeaponPrefab;", projectiles);
            Assert.Contains("SkillProjectiles.CreateSwordVisual(null, col, _weaponScale, _weaponPrefab)", projectiles);

            // 随动记录（联机表现 C · Wave 2 批 B）：CreateSwordVisual 参数化重载（soulId + allowLocalHeldWeapon）；
            // 本地 4 参旧签名转发 allowLocalHeldWeapon:true，核心体在新重载里（逐位旧行为）。
            string createBody = ExtractMethodBody(projectiles, "internal static GameObject CreateSwordVisual(");
            Assert.Contains("SkillVanillaWeaponCatalog.IsWhitelisted", createBody);
            // 白名单外的钉死值不采信（回退旧链路），绝不拿脏名去 GetPrefab
            Assert.Contains("if (!string.IsNullOrEmpty(weaponPrefab) && SkillVanillaWeaponCatalog.IsWhitelisted(weaponPrefab))", createBody);
        }

        [Fact]
        public void Chain_Consume_SoulFallbackGoesThroughCatalog_NoHardcodedNames()
        {
            string projectiles = ReadSource("src", "SkillProjectiles.cs");
            // 随动记录（联机表现 C · Wave 2 批 B）：soulId 参数化（本地传 SoulState.Local?.SoulId，远端传镜像 soulId）。
            string body = ExtractMethodBody(projectiles, "private static GameObject FallbackWeaponPrefab(string soulId)");

            // 走目录候选 + 白名单过滤（此前这里硬编码四组名字数组，是白名单之外的第二真源）
            Assert.Contains("SkillVanillaWeaponCatalog.FallbackPreferenceFor(wid)", body);
            Assert.Contains("SkillVanillaWeaponCatalog.IsWhitelisted(name)", body);
            Assert.Contains("SkillVanillaWeaponCatalog.LastResortPrefab", body);
            foreach (string name in new[] { "\"AxeBlackMetal\"", "\"SwordIron\"", "\"SledgeStagbreaker\"", "\"KnifeFlint\"" })
            {
                Assert.DoesNotContain(name, body);   // 名字一律回目录表，函数体只负责「取到就用」
            }
        }

        // ============================================================================================
        // ②-e 链：种子 + 编辑器 UI（落种空串 / 真下拉 / 中文标签与别名）
        // ============================================================================================

        [Fact]
        public void Chain_Seed_ProjectileCardSeedsUnsetPlaceholder()
        {
            var seeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "projectile");
            Assert.True(seeds.ContainsKey(Key), "projectile 卡必须落种 " + Key + "（否则切主枚举时用户写的值被静默删）");
            Assert.Equal("", seeds[Key]);            // 空 = 未设哨兵（照 prefab= 范例）

            // 重建参数字典时保留用户写的值（与 prefab 同一条路径）
            var def = new SkillDefV3 { Delivery = SkillDelivery.Projectile };
            def.DeliveryParams[Key] = "sword_iron";
            SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "projectile");
            Assert.Equal("sword_iron", def.DeliveryParams[Key]);

            // 切到别的形态：与 prefab/weapon_scale 同一处置（形态不消费就随重建移除，面板另有「将移除 N 键」人话）
            SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "instant");
            Assert.False(def.DeliveryParams.ContainsKey(Key));
        }

        [Fact]
        public void Chain_Ui_DropdownAndChineseLabelSingleSource()
        {
            IReadOnlyList<string> options = SkillForgeEditing.ParamEnumOptions(Key);
            Assert.NotNull(options);
            Assert.Equal(SkillVanillaWeaponCatalog.ParamOptions.Count, options.Count);
            Assert.Equal("", options[0]);                    // 首项 = 未设
            Assert.Contains("sword_iron", options);

            // 卡片摘要中文：标签「武器造型」+ 取值显示中文别名（未设给「按当前武器」人话）
            Assert.Equal("武器造型", SkillForgeFieldLabels.ParamKey(Key));
            Assert.Equal("铁剑", SkillForgeFieldLabels.ParamValue(Key, "sword_iron"));
            Assert.Equal("未设（按当前武器）", SkillForgeFieldLabels.ParamValue(Key, ""));
            Assert.Equal("bad_name", SkillForgeFieldLabels.ParamValue(Key, "bad_name"));   // 坏值原样回显，不掩盖

            // 每个下拉项都必须有非空中文、且闭框显示不得混入指示符（SkillForgeDropdownText 契约）
            for (int i = 0; i < options.Count; i++)
            {
                string label = SkillForgeFieldLabels.ParamValue(Key, options[i]);
                Assert.False(string.IsNullOrEmpty(label), options[i] + " 中文值为空");
                Assert.Equal(label, SkillForgeDropdownText.ClosedBoxValue(label));
            }
        }

        // ============================================================================================
        // ③ C29：模板随 07 接线更新
        // ============================================================================================

        [Fact]
        public void C29_WeaponMeteor_IsMeteorForm_WithWeaponPrefabAndFall()
        {
            SkillTemplate tmpl = Archetype("TMPL_weapon_meteor");
            SkillDefV3 def = tmpl.Definition;

            // 形态大改的硬断言：不再是引导齐射（channel_hold + orbit_weapon_volley），而是天降弹道
            Assert.Equal(SkillDelivery.Projectile, def.Delivery);
            Assert.Equal(SkillSpecialHandler.None, def.SpecialHandler);
            Assert.Equal(SkillTemplateCastMode.Instant, tmpl.Interaction.CastMode);

            Assert.Equal("1", def.DeliveryParams["fall"]);            // G7 垂直下落
            Assert.Equal("22", def.DeliveryParams["spawn_height"]);   // G7 出生高度
            Assert.Equal("3", def.DeliveryParams["count"]);           // 落点周围小圆环错开（三柄齐落）
            Assert.Equal("1.8", def.DeliveryParams["weapon_scale"]);  // G8 尺寸

            // G8/C28 新键确实出现在模板里，且取值在白名单内（模板本身不许写坏值）
            Assert.True(def.DeliveryParams.ContainsKey(SkillVanillaWeaponCatalog.ParamKey));
            string canonical;
            Assert.True(SkillVanillaWeaponCatalog.TryNormalize(def.DeliveryParams[SkillVanillaWeaponCatalog.ParamKey], out canonical));
            Assert.Equal("SwordIron", canonical);

            // 降型 → V2 行 → TryCompile 全过（模板是「起点」，必须能存成真技能）
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), tmpl.Id + " 降型编译失败：" + error);
            Assert.Equal(SkillDelivery.Projectile, plan.Delivery.Kind);
        }

        [Fact]
        public void C29_SkyWeaponDrop_UsesSpawnHeightFallAndVanillaPrefab()
        {
            SkillTemplate tmpl = Archetype("TMPL_sky_weapon_drop");
            SkillDefV3 def = tmpl.Definition;

            Assert.Equal(SkillDelivery.Projectile, def.Delivery);
            Assert.Equal("1", def.DeliveryParams["fall"]);
            Assert.Equal("16", def.DeliveryParams["spawn_height"]);

            // 07 原版弹道造型（prefab）：模板必须用上，且取值在投射物白名单内
            Assert.True(def.DeliveryParams.ContainsKey(SkillVanillaProjectileCatalog.ParamKey));
            string canonical;
            Assert.True(SkillVanillaProjectileCatalog.TryNormalize(def.DeliveryParams[SkillVanillaProjectileCatalog.ParamKey], out canonical));
            Assert.Equal("bronzespear_projectile", canonical);
            Assert.Equal("2.5", def.DeliveryParams["weapon_scale"]);

            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), tmpl.Id + " 降型编译失败：" + error);

            // 旧的失真注释必须已消失（「spawn_height 未接线→降型」那句是 C29 的原始证据）
            string seeds = ReadSource("src", "Core", "SkillDefV3TemplateSeeds.cs");
            Assert.DoesNotContain("spawn_height 未接线", seeds);
        }

        [Fact]
        public void C29_AllArchetypes_StillDowncastExceptEmpower()
        {
            // 模板是「起点」：14 个种子里除 empower（schema-only）外都必须能降型编译
            int compiled = 0;
            int skippedEmpower = 0;
            foreach (SkillTemplate t in SkillDefV3TemplateSeeds.BuildArchetypes())
            {
                if (t.Definition.Delivery == SkillDelivery.Empower) { skippedEmpower++; continue; }
                SkillPrimitivePlan plan;
                string error;
                Assert.True(SkillDefV3Downcast.TryCompile(t.Definition, out plan, out error),
                    t.Id + " 降型编译失败：" + error);
                compiled++;
            }
            Assert.True(compiled >= 12, "除 empower 外应≥12 种子降型编译全过，实际 " + compiled);
            Assert.Equal(1, skippedEmpower);
        }

        // ============================================================================================
        // 助手
        // ============================================================================================

        private static SkillDefV3 ProjectileDef(string weaponPrefab)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                // C 平衡批 C3：零代价压力红门（RZeroCostNoPressure）要求主动定义至少一项代价 ⇒ 探针统一给 CD 5
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f,
                SkillId = "CUST_R4B",
                WuhunId = "W01",
                School = "强攻",
                Name = "武器造型",
                Targeting = SkillTargeting.EnemyCirclePoint,
                Delivery = SkillDelivery.Projectile,
                MinRing = 1,
                FixedRing = 0,
                TargetParams = new Dictionary<string, string>(StringComparer.Ordinal) { { "radius", "4" } },
                DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { "speed", "25" }, { "pattern", "linear" }, { Key, weaponPrefab }
                }
            };
            def.Payloads.Add(new SkillDefPayloadV3
            {
                Kind = SkillPayloadKind.Damage,
                Params = new Dictionary<string, string>(StringComparer.Ordinal) { { "scale", "1" }, { "type", "blunt" } }
            });
            return def;
        }

        private static SkillTemplate Archetype(string id)
        {
            List<SkillTemplate> all = SkillDefV3TemplateSeeds.BuildArchetypes();
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Id == id) return all[i];
            }
            Assert.Fail("找不到原型模板：" + id);
            return null;
        }

        /// <summary>取某个方法从签名行到与之匹配的右花括号的方法体（源码结构锁用）。</summary>
        private static string ExtractMethodBody(string source, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(source, signature);
        }

        private static int CountOccurrences(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        // ============================================================================================
        // ⑦ 废案残留锁（m8-cleanup）：等级驱动档位链的宿主包装必须保持删除
        // ============================================================================================

        [Fact]
        public void Host_LevelDrivenTierWrappers_StayDeleted()
        {
            // 档位自 0.18.0 起由觉醒随机定死（SoulState.ModelTier / EffectiveTier）；等级链只剩 Core 纯函数
            // （TierIndexForLevel / WeaponPrefabForLevel / ArmorPrefabForLevel）做测试对账。
            // 宿主若再长回这四个包装，就会重新出现「等级驱动」与「觉醒定死」两套口径并存。
            string ss = ReadSource("src", "SkillSystem.cs");
            Assert.DoesNotContain("public static int TierIndex(string soulId, int level)", ss);
            Assert.DoesNotContain("public static string TierPrefab(string soulId, int level)", ss);
            Assert.DoesNotContain("public static string WeaponPrefab(string soulId)", ss);
            Assert.DoesNotContain("public static string ArmorPrefab(string soulId, int level)", ss);
            // 现役只剩 SoulState 版（EffectiveTier）——防「删过头」把显示链一起断掉
            Assert.Contains("public static string TierPrefab(SoulState soul)", ss);
            Assert.Contains("public static string ArmorPrefab(SoulState soul)", ss);
        }
    }
}
