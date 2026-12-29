using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 真身 HUD · 怪物招名 → 中文短名（Core 纯逻辑：**零 UnityEngine / 零 BepInEx / 零 try-catch**）
    //
    // 为什么需要这一层（尘 2026-12-08 端内实测）：HUD 槽名硬上限 `HudViewModel.SkillNameMaxChars = 4`
    //   （`DouluoHud.ShortName` 按码位硬截断），而模板招名取自怪物那件隐形武器的名字（`troll_punch` /
    //   `troll_groundslam` / `troll_throw` 之类英文）。巨魔三招截断后全部变成 `trol` —— 三个槽写着同一个
    //   词，玩家分不清哪个是哪个。本层把英文招名翻成 **≤4 字的中文短名**，截断永不发生。
    //
    // 口径四条（拍板）：
    //   ① **匹配不到一律返回 null**。调用方据此回落原名（现状行为逐字不变），所以「漏翻」只会退化成
    //      `trol` 这类旧显示，绝不会变成空格或乱码 —— 失败模式是安全的。
    //   ② **具体词优先于通用词**。实现上就是下面 `Keywords` 数组的**顺序即优先级**：`IndexOf` 命中第一条
    //      就返回，所以谁排在前面谁赢。这不是偷懒——数组顺序是唯一可读、可测、不会「靠字典遍历顺序撞运气」
    //      的表达方式（.NET 的 `Dictionary` 遍历顺序是未定义行为，禁用作匹配优先级载体）。
    //   ③ **不认识的词不做猜测**。装备件（`Charred_Breastplate` / `ShieldWood` / `StoneGolem_hat` 等）
    //      会上到源码锁的测试名单里，但它们本来就被 `MonsterAttackTemplateRules.IsUsable`（动画名为空）挡在
    //      招池之外，永远走不到这里；真走到了也只会返回 null（或撞上某个词根翻个无害的名），不会崩。
    //      注：`StoneGolem_spikes` 撞上 `spike` ⇒「尖刺」，它同样是动画为空的装备件，永远不进 HUD。
    //   ④ **验收按全池，不按精选名单**（补审教训）：本表要保证「同一只怪的每一招都不同名，且每条都命中」，
    //      验收数据必须是端内探针 dump 的**全池**（`.scratch/atkflags-all-rerun-*.txt`：22 只兽 / 62 条招名），
    //      不能是手挑的一小撮。上一版只测了 37 条精选名，于是石魔两招都读「攻击」、Seeker 三招回落截成
    //      `seek`、飞行砸与地面砸都读「砸击」——测试全绿而端内仍撞名。
    //
    // 为什么不做「整名精确表」：端内实测的招名是按 prefab 变的（`Bite` / `bite` / `Asksvin_Bite` 混排），
    //   写死整名会随任何一个 prefab 改字而整片失效。按**词根**匹配 + 优先级，才能用一张小表覆盖 60+ 条招名。
    // ============================================================================================

    /// <summary>
    /// 把怪物武器名（<see cref="MonsterAttackTemplate.SourceName"/>，如 `troll_punch`）映射成 ≤4 字中文短名。
    /// <para>**纯函数**：不读配置、不读时间、不缓存、不写日志、不抛异常；同一输入恒同一输出。</para>
    /// </summary>
    public static class MonsterAttackCnNameRules
    {
        /// <summary>
        /// 中文短名的最大字数（与 <see cref="HudViewModel.SkillNameMaxChars"/> 必须相等，有单测锁死）。
        /// <para>这里**另立一个常量而不是直接引用** HudViewModel：本类要保持「只依赖 BCL」的最薄一层，
        /// 免得将来 HudViewModel 挪走/改名时连累映射表。两处相等由 `MaxCharsMatchesHudLimit` 用例盯着。</para>
        /// </summary>
        public const int MaxChars = 4;

        /// <summary>一条「词根 → 中文」。</summary>
        private struct Entry
        {
            public readonly string Key;
            public readonly string Cn;

            public Entry(string key, string cn)
            {
                Key = key;
                Cn = cn;
            }
        }

        /// <summary>
        /// **顺序即优先级**（先命中先返回）。排列原则：越具体的词越靠前。
        /// <list type="bullet">
        /// <item>第一梯队 = 复合词与连写键 `thrustfeint` / `spikesweep` / `slam_flying`（不先吃掉它们，就会被
        ///   `feint` / `thrust` / `spike` / `slam` 拆成别人的名字）；</item>
        /// <item>第二梯队 = 修饰词 `combo` / `flurry` / `heavy` / `feint`（它们修饰后面的基础动词，
        ///   例如 `swipe_combo` 要读成「连击」而不是「横扫」，`HeavySwing` 要读成「重击」而不是「挥砍」）；</item>
        /// <item>第三梯队 = 有专名义的特征词 `headbutt` / `pounce` / `drive` / `aoe` / `egg` / `shake` /
        ///   `takeoff` / `pincers` / `land`；</item>
        /// <item>第四梯队 = 基础动词与基础名词 `claw` / `bite` / `whip` / `slam` / … / `spike` / `sword`；</item>
        /// <item>第五梯队 = 最泛的 `attack`（放最后，只有前面全不中才轮到它）。</item>
        /// </list>
        /// </summary>
        private static readonly Entry[] Keywords =
        {
            // —— 第一梯队：复合词 / 两词连写键（必须整体吃掉，否则会被下面的单字动词拆散）——
            new Entry("thrustfeint", "虚刺"),   // charred_greatsword_thrustfeint：突刺的虚招，与 feint / thrust 各自成招
            new Entry("spikesweep", "扫刺"),    // stonegolem_attack3_spikesweep：不抢在 spike 前面，石魔两招就都是「尖刺」（补审发现）
            new Entry("slam_flying", "飞砸"),   // seeker_groundslam_flying：**两词连写成一个键**（组合判断，不做裸
                                                // flying）+ 排在 slam 之前，才能与地面砸「砸击」分开（补审发现）

            // —— 第二梯队：修饰词，优先于它所修饰的动词 ——
            new Entry("combo", "连击"),         // bjorn_swipe_combo：连段三连，不是「横扫」
            new Entry("flurry", "乱舞"),        // Barka_WhipFlurry：连续的鞭舞，不是单次「鞭击」
            new Entry("heavy", "重击"),         // Barka_HeavySwing：重挥，不是普通「挥砍」
            new Entry("feint", "虚招"),         // charred_greatsword_feint

            // —— 第三梯队：特征词（自带专义，和基础动词撞车时更该被选中）——
            new Entry("headbutt", "头撞"),      // Asksvin_Headbutt
            new Entry("pounce", "扑击"),        // Asksvin_Pounce
            new Entry("drive", "冲撞"),         // Barka_SlamDrive：撞过去，与 Backslam 的「砸击」区分开
            new Entry("aoe", "范围"),           // blob_attack_aoe：唯一的范围招
            new Entry("egg", "产卵"),           // gjall_attack_egg
            new Entry("shake", "震击"),         // gjall_attack_shake
            new Entry("takeoff", "起飞"),       // seeker_takeoff：起跳上天（原先无词根 ⇒ 回落截成 seek，与另两招同名）
            new Entry("pincers", "钳夹"),       // seeker_pincers：钳形夹击（同上，补审发现）
            new Entry("land", "落地"),          // seeker_land：落地砸（同上）。`land` 是完整单词，全池仅此一条含它；
                                                // 将来若出现 island / highland 类 prefab 名，需改成尾段匹配

            // —— 第四梯队：基础动词与基础名词 ——
            new Entry("claw", "爪击"),          // bjorn_claws / Fenring_attack_claw（"claws" 一并覆盖）
            new Entry("bite", "撕咬"),          // Asksvin_Bite / BonemawSerpent_bite / bjorn_bite
            new Entry("whip", "鞭击"),          // Barka_WhipSlam：排在 slam 之前 ⇒「鞭击」（Barka 已有「砸击」）
            new Entry("slam", "砸击"),          // troll_groundslam / Barka_Backslam / bjorn_slam
            new Entry("swing", "挥砍"),         // charred_greatsword_swing
            new Entry("thrust", "突刺"),        // charred_greatsword_thrust
            new Entry("punch", "重拳"),         // troll_punch
            new Entry("stomp", "践踏"),         // lox_stomp：全池复扫后确认池内确有（旧注释「实测未出现」是精选名单的漏看，已更正）
            new Entry("spit", "喷吐"),          // gjall_attack_spit / BonemawSerpent_spit
            new Entry("breath", "吐息"),        // 全池无此词根（Bonemaw 的吐息在池里叫 _spit ⇒ 喷吐）；按原版吐息招预留
            new Entry("swipe", "横扫"),         // bjorn_swipe_l / bjorn_swipe_r（尾号后缀见 Suffix）
            new Entry("jump", "跃击"),          // Fenring_attack_jump
            new Entry("taunt", "咆哮"),         // Fenring_taunt / Serpent_taunt / BonemawSerpent_taunt
            new Entry("throw", "投石"),         // troll_throw
            new Entry("spike", "尖刺"),          // stonegolem_attack1_spike：石魔两招之一（另一招走 spikesweep）
            new Entry("melee", "近战"),          // wraith_melee：近身抓（原先无词根 ⇒ 回落截成 wrai）
            new Entry("talon", "利爪"),          // volture_talons：爪击（原先无词根 ⇒ 回落截成 volt）
            new Entry("sword", "剑击"),          // skeleton_sword：骷髅的剑（原先无词根 ⇒ 回落截成 skel）。
                                                 // **必须压在 swing / thrust / feint 之后**：`greatsword` 也含 sword，
                                                 // 排前面会把 charred_greatsword_swing 读成「剑击」而不是「挥砍」

            // —— 第五梯队：最泛，压到最后一格 ——
            new Entry("attack", "攻击"),        // Serpent_attack / boar_base_attack / Wolf_Attack1~3
        };

        /// <summary>分节符：招名里出现过的 `_`（实测全是下划线；另收 `-`/空格/`.` 兜其它 prefab 写法）。</summary>
        private static readonly char[] Separators = { '_', '-', ' ', '.' };

        /// <summary>尾号的汉字（1→一 … 9→九）。</summary>
        private const string Digits = "一二三四五六七八九";

        /// <summary>
        /// 把怪物武器名映射成 ≤4 字的中文短名；**匹配不到返回 null**（调用方回落原名，行为与改造前一致）。
        /// <para>大小写不敏感（`TROLL_PUNCH` 与 `troll_punch` 同解），首尾空白忽略。</para>
        /// <para>同名招族的尾号会被翻译成汉字（`Wolf_Attack1/2/3` → 攻击一/攻击二/攻击三），
        /// 左右对称招的尾号同理（`bjorn_swipe_l/r` → 横扫左/横扫右）。详见 <see cref="Suffix"/>。</para>
        /// </summary>
        public static string ToCnName(string sourceName)
        {
            if (string.IsNullOrWhiteSpace(sourceName)) return null;

            string lower = sourceName.Trim().ToLowerInvariant();

            for (int i = 0; i < Keywords.Length; i++)
            {
                if (lower.IndexOf(Keywords[i].Key, StringComparison.Ordinal) < 0) continue;
                return ApplySuffix(Keywords[i].Cn, lower);
            }

            return null;
        }

        /// <summary>基础中文名 + 尾号后缀，再按 <see cref="MaxChars"/> 兜一刀（当前表最长 3 字，此刀是防将来加长条目）。</summary>
        private static string ApplySuffix(string baseName, string lower)
        {
            string joined = baseName + Suffix(lower);
            return joined.Length <= MaxChars ? joined : joined.Substring(0, MaxChars);
        }

        /// <summary>
        /// 尾号后缀（无则空串）。**这是 `Wolf_Attack1/2/3` 不被映射成三个「攻击」的唯一手段**。
        /// <para>为什么必须区分：`Wolf_Attack1/2/3` 是同一族的三招独立动画，若都读「攻击」，HUD 三个槽又是
        /// 一模一样的字 —— 本单要修的毛病（`trol`/`trol`/`trol`）原样复发。</para>
        /// <para>为什么选「攻击一」而不是「攻击壹/贰/叁」：三字中文在 4 字上限内都放得下，但 HUD 只有 0.15s
        /// 一次的刷新频率、玩家是**斜眼扫**过去的。`一/二/三` 是小学一年级就反射识别的字形，`壹/贰/叁` 需要
        /// 读一步再反应；HUD 要的是一眼分清，不是文雅。故取 `攻击一/二/三`。</para>
        /// <para>左右招：`bjorn_swipe_l` / `bjorn_swipe_r` 是同一招的左右两侧，若都读「横扫」则又是同字；
        /// 按末段 `l`/`r`（或 `left`/`right`）追加「左」/「右」。这是**唯一**一处基于未端内验证的推断
        /// （l/r 的语义来自命名惯例）；即便推断有误，显示退化成「横扫左/横扫右」也只是措辞偏差，不会崩、
        /// 不会超长。</para>
        /// </summary>
        private static string Suffix(string lower)
        {
            // ① 尾号：name 以数字 1~9 结尾（Wolf_Attack1 → 一）。必须是整体末字符——中间的数字是版本号/
            //    编号，不该被读成招名的一部分（实测数据里只有 Wolf_Attack1~3 这一族带数字）。
            char last = lower[lower.Length - 1];
            if (last >= '1' && last <= '9') return Digits[last - '1'].ToString();

            // ② 左右：末段是独立单词 l / left / r / right
            string tail = LastToken(lower);
            if (tail == "l" || tail == "left") return "左";
            if (tail == "r" || tail == "right") return "右";

            return string.Empty;
        }

        /// <summary>取末段单词（按 <see cref="Separators"/> 切；无分隔符则返回整串）。</summary>
        private static string LastToken(string lower)
        {
            int cut = lower.LastIndexOfAny(Separators);
            return cut < 0 ? lower : lower.Substring(cut + 1);
        }
    }
}
