using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 真身 HUD · 怪物招名中文短名（尘 2026-12-08 端内实测拍板）。
    ///
    /// <para>被修的缺陷原貌：HUD 槽名硬上限 4 字（`HudViewModel.SkillNameMaxChars`），而模板招名取自怪物
    /// 那件隐形武器名。巨魔三招 `troll_punch` / `troll_groundslam` / `troll_throw` 截断后**全是 `trol`**，
    /// 三个槽写着同一个词，玩家分不清按哪个键放哪招。</para>
    ///
    /// <para>本文件两半：**前半**是 Core 纯函数的行为锁（可直接跑）；**后半**是宿主面源码锁
    /// （`DouluoHud` / `ConsoleCommands` 带 Unity 依赖跑不了行为，只能钉文本不变量）。</para>
    ///
    /// <para>**补审（a09981fa）教训**：验收数据必须是端内探针 dump 的**全池**（22 只兽 / 62 条招名），
    /// 不是手挑的一小撮。上一版只测 37 条精选名单，于是石魔两招都读「攻击」、Seeker 三招回落截成 `seek`、
    /// 飞行砸与地面砸都读「砸击」——测试全绿而端内仍撞名。现由 `PoolAttacks` 一表到底，
    /// `全池规模锁_21只兽57条招名` 防止名单被裁回「精选」。</para>
    ///
    /// <para>**B1 同步（兽武魂真身重做 · 规格 v2.2 §2.9 ／ 口径卡 K10）**：真身重做把 7 条不干净怪物招剔出招池
    /// （4 嘲讽攻击类型 None：B06#1/B18#0/B20#3/B23#1；2 飞行开关：B16#0/B16#1；1 产卵 B20#1），
    /// 池 **62→55**。本表按新口径同步（**同步不是放宽**：仍是全量逐条表、数量仍用 `Assert.Equal` 硬等值，
    /// 只少 7 条被剔的招；哪 7 条逐条钉在 `BeastAttackPoolFilterRulesTests.被剔7条逐条快照_四嘲讽两飞行一产卵`，
    /// 改了口径两边会一起红）。规格 §2.9 早就写明「池 62→55、逐只剩余」，即预留口子；此处按预留口子同步。</para>
    ///
    /// <para>**B17 缺口补（2026-12-20，非放宽同步）**：B17 冰霜巨魔自 F-23 起映射 `TrollFrost`（武器池
    /// `m_defaultItems` 5 件），本表 B17 三行订正为实际 5 行（trollsnow_punch / groundslam / throw /
    /// punch_r / groundslam_r；投掷经剥离白名单后保留）⇒ 全池 **62→55 的 55 变 57**（B17 由 3 变 5）。</para>
    /// </summary>
    public sealed class MonsterAttackCnNameRulesTests
    {
        // ============================================================================================
        // 一、词根 → 中文：每个关键词一条样本
        // ============================================================================================

        /// <summary>
        /// 词根样本表（keyword, 样本招名, 期望中文）。
        /// <para>样本优先取**端内实测的真实招名**；只有实测清单里该词根从不出现在「干净位置」时才用合成名
        /// （`stomp` / `breath` / `swipe` 三条，均已就地注明）。`ToCnName_每个词根都有样本且命中期望值` 会逐行
        /// 反向校验「样本里真的含这个词根」，所以样本写错会当场红，不会静默放过。</para>
        /// </summary>
        public static IEnumerable<object[]> KeywordSamples()
        {
            // —— 第一梯队：复合词 / 连写键 ——
            yield return new object[] { "thrustfeint", "charred_greatsword_thrustfeint", "虚刺" };
            yield return new object[] { "spikesweep", "stonegolem_attack3_spikesweep", "扫刺" };
            yield return new object[] { "slam_flying", "seeker_groundslam_flying", "飞砸" };
            // —— 第二梯队：修饰词 ——
            yield return new object[] { "combo", "bjorn_swipe_combo", "连击" };
            yield return new object[] { "flurry", "Barka_WhipFlurry", "乱舞" };
            yield return new object[] { "heavy", "Barka_HeavySwing", "重击" };
            yield return new object[] { "feint", "charred_greatsword_feint", "虚招" };
            // —— 第三梯队：特征词 ——
            yield return new object[] { "headbutt", "Asksvin_Headbutt", "头撞" };
            yield return new object[] { "pounce", "Asksvin_Pounce", "扑击" };
            yield return new object[] { "drive", "Barka_SlamDrive", "冲撞" };
            yield return new object[] { "aoe", "blob_attack_aoe", "范围" };
            yield return new object[] { "egg", "gjall_attack_egg", "产卵" };
            yield return new object[] { "shake", "gjall_attack_shake", "震击" };
            yield return new object[] { "takeoff", "seeker_takeoff", "起飞" };  // 补审三条：原先全落到 null，HUD 三个槽都截成 seek
            yield return new object[] { "pincers", "seeker_pincers", "钳夹" };
            yield return new object[] { "land", "seeker_land", "落地" };
            // —— 第四梯队：基础动词 ——
            yield return new object[] { "claw", "bjorn_claws", "爪击" };          // 复数一并覆盖
            yield return new object[] { "bite", "Asksvin_Bite", "撕咬" };
            yield return new object[] { "whip", "Barka_WhipSlam", "鞭击" };
            yield return new object[] { "slam", "troll_groundslam", "砸击" };
            yield return new object[] { "swing", "charred_greatsword_swing", "挥砍" };
            yield return new object[] { "thrust", "charred_greatsword_thrust", "突刺" };
            yield return new object[] { "punch", "troll_punch", "重拳" };
            yield return new object[] { "stomp", "troll_stomp", "践踏" };          // 合成名（实测清单无此词）
            yield return new object[] { "spit", "gjall_attack_spit", "喷吐" };
            yield return new object[] { "breath", "Drake_breath", "吐息" };        // 合成名（实测清单无此词）
            yield return new object[] { "swipe", "Barka_Swipe", "横扫" };          // 合成名（真实 swipe 招都带 combo/l/r 尾缀）
            yield return new object[] { "jump", "Fenring_attack_jump", "跃击" };
            yield return new object[] { "taunt", "Fenring_taunt", "咆哮" };
            yield return new object[] { "throw", "troll_throw", "投石" };
            yield return new object[] { "spike", "stonegolem_attack1_spike", "尖刺" };   // 补审：与 spikesweep 原先都读「攻击」
            yield return new object[] { "melee", "wraith_melee", "近战" };      // 补审：原先 null（截成 wrai）
            yield return new object[] { "talon", "volture_talons", "利爪" };     // 补审：原先 null（截成 volt）
            yield return new object[] { "sword", "skeleton_sword", "剑击" };     // 补审：原先 null（截成 skel）
            // —— 第五梯队：最泛 ——
            yield return new object[] { "attack", "Serpent_attack", "攻击" };
        }

        [Theory]
        [MemberData(nameof(KeywordSamples))]
        public void ToCnName_每个词根都有样本且命中期望值(string keyword, string sourceName, string expected)
        {
            Assert.Contains(keyword, sourceName.ToLowerInvariant(), System.StringComparison.Ordinal);
            Assert.Equal(expected, MonsterAttackCnNameRules.ToCnName(sourceName));
        }

        /// <summary>
        /// **漏测即红**：从规则源码里把 `new Entry("xxx", "yyy")` 的关键词全抽出来，逐个要求
        /// ① 样本表里有它；② 拿它拼一个探针名真的能翻出中文。新增词根却不加样本 → 本用例当场红
        /// （防「表加了、没人验、翻错也没人知道」）。
        /// </summary>
        [Fact]
        public void 每个关键词都有对应样本且可命中()
        {
            List<string> sourceKeywords = KeywordsFromSource();
            Assert.True(sourceKeywords.Count >= 20, "规则表关键词数量异常少：" + sourceKeywords.Count);

            var covered = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (object[] row in KeywordSamples()) covered.Add((string)row[0]);

            foreach (string kw in sourceKeywords)
            {
                Assert.True(covered.Contains(kw), "关键词「" + kw + "」在规则表里但样本表没覆盖（漏测）");
                Assert.False(string.IsNullOrEmpty(MonsterAttackCnNameRules.ToCnName("probe_" + kw)),
                    "关键词「" + kw + "」拼成探针名后翻不出来");
            }

            foreach (string kw in covered)
                Assert.Contains(kw, sourceKeywords);
        }

        // ============================================================================================
        // 二、具体词优先于通用词（顺序即优先级）
        // ============================================================================================

        /// <summary>
        /// 实测里真实撞车的组合：同一个招名里同时含两个关键词，**更具体的那个必须赢**。
        /// 每行第三列是「若顺序写反会得到的错名」，第四列是正确名 —— 断言只认正确名。
        /// </summary>
        [Theory]
        [InlineData("troll_groundslam", "砸击", "攻击")]         // slam 必须先于最泛的 attack
        [InlineData("bjorn_swipe_combo", "连击", "横扫")]        // combo 是修饰词，先于 swipe
        [InlineData("Barka_HeavySwing", "重击", "挥砍")]         // heavy 是修饰词，先于 swing
        [InlineData("Barka_WhipFlurry", "乱舞", "鞭击")]         // flurry 是修饰词，先于 whip
        [InlineData("Fenring_attack_claw", "爪击", "攻击")]       // 具体动词先于 attack
        [InlineData("gjall_attack_spit", "喷吐", "攻击")]
        [InlineData("blob_attack_aoe", "范围", "攻击")]
        [InlineData("charred_greatsword_thrustfeint", "虚刺", "突刺")]   // 复合词先于它的两个组成部分
        [InlineData("Barka_SlamDrive", "冲撞", "砸击")]          // drive 让 SlamDrive 不与 Backslam 同名
        [InlineData("Barka_WhipSlam", "鞭击", "砸击")]           // whip 先于 slam，Barka 已有「砸击」
        [InlineData("stonegolem_attack3_spikesweep", "扫刺", "尖刺")]   // spikesweep 先于 spike（补审：否则石魔两招同名）
        [InlineData("seeker_groundslam_flying", "飞砸", "砸击")]        // slam_flying 先于 slam（补审：否则与地面砸同名）
        [InlineData("charred_greatsword_swing", "挥砍", "剑击")]        // sword 不能吃掉 greatsword 里的 swing
        public void ToCnName_具体词优先于通用词(string sourceName, string expected, string wrongCandidate)
        {
            string actual = MonsterAttackCnNameRules.ToCnName(sourceName);
            Assert.Equal(expected, actual);
            Assert.NotEqual(wrongCandidate, actual);
        }

        /// <summary>
        /// 顺序锁（结构面）：优先级靠数组顺序表达，所以直接在源码上钉几条「谁必须排在谁前面」。
        /// 改顺序而没改测试 = 有人偷偷重排了表，本条必红。
        /// </summary>
        [Fact]
        public void 优先级顺序_源码里钉死()
        {
            List<string> kw = KeywordsFromSource();

            Assert.Equal("attack", kw[kw.Count - 1]);   // 最泛的必须压到最后

            AssertBefore(kw, "thrustfeint", "feint");
            AssertBefore(kw, "thrustfeint", "thrust");
            AssertBefore(kw, "combo", "swipe");
            AssertBefore(kw, "flurry", "whip");
            AssertBefore(kw, "heavy", "swing");
            AssertBefore(kw, "drive", "slam");
            AssertBefore(kw, "whip", "slam");
            AssertBefore(kw, "claw", "attack");
            AssertBefore(kw, "spit", "attack");
            AssertBefore(kw, "aoe", "attack");
            AssertBefore(kw, "taunt", "attack");
            // 补审新增的三组顺序锁
            AssertBefore(kw, "spikesweep", "spike");   // 石魔：扫刺先于尖刺
            AssertBefore(kw, "slam_flying", "slam");   // Seeker：连写键先于 slam
            AssertBefore(kw, "spike", "attack");       // 尖刺先于最泛的 attack
            AssertBefore(kw, "swing", "sword");        // 反序锁：greatsword 含 sword，sword 必须压在 swing 之后
            AssertBefore(kw, "thrust", "sword");
        }

        // ============================================================================================
        // 三、尾号：Wolf_Attack1/2/3 必须三个不同名
        // ============================================================================================

        /// <summary>
        /// 同族三招靠尾号区分（**本单最容易翻车的一条**：都读「攻击」= 毛病原样复发）。
        /// 同时钉住「汉字而不是阿拉伯数字」的选择：`攻击一` 而不是 `攻击1`（HUD 全中文，扫读更快，
        /// 且 `1` 与形近字混淆风险比汉字高）。三字都在 4 字上限内。
        /// </summary>
        [Fact]
        public void Wolf三连_必须三个不同的名字()
        {
            string a1 = MonsterAttackCnNameRules.ToCnName("Wolf_Attack1");
            string a2 = MonsterAttackCnNameRules.ToCnName("Wolf_Attack2");
            string a3 = MonsterAttackCnNameRules.ToCnName("Wolf_Attack3");

            Assert.Equal("攻击一", a1);
            Assert.Equal("攻击二", a2);
            Assert.Equal("攻击三", a3);

            Assert.NotEqual(a1, a2);
            Assert.NotEqual(a2, a3);
            Assert.NotEqual(a1, a3);
        }

        /// <summary>尾号只在「名字真的以数字结尾」时生效，且必须是 1~9；0 或两位数不当尾号。</summary>
        [Theory]
        [InlineData("bjorn_slam2", "砸击二")]
        [InlineData("bjorn_slam9", "砸击九")]
        [InlineData("bjorn_slam0", "砸击")]     // 尾号只认 1~9
        [InlineData("bjorn_slam10", "砸击")]    // 两位数不当尾号（末字符是 0）
        [InlineData("bjorn_slam", "砸击")]      // 无尾号
        public void ToCnName_尾号后缀(string sourceName, string expected)
        {
            Assert.Equal(expected, MonsterAttackCnNameRules.ToCnName(sourceName));
        }

        /// <summary>
        /// 左右对称招：`bjorn_swipe_l` / `bjorn_swipe_r` 若都读「横扫」又是同字，按末段 l/r 追加左/右。
        /// 这是本表唯一一处基于命名惯例（未端内验证）的推断 —— 即使猜错，显示退化成「横扫左」也只是措辞偏差。
        /// </summary>
        [Theory]
        [InlineData("bjorn_swipe_l", "横扫左")]
        [InlineData("bjorn_swipe_r", "横扫右")]
        [InlineData("bjorn_swipe_left", "横扫左")]
        [InlineData("bjorn_swipe_right", "横扫右")]
        public void ToCnName_左右后缀(string sourceName, string expected)
        {
            Assert.Equal(expected, MonsterAttackCnNameRules.ToCnName(sourceName));
        }

        // ============================================================================================
        // 四、原始缺陷的回归锚：巨魔三招不再同名
        // ============================================================================================

        /// <summary>
        /// 端内实测原缺陷：`troll_punch` / `troll_groundslam` / `troll_throw` 截成 4 字后全是 `trol`。
        /// 本用例就是那条缺陷的墓志铭 —— 三者必须互不相同、且全部 ≤4 字（HUD 不会二次截断）。
        /// </summary>
        [Fact]
        public void 巨魔三招_不再塌成同一个trol()
        {
            string punch = MonsterAttackCnNameRules.ToCnName("troll_punch");
            string slam = MonsterAttackCnNameRules.ToCnName("troll_groundslam");
            string thr = MonsterAttackCnNameRules.ToCnName("troll_throw");

            Assert.Equal("重拳", punch);
            Assert.Equal("砸击", slam);
            Assert.Equal("投石", thr);

            // 改造前 HUD 的样子：原名按 4 字硬截断 ⇒ 三招全是 "trol"（就地复算，不碰 HUD 私有方法）
            Assert.Equal("trol", "troll_punch".Substring(0, HudViewModel.SkillNameMaxChars));
            Assert.NotEqual("trol", punch);
            Assert.NotEqual(slam, punch);
            Assert.NotEqual(thr, punch);
            Assert.NotEqual(slam, thr);
        }

        // ============================================================================================
        // 五、兜底：匹配不到 = null；空/null/空白不崩
        // ============================================================================================

        /// <summary>
        /// 装备件（甲/盔/盾）在端内也上到了源码锁的名单里，但它们动画名为空，早被
        /// `MonsterAttackTemplateRules.IsUsable` 挡在招池之外 —— 不会进 HUD。**本表的立场：不为它们编映射，
        /// 但也绝不因为它们崩**（匹配不到 → null → 调用方回落原名）。这类名字同时充当「无词根」的负样本。
        /// <para>注：「StoneGolem_spikes」已从本表移出 —— `spike` 成为合法词根后它会翻成「尖刺」（见
        /// `装备件命中词根也无害` 用例），拿它当「无词根」负样本已是假话。</para>
        /// </summary>
        [Theory]
        [InlineData("Charred_Breastplate")]
        [InlineData("Charred_Helmet")]
        [InlineData("Charred_HipCloth")]
        [InlineData("ShieldWood")]
        [InlineData("StoneGolem_hat")]
        [InlineData("troll")]          // 只有怪物名、没有招名
        [InlineData("_")]              // 全分隔符
        [InlineData("123")]
        public void ToCnName_匹配不到返回null(string sourceName)
        {
            Assert.Null(MonsterAttackCnNameRules.ToCnName(sourceName));
        }

        /// <summary>
        /// `StoneGolem_spikes` 命中词根 `spike` ⇒「尖刺」。「装装备件要不要翻」是个假问题：它动画名为空，
        /// `MonsterAttackTemplateRules.IsUsable` 永远不会把它交到 HUD；就算真交到了，显示一个正确无害的中文名
        /// 也远优于“spik”截断。本条把这个“新事实”钉住，以后谁改 `spike` 词根本条会先红。
        /// </summary>
        [Fact]
        public void 装备件命中词根也无害()
        {
            Assert.Equal("尖刺", MonsterAttackCnNameRules.ToCnName("StoneGolem_spikes"));
            Assert.True(MonsterAttackCnNameRules.ToCnName("StoneGolem_spikes").Length <= MonsterAttackCnNameRules.MaxChars);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("\t\n")]
        public void ToCnName_空输入不崩且返回null(string sourceName)
        {
            Assert.Null(MonsterAttackCnNameRules.ToCnName(sourceName));
        }

        [Fact]
        public void ToCnName_大小写不敏感且忽略首尾空白()
        {
            Assert.Equal("重拳", MonsterAttackCnNameRules.ToCnName("TROLL_PUNCH"));
            Assert.Equal("重拳", MonsterAttackCnNameRules.ToCnName("Troll_Punch"));
            Assert.Equal("攻击二", MonsterAttackCnNameRules.ToCnName("WOLF_ATTACK2"));
            Assert.Equal("重击", MonsterAttackCnNameRules.ToCnName("barka_heavyswing"));
            Assert.Equal("砸击", MonsterAttackCnNameRules.ToCnName("  troll_groundslam  "));
            Assert.Equal("咆哮", MonsterAttackCnNameRules.ToCnName("Serpent_TAUNT"));
        }

        [Fact]
        public void ToCnName_纯函数_同输入同输出()
        {
            string first = MonsterAttackCnNameRules.ToCnName("troll_groundslam");
            string second = MonsterAttackCnNameRules.ToCnName("troll_groundslam");
            Assert.Equal(first, second);
        }

        // ============================================================================================
        // 六、长度与覆盖：**全池**（剔 7 条后的 57 条招名；端内探针 dump 原 62 条＋B17 缺口补 2 条＝64）≤4 字、逐条命中、同怪不同名
        // ============================================================================================

        /// <summary>
        /// 端内探针 dump 的一条招：`.scratch/atkflags-all-rerun-223ff277.txt` 的 `dd: atkflags` 行逐条照抄
        /// （只收 `anim` 非空 = 真的会进招池；动画为空的装备件另见 <see cref="NotAnAttackNames"/>）。
        /// <para>为何按「兽号」而不是 prefab 前缀分组：dump 里 B08 / B17 曾是两只共用同一套武器名的 Troll
        /// （F-23 后 B17 映射 `TrollFrost`、武器池另成一套 `trollsnow_*`），只有兽号能把同一只怪稳定分开；
        /// B02 Bjorn 与 B25 Unbjorn 也是两套 prefab。</para>
        /// <para>**这是本单的验收数据源**。上一版只用一张 37 条的手挑名单，于是石魔两招同名、Seeker 三招回落
        /// 截断全没被测到 —— 测试全绿、端内仍撞名（补审 a09981fa 发现）。</para>
        /// </summary>
        private sealed class PoolAttack
        {
            public readonly string Soul;   // dump 的兽号（B01…B28）＝「同一只怪」的判定依据
            public readonly string Name;   // 隐形武器名 = MonsterAttackTemplate.SourceName（HUD 真正拿到的串）
            public readonly string Cn;     // 期望中文短名（HUD 上应当出现的字）

            public PoolAttack(string soul, string name, string cn)
            {
                Soul = soul;
                Name = name;
                Cn = cn;
            }
        }

        /// <summary>端内探针 dump 的 22 只兽 / 原 62 条招名（`attacks=68` 是含 6 件动画为空装备的**武器件**数）；
        /// **B1 剔 7 条后＝55 条**；**B17 缺口补后本表＝57 条**（B17 按 TrollFrost 实际池订正为 5 招，被剔的 7 条
        /// 以注释形式留在原位，便于对照）。</summary>
        private static readonly PoolAttack[] PoolAttacks =
        {
            // —— B01 Wolf：同族三招靠尾号区分 ——
            new PoolAttack("B01", "Wolf_Attack1", "攻击一"),
            new PoolAttack("B01", "Wolf_Attack2", "攻击二"),
            new PoolAttack("B01", "Wolf_Attack3", "攻击三"),
            // —— B02 Bjorn：6 招（横扫分左右 + 连段）——
            new PoolAttack("B02", "bjorn_bite", "撕咬"),
            new PoolAttack("B02", "bjorn_claws", "爪击"),
            new PoolAttack("B02", "bjorn_swipe_l", "横扫左"),
            new PoolAttack("B02", "bjorn_swipe_r", "横扫右"),
            new PoolAttack("B02", "bjorn_swipe_combo", "连击"),
            new PoolAttack("B02", "bjorn_slam", "砸击"),
            // —— B03 Boar ——
            new PoolAttack("B03", "boar_base_attack", "攻击"),
            // —— B04 Deer：dump 明写「prefab 无 Humanoid（读不到武器池）」⇒ 0 招，本表不列，HUD 三格留空 ——
            // —— B05 Hatchling ——
            new PoolAttack("B05", "hatchling_spit_cold", "喷吐"),
            // —— B06 Serpent ——
            new PoolAttack("B06", "Serpent_attack", "攻击"),
            // [B1 剔 · 规格 §2.9] Serpent_taunt（攻击类型 None 嘲讽，4 条之一）——不在池内
            // —— B07 Lox ——
            new PoolAttack("B07", "lox_bite", "撕咬"),
            new PoolAttack("B07", "lox_stomp", "践踏"),      // 精选名单漏了这条，旧注释才误记「实测未出现」
            // —— B08 Troll ——
            new PoolAttack("B08", "troll_punch", "重拳"),
            new PoolAttack("B08", "troll_groundslam", "砸击"),
            new PoolAttack("B08", "troll_throw", "投石"),
            // —— B10 Skeleton（ShieldWood 动画为空，不进池）——
            new PoolAttack("B10", "skeleton_sword", "剑击"),            // 补审：原 null（HUD 截成 skel）
            // —— B11 StoneGolem（hat / spikes 是装备件，动画为空）——
            new PoolAttack("B11", "stonegolem_attack1_spike", "尖刺"),   // 补审：与下一条原先都读「攻击」
            new PoolAttack("B11", "stonegolem_attack3_spikesweep", "扫刺"),
            // —— B14 Wraith ——
            new PoolAttack("B14", "wraith_melee", "近战"),      // 补审：原 null（HUD 截成 wrai）
            // —— B15 Blob ——
            new PoolAttack("B15", "blob_attack_aoe", "范围"),
            // —— B16 Seeker：本案剔 2 条后剩 5 招（补审时是 7 招重灾区）——
            // [B1 剔 · 规格 §2.9] seeker_takeoff（飞行开关 toggleFlying，2 条之一）——不在池内
            // [B1 剔 · 规格 §2.9] seeker_land（飞行开关 toggleFlying）——不在池内
            new PoolAttack("B16", "seeker_pincers", "钳夹"),             // 原 null
            new PoolAttack("B16", "seeker_claw_left", "爪击左"),
            new PoolAttack("B16", "seeker_claw_right", "爪击右"),
            new PoolAttack("B16", "seeker_groundslam", "砸击"),
            new PoolAttack("B16", "seeker_groundslam_flying", "飞砸"),   // 原先与上一条都读「砸击」
            // —— B17 冰霜巨魔（F-23 后 prefab=TrollFrost；B17 缺口补订正为实际 5 招，投掷剥生成后留池）——
            new PoolAttack("B17", "trollsnow_punch", "重拳"),
            new PoolAttack("B17", "trollsnow_groundslam", "砸击"),
            new PoolAttack("B17", "trollsnow_throw", "投石"),
            new PoolAttack("B17", "trollsnow_punch_r", "重拳右"),
            new PoolAttack("B17", "trollsnow_groundslam_r", "砸击右"),
            // —— B18 Fenring ——
            // [B1 剔 · 规格 §2.9] Fenring_taunt（攻击类型 None 嘲讽）——不在池内
            new PoolAttack("B18", "Fenring_attack_claw", "爪击"),
            new PoolAttack("B18", "Fenring_attack_jump", "跃击"),
            // —— B19 Asksvin ——
            new PoolAttack("B19", "Asksvin_Bite", "撕咬"),
            new PoolAttack("B19", "Asksvin_Headbutt", "头撞"),
            new PoolAttack("B19", "Asksvin_Pounce", "扑击"),
            // —— B20 Gjall ——
            new PoolAttack("B20", "gjall_attack_spit", "喷吐"),
            // [B1 剔 · 规格 §2.9] gjall_attack_egg（产卵：弹体命中生成带 SpawnAbility，会真孵壁虱幼体）——不在池内
            new PoolAttack("B20", "gjall_attack_shake", "震击"),
            // [B1 剔 · 规格 §2.9] gjall_attack_taunt（攻击类型 None 嘲讽）——不在池内
            // —— B23 BonemawSerpent ——
            new PoolAttack("B23", "BonemawSerpent_spit", "喷吐"),
            // [B1 剔 · 规格 §2.9] BonemawSerpent_taunt（攻击类型 None 嘲讽）——不在池内
            new PoolAttack("B23", "BonemawSerpent_bite", "撕咬"),
            // —— B25 Unbjorn：与 B02 Bjorn 同一套招名 ——
            new PoolAttack("B25", "unbjorn_bite", "撕咬"),
            new PoolAttack("B25", "unbjorn_claws", "爪击"),
            new PoolAttack("B25", "unbjorn_swipe_l", "横扫左"),
            new PoolAttack("B25", "unbjorn_swipe_r", "横扫右"),
            new PoolAttack("B25", "unbjorn_swipe_combo", "连击"),
            new PoolAttack("B25", "unbjorn_slam", "砸击"),
            // —— B26 Volture ——
            new PoolAttack("B26", "volture_talons", "利爪"),    // 补审：原 null（HUD 截成 volt）
            // —— B27 Barka：5 招全不同（重击 / 冲撞 / 乱舞 / 鞭击 / 砸击）——
            new PoolAttack("B27", "Barka_HeavySwing", "重击"),
            new PoolAttack("B27", "Barka_SlamDrive", "冲撞"),
            new PoolAttack("B27", "Barka_WhipFlurry", "乱舞"),
            new PoolAttack("B27", "Barka_WhipSlam", "鞭击"),
            new PoolAttack("B27", "Barka_Backslam", "砸击"),
            // —— B28 Charred_Melee：4 招（甲 / 盔 / 腰布动画为空）——
            new PoolAttack("B28", "charred_greatsword_swing", "挥砍"),
            new PoolAttack("B28", "charred_greatsword_thrust", "突刺"),
            new PoolAttack("B28", "charred_greatsword_feint", "虚招"),
            new PoolAttack("B28", "charred_greatsword_thrustfeint", "虚刺"),
        };

        /// <summary>
        /// dump 里**不在招池**的武器件（盾/甲/盔/帽/尖刺，`anim` 为空）：它们被 `IsUsable` 挡在外面，
        /// 只用来验「不崩 + ≤4 字」。注意 `StoneGolem_spikes` 现在会命中 `spike` ⇒「尖刺」，这是无害的（见
        /// `装备件命中词根也无害`）。
        /// </summary>
        private static readonly string[] NotAnAttackNames =
        {
            "Charred_Breastplate", "Charred_Helmet", "Charred_HipCloth",
            "ShieldWood", "StoneGolem_hat", "StoneGolem_spikes",
        };

        [Fact]
        public void 全池招名逐条对照期望名()
        {
            var wrong = new List<string>();
            foreach (PoolAttack a in PoolAttacks)
            {
                string cn = MonsterAttackCnNameRules.ToCnName(a.Name);
                if (cn != a.Cn)
                    wrong.Add(a.Soul + " " + a.Name + "→" + (cn ?? "null") + "（期望 " + a.Cn + "）");
            }

            Assert.True(wrong.Count == 0, "映射与全池验收单不符：" + string.Join(" / ", wrong.ToArray()));
        }

        /// <summary>
        /// **规模锁（补审根因的墓志铭）**：dump 的 `attacks=68` 是「武器件数」（含 6 件动画为空的装备），
        /// 真正的招原是 **62 条 / 21 只兽有招**（B04 Deer 读不到 Humanoid，0 招）；**B1 剔 7 条后＝55 条 / 21 只**；
        /// **B17 缺口补后＝57 条 / 21 只**（B17 = TrollFrost 实际 5 招，投掷剥生成后保留）。
        /// 上一版只测 37 条手挑名单，所以石魔 / Seeker 的真实招名从没进过测试。谁把这张表裁回「精选」，本条当场红。
        /// <para>**B1 同步（规格 v2.2 §2.9 预留口子，非放宽）**：数量仍是 `Assert.Equal` 硬等值 62→55（现 57），
        /// 逐只在册的兽号仍全查；被剔 7 条与 B17 订正逐条钉在 `BeastAttackPoolFilterRulesTests`（含变异反例）。</para>
        /// </summary>
        [Fact]
        public void 全池规模锁_21只兽57条招名()
        {
            Assert.Equal(57, PoolAttacks.Length);

            var souls = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (PoolAttack a in PoolAttacks) souls.Add(a.Soul);

            Assert.Equal(21, souls.Count);              // 22 只兽 − B04 Deer（无武器池）
            Assert.False(souls.Contains("B04"), "B04 Deer 在 dump 里读不到武器池，本表不该有它");
            Assert.True(souls.Contains("B11"), "石魔（补审撞名兽）必须在全池表里");
            Assert.True(souls.Contains("B16"), "Seeker（补审 3 null + 撞名）必须在全池表里");
        }

        /// <summary>
        /// **本单真正的验收标准**：同一只怪的几种招在 HUD 上必须**互不同名**。当年「trol/trol/trol」错在
        /// 截断把不同招撞成同名，若新表只是把「trol」换成三个「攻击」，毛病一模一样（只是换了字符）。
        /// <para>按 **dump 兽号**分组（不是 prefab 前缀）：F-23 前 B08 / B17 是两只共用同一套武器名的 Troll，
        /// 按前缀会被并成一组；按兽号才是「同一只怪」的真口径。补审正是这里漏的 —— 石魔两招「攻击」、Seeker
        /// 两招「砸击」在旧的 37 条名单里根本不存在，所以测试全绿而端内仍撞名。</para>
        /// </summary>
        [Fact]
        public void 同一只怪的多招不得同名()
        {
            var groups = new Dictionary<string, List<string>>(System.StringComparer.Ordinal);
            var order = new List<string>();

            foreach (PoolAttack a in PoolAttacks)
            {
                if (!groups.ContainsKey(a.Soul)) { groups.Add(a.Soul, new List<string>()); order.Add(a.Soul); }
                groups[a.Soul].Add(MonsterAttackCnNameRules.ToCnName(a.Name) ?? a.Name);
            }

            var dup = new List<string>();
            foreach (string soul in order)
            {
                List<string> names = groups[soul];
                var seen = new HashSet<string>(System.StringComparer.Ordinal);
                foreach (string display in names)
                    if (!seen.Add(display)) dup.Add(soul + " 重复了「" + display + "」");
            }

            Assert.True(dup.Count == 0, "同一只怪多招同名（玩家仍分不清）：" + string.Join(" / ", dup.ToArray()));
        }

        /// <summary>
        /// **覆盖锚**：全池 55 条招名（B1 剔 7 条后）必须逐条命中（非 null）。任何一条漏翻，HUD 就退回英文 4 字截断
        /// （`seek` / `wrai` / `volt` / `skel`）—— 本单等于没做完。补审发现的 6 条 null 就是被这条漏掉的。
        /// </summary>
        [Fact]
        public void 全池招名逐条命中()
        {
            var missed = new List<string>();
            foreach (PoolAttack a in PoolAttacks)
                if (MonsterAttackCnNameRules.ToCnName(a.Name) == null) missed.Add(a.Soul + " " + a.Name);

            Assert.True(missed.Count == 0, "未命中（会退回原英文截断）：" + string.Join(" / ", missed.ToArray()));
        }

        /// <summary>
        /// **长度铁律**：HUD 按 4 字硬截断，映射结果一旦超过 4 字就是白做（截断点会落在词中间）。
        /// 这里把全池招名 + 装备件 + 全部词根探针（含尾号 / 左右后缀两种变体）一起过一遍。
        /// </summary>
        [Fact]
        public void 所有映射结果不超过4字()
        {
            var tooLong = new List<string>();

            foreach (PoolAttack a in PoolAttacks) CheckLen(a.Name, tooLong);
            foreach (string name in NotAnAttackNames) CheckLen(name, tooLong);
            foreach (string kw in KeywordsFromSource())
            {
                CheckLen("probe_" + kw, tooLong);
                CheckLen("probe_" + kw + "2", tooLong);   // 带尾号也不能超
                CheckLen("probe_" + kw + "_l", tooLong);  // 带左右后缀也不能超
            }

            Assert.True(tooLong.Count == 0, "超过 4 字：" + string.Join(" / ", tooLong.ToArray()));
        }

        /// <summary>4 字上限必须与 HUD 同源：两处漂移（比如以后有人把 HUD 放宽到 6 字）本锁必红。</summary>
        [Fact]
        public void MaxChars与HUD上限相等()
        {
            Assert.Equal(HudViewModel.SkillNameMaxChars, MonsterAttackCnNameRules.MaxChars);
            Assert.Equal(4, MonsterAttackCnNameRules.MaxChars);   // 顺带钉住「本单不许改 HUD 上限」
        }

        /// <summary>映射结果必须是中文（防有人手滑填英文/数字，4 字上限会当场把英文截成鬼画符）。</summary>
        [Fact]
        public void 映射结果全是中文字符()
        {
            foreach (PoolAttack row in PoolAttacks)
            {
                string name = row.Name;
                string cn = MonsterAttackCnNameRules.ToCnName(name);
                Assert.NotNull(cn);
                Assert.InRange(cn.Length, 1, MonsterAttackCnNameRules.MaxChars);
                foreach (char c in cn)
                    Assert.True(c >= 0x4E00 && c <= 0x9FFF, name + " 的映射「" + cn + "」含非汉字字符：" + c);
            }
        }

        // ============================================================================================
        // 七、Core 纯洁性（本仓 Core 工程铁律）
        // ============================================================================================

        [Fact]
        public void Core文件零Unity零BepInEx零catch()
        {
            string rules = ReadSource("src", "Core", "MonsterAttackCnNameRules.cs");

            Assert.DoesNotContain("using UnityEngine", rules, System.StringComparison.Ordinal);
            Assert.DoesNotContain("using BepInEx", rules, System.StringComparison.Ordinal);
            Assert.DoesNotContain("catch (", rules, System.StringComparison.Ordinal);
            Assert.DoesNotContain("input.SkillName", rules, System.StringComparison.Ordinal);   // 不越界碰 HUD 模型
        }

        // ============================================================================================
        // 八、宿主接入面源码锁（DouluoHud / ConsoleCommands 带 Unity 依赖，只能钉文本）
        // ============================================================================================

        /// <summary>
        /// 锁①：`FillTemplateSlot` 里**真的**先查中文名再赋给槽，且**回落原名**（`?? name`）。
        /// 回落是安全网：漏翻只退化成旧显示，绝不出现空槽/乱码。少一半（没 `?? name`）就会在漏翻时
        /// 把 `SkillName` 写成 null ⇒ `ComputeSlot` 判 Empty ⇒ 有招的格子画成空格子，比 `trol` 更糟。
        /// </summary>
        [Fact]
        public void SourceLock01_FillTemplateSlot接中文名且回落原名()
        {
            string hud = ReadSource("src", "DouluoHud.cs");

            Assert.Contains("input.SkillName = MonsterAttackCnNameRules.ToCnName(name) ?? name;",
                hud, System.StringComparison.Ordinal);

            // 赋值必须落在 FillTemplateSlot 内（不是散在别处）
            int method = hud.IndexOf("private static void FillTemplateSlot(", System.StringComparison.Ordinal);
            int assign = hud.IndexOf("MonsterAttackCnNameRules.ToCnName(name) ?? name", System.StringComparison.Ordinal);
            Assert.True(method > 0, "FillTemplateSlot 定义缺失");
            Assert.True(assign > method, "中文名赋值必须落在 FillTemplateSlot 方法体内");
        }

        /// <summary>锁②：**唯一**接入点。地址只有一处才不会出现「HUD 翻一半、探针翻另一半」的分裂口径。</summary>
        [Fact]
        public void SourceLock02_HUD只有一处中文名调用()
        {
            string hud = ReadSource("src", "DouluoHud.cs");
            Assert.Equal(1, CountOf(hud, "MonsterAttackCnNameRules.ToCnName("));
        }

        /// <summary>
        /// 锁③：`SkillNameMaxChars` 保持 4（本单是「翻短」，不是「把上限撑大」）；`ShortName` 仍是唯一截断点。
        /// </summary>
        [Fact]
        public void SourceLock03_HUD字数上限未改()
        {
            string core = ReadSource("src", "Core", "HudViewModel.cs");
            Assert.Contains("public const int SkillNameMaxChars = 4;", core, System.StringComparison.Ordinal);

            string hud = ReadSource("src", "DouluoHud.cs");
            Assert.Contains("if (name.Length <= HudViewModel.SkillNameMaxChars) return name;",
                hud, System.StringComparison.Ordinal);
        }

        /// <summary>锁④：`dd_truebody` 探针的左右键回显追加中文名（`L=troll_punch(重拳)`），端内可一眼核对。</summary>
        [Fact]
        public void SourceLock04_探针回显追加中文名()
        {
            string cmd = ReadSource("src", "ConsoleCommands.cs");

            Assert.Contains("string cn = MonsterAttackCnNameRules.ToCnName(src);", cmd, System.StringComparison.Ordinal);
            Assert.Contains("return cn == null ? src : src + \"(\" + cn + \")\";", cmd, System.StringComparison.Ordinal);
        }

        // ---------- 辅助 ----------

        private static void CheckLen(string name, List<string> offenders)
        {
            string cn = MonsterAttackCnNameRules.ToCnName(name);
            if (cn != null && cn.Length > MonsterAttackCnNameRules.MaxChars)
                offenders.Add(name + "→" + cn);
        }

        private static void AssertBefore(List<string> keywords, string earlier, string later)
        {
            int a = keywords.IndexOf(earlier);
            int b = keywords.IndexOf(later);
            Assert.True(a >= 0, "规则表缺少关键词「" + earlier + "」");
            Assert.True(b >= 0, "规则表缺少关键词「" + later + "」");
            Assert.True(a < b, "优先级顺序错了：「" + earlier + "」必须在「" + later + "」之前");
        }

        /// <summary>
        /// 从规则源码按出现顺序抽出全部关键词（`new Entry("key", "中文")`）。
        /// 不引正则：本仓测试一贯用 `IndexOf` 扫源码，行为可读、失败信息可复现。
        /// </summary>
        private static List<string> KeywordsFromSource()
        {
            string rules = ReadSource("src", "Core", "MonsterAttackCnNameRules.cs");
            var list = new List<string>();
            const string anchor = "new Entry(\"";
            int at = 0;
            while ((at = rules.IndexOf(anchor, at, System.StringComparison.Ordinal)) >= 0)
            {
                int start = at + anchor.Length;
                int end = rules.IndexOf('"', start);
                Assert.True(end > start, "规则表 Entry 字面量格式异常（源码锁锚点漂移）");
                list.Add(rules.Substring(start, end - start));
                at = end;
            }
            return list;
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, System.StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
