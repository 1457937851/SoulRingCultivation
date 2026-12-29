using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 怪物年份体系二期 issue 02「召唤物精细化」：
    ///   ① 政策表：只有调试靶怪净化；驯养保留野生年份 = 既定特性（零行为改动）；幻影天然免疫；
    ///   ② 净化恢复因子：精英体型 / 词缀移速都按 Core 单源除回（禁宿主另抄系数、禁把 1.15 当定值）；
    ///   ③ 墓碑四链：dd_spawndummy 生成后净化时写 Year=0 / Init=true 的墓碑，
    ///      用源码证据把「EnsureInfo 早退 / HpMult 不乘 / 头顶不显示 / RewardKill 不掉环」四条消费链逐一钉死；
    ///   ④ 时序：净化必须先于 SetMaxHealth/SetHealth，否则面板血量仍被 HpMult 污染。
    /// 宿主层带 Unity 依赖，离线只能测纯规则 + 用真实文本子串锁不变量（仓库 M8-17 先例）。
    /// </summary>
    // 本类消费 Affix 静态表（词缀乘子区间/拼串去重）与 CSV 文本：按仓库纪律与 StaticRuntimeState 族同集合串行，
    // 防他类翻 L.UseEnglish / 改静态缓存时与本类的词缀断言交错（隔离属性，零断言改动）。
    [Collection("StaticRuntimeState")]
    public sealed class SummonYearRulesTests
    {
        // ---------- 1. 政策表：只有调试靶怪净化 ----------

        [Fact]
        public void Policy_OnlyDebugDummyPurges()
        {
            foreach (EntityYearSource source in Enum.GetValues(typeof(EntityYearSource)))
            {
                if (source == EntityYearSource.DebugDummy)
                {
                    Assert.True(SummonYearRules.ShouldPurgeYear(source), "调试靶怪必须净化：" + source);
                }
                else
                {
                    Assert.False(SummonYearRules.ShouldPurgeYear(source), "非靶怪不得净化：" + source);
                }
            }

            // 五个来源一个不少（枚举扩位必须同时重新想清楚政策，不能静默默认 false 混过去）
            Assert.Equal(5, Enum.GetValues(typeof(EntityYearSource)).Length);
            // tripwire：下列枚举 int 值**没有契约含义**——EntityYearSource 不持久化、不网络编码
            // （只在本进程内做政策分类），改值只需同步本用例 + docs 参数契约 §11.1 政策表，
            // 不需要换包/存档迁移。它们存在只为「扩位或重排必须显式看一眼」。
            Assert.Equal(0, (int)EntityYearSource.WildMonster);
            Assert.Equal(1, (int)EntityYearSource.TamedAnimal);
            Assert.Equal(2, (int)EntityYearSource.DebugDummy);
            Assert.Equal(3, (int)EntityYearSource.ModPhantom);
            Assert.Equal(4, (int)EntityYearSource.VanillaSummonedMinion);
        }

        // ---------- 2. 驯养保留 = 既定特性（用例名即文档，防未来顺手「修掉」） ----------

        [Fact]
        public void Policy_TamedAnimal_KeepsWildYear()
        {
            // 拍板②：驯养动物保留野生时已掷的年份与词缀，驯服不改强度 —— 这是特性不是缺陷。
            // 真要改行为必须走新的拍板 + 改本用例 + 改 docs/玩家手册.md 3.3.10，不许在宿主偷偷加驯养分支。
            Assert.False(SummonYearRules.ShouldPurgeYear(EntityYearSource.TamedAnimal));
            // 原版 Boss/事件召唤的小怪同样视为野生，保留（不要顺手豁免）
            Assert.False(SummonYearRules.ShouldPurgeYear(EntityYearSource.VanillaSummonedMinion));
            Assert.False(SummonYearRules.ShouldPurgeYear(EntityYearSource.WildMonster));
            // 幻影政策位预留（远期真 Character 化时直接生效，本波不实现）
            Assert.False(SummonYearRules.ShouldPurgeYear(EntityYearSource.ModPhantom));
        }

        // ---------- 3. 恢复因子：精英体型按 Core 常量除回（期望值跟随常量，不硬编码数字） ----------

        [Fact]
        public void PurgeRestore_Elite_DividesScale()
        {
            // ⚠ 波 A §8.5 债①（参数契约）：实现 1.15 vs 设计文档 ×1.2 未拍板。
            // 本用例一律引用 SummonYearRules.EliteScale，不写字面量 —— 尘若拍板 1.2 只改常量一处，测试自动跟随。
            Assert.True(SummonYearRules.EliteScale > 1f, "精英体型必须是放大系数（>1），否则恢复因子方向反了");

            SummonYearRules.ComputePurgeRestore(true, 1f, "", out float scaleDiv, out float speedDiv);
            Assert.Equal(SummonYearRules.EliteScale, scaleDiv);
            Assert.Equal(1f, speedDiv);

            SummonYearRules.ComputePurgeRestore(false, 1f, "", out float scaleDiv2, out float speedDiv2);
            Assert.Equal(1f, scaleDiv2);   // 非精英不缩放，宿主不得做任何除法
            Assert.Equal(1f, speedDiv2);
        }

        // S17 ③：净化恢复因子必须含年份体型，且与精英体型取大不叠乘（与 EnsureInfo 应用值完全同口径）
        [Theory]
        [InlineData(false, 1.0f, 1.0f)]
        [InlineData(false, 1.125f, 1.125f)]
        [InlineData(false, 1.25f, 1.25f)]
        [InlineData(true, 1.0f, 1.15f)]     // 精英下限年：取精英 1.15
        [InlineData(true, 1.10f, 1.15f)]    // 年份体型 < 1.15：取 1.15 不叠乘
        [InlineData(true, 1.15f, 1.15f)]    // 相等
        [InlineData(true, 1.25f, 1.25f)]    // 年份体型 > 1.15：取年份值
        public void PurgeRestore_IncludesYearBodyScale_AndUsesMaxWithElite(bool elite, float yearScale, float expectedScaleDiv)
        {
            SummonYearRules.ComputePurgeRestore(elite, yearScale, "", out float scaleDiv, out float speedDiv);
            Assert.Equal(expectedScaleDiv, scaleDiv, 4);
            Assert.Equal(1f, speedDiv);
        }

        // ---------- 4. 恢复因子：词缀移速走 Affix.SpeedMultiplier 单源 ----------

        [Theory]
        [InlineData("")]           // 无词缀
        [InlineData("swift")]      // 迅捷 ×1.2
        [InlineData("heavy")]      // 沉重 ×0.85
        [InlineData("swift,heavy")]// 两词缀叠加
        [InlineData("stout,sharp")]// 纯生命/伤害词缀：不影响移速
        public void PurgeRestore_AffixSpeed_DividesBySingleSource(string affixCsv)
        {
            SummonYearRules.ComputePurgeRestore(false, 1f, affixCsv, out float scaleDiv, out float speedDiv);

            Assert.Equal(1f, scaleDiv);
            // 单源：宿主不另抄系数表，Core 直接复用 Affix.SpeedMultiplier（Affix.cs）
            Assert.Equal(Affix.SpeedMultiplier(affixCsv), speedDiv);
            Assert.True(speedDiv > 0f, "移速除数必须为正，否则靶怪 m_speed 会被除成 0/负数");
        }

        [Fact]
        public void PurgeRestore_NullAffixCsv_TreatedAsEmpty()
        {
            // ZDO 读回的字符串理论上不会是 null，但宿主直传 null 也不许炸（净化在命令路径上，炸了靶怪就残缺）
            SummonYearRules.ComputePurgeRestore(true, 1f, null, out float scaleDiv, out float speedDiv);
            Assert.Equal(SummonYearRules.EliteScale, scaleDiv);
            Assert.Equal(1f, speedDiv);
        }

        // ---------- 4b. 除数洗白可证化（年份 issue02 找茬②） ----------

        [Theory]
        [InlineData(0f)]
        [InlineData(-1f)]
        [InlineData(float.NaN)]
        public void SanitizeDivisor_NonPositiveOrNaN_FallsBackToOne(float div)
        {
            // 把不可达的兜底变成可验证的防御：三例直接喂纯函数（经 ComputePurgeRestore 永远喂不进去）。
            Assert.Equal(1f, SummonYearRules.SanitizeDivisor(div));
        }

        [Theory]
        [InlineData(0.85f)]
        [InlineData(1f)]
        [InlineData(1.2f)]
        public void SanitizeDivisor_PositiveValuesArePassedThroughUnchanged(float div)
        {
            // 洗白不得顺手改变合法值（否则净化会把 m_speed 除错）
            Assert.Equal(div, SummonYearRules.SanitizeDivisor(div));
        }

        [Fact]
        public void AffixSpeedMultiplier_ValueRange_KeepsDivisorAlwaysPositive()
        {
            // 值域断言（把「兜底不可达」变成可证）：唯一入参源恒在 [0.85, 1.2]，故除数永远为正。
            // 若将来给词缀表加零/负乘子，本用例先红——那时 SanitizeDivisor 的兜底就从「防御」变成「必达」，
            // 必须同时补行为用例并复核 docs 参数契约 §11.3 的文案口径。
            // 无词缀必须恰为 1（闸门 N-7：断言与消息对齐——旧消息说「必须为 1」却在写区间）
            Assert.Equal(1f, Affix.SpeedMultiplier(""));
            foreach (AffixDef def in Affix.All)
            {
                float m = Affix.SpeedMultiplier(def.Id);
                Assert.True(m >= 0.85f && m <= 1.2f, "单词缀移速乘子越界：" + def.Id + " -> " + m);
            }
            // 全表拼接（FromCsv 去重 ⇒ 同 id 不重复累乘）与常见两两组合同样落在区间内
            string all = string.Join(",", Affix.All.ConvertAll(d => d.Id).ToArray());
            foreach (string csv in new[] { "swift", "heavy", "swift,heavy", "stout,sharp", "swift,swift,heavy,heavy", all })
            {
                float m = Affix.SpeedMultiplier(csv);
                Assert.True(m >= 0.85f && m <= 1.2f, "词缀组合移速乘子越界：" + csv + " -> " + m);
                Assert.True(SummonYearRules.SanitizeDivisor(m) == m, "合法乘子不得被洗白改写：" + csv);
            }
        }

        // ---------- 5. 墓碑判据镜像 EnsureInfo 早退 ----------

        [Fact]
        public void Tombstone_Mirror_EnsureInfoEarlyReturn()
        {
            // 镜像宿主 `if (info != null && info.Init) return info;`：
            // 墓碑（组件在场 + Init=true）⇒ 永不重掷；缺组件 / Init=false ⇒ EnsureInfo 会继续走掷年逻辑。
            Assert.True(SummonYearRules.EnsureInfoSkipsReroll(true, true));
            Assert.False(SummonYearRules.EnsureInfoSkipsReroll(true, false));
            Assert.False(SummonYearRules.EnsureInfoSkipsReroll(false, true));
            Assert.False(SummonYearRules.EnsureInfoSkipsReroll(false, false));

            // 双保险：镜像判据必须与宿主真实文本一致（宿主改了口径而 Core 没跟上 = 墓碑失守）
            string body = EnsureInfoBody();
            Assert.Contains("if (info != null && info.Init) return info;", body);
        }

        // ---------- 6. 年份三键一致性锁（EnsureInfo 写回 vs Core 常量 vs 净化清零） ----------

        [Fact]
        public void YearZdoKeys_MatchMonsterYearWriteback()
        {
            Assert.Equal(3, SummonYearRules.YearZdoKeys.Length);
            Assert.Equal(new[] { "dd_year", "dd_elite", "dd_affix" }, SummonYearRules.YearZdoKeys);

            // ① EnsureInfo 的正向写回：不重构（与 issue 01 的 SourceLock_WritebackStillThreeZdoKeys 互不踩），只做一致性核对
            string ensure = EnsureInfoBody();
            Assert.Equal(3, CountOf(ensure, "zdo.Set("));
            foreach (string key in SummonYearRules.YearZdoKeys)
            {
                Assert.Contains("zdo.Set(\"" + key + "\"", ensure);
            }

            // ② 净化助手的清零：同一组三键、同样恰三处（零第四键 = 非换包边界）
            string purge = PurgeBody();
            Assert.Equal(3, CountOf(purge, "zdo.Set("));
            foreach (string key in SummonYearRules.YearZdoKeys)
            {
                Assert.Contains("zdo.Set(\"" + key + "\"", purge);
            }
            // dd_year 写成 0（「未掷」现值域），不是哨兵负数（哨兵方案会改共享 EnsureInfo 值域，已被 spec §9.1 否掉）
            Assert.Contains("zdo.Set(\"dd_year\", 0)", purge);
            Assert.Contains("zdo.Set(\"dd_elite\", false)", purge);
            Assert.Contains("zdo.Set(\"dd_affix\", \"\")", purge);
        }

        // ---------- 7. 幻影名一致性锁（远期预案防漂移；本波不实现真 Character 化） ----------

        [Fact]
        public void PhantomName_MatchesBossMechanicRuntime()
        {
            Assert.Equal("dd_summon_phantom", SummonYearRules.PhantomGameObjectName);

            string src = ReadSource("src", "BossMechanicRuntime.cs");
            // 两处召唤点（DispatchSummon / SpawnSummons）都用同一个字面量；改名必须同步 Core 常量与测试
            Assert.Equal(2, CountOf(src, "new GameObject(\"" + SummonYearRules.PhantomGameObjectName + "\")"));

            // Ordinal 全等：大小写不同 / 前后缀不同都不算幻影（防同名族误命中）
            Assert.True(SummonYearRules.IsModPhantomName("dd_summon_phantom"));
            Assert.False(SummonYearRules.IsModPhantomName("DD_SUMMON_PHANTOM"));
            Assert.False(SummonYearRules.IsModPhantomName("dd_summon_phantom(Clone)"));
            Assert.False(SummonYearRules.IsModPhantomName(""));
            Assert.False(SummonYearRules.IsModPhantomName(null));

            // 远期预案不落地的证据：本波零新 ZDO 键（恒无 dd_summon_kind 类持久标记）
            Assert.DoesNotContain("dd_summon_kind", ReadAllSource());
        }

        // ---------- 8. 时序锁：净化先于设血 ----------

        [Fact]
        public void SourceLock_PurgeBeforeSetHealth()
        {
            string body = DdSpawnDummyBody();

            // 先 grep 式确认子串在函数体内唯一（禁虚锁：出现两次就锁不住先后）
            Assert.Equal(1, CountOf(body, "MonsterYear.PurgeYearForDebugDummy(ch)"));
            Assert.Equal(1, CountOf(body, "ch.SetMaxHealth(hp)"));
            Assert.Equal(1, CountOf(body, "ch.SetHealth(hp)"));

            int idxPurge = body.IndexOf("MonsterYear.PurgeYearForDebugDummy(ch)", StringComparison.Ordinal);
            int idxMax = body.IndexOf("ch.SetMaxHealth(hp)", StringComparison.Ordinal);
            int idxHealth = body.IndexOf("ch.SetHealth(hp)", StringComparison.Ordinal);

            Assert.True(idxPurge >= 0 && idxMax > idxPurge,
                "净化必须在 SetMaxHealth 之前：否则 GetMaxHealth 仍乘 HpMult，面板血量 ≠ 指定 hp");
            Assert.True(idxPurge >= 0 && idxHealth > idxPurge, "净化必须在 SetHealth 之前");

            // 净化必须在 Instantiate 之后（年份是 Awake 内掷的，之前没有 ZDO/组件可清）
            int idxInstantiate = body.IndexOf("UnityEngine.Object.Instantiate(prefab", StringComparison.Ordinal);
            Assert.True(idxInstantiate >= 0 && idxInstantiate < idxPurge, "净化必须发生在生成之后");
        }

        // ---------- 9. 墓碑论证的源码证据（链1 EnsureInfo 早退 + 链4 RewardKill 兜底/闸） ----------

        [Fact]
        public void SourceLock_TombstoneGuard_Intact()
        {
            // 链1：EnsureInfo 早退 —— 墓碑即便被 RewardKill 兜底调用，也原样返回、永不重掷
            Assert.Contains("if (info != null && info.Init) return info;", EnsureInfoBody());

            // 链4：RewardKill 的兜底条件与掉环闸（两行都必须原样在案，改动即墓碑失效）
            string host = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("if (info == null || info.Year <= 0) info = MonsterYear.EnsureInfo(victim);", host);
            Assert.Contains("if (info != null && info.Year > 0)", host);
        }

        // ---------- 9b. 墓碑字段与摘组件（宿主的墓碑本身，四链能成立的前提） ----------

        [Fact]
        public void SourceLock_PurgeWritesYearZeroTombstoneAndDropsDelayedInit()
        {
            string purge = PurgeBody();

            Assert.Contains("info.Year = 0;", purge);
            Assert.Contains("info.Elite = false;", purge);
            Assert.Contains("info.AffixCsv = \"\";", purge);
            Assert.Contains("info.Init = true;", purge);    // 链1 的关键：没有 Init=true 就不是墓碑
            Assert.Contains("info.Scaled = true;", purge);  // 挡 EnsureInfo 的 Scaled 块再次放大
            Assert.Contains("info.RefreshCache();", purge); // 缓存回 1 倍 + 空词缀 + 空 HUD 前缀

            // 摘 DdMonsterInit：防客机 10 秒重试窗口把年份「补」回来（组件本体与窗口语义零改动）
            Assert.Contains("c.GetComponent<DdMonsterInit>()", purge);
            Assert.Contains("UnityEngine.Object.Destroy(pending)", purge);

            // 恢复因子走 Core，宿主不另抄系数（1.15/1.2 都不得出现在本助手内）
            Assert.Contains("SummonYearRules.ComputePurgeRestore(", purge);
            Assert.Contains("c.transform.localScale / scaleDiv", purge);
            Assert.Contains("c.m_speed /= speedDiv", purge);
        }

        // ---------- 10. 驯养零行为改动：宿主无任何驯养分支 ----------

        [Fact]
        public void SourceLock_NoTamedBranchInMonsterYear()
        {
            // 拍板②：驯养保留野生年份 = 既定特性，宿主不得加任何 IsTamed/驯养清键代码。
            string src = ReadSource("src", "MonsterYear.cs");
            Assert.DoesNotContain("IsTamed", src);
            Assert.DoesNotContain("Tame", src);
            // 净化助手只能服务调试靶怪，名字自带 ForDebugDummy（见用例 11 的单调用点锁）
            Assert.DoesNotContain("TamedAnimal", src);
        }

        // ---------- 11. 净化助手单调用点（防误挂到正常刷怪链） ----------

        [Fact]
        public void SourceLock_PurgeSingleCaller()
        {
            // 恰两处出现：1 处声明（MonsterYear.cs）+ 1 处调用（ConsoleCommands.DdSpawnDummy）。
            // 出现 3+ 处 = 有人把净化挂到了正常刷怪/客机路径上，直接红。
            Assert.Equal(2, CountOf(ReadAllSource(), "PurgeYearForDebugDummy("));

            Assert.Equal(1, CountOf(ReadAllSource(), "MonsterYear.PurgeYearForDebugDummy("));
            Assert.Contains("MonsterYear.PurgeYearForDebugDummy(ch);", DdSpawnDummyBody());
            Assert.Contains("public static void PurgeYearForDebugDummy(Character c)", ReadSource("src", "MonsterYear.cs"));
        }

        // ---------- 11b. 净化调用不得被条件/不可达块包裹（issue02 找茬⑦(b) 天花板收口） ----------

        [Fact]
        public void SourceLock_PurgeCallNotInsideConditionalWrapper()
        {
            // 旧锁（11 的单调用点 + 8 的先后序）只比「出现次数」与「字面位置」，
            // `if (false) { MonsterYear.PurgeYearForDebugDummy(ch); }` 这种**不可达包裹**照样全绿（⑦(b) 天花板）。
            // 本用例把「祖先代码块」也纳入靶面：调用语句上方的每一层花括号，块头都不得是条件关键字；
            // 无花括号单语句形态（`if (false) X;`）则用「前一个代码字符必须是语句边界」收口。
            //
            // 已覆盖（对应闸门 N2 修正）：块头里的括号嵌套花括号也算在内——
            // `if (new Func<bool>(() => { return false; })()) { … }` 与嵌套 lambda 都会红
            // （SourceLockKit.BlockHeaderBefore 正向扫 + 跟踪圆/方括号深度，且跳过字面量/注释；
            //   边界单测见 SourceLockKitTests 的 BlockHeaderBefore_* 5 例）。
            //
            // **残留天花板（实际仍绿的形态，逐条实测）**：本锁只看「调用点字面位置 + 包裹语法」，仍不证明可达性：
            //   ① 运行期守卫的前置早退：调用之前写 `if (p != null) return;`（守卫恒真、无编译告警）
            //      —— 实测 5 条 Purge 锁全绿；
            //   ② 同族控制流绕过：`throw` 前置 / `goto` 跳过——常量形态会触发 CS0162（TreatWarningsAsErrors
            //      下编不过），但 `if (someGuard()) throw …;` 这类运行期形态仍可绕过；
            //   ③ 不带条件块头的可达包装（普通块 / try / lock / using）不判红——这类本身可达，
            //      属「无关键字不判」的边界，不是不可达漏洞。
            // 注：`if (SomeRuntimeFalse())`、`while (false)`、`#if false` 这类都**不是**天花板——
            //   块头只要带 if/while 就红，不依赖常量求值；`#if false` 因前导字符非语句边界也红。
            string code = SourceLockKit.StripComments(DdSpawnDummyBody());

            // 调用点唯一：两处同名调用会让「只检第一处」的扫描漏掉被包裹的那一处
            Assert.Equal(1, CountOf(code, "MonsterYear.PurgeYearForDebugDummy(ch);"));
            int call = code.IndexOf("MonsterYear.PurgeYearForDebugDummy(ch);", StringComparison.Ordinal);
            Assert.True(call >= 0, "dd_spawndummy 里找不到净化调用");

            // ① 花括号形态：逐层审祖先块头（由内向外的每一个 {；open==0 是 ExtractMethodBody 返回的方法体自身开括号，
            //    它由签名锚点定位而来，不可能是条件块，故不进靶面）
            foreach (int open in SourceLockKit.EnclosingBlockOpeners(code, call))
            {
                if (open == 0) continue;
                string header = BlockHeaderBefore(code, open);
                Assert.False(IsConditionalBlockHeader(header),
                    "净化调用不得被条件块包裹（if(false) 不可达天花板）：块头 = " + header);
            }

            // ② 无花括号形态：前一个非空白代码字符必须是语句边界（; { }）；是 ')' 就说明前面紧跟 if/while 头
            int prev = call - 1;
            while (prev >= 0 && char.IsWhiteSpace(code[prev])) prev--;
            Assert.True(prev >= 0, "净化调用前没有任何代码字符");
            Assert.True(code[prev] == ';' || code[prev] == '{' || code[prev] == '}',
                "净化调用前一个代码字符应为语句边界（; { }），实际 '" + code[prev] + "' ⇒ 疑似被无花括号 if/else 前缀包裹");
        }

        // ---------- 12. 精英体型常量单源（1.15f 字面量不得散落宿主） ----------

        [Fact]
        public void SourceLock_EliteScaleSingleSource()
        {
            string monsterYear = ReadSource("src", "MonsterYear.cs");
            string ensure = EnsureInfoBody();
            string scaleHelper = ExtractMethodBody(monsterYear,
                "public static float YearBodyScaleFor(Character c, ZDO zdo, int year, bool elite)");

            // S17 ③：体型组合（年份体型 × 精英体型取大不叠乘）单源 MonsterScalingRules.CombineBodyScale，
            // 精英系数单源 SummonYearRules.EliteScale；EnsureInfo 只消费 YearBodyScaleFor 的结果。
            Assert.Contains("MonsterScalingRules.CombineBodyScale(", scaleHelper);
            Assert.Contains("SummonYearRules.EliteScale", scaleHelper);
            Assert.Contains("MonsterScalingRules.YearBodyScale(", scaleHelper);
            Assert.Contains("YearBodyScaleFor(c, zdo, info.Year, info.Elite)", ensure);
            // 字面量彻底退场：宿主里再出现 1.15f 就是第二份系数（禁改 1.2 也由本常量一处管辖）
            Assert.DoesNotContain("1.15f", monsterYear);
            Assert.DoesNotContain("1.2f", ensure);
        }

        // ---------- 14. 墓碑链2：GetMaxHealth 要求 Year > 0（不乘 HpMult） ----------

        [Fact]
        public void SourceLock_TombstoneChain2_GetMaxHealth()
        {
            string body = ExtractMethodBody(ReadSource("src", "MonsterYear.cs"),
                "public static class PatchGetMaxHealth");

            Assert.Contains("var info = __instance.GetComponent<DdMonsterInfo>();", body);
            // 闸：Year <= 0（墓碑）⇒ 直接跳过 HpMult 乘算 ⇒ 面板血量恰为 SetMaxHealth 传入值
            // M1-b 随动（年份质量 B4）：gate 从「info != null && info.Year > 0」拆成两层——
            //   info != null 后，年份与质量各走各的条件；墓碑链语义不变（Year<=0 仍不乘 HpMult），
            //   质量倍率是独立通道（召唤体 Year=0 也要乘，普通怪 QualityMult 恒 1）。
            Assert.Contains("if (info != null)", body);
            Assert.Contains("if (info.Year > 0) __result *= info.HpMult;", body);
            Assert.Contains("if (info.QualityMult != 1f) __result *= info.QualityMult;", body);
            // HpMult 必须仍被 Year>0 单独门控（不得并入质量条件一起乘，否则墓碑链失效）
            Assert.DoesNotContain("__result *= info.HpMult * info.QualityMult;", body);
        }

        // ---------- 15. 墓碑链3：HoverName 的 Year <= 0 早退（不显示年份/词缀前缀） ----------

        [Fact]
        public void SourceLock_TombstoneChain3_HoverName()
        {
            string body = ExtractMethodBody(ReadSource("src", "MonsterYear.cs"),
                "public static class PatchGetHoverName");

            Assert.Contains("var info = __instance.GetComponent<DdMonsterInfo>();", body);
            Assert.Contains("if (info == null || info.Year <= 0) return;", body);
            // 前缀只在闸之后拼；且 Year<=0 时 BuildHudPrefix 返回空串（宿主单源，见其定义）
            int idxGate = body.IndexOf("if (info == null || info.Year <= 0) return;", StringComparison.Ordinal);
            int idxPrefix = body.IndexOf("string prefix = info.HudText;", StringComparison.Ordinal);
            Assert.True(idxGate >= 0 && idxPrefix > idxGate, "早退闸必须在拼前缀之前");
        }

        // ---------- 16. 净化助手自身绝不触发重掷路径（负向锁） ----------

        [Fact]
        public void SourceLock_PurgeHelper_NoRerollPath()
        {
            // **已知天花板（只登记，本批不折面；对应参数契约 :803 ⑦(b) 第二个半边）**：
            // 本用例的打靶面是 PurgeBody() 的**未剔注释**原文（ExtractMethodBody 只做花括号配对，注释原样保留），
            // 所以注释里只要出现 `EnsureInfo(`/`RollYear(`/`SetMaxHealth(` 等字样（哪怕只是解释“这里不再调 X”），
            // 本锁就会**假红**（真实代码并无该调用）；反向不成立：真加了调用一定红，不会假绿。
            // 若要洗白：给 PurgeBody() 套 SourceLockKit.StripComments（仓内单源）即可；
            // 本批按简报 §B「同批顺手…只登记不折面」只登记，不在此动口径。
            string purge = PurgeBody();

            Assert.DoesNotContain("EnsureInfo(", purge);
            Assert.DoesNotContain("RollYear(", purge);
            // 也不许直接调命中/HUD/掉落链的任何消费点（净化是本波唯一行为改动，必须止步于写墓碑）
            Assert.DoesNotContain("SetMaxHealth(", purge);
            Assert.DoesNotContain("SetHealth(", purge);
            Assert.DoesNotContain("DropRing(", purge);
            Assert.DoesNotContain("DropBone(", purge);
        }

        // ---------- helpers ----------

        private static string EnsureInfoBody()
        {
            return ExtractMethodBody(ReadSource("src", "MonsterYear.cs"), "public static DdMonsterInfo EnsureInfo(Character c)");
        }

        private static string PurgeBody()
        {
            // 注意：此处**不剔注释**（返回原文）——调用方的 DoesNotContain 会因此对“注释里提到 API 名”假红（见
            // SourceLock_PurgeHelper_NoRerollPath 的天花板注释，本批只登记不折面）。
            return ExtractMethodBody(ReadSource("src", "MonsterYear.cs"), "public static void PurgeYearForDebugDummy(Character c)");
        }

        private static string DdSpawnDummyBody()
        {
            return ExtractMethodBody(ReadSource("src", "ConsoleCommands.cs"), "private static void DdSpawnDummy(Terminal.ConsoleEventArgs args)");
        }

        /// <summary>
        /// 取 <paramref name="open"/>（必须是 '{'）之前、到最近一个顶层语句边界之间的块头文本。
        /// 单源实现在 <see cref="SourceLockKit.BlockHeaderBefore"/>（正向扫 + 括号深度；
        /// 首版「向回扫到最近 ; { }」在 lambda 体的 '}' 处截断——闸门 N2 实测漏判，已升级）。
        /// </summary>
        private static string BlockHeaderBefore(string code, int open)
        {
            return SourceLockKit.BlockHeaderBefore(code, open);
        }

        /// <summary>块头是否带「能让块内语句不可达/条件执行」的关键字（方法签名/using/lock/try 不在此列）。</summary>
        private static bool IsConditionalBlockHeader(string header)
        {
            string[] words = header.Split(
                new[] { ' ', '\t', '\r', '\n', '(', ')', '{', '}', '[', ']', ';', ':', ',', '.', '<', '>', '=', '+', '-', '*', '/', '&', '|', '!', '?', '"', '\'', '@' },
                StringSplitOptions.RemoveEmptyEntries);
            foreach (string w in words)
            {
                if (w == "if" || w == "else" || w == "while" || w == "for" || w == "foreach"
                    || w == "switch" || w == "case" || w == "do") return true;
            }
            return false;
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ReadAllSource()
        {
            // src/** 全文拼接（排除 obj/bin 里的生成文件）：用于「单调用点 / 零新键」这类全仓不变量
            var sb = new System.Text.StringBuilder();
            foreach (string file in Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
            {
                string normalized = file.Replace('\\', '/');
                if (normalized.Contains("/obj/") || normalized.Contains("/bin/")) continue;
                sb.Append(File.ReadAllText(file).Replace("\r\n", "\n")).Append('\n');
            }
            return sb.ToString();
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
