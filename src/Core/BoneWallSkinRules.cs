using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 物理骨墙的「皮肤」（B 波 · V 片）：**同一个预制体** <c>DdBoneWall</c> 的两套视觉。
    /// <para>
    /// 为什么是枚举而不是第二个预制体：碰撞盒 / 血量曲线 / 寿命钳制 / ZDO 键 / 联网壳（<c>ZNetView(Persistent=false)</c>）
    /// 全部与皮肤无关，另起预制体 = 把这五样各抄一份（单源破裂）。所以皮肤只决定
    /// 「拼装哪些原版件 + 各自什么颜色」，壳/机制/联网一个字节都不分叉。
    /// </para>
    /// </summary>
    public enum BoneWallSkin
    {
        /// <summary>缺省皮肤：骨件 + 骨色 + 魂力紫冠（B10 / B28 的既有观感；旧 ZDO 无 <c>dd_wall_skin</c> 键也读到这里）。</summary>
        Bone = 0,

        /// <summary>B 波 V 片：绿藤件 + 藤绿主体 + 花点缀（W17_A09a 藤蔓墙）。</summary>
        Vine = 1
    }

    /// <summary>
    /// 纯核心层的线性 RGB 染色（0~1，不含 alpha —— 透明度由 Unity 侧按件决定）。
    /// <para>
    /// 为什么不直接用 <c>UnityEngine.Color</c>：Core 工程零 UnityEngine 引用是硬约束（见 csproj 注释），
    /// 而皮肤颜色要能被离线 xUnit 断言（「藤绿绿分量 &gt; 红分量」这类口径）。Unity 侧只做一次
    /// <c>BoneWallTint → Color</c> 的翻译（<c>src/BoneWallRuntime.cs</c> 的 <c>ToColor</c>）。
    /// </para>
    /// </summary>
    public readonly struct BoneWallTint
    {
        public readonly float R;
        public readonly float G;
        public readonly float B;

        public BoneWallTint(float r, float g, float b)
        {
            R = r;
            G = g;
            B = b;
        }

        /// <summary>是否三个分量都是有限值且在 0~1 内（端内日志/测试的防御判据）。</summary>
        public bool IsSane()
        {
            return IsUnit(R) && IsUnit(G) && IsUnit(B);
        }

        /// <summary>回写成 <c>RRGGBB</c>（自查/日志用：核对端内看到的绿是否就是表里那一个）。</summary>
        public string ToHexRgb()
        {
            return ToHexByte(R) + ToHexByte(G) + ToHexByte(B);
        }

        private static string ToHexByte(float value)
        {
            float clamped = value;
            if (float.IsNaN(clamped) || clamped < 0f) clamped = 0f;
            if (clamped > 1f) clamped = 1f;
            int b = (int)Math.Round(clamped * 255f, MidpointRounding.AwayFromZero);
            return b.ToString("X2");
        }

        private static bool IsUnit(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f && value <= 1f;
        }
    }

    /// <summary>
    /// 物理骨墙「皮肤参数化」的**纯规则单源**（B 波 · V 片，规格 <c>b-wave-spec.md</c> §6）。
    ///
    /// <para>
    /// <b>四件事</b>：
    /// ① 皮肤选择通道：数据里的旗标声明 <c>set_cooldown_or_flag{flag=dd_w17_vine_wall}</c> →
    ///    <see cref="ResolveFromFlag"/>（规格裁决「旗标方案 a」：零 schema 值域变更、零 UI 改动）；
    /// ② 两套染色（骨＝旧常量逐位；藤＝<c>#3F8F4A</c> 主体 + <c>#C8E66A</c> 花点缀）；
    /// ③ 两套拼装表（<see cref="BuildAssembly"/>：<see cref="BoneWallSkin.Bone"/> **逐字节**回旧
    ///    <see cref="BoneWallVisualLayoutRules.BuildAssembly()"/>，藤走本文件新表）；
    /// ④ 实例 ZDO 皮肤的编解码（<c>dd_wall_skin</c>，非持久键 ⇒ 不落盘、远端靠 ZDO 同步一致）。
    /// </para>
    ///
    /// <para>
    /// <b>为什么皮肤判定读「计划里的声明」而不是去消费运行时旗标</b>（规格措辞订正，执行面取证）：
    /// 施法编排里 <c>special_handler</c> 在**第 1 步**分发（<c>src/SkillPrimitiveRunner.cs</c> 的 <c>Execute</c>：
    /// <c>// 1) 6 扩展钩子分发</c>），而 `set_cooldown_or_flag` 载荷要到**第 3 步**才结算
    /// （instant 分支 <c>SkillPayloadExecutor.ExecutePayloads</c>；骨墙自己是在 <c>ExecuteSecondaryPayloads</c> 里才跑）。
    /// 也就是说「钩子入口 <c>TryConsumeFlag</c>」读到的只会是**上一发**留下的旗标 ⇒ 第一发藤蔓墙会变骨墙、
    /// 第二发才变藤蔓——这不是我们要的语义。改为读**同一份计划里的声明**后：第一发就正确、不依赖旗标生命周期、
    /// 也不受「上一发残留 7 秒」影响（世界钩子 <c>WorldHookRuntime</c> 能用 <c>TryConsumeFlag</c> 是因为它自己在
    /// 钩子内部先结算了载荷；骨墙的载荷结算在落点确定之后，顺序不同，不能照抄）。
    /// 旗标仍然是**唯一的数据声明通道**（零值域变更），运行时只把它当「作者声明」读一次。
    /// </para>
    /// </summary>
    public static class BoneWallSkinRules
    {
        // ============================================================================================
        // ① 选择通道：数据声明的旗标名（唯一真源；数据 / 运行时 / 文档都指这一处）
        // ============================================================================================

        /// <summary>
        /// 藤蔓墙旗标名：数据侧写在 <c>set_cooldown_or_flag{flag=…}</c>，运行时只把它当**皮肤声明**读。
        /// 命名遵循既有的 <c>w17_*</c> 系列（<c>w17_ripen/harvest/seed/fertile</c>），前缀 <c>dd_</c> 标明
        /// 「本 Mod 内部标记，不是原版状态」。
        /// </summary>
        public const string VineWallFlag = "dd_w17_vine_wall";

        /// <summary>数据是否声明了藤蔓墙皮肤（只看 `set_cooldown_or_flag` 的 <c>flag</c> 原文，逐字符比较）。</summary>
        public static bool HasVineWallFlag(IReadOnlyList<PayloadPlan> payloads)
        {
            if (payloads == null) return false;
            for (int i = 0; i < payloads.Count; i++)
            {
                PayloadPlan payload = payloads[i];
                if (payload == null) continue;
                if (payload.Kind != SkillPayloadKind.SetCooldownOrFlag) continue;
                string flag = payload.FlagRaw;
                if (flag == null) continue;
                // 与 SkillPrimitiveRunner.SetFlag / TryConsumeFlag 同一条口径（两侧都 Trim）
                if (string.Equals(flag.Trim(), VineWallFlag, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>旗标声明 → 皮肤（缺省 <see cref="BoneWallSkin.Bone"/>：没声明就是骨墙，逐位旧行为）。</summary>
        public static BoneWallSkin ResolveFromFlag(bool hasVineFlag)
        {
            return hasVineFlag ? BoneWallSkin.Vine : BoneWallSkin.Bone;
        }

        // ============================================================================================
        // ② 实例 ZDO 皮肤的编解码（`dd_wall_skin`，非持久键）
        // ============================================================================================

        /// <summary>皮肤 → ZDO int。骨写 0（= ZDO 缺省值 ⇒ 旧墙/CSV 骨墙读不到键时天然是骨）。</summary>
        public static int ToZdoInt(BoneWallSkin skin)
        {
            return skin == BoneWallSkin.Vine ? (int)BoneWallSkin.Vine : (int)BoneWallSkin.Bone;
        }

        /// <summary>
        /// ZDO int → 皮肤。未知值（含负数、将来被别的版本写脏的键）一律**回落骨**：
        /// 骨是原版皮肤、视觉必然存在；反过来把未知值当藤会拿藤件名单去拼一个可能取不到的墙。
        /// </summary>
        public static BoneWallSkin FromZdoInt(int raw)
        {
            return raw == (int)BoneWallSkin.Vine ? BoneWallSkin.Vine : BoneWallSkin.Bone;
        }

        /// <summary>日志/物件名用的短标识（端内核对「这一面到底是哪套皮肤」）。</summary>
        public static string SlugOf(BoneWallSkin skin)
        {
            return skin == BoneWallSkin.Vine ? "vine" : "bone";
        }

        /// <summary>
        /// 提示文案里的墙体名词。骨档与 V 片之前**逐字相同**（"物理骨墙"），所以 Bone 分支不引入任何文案变化。
        /// </summary>
        public static string DescribeWallNoun(BoneWallSkin skin)
        {
            return skin == BoneWallSkin.Vine ? "藤蔓墙" : "物理骨墙";
        }

        // ============================================================================================
        // ③ 染色（骨＝旧常量逐位；藤＝规格给的两色）
        // ============================================================================================

        /// <summary>主体染色（骨 = 长骨骨色，与 <c>BoneWallRuntime</c> 旧 <c>BoneTint</c> 逐位相同）。</summary>
        public static readonly BoneWallTint BoneBodyTint = new BoneWallTint(0.90f, 0.86f, 0.74f);

        /// <summary>第二染色位·骨档（头骨冠魂力紫，与旧 <c>SoulBoneTint</c> 逐位相同）。</summary>
        public static readonly BoneWallTint BoneAccentTint = new BoneWallTint(0.65f, 0.45f, 0.95f);

        /// <summary>主体染色·藤（规格 §6.3 <c>#3F8F4A</c> 藤绿）。</summary>
        public static readonly BoneWallTint VineBodyTint = new BoneWallTint(63f / 255f, 143f / 255f, 74f / 255f);

        /// <summary>第二染色位·藤（规格 §6.3 <c>#C8E66A</c> 花点缀；<see cref="BoneWallVisualPiece.SoulTint"/> = true 的件用它）。</summary>
        public static readonly BoneWallTint VineAccentTint = new BoneWallTint(200f / 255f, 230f / 255f, 106f / 255f);

        /// <summary>皮肤主体色（规格 §6.3 的 <c>TintOf(skin)</c>）。</summary>
        public static BoneWallTint TintOf(BoneWallSkin skin)
        {
            return skin == BoneWallSkin.Vine ? VineBodyTint : BoneBodyTint;
        }

        /// <summary>皮肤第二染色位（骨档 = 魂力紫冠；藤档 = 花点缀）。</summary>
        public static BoneWallTint AccentTintOf(BoneWallSkin skin)
        {
            return skin == BoneWallSkin.Vine ? VineAccentTint : BoneAccentTint;
        }

        /// <summary>
        /// 屏幕侧唯一消费点：<c>piece.SoulTint</c> 直接进——骨档它是「魂力紫冠」，藤档它是「花点缀」，
        /// 语义都是「本件的第二染色位」，所以两条皮肤共用这一个入口，不各写一份三元表达式。
        /// </summary>
        public static BoneWallTint TintOf(BoneWallSkin skin, bool accent)
        {
            return accent ? AccentTintOf(skin) : TintOf(skin);
        }

        // ============================================================================================
        // ④ 原版藤件清单（与 <see cref="BoneWallVisualLayoutRules.IsKnownBonePrefab"/> 同形）
        // ============================================================================================

        /// <summary>
        /// 绿藤件：<c>Assets/world/Props/Vines_Green/VineGreen.prefab</c>（本地资产清单
        /// <c>valheim_Data/StreamingAssets/SoftRef/manifest_extended</c> 实读；同目录还有
        /// <c>VineGreen_sapling</c>=幼苗、<c>VineGreenSeeds</c>=种子、<c>fx/fx_vinegreen_destruction</c>=破坏特效，
        /// 三者语义/尺度都不是藤条，**不入表**）。
        /// </summary>
        public const string PrefabVineGreen = "VineGreen";

        /// <summary>
        /// 粗藤件：<c>Assets/world/Props/Vines/vines.prefab</c>（同清单实读；<c>fx/vfx_vines_destroyed</c> 是崩解特效，
        /// 缺省不强求接线，见规格 §6.2 T6）。
        /// </summary>
        public const string PrefabVines = "vines";

        /// <summary>拼装件是否只用了本次背书的原版藤件（防后人顺手塞一个骨件/石墙件/特效件进来）。</summary>
        public static bool IsKnownVinePrefab(string prefabName)
        {
            return string.Equals(prefabName, PrefabVineGreen, StringComparison.Ordinal)
                || string.Equals(prefabName, PrefabVines, StringComparison.Ordinal);
        }

        /// <summary>按皮肤取「本套视觉背书的件白名单」：骨档回 <see cref="BoneWallVisualLayoutRules.IsKnownBonePrefab"/>（不改口径）。</summary>
        public static bool IsKnownPrefabFor(BoneWallSkin skin, string prefabName)
        {
            return skin == BoneWallSkin.Vine
                ? IsKnownVinePrefab(prefabName)
                : BoneWallVisualLayoutRules.IsKnownBonePrefab(prefabName);
        }

        // ============================================================================================
        // ⑤ 藤蔓墙拼装表（骨架沿用骨墙的「目标米数 + 竖直长轴」范式）
        // ============================================================================================

        /// <summary>前排主藤条的目标长度（米）：2.5 / 2.6 = 96% 墙高，够到碰撞盒顶。</summary>
        public const float VineStrandLongestMeters = 2.5f;

        /// <summary>后排藤条的目标长度（米）：略短，做出「墙有厚度」的层次。</summary>
        public const float VineBackStrandLongestMeters = 2.3f;

        /// <summary>两侧收边藤条的目标长度（米）。</summary>
        public const float VineEdgeStrandLongestMeters = 2.35f;

        /// <summary>花点缀件的目标长度（米）：0.55 = 骨墙头骨的同一尺度（点缀，不参与填充）。</summary>
        public const float VineBudLongestMeters = 0.55f;

        /// <summary>前排主藤条根数。</summary>
        public const int VineFrontStrandCount = 6;

        /// <summary>后排藤条根数。</summary>
        public const int VineBackStrandCount = 4;

        /// <summary>两侧收边根数（左右各一）。</summary>
        public const int VineEdgeStrandCount = 2;

        /// <summary>花点缀件数。</summary>
        public const int VineBudCount = 4;

        /// <summary>
        /// 拼装件总数（6 前 + 4 后 + 2 边 + 4 花）。单独暴露给运行时与 xUnit 共用
        /// （两侧各写一份 = 断环根因，与 <see cref="BoneWallVisualLayoutRules.PieceCount"/> 同一条纪律）。
        /// </summary>
        public const int VinePieceCount = VineFrontStrandCount + VineBackStrandCount + VineEdgeStrandCount + VineBudCount;

        /// <summary>
        /// 面密度不变量阈值：相邻主藤条的中心间距上限（米）。藤条本身有茎宽，0.8m 的间距下帘面是连续的
        /// （骨墙用「每排 3 根端接 ≥ 盒宽 90%」守同一件事，藤帘没有端接关系，改用间距上限）。
        /// </summary>
        public const float VineMaxStrandSpacingMeters = 0.8f;

        /// <summary>
        /// 按皮肤取拼装表。<see cref="BoneWallSkin.Bone"/> 分支**直接回旧表**（<see cref="BoneWallVisualLayoutRules.BuildAssembly"/>）——
        /// 不是抄一份同样数字的新表，而是真的调它：这样「骨墙逐字节旧结果」是编译期就成立的强断言，
        /// 而不是靠两份表格保持同步（后人改了旧表，骨档自动跟着走）。
        /// </summary>
        public static BoneWallVisualPiece[] BuildAssembly(BoneWallSkin skin)
        {
            return skin == BoneWallSkin.Vine ? BuildVineAssembly() : BoneWallVisualLayoutRules.BuildAssembly();
        }

        /// <summary>
        /// 藤蔓墙拼装表（每次返回**新数组**，与骨表同一条纪律：调用方改拿到的表不影响下一次构建）。
        /// <para>
        /// 布局口径：所有件都走 <see cref="BoneWallVisualAxisMode.Vertical"/>（长轴归一到 Y）——
        /// 这是**离线取不到藤件几何**时的稳健选择：无论原版藤条/藤团的长轴在 X/Y/Z 哪一根上，
        /// 拼出来都是「竖直藤条」，不会出现横躺的藤把墙做成篱笆。
        /// 摆位只落在碰撞盒（4.2 × 2.6 × 0.9，center y=1.3）内：横向 |x| ≤ 2.02、高度 y ∈ [0, 2.6]、厚度 |z| ≤ 0.22。
        /// </para>
        /// </summary>
        public static BoneWallVisualPiece[] BuildVineAssembly()
        {
            return new[]
            {
                // —— 前排主藤帘（z 靠前，间距 0.74m，铺满 3.7m 墙宽）——
                Strand(PrefabVineGreen, -1.85f, 1.26f, 0.09f, VineStrandLongestMeters, 4f, -6f),
                Strand(PrefabVineGreen, -1.11f, 1.26f, 0.09f, VineStrandLongestMeters, -3f, 5f),
                Strand(PrefabVineGreen, -0.37f, 1.26f, 0.09f, VineStrandLongestMeters, 2f, -4f),
                Strand(PrefabVineGreen, 0.37f, 1.26f, 0.09f, VineStrandLongestMeters, -4f, 6f),
                Strand(PrefabVineGreen, 1.11f, 1.26f, 0.09f, VineStrandLongestMeters, 3f, -5f),
                Strand(PrefabVineGreen, 1.85f, 1.26f, 0.09f, VineStrandLongestMeters, -5f, 4f),

                // —— 后排藤条（z 靠后，错开厚度；粗藤件，略短）——
                Strand(PrefabVines, -1.48f, 1.16f, -0.22f, VineBackStrandLongestMeters, 5f, 8f),
                Strand(PrefabVines, -0.49f, 1.16f, -0.22f, VineBackStrandLongestMeters, -4f, -7f),
                Strand(PrefabVines, 0.49f, 1.16f, -0.22f, VineBackStrandLongestMeters, 4f, 7f),
                Strand(PrefabVines, 1.48f, 1.16f, -0.22f, VineBackStrandLongestMeters, -5f, -8f),

                // —— 两端收边（把墙宽顶到碰撞盒两端，防「中间一蓬、两边漏风」）——
                Strand(PrefabVines, -2.02f, 1.18f, 0f, VineEdgeStrandLongestMeters, 6f, 12f),
                Strand(PrefabVines, 2.02f, 1.18f, 0f, VineEdgeStrandLongestMeters, -6f, -12f),

                // —— 花点缀（第二染色位 = 花黄绿；体积小、只在冠部，不参与填充）——
                Bud(PrefabVineGreen, -1.60f, 2.30f, 0.05f, 10f),
                Bud(PrefabVineGreen, -0.55f, 2.32f, 0.05f, -6f),
                Bud(PrefabVineGreen, 0.55f, 2.32f, 0.05f, 7f),
                Bud(PrefabVineGreen, 1.60f, 2.30f, 0.05f, -11f)
            };
        }

        /// <summary>一根竖直藤条（长轴归一到 Y；<paramref name="leanDegrees"/> 只做轻微倾斜打破「梳齿感」）。</summary>
        private static BoneWallVisualPiece Strand(
            string prefabName, float x, float y, float z, float targetMeters, float leanDegrees, float yawDegrees)
        {
            return new BoneWallVisualPiece(
                prefabName, x, y, z, BoneWallVisualAxisMode.Vertical,
                leanDegrees, yawDegrees, -leanDegrees * 0.5f,
                targetMeters, soulTint: false);
        }

        /// <summary>一颗花点缀（第二染色位；竖直长轴 + 近等轴小件，尺度由目标米数归一）。</summary>
        private static BoneWallVisualPiece Bud(string prefabName, float x, float y, float z, float yawDegrees)
        {
            return new BoneWallVisualPiece(
                prefabName, x, y, z, BoneWallVisualAxisMode.Vertical,
                0f, yawDegrees, 0f,
                VineBudLongestMeters, soulTint: true);
        }
    }
}
