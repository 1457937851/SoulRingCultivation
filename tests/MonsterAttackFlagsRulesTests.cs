using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 真身攻击模板 P2-R1 · 危险旗标判据与探针文本锁定（纯 Core，规格 §七 P2）。
    //
    // 覆盖三件事：
    //   ① `IsDangerous` 的 11 条判据逐条命中（工单原文列的就是它们），且「默认值 = 不危险」；
    //   ② 刻意**不**算危险的字段（bowDraw / harvest / snowShovel / stamina / originJoint）不许被后人“好心”加进判据
    //      —— 否则 22 兽里绝大多数招都会变 ⚠DANGER，标记直接失去分辨力；
    //   ③ 探针两行文本的格式逐字锁（`dd_atkflags` 的 bridge/grep 解析依据），含空值口径
    //      （`ammo=` 空、`joint=none`、数值去尾零、布尔小写）。
    public sealed class MonsterAttackFlagsRulesTests
    {
        /// <summary>原版默认值形态：`m_projectileBursts=1`、`m_snowShovel=true`、其余 0/false/空。</summary>
        private static MonsterAttackFlags Default()
        {
            return new MonsterAttackFlags();
        }

        // ---------- ① 不危险 ----------

        /// <summary>纯默认值（单发、无自伤、无消耗、无弹药）必须判定为「不危险」。</summary>
        [Fact]
        public void Defaults_AreNotDangerous()
        {
            Assert.False(MonsterAttackFlagsRules.IsDangerous(Default()));
            // null 容忍：探针在任何一步读空时都不该抛（只读探针优先级：宁可少一行也别炸）
            Assert.False(MonsterAttackFlagsRules.IsDangerous(null));
        }

        /// <summary>一条「干净」的常见形态（横扫 + 20 耐力 + snowShovel 默认 true）也必须是「不危险」。</summary>
        [Fact]
        public void TypicalMelee_IsNotDangerous()
        {
            var f = Default();
            f.AttackStamina = 20f;
            f.BowDraw = false;
            f.Harvest = false;
            f.SnowShovel = true;      // 原版默认 true，人人如此 ⇒ 不算危险
            f.OriginJoint = "jaws";
            Assert.False(MonsterAttackFlagsRules.IsDangerous(f));
        }

        // ---------- ② 11 条判据逐条命中 ----------

        /// <summary>工单原文的 11 条危险判据，逐个开关一次都必须翻成 true（缺一即漏报）。</summary>
        [Theory]
        [InlineData("killSelf")]
        [InlineData("attach")]
        [InlineData("loop")]
        [InlineData("selfDmg")]
        [InlineData("consume")]
        [InlineData("reload")]
        [InlineData("toggleFly")]
        [InlineData("bursts")]
        [InlineData("ammo")]
        [InlineData("eitr")]
        [InlineData("hp")]
        public void EachDangerFlag_TurnsDangerous(string which)
        {
            var f = Default();
            switch (which)
            {
                case "killSelf": f.KillsSelf = true; break;
                case "attach": f.Attach = true; break;
                case "loop": f.Looping = true; break;
                case "selfDmg": f.SelfDamage = 5; break;
                case "consume": f.ConsumeItem = true; break;
                case "reload": f.RequiresReload = true; break;
                case "toggleFly": f.ToggleFlying = true; break;
                case "bursts": f.ProjectileBursts = 3; break;
                case "ammo": f.AmmoType = "arrow_wood"; break;
                case "eitr": f.AttackEitr = 10f; break;
                case "hp": f.AttackHealth = 5f; break;
                default: Assert.Fail("未覆盖的判据: " + which); break;
            }
            Assert.True(MonsterAttackFlagsRules.IsDangerous(f), which + " 必须判危险");
        }

        /// <summary>`m_projectileBursts` 的两个边界：0 与 2 都危险（≠1 即危险，0 也是「一发不发」的极端）。</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(2)]
        [InlineData(10)]
        public void ProjectileBurstsNotOne_IsDangerous(int bursts)
        {
            var f = Default();
            f.ProjectileBursts = bursts;
            Assert.True(MonsterAttackFlagsRules.IsDangerous(f));
        }

        /// <summary>1 是唯一安全值（`ProjectileAttackTriggered` 只在 ==1 时当场发弹）。</summary>
        [Fact]
        public void ProjectileBurstsOne_IsSafe()
        {
            var f = Default();
            f.ProjectileBursts = 1;
            Assert.False(MonsterAttackFlagsRules.IsDangerous(f));
        }

        /// <summary>
        /// 三条「非危险」字段的反向锁：把它们单独打开**不得**翻成危险
        /// （bowDraw 走 StartDraw 才有语义；harvest 由已补齐的掩码驱动；snowShovel 原版默认 true）。
        /// </summary>
        [Fact]
        public void NonDangerFields_StaySafe()
        {
            var f = Default();
            f.BowDraw = true;
            f.Harvest = true;
            f.SnowShovel = true;
            f.AttackStamina = 999f;
            f.OriginJoint = "spine";
            Assert.False(MonsterAttackFlagsRules.IsDangerous(f));
        }

        // ---------- ③ 探针文本格式 ----------

        /// <summary>默认值两行文本逐字对齐工单样例（分隔符/字段顺序/空值口径全部锁死）。</summary>
        [Fact]
        public void WireLines_MatchSpecSample()
        {
            var f = Default();
            f.AttackStamina = 20f;
            Assert.Equal("bursts=1 bowDraw=false ammo= attach=false loop=false killSelf=false selfDmg=0",
                MonsterAttackFlagsRules.LineBursts(f));
            Assert.Equal(
                "consume=false reload=false toggleFly=false eitr=0 hp=0 stam=20 harvest=false snow=true joint=none",
                MonsterAttackFlagsRules.LineCost(f));
        }

        /// <summary>非默认值渲染：弹药名/骨骼名原样带出，数值最多两位小数且去尾零（invariant，跨 region 稳定）。</summary>
        [Fact]
        public void WireLines_RenderValues()
        {
            var f = Default();
            f.ProjectileBursts = 3;
            f.BowDraw = true;
            f.AmmoType = "arrow_wood";
            f.Attach = true;
            f.Looping = true;
            f.KillsSelf = true;
            f.SelfDamage = 7;
            f.ConsumeItem = true;
            f.RequiresReload = true;
            f.ToggleFlying = true;
            f.AttackEitr = 12.5f;
            f.AttackHealth = 30f;
            f.AttackStamina = 0.333f;
            f.Harvest = true;
            f.SnowShovel = false;
            f.OriginJoint = "jaws";

            Assert.Equal("bursts=3 bowDraw=true ammo=arrow_wood attach=true loop=true killSelf=true selfDmg=7",
                MonsterAttackFlagsRules.LineBursts(f));
            Assert.Equal(
                "consume=true reload=true toggleFly=true eitr=12.5 hp=30 stam=0.33 harvest=true snow=false joint=jaws",
                MonsterAttackFlagsRules.LineCost(f));
        }

        /// <summary>`null` 快照渲染成空串（探针不会因为少抄一个字段就把 `=null` 打进日志）。</summary>
        [Fact]
        public void WireLines_NullFlags_Empty()
        {
            Assert.Equal("", MonsterAttackFlagsRules.LineBursts(null));
            Assert.Equal("", MonsterAttackFlagsRules.LineCost(null));
        }

        /// <summary>危险后缀：只有 true 才追加 ` ⚠DANGER`（前导空格 + 警告符，grep 的唯一锚点）。</summary>
        [Fact]
        public void DangerSuffix_OnlyWhenDangerous()
        {
            Assert.Equal(" ⚠DANGER", MonsterAttackFlagsRules.DangerSuffix(true));
            Assert.Equal("", MonsterAttackFlagsRules.DangerSuffix(false));
        }

        /// <summary>拼起来的整行必须能以 ` ⚠DANGER` 结尾（探针就是这么写的，bridge 按行尾匹配）。</summary>
        [Fact]
        public void DangerLine_EndsWithSuffix()
        {
            var f = Default();
            f.KillsSelf = true;
            string line = "     " + MonsterAttackFlagsRules.LineCost(f)
                + MonsterAttackFlagsRules.DangerSuffix(MonsterAttackFlagsRules.IsDangerous(f));
            Assert.EndsWith(" ⚠DANGER", line);
        }
    }
}
