using System;

namespace DouluoDalu
{
    // ============================================================================================
    // Boss 真身重做 BA4 · 池路径剥 m_spawnOnHit 的纯规则（**唯一真源**，纯 Core 零 UnityEngine /
    // 零 BepInEx / 零 Harmony / 零 try-catch）
    //
    // 规格真源：
    //   · `spec-boss-truebody-v1.1.md` §2.2.5（池路径剥 m_spawnOnHit 能力）
    //   · `decision-supplement-n1n2.md` K-B10（S06#4 酸液弹幕做进左键轮播 ⇒ 池路径剥生成）
    //   · `forensics-spawn-strip-and-summon.md` C.3（落地要点：Setup Prefix＋三门控＝owner/真身/prefab 名）
    //
    // 口径：
    //   · 白名单**只此一份**（BA1 新增的 `BossPoolStripWhitelist`：`SeekerQueen_projectile_spit` ＋
    //     B17 投掷补的 `trollsnow_throw_projectile`）；本类不另抄字面量、不另做名称归一化——直接调
    //     `BossPoolStripWhitelist.Contains`（它已去 `(Clone)` 后缀 + Ordinal 全等）。兽池 B20#1 产卵的
    //     `gjall_egg_projectile` 不在名单 ⇒ 永不被剥。
    //   · 三门控同时成立才剥（缺一不可，防误伤工坊/别处弹体）：
    //       ① ownerIsLocalPlayer：`owner == Player.m_localPlayer`（原版怪物/队友/远端弹体不碰）；
    //       ② trueBodyActive：`TrueBodyInput.IsActive`（非真身期不碰）；
    //       ③ prefab 名 ∈ 白名单（去 `(Clone)` 后 Ordinal 相等，禁子串）。
    //   · 生效面：弹体在 `Projectile.Setup` 时刻被置 `m_spawnOnHit = null`（宿主 `src/BossPoolStripPatch.cs`
    //     的 Setup Prefix）。原版 `Projectile.FixedUpdate` 首行 IsOwner 门 ⇒ 只有 Owner 端跑命中/生成，
    //     Owner（= 本地玩家）端剥即够，**禁加跨端逻辑**。
    //   · 幂等：机制位 `DdQueenSpit`（QueenSpitRuntime）自己也在 Setup 前剥一次；槽5 随 BA5 谓词退役后
    //     只剩池路径（左键轮播）与 `dd_bossmechanic cast` 调试旁路，本规则两边都覆盖。
    // ============================================================================================

    /// <summary>
    /// 池路径剥 <c>m_spawnOnHit</c> 的三门控纯函数（消费点唯一：<c>src/BossPoolStripPatch.cs</c>
    /// 的 <c>Projectile.Setup</c> Prefix）。白名单单源＝<see cref="BossPoolStripWhitelist"/>。
    /// </summary>
    public static class BossPoolStripRules
    {
        /// <summary>
        /// 这一发弹体是否该在 Setup 前剥掉 <c>m_spawnOnHit</c>：
        /// <paramref name="ownerIsLocalPlayer"/> ∧ <paramref name="trueBodyActive"/> ∧
        /// 弹体 prefab 名 ∈ <see cref="BossPoolStripWhitelist"/>（去 <c>(Clone)</c> 后 Ordinal 相等）。
        /// <para>三条缺一不可：去 owner 门会剥到怪物/队友弹；去真身门会剥非真身期普攻/工坊弹；
        /// 去名门会把所有弹体的孵化链都剥光（白名单形同虚设）。</para>
        /// </summary>
        public static bool ShouldStripOnHit(bool ownerIsLocalPlayer, bool trueBodyActive, string projectilePrefabName)
        {
            return ownerIsLocalPlayer && trueBodyActive && BossPoolStripWhitelist.Contains(projectilePrefabName);
        }
    }
}
