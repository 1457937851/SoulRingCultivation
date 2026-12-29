using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 附体挂件的权威骨骼挂点：Head/LeftHand/RightHand 优先走 VisEquipment 装备槽，
    /// Back 优先走背装槽（m_backTool/m_backShield），Spine/Hips/Head 兜底走玩家 SkinnedMeshRenderer.bones。
    /// </summary>
    public enum KitMountPoint
    {
        Head,
        LeftHand,
        RightHand,
        Back,
        Hips,
        Spine
    }

    /// <summary>
    /// 部件图元（M4 工单 02 整改切片 R2 终版）：
    ///  - Capsule/Sphere/Cube 为 Unity 图元，Torus 为 ProcAssets 现成程序化网格；
    ///  - Antler/Wing/Fin/Horn/Crystal/TailSeg 为 FormMeshes 的 6 种闭合高质量单位网格
    ///    （鹿角 / 膜翼 / 背鳍 / 角牙 / 晶簇 / 尾节，全部自带外法线与 [0,1] UV）；
    ///  - 旧 ConeSector/SpikeCluster/LanceTip/Beam 已永久退场，任何代码不得再引用。
    /// </summary>
    public enum KitShape
    {
        Capsule,
        Sphere,
        Cube,
        Torus,
        Antler,
        Wing,
        Fin,
        Horn,
        Crystal,
        TailSeg
    }

    /// <summary>
    /// 单个附体部件的纯数据规格。全部数值为「世界米」口径（宿主层经 Part()/MeshPart() 反除
    /// 骨骼 lossyScale 与网格原生单位外径换算），旋转为欧拉角（度，Unity 左手系 Z-X-Y 内旋序：
    /// Quaternion.Euler(rx, ry, rz) = Qy(ry) * Qx(rx) * Qz(rz)）。
    /// 坐标系：玩家根 +X=右、+Y=上、+Z=前；+RotX 把 +Y 转向 +Z（前方），-RotX 才把 +Y 转向 -Z（后方）。
    /// SwayAxis：0=无摆动，1=X 俯仰，2=Y 滚/旋，3=Z 滚转（挂件局部轴）。
    /// </summary>
    public readonly struct KitPartSpec
    {
        public readonly string PartName;
        public readonly KitMountPoint Mount;
        public readonly KitShape Shape;
        public readonly float OffsetX;
        public readonly float OffsetY;
        public readonly float OffsetZ;
        public readonly float RotX;
        public readonly float RotY;
        public readonly float RotZ;
        public readonly float ScaleX;
        public readonly float ScaleY;
        public readonly float ScaleZ;
        public readonly float BrightnessMult;
        public readonly float SwayAmpDeg;
        public readonly float SwayFreq;
        public readonly int SwayAxis;

        public KitPartSpec(string partName, KitMountPoint mount, KitShape shape,
            float offsetX, float offsetY, float offsetZ,
            float rotX, float rotY, float rotZ,
            float scaleX, float scaleY, float scaleZ,
            float brightnessMult, float swayAmpDeg, float swayFreq, int swayAxis)
        {
            PartName = partName ?? "";
            Mount = mount;
            Shape = shape;
            OffsetX = offsetX;
            OffsetY = offsetY;
            OffsetZ = offsetZ;
            RotX = rotX;
            RotY = rotY;
            RotZ = rotZ;
            ScaleX = scaleX;
            ScaleY = scaleY;
            ScaleZ = scaleZ;
            BrightnessMult = brightnessMult;
            SwayAmpDeg = swayAmpDeg;
            SwayFreq = swayFreq;
            SwayAxis = swayAxis;
        }
    }

    /// <summary>
    /// `form_kit` 白名单与套件部件规格的**唯一 Core 真源**（M4 工单 02）。
    /// 覆盖 `data/wuhun.csv` 中已落盘的全部 36 只 beast/boss 武魂所用 kit ID；
    /// `FourCsvValidator.ValidateWuhun` 的外观列门禁与 BeastMorph.BuildKitPart 的部件装配全部消费这一份清单，
    /// 禁止在任何其它文件散落第二份 kit 名单（新增 kit 必须同时落盘 CSV、本表与宿主映射）。
    ///
    /// 整改切片 R2 几何规范（离线单测 FormKitCatalogTests 锁死）：
    ///  - 玩家标准身高 1.85m；Head 中心 ~1.62m（颅顶 +0.22、脸前 z≈+0.12、半宽 ≈0.085）；
    ///    Back=胸背 Chest/Spine1 ~1.34m（背表面 z≈-0.11、半肩宽 ≈0.19）；Hips ~0.92m（臀后 z≈-0.12）。
    ///  - 尾巴一律 -RotX ∈ [-115°,-75°]（把 +Y 转到 -Z 正后方），绝不用 +RotX 插进两腿之间；
    ///  - 双翼用 Wing（局部 +X 展开）：右翼 Rot=(-12, +26, +14) 使 +X 指向右后上方 (+X,+Y,-Z)，
    ///    左翼 Rot=(+12, +154, +14) 为右翼绕 YZ 面的精确镜像（经四元数验算：+X → (-X,+Y,-Z)），
    ///    全程无负缩放（Wing 网格前后对称，镜像旋转即可）；
    ///  - 背鳍/背棘用 Fin（Rot=(0,0,0)：+Y 竖直、脊峰 -Z 向后），绝不横穿肚腹。
    /// </summary>
    public static class FormKitCatalog
    {
        /// <summary>
        /// 36 只 beast/boss 武魂的合法 kit ID（全小写蛇形，与 data/wuhun.csv 逐字一致）：
        /// B01~B17 基础兽武魂、B18~B28 灰烬之地兽武魂、S01~S08 Boss 武魂。
        /// </summary>
        private static readonly string[] s_knownKits =
        {
            // B01~B17 基础兽武魂
            "canine", "ursine", "boar", "cervid", "drake_whelp", "serpent", "bovine",
            "brute_moss", "sylvan_bark", "undead_skull", "rock", "insect_sting", "winged_bat",
            "spectral", "ooze", "insect_arachnid", "brute_frost",
            // B18~B28 灰烬之地兽武魂
            "canine_mane", "boar_ash", "insect_queen", "insect_small", "dvergr",
            "serpent_bone", "brute_frost_elaking", "ursine_undead", "avian", "rock_bark",
            "undead_charred",
            // S01~S08 Boss 武魂
            "boss_stag", "boss_tree", "boss_ooze", "boss_drake_frost",
            "boss_king", "boss_queen", "boss_drake_fire", "boss_jotun"
        };

        /// <summary>全部合法 kit ID（只读；顺序即上表顺序，新增 kit 只允许追加在对应分组内）。</summary>
        public static IReadOnlyCollection<string> KnownKits { get { return s_knownKits; } }

        private static readonly KitPartSpec[] s_emptySpecs = new KitPartSpec[0];

        /// <summary>
        /// 白名单精确匹配：Trim 后按 Ordinal 全小写蛇形比对，不做大小写折叠、不接受任何别名。
        /// 打错（如 "canin"）或改形（如 "CANINE" / "Canine"）一律返回 false，由校验器报行号拦截，
        /// 杜绝「kit 名打错 → 附体部件静默缺失、门禁照样全绿」的失效链。
        /// </summary>
        public static bool IsKnownKit(string kit)
        {
            if (string.IsNullOrEmpty(kit)) return false;
            string key = kit.Trim();
            if (key.Length == 0) return false;
            for (int i = 0; i < s_knownKits.Length; i++)
            {
                if (string.Equals(key, s_knownKits[i], StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 返回 kit 的全部部件规格（结构化纯数据，宿主层只读消费）。
        /// 未知/空 kit 一律返回空数组（绝不抛异常、绝不返回 null），由调用方决定告警策略。
        /// </summary>
        public static KitPartSpec[] SpecsFor(string kit)
        {
            if (string.IsNullOrEmpty(kit)) return s_emptySpecs;
            KitPartSpec[] specs;
            if (!s_specs.TryGetValue(kit.Trim(), out specs)) return s_emptySpecs;
            return specs;
        }

        /// <summary>
        /// kit → 中文显示名（36 套全覆盖，与 data/wuhun.csv 的 wuhun_name 逐字一致）。
        /// 供 UI 显示 form_kit 时把内部枚举名（如 drake_whelp）翻译为中文（霜龙）。
        /// 未知/空 kit 返回空串（调用方回退到原始 id 或其它策略）。
        /// </summary>
        public static string DisplayName(string kit)
        {
            if (string.IsNullOrEmpty(kit)) return "";
            string key = kit.Trim();
            string name;
            if (s_displayNames.TryGetValue(key, out name)) return name;
            return "";
        }

        private static readonly Dictionary<string, string> s_displayNames = BuildDisplayNames();

        private static Dictionary<string, string> BuildDisplayNames()
        {
            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                // B01~B17 基础兽武魂
                { "canine", "疾风狼" },
                { "ursine", "大地熊" },
                { "boar", "獠牙野猪" },
                { "cervid", "灵鹿" },
                { "drake_whelp", "霜龙" },
                { "serpent", "深海蛇" },
                { "bovine", "铁背牦牛" },
                { "brute_moss", "山岳巨魔" },
                { "sylvan_bark", "灰矮人" },
                { "undead_skull", "白骨" },
                { "rock", "石魔哥伦" },
                { "insect_sting", "血蚊" },
                { "winged_bat", "夜蝠" },
                { "spectral", "怨灵" },
                { "ooze", "剧毒史莱姆" },
                { "insect_arachnid", "邪蛛探索者" },
                { "brute_frost", "冰霜巨魔" },
                // B18~B28 灰烬之地兽武魂
                { "canine_mane", "芬里" },
                { "boar_ash", "灰烬刚鬣" },
                { "insect_queen", "壁虱后" },
                { "insect_small", "壁虱幼虫" },
                { "dvergr", "矮人" },
                { "serpent_bone", "骨骺蛟龙" },
                { "brute_frost_elaking", "厄妖" },
                { "ursine_undead", "恶骨" },
                { "avian", "灰烬之鹫" },
                { "rock_bark", "灰巨人" },
                { "undead_charred", "灰烬僵尸" },
                // S01~S08 Boss 武魂
                { "boss_stag", "赤血灵鹿" },
                { "boss_tree", "古树长老" },
                { "boss_ooze", "邪骨恶灵" },
                { "boss_drake_frost", "冰霜龙母" },
                { "boss_king", "亚格鲁斯" },
                { "boss_queen", "蜂后" },
                { "boss_drake_fire", "青焰龙王" },
                { "boss_jotun", "冰霜之王" },
            };
        }

        // ---------- 36 套逐兽差异化部件规格（每 kit 部件数 >= 2，配合宿主层耳/爪基底立辨形象） ----------
        //
        // 常用造型约定（Scale 全部为世界米，宿主按网格原生外径反除）：
        //  - 鹿角/树冠：Antler 左/右各一，右 Rot=(-12,0,0)、左 Rot=(+18,180,0)（绕 Y 180° 镜像 + 补偿俯仰，
        //    左角尖端与右角近似镜像向后上方微倾微外展）；
        //  - 獠牙/喙：Horn，Rot=(+60, ±10, 0) 从嘴角向前/向上突出（+RotX 把 +Y 转向前方 +Z）；
        //  - 头角/冰角：Horn 左/右，Rot=(-10, ∓25, 0) 向后外展；
        //  - 双翼：Wing，右 Rot=(-12, +26, +14)、左 Rot=(+12, +154, +14)，SwayAxis=3（局部 +Z 经旋转
        //    后近似世界前后轴，双翼同相上下振翅）；尾 SwayAxis=3（局部 +Z 经 -RotX 放倒后指向上方，
        //    绕它转 = 水平左右摆尾）。
        private static KitPartSpec P(string name, KitMountPoint mount, KitShape shape,
            float ox, float oy, float oz, float rx, float ry, float rz,
            float sx, float sy, float sz,
            float bright = 1f, float amp = 0f, float freq = 0f, int axis = 0)
        {
            return new KitPartSpec(name, mount, shape, ox, oy, oz, rx, ry, rz, sx, sy, sz, bright, amp, freq, axis);
        }

        private static readonly Dictionary<string, KitPartSpec[]> s_specs = BuildSpecs();

        private static Dictionary<string, KitPartSpec[]> BuildSpecs()
        {
            var d = new Dictionary<string, KitPartSpec[]>(StringComparer.Ordinal);

            // B01 疾风狼：吻部 + 颈鬃 + 摆尾（水平左右摆尾）
            d["canine"] = new KitPartSpec[]
            {
                P("dd_muzzle", KitMountPoint.Head, KitShape.Capsule, 0f, -0.02f, 0.14f, 0f, 0f, 0f, 0.07f, 0.10f, 0.07f, 0.9f),
                P("dd_neck_ruff", KitMountPoint.Head, KitShape.Torus, 0f, -0.05f, -0.02f, 0f, 0f, 0f, 0.12f, 0.12f, 0.05f, 0.85f, 3f, 0.9f, 2),
                P("dd_tail", KitMountPoint.Hips, KitShape.TailSeg, 0f, -0.02f, -0.14f, -105f, 0f, 0f, 0.06f, 0.28f, 0.06f, 0.9f, 8f, 1.6f, 3)
            };

            // B02 大地熊：圆耳 + 肩峰 + 背脊 + 尾球
            d["ursine"] = new KitPartSpec[]
            {
                P("dd_round_ear_L", KitMountPoint.Head, KitShape.Sphere, -0.11f, 0.10f, 0.02f, 0f, 0f, 0f, 0.06f, 0.06f, 0.06f, 0.9f),
                P("dd_round_ear_R", KitMountPoint.Head, KitShape.Sphere, 0.11f, 0.10f, 0.02f, 0f, 0f, 0f, 0.06f, 0.06f, 0.06f, 0.9f),
                P("dd_shoulder_hump", KitMountPoint.Back, KitShape.Sphere, 0f, 0.12f, -0.06f, 0f, 0f, 0f, 0.22f, 0.16f, 0.14f, 0.85f),
                P("dd_back_ridge", KitMountPoint.Back, KitShape.Fin, 0f, 0.02f, -0.11f, 0f, 0f, 0f, 0.045f, 0.28f, 0.12f),
                P("dd_tail_nub", KitMountPoint.Hips, KitShape.Sphere, 0f, 0f, -0.10f, 0f, 0f, 0f, 0.07f, 0.07f, 0.07f)
            };

            // B03 獠牙野猪：双獠牙 + 背鬃 + 上翘卷尾 + 卷尾球
            d["boar"] = new KitPartSpec[]
            {
                P("dd_tusk_L", KitMountPoint.Head, KitShape.Horn, -0.045f, -0.055f, 0.105f, 60f, -10f, 0f, 0.05f, 0.15f, 0.05f),
                P("dd_tusk_R", KitMountPoint.Head, KitShape.Horn, 0.045f, -0.055f, 0.105f, 60f, 10f, 0f, 0.05f, 0.15f, 0.05f),
                P("dd_back_bristles", KitMountPoint.Back, KitShape.Fin, 0f, 0.02f, -0.11f, 0f, 0f, 0f, 0.04f, 0.30f, 0.13f),
                P("dd_tail_curl", KitMountPoint.Hips, KitShape.TailSeg, 0f, 0.02f, -0.13f, -75f, 0f, 0f, 0.05f, 0.16f, 0.05f, 1f, 6f, 1.2f, 3),
                P("dd_tail_curl_tip", KitMountPoint.Hips, KitShape.Sphere, 0f, 0.06f, -0.29f, 0f, 0f, 0f, 0.06f, 0.06f, 0.06f)
            };

            // B04 灵鹿：三叉鹿角 + 尾绒球
            d["cervid"] = new KitPartSpec[]
            {
                P("dd_antler_L", KitMountPoint.Head, KitShape.Antler, -0.055f, 0.17f, -0.01f, 18f, 180f, 0f, 0.11f, 0.30f, 0.11f),
                P("dd_antler_R", KitMountPoint.Head, KitShape.Antler, 0.055f, 0.17f, -0.01f, -12f, 0f, 0f, 0.11f, 0.30f, 0.11f),
                P("dd_tail_fluff", KitMountPoint.Hips, KitShape.Sphere, 0f, 0.02f, -0.12f, 0f, 0f, 0f, 0.09f, 0.09f, 0.09f, 1.05f)
            };

            // B05 霜龙：双膜翼 + 背棘 + 长尾
            d["drake_whelp"] = new KitPartSpec[]
            {
                P("dd_wing_L", KitMountPoint.Back, KitShape.Wing, -0.12f, 0.05f, -0.11f, 12f, 154f, 14f, 0.55f, 0.36f, 0.04f, 1f, 10f, 3.0f, 3),
                P("dd_wing_R", KitMountPoint.Back, KitShape.Wing, 0.12f, 0.05f, -0.11f, -12f, 26f, 14f, 0.55f, 0.36f, 0.04f, 1f, 10f, 3.0f, 3),
                P("dd_back_spines", KitMountPoint.Back, KitShape.Fin, 0f, 0.02f, -0.11f, 0f, 0f, 0f, 0.04f, 0.34f, 0.14f),
                P("dd_long_tail", KitMountPoint.Hips, KitShape.TailSeg, 0f, -0.03f, -0.15f, -100f, 0f, 0f, 0.08f, 0.30f, 0.08f, 1f, 7f, 1.2f, 3)
            };

            // B06 深海蛇：三节摆尾 + 背鳍
            d["serpent"] = new KitPartSpec[]
            {
                P("dd_tail_seg_1", KitMountPoint.Hips, KitShape.TailSeg, 0f, -0.03f, -0.14f, -100f, 0f, 0f, 0.08f, 0.22f, 0.08f, 1f, 6f, 1.3f, 3),
                P("dd_tail_seg_2", KitMountPoint.Hips, KitShape.TailSeg, 0f, -0.07f, -0.32f, -108f, 0f, 0f, 0.065f, 0.20f, 0.065f, 1f, 8f, 1.3f, 3),
                P("dd_tail_tip", KitMountPoint.Hips, KitShape.TailSeg, 0f, -0.12f, -0.48f, -115f, 0f, 0f, 0.06f, 0.16f, 0.06f, 1f, 10f, 1.3f, 3),
                P("dd_dorsal_fin", KitMountPoint.Back, KitShape.Fin, 0f, 0.02f, -0.11f, 0f, 0f, 0f, 0.045f, 0.40f, 0.15f)
            };

            // B07 铁背牦牛：双弯角 + 肩峰 + 背板
            d["bovine"] = new KitPartSpec[]
            {
                P("dd_horn_L", KitMountPoint.Head, KitShape.Horn, -0.08f, 0.10f, -0.01f, -10f, 30f, 0f, 0.05f, 0.16f, 0.05f),
                P("dd_horn_R", KitMountPoint.Head, KitShape.Horn, 0.08f, 0.10f, -0.01f, -10f, -30f, 0f, 0.05f, 0.16f, 0.05f),
                P("dd_shoulder_hump", KitMountPoint.Back, KitShape.Capsule, 0f, 0.12f, -0.09f, 0f, 0f, 0f, 0.24f, 0.12f, 0.12f),
                P("dd_back_plate", KitMountPoint.Back, KitShape.Cube, 0f, 0.04f, -0.08f, 0f, 0f, 0f, 0.34f, 0.08f, 0.24f, 0.9f)
            };

            // B08 山岳巨魔：肩岩棘 + 巨齿 + 双拳棘
            d["brute_moss"] = new KitPartSpec[]
            {
                P("dd_shoulder_rock_L", KitMountPoint.Back, KitShape.Crystal, -0.20f, 0.05f, -0.02f, 0f, 25f, 0f, 0.20f, 0.22f, 0.20f),
                P("dd_shoulder_rock_R", KitMountPoint.Back, KitShape.Crystal, 0.20f, 0.05f, -0.02f, 0f, -25f, 0f, 0.20f, 0.22f, 0.20f),
                P("dd_giant_tusk_L", KitMountPoint.Head, KitShape.Horn, -0.045f, -0.06f, 0.10f, 55f, -8f, 0f, 0.05f, 0.16f, 0.05f),
                P("dd_giant_tusk_R", KitMountPoint.Head, KitShape.Horn, 0.045f, -0.06f, 0.10f, 55f, 8f, 0f, 0.05f, 0.16f, 0.05f),
                P("dd_knuckle_spike_L", KitMountPoint.LeftHand, KitShape.Crystal, 0f, 0.04f, 0.04f, 0f, 0f, 0f, 0.12f, 0.10f, 0.10f),
                P("dd_knuckle_spike_R", KitMountPoint.RightHand, KitShape.Crystal, 0f, 0.04f, 0.04f, 0f, 0f, 0f, 0.12f, 0.10f, 0.10f)
            };

            // B09 灰矮人：双枝角 + 木背板 + 苔藓颈环
            d["sylvan_bark"] = new KitPartSpec[]
            {
                P("dd_branch_L", KitMountPoint.Head, KitShape.Antler, -0.055f, 0.15f, -0.01f, 18f, 180f, 0f, 0.10f, 0.26f, 0.10f),
                P("dd_branch_R", KitMountPoint.Head, KitShape.Antler, 0.055f, 0.15f, -0.01f, -12f, 0f, 0f, 0.10f, 0.26f, 0.10f),
                P("dd_wood_plate", KitMountPoint.Back, KitShape.Cube, 0f, 0.02f, -0.08f, 0f, 0f, 0f, 0.30f, 0.10f, 0.24f),
                P("dd_moss_ruff", KitMountPoint.Head, KitShape.Torus, 0f, -0.08f, 0f, 0f, 0f, 0f, 0.13f, 0.13f, 0.05f, 0.8f)
            };

            // B10 白骨：头骨穹顶 + 三肋环 + 肩骨刺
            d["undead_skull"] = new KitPartSpec[]
            {
                P("dd_skull_dome", KitMountPoint.Head, KitShape.Sphere, 0f, 0.06f, 0.04f, 0f, 0f, 0f, 0.11f, 0.11f, 0.13f, 1.1f),
                P("dd_rib_1", KitMountPoint.Spine, KitShape.Torus, 0f, 0.06f, 0.05f, 20f, 0f, 0f, 0.24f, 0.24f, 0.04f, 1.05f),
                P("dd_rib_2", KitMountPoint.Spine, KitShape.Torus, 0f, -0.04f, 0.05f, 20f, 0f, 0f, 0.20f, 0.20f, 0.03f, 1.05f),
                P("dd_rib_3", KitMountPoint.Spine, KitShape.Torus, 0f, -0.13f, 0.05f, 20f, 0f, 0f, 0.15f, 0.15f, 0.025f, 1.05f),
                P("dd_shoulder_bone_L", KitMountPoint.Back, KitShape.Horn, -0.13f, 0.10f, -0.06f, -12f, 18f, 0f, 0.05f, 0.14f, 0.05f, 1.05f),
                P("dd_shoulder_bone_R", KitMountPoint.Back, KitShape.Horn, 0.13f, 0.10f, -0.06f, -12f, -18f, 0f, 0.05f, 0.14f, 0.05f, 1.05f)
            };

            // B11 石魔哥伦：双肩巨岩 + 石拳 + 背岩板
            d["rock"] = new KitPartSpec[]
            {
                P("dd_boulder_L", KitMountPoint.Back, KitShape.Sphere, -0.20f, 0.10f, -0.04f, 0f, 0f, 0f, 0.20f, 0.20f, 0.20f),
                P("dd_boulder_R", KitMountPoint.Back, KitShape.Sphere, 0.20f, 0.10f, -0.04f, 0f, 0f, 0f, 0.20f, 0.20f, 0.20f),
                P("dd_stone_knuckle_L", KitMountPoint.LeftHand, KitShape.Cube, 0f, 0.02f, 0.04f, 0f, 0f, 0f, 0.10f, 0.09f, 0.08f),
                P("dd_stone_knuckle_R", KitMountPoint.RightHand, KitShape.Cube, 0f, 0.02f, 0.04f, 0f, 0f, 0f, 0.10f, 0.09f, 0.08f),
                P("dd_back_slab", KitMountPoint.Back, KitShape.Cube, 0f, 0.02f, -0.10f, 0f, 0f, 0f, 0.40f, 0.16f, 0.22f)
            };

            // B12 血蚊：口器 + 双速振翅 + 尾螫针
            d["insect_sting"] = new KitPartSpec[]
            {
                P("dd_proboscis", KitMountPoint.Head, KitShape.Horn, 0f, -0.01f, 0.13f, 70f, 0f, 0f, 0.04f, 0.15f, 0.04f),
                P("dd_wing_L", KitMountPoint.Back, KitShape.Wing, -0.12f, 0.05f, -0.11f, 12f, 154f, 14f, 0.45f, 0.30f, 0.035f, 1f, 14f, 4.5f, 3),
                P("dd_wing_R", KitMountPoint.Back, KitShape.Wing, 0.12f, 0.05f, -0.11f, -12f, 26f, 14f, 0.45f, 0.30f, 0.035f, 1f, 14f, 4.5f, 3),
                P("dd_stinger", KitMountPoint.Hips, KitShape.Horn, 0f, -0.02f, -0.14f, -95f, 0f, 0f, 0.04f, 0.16f, 0.04f)
            };

            // B13 夜蝠：双大蝠翼 + 双獠牙 + 耳尖
            d["winged_bat"] = new KitPartSpec[]
            {
                P("dd_bat_wing_L", KitMountPoint.Back, KitShape.Wing, -0.12f, 0.05f, -0.11f, 12f, 154f, 14f, 0.55f, 0.40f, 0.04f, 1f, 12f, 3.5f, 3),
                P("dd_bat_wing_R", KitMountPoint.Back, KitShape.Wing, 0.12f, 0.05f, -0.11f, -12f, 26f, 14f, 0.55f, 0.40f, 0.04f, 1f, 12f, 3.5f, 3),
                P("dd_fang_L", KitMountPoint.Head, KitShape.Horn, -0.035f, -0.05f, 0.095f, 60f, -6f, 0f, 0.035f, 0.12f, 0.035f),
                P("dd_fang_R", KitMountPoint.Head, KitShape.Horn, 0.035f, -0.05f, 0.095f, 60f, 6f, 0f, 0.035f, 0.12f, 0.035f),
                P("dd_ear_tip_L", KitMountPoint.Head, KitShape.Horn, -0.07f, 0.20f, -0.01f, -15f, 0f, 15f, 0.05f, 0.12f, 0.05f),
                P("dd_ear_tip_R", KitMountPoint.Head, KitShape.Horn, 0.07f, 0.20f, -0.01f, -15f, 0f, -15f, 0.05f, 0.12f, 0.05f)
            };

            // B14 怨灵：头顶光轮 + 灵核 + 双飘带
            d["spectral"] = new KitPartSpec[]
            {
                P("dd_halo", KitMountPoint.Head, KitShape.Torus, 0f, 0.25f, 0f, 0f, 0f, 0f, 0.16f, 0.16f, 0.05f, 1.3f),
                P("dd_wisp_core", KitMountPoint.Spine, KitShape.Sphere, 0f, 0.02f, 0.02f, 0f, 0f, 0f, 0.14f, 0.18f, 0.14f, 1.2f, 3f, 1.1f, 1),
                P("dd_ribbon_L", KitMountPoint.Hips, KitShape.TailSeg, -0.05f, 0.02f, -0.10f, -90f, 15f, 0f, 0.045f, 0.40f, 0.045f, 1.1f, 12f, 1.2f, 3),
                P("dd_ribbon_R", KitMountPoint.Hips, KitShape.TailSeg, 0.05f, 0.02f, -0.10f, -90f, -15f, 0f, 0.045f, 0.40f, 0.045f, 1.1f, 12f, 1.2f, 3)
            };

            // B15 剧毒史莱姆：头顶大液泡 + 滴垂棘 + 双气泡
            d["ooze"] = new KitPartSpec[]
            {
                P("dd_blob_dome", KitMountPoint.Head, KitShape.Sphere, 0f, 0.02f, 0.06f, 0f, 0f, 0f, 0.16f, 0.13f, 0.16f, 1.05f),
                P("dd_drip_spikes", KitMountPoint.Back, KitShape.Crystal, 0f, 0.02f, -0.06f, 180f, 0f, 0f, 0.16f, 0.12f, 0.14f),
                P("dd_bubble_L", KitMountPoint.Hips, KitShape.Sphere, -0.05f, 0.08f, -0.10f, 0f, 0f, 0f, 0.04f, 0.04f, 0.04f, 1.2f),
                P("dd_bubble_R", KitMountPoint.Hips, KitShape.Sphere, 0.05f, 0.08f, -0.10f, 0f, 0f, 0f, 0.04f, 0.04f, 0.04f, 1.2f)
            };

            // B16 邪蛛探索者：三复眼 + 侧足刺 + 腹螫针
            d["insect_arachnid"] = new KitPartSpec[]
            {
                P("dd_eye_1", KitMountPoint.Head, KitShape.Sphere, -0.035f, 0.03f, 0.10f, 0f, 0f, 0f, 0.022f, 0.022f, 0.022f, 1.4f),
                P("dd_eye_2", KitMountPoint.Head, KitShape.Sphere, 0.035f, 0.03f, 0.10f, 0f, 0f, 0f, 0.022f, 0.022f, 0.022f, 1.4f),
                P("dd_eye_3", KitMountPoint.Head, KitShape.Sphere, 0f, 0.045f, 0.10f, 0f, 0f, 0f, 0.025f, 0.025f, 0.025f, 1.4f),
                P("dd_leg_spike_L", KitMountPoint.Back, KitShape.Horn, -0.10f, -0.05f, -0.06f, -20f, 45f, 0f, 0.04f, 0.20f, 0.04f),
                P("dd_leg_spike_R", KitMountPoint.Back, KitShape.Horn, 0.10f, -0.05f, -0.06f, -20f, -45f, 0f, 0.04f, 0.20f, 0.04f),
                P("dd_abdomen_stinger", KitMountPoint.Hips, KitShape.Horn, 0f, -0.02f, -0.15f, -95f, 0f, 0f, 0.045f, 0.18f, 0.045f)
            };

            // B17 冰霜巨魔：冰棘冠 + 肩冰棱 + 冰拳
            d["brute_frost"] = new KitPartSpec[]
            {
                P("dd_ice_crown", KitMountPoint.Head, KitShape.Crystal, 0f, 0.16f, 0f, 0f, 0f, 0f, 0.16f, 0.20f, 0.16f, 1.15f),
                P("dd_ice_shard_L", KitMountPoint.Back, KitShape.Horn, -0.18f, 0.10f, -0.06f, -15f, 25f, 0f, 0.05f, 0.15f, 0.05f, 1.15f),
                P("dd_ice_shard_R", KitMountPoint.Back, KitShape.Horn, 0.18f, 0.10f, -0.06f, -15f, -25f, 0f, 0.05f, 0.15f, 0.05f, 1.15f),
                P("dd_frost_fist_L", KitMountPoint.LeftHand, KitShape.Cube, 0f, 0.02f, 0.03f, 0f, 0f, 0f, 0.10f, 0.10f, 0.08f, 1.15f),
                P("dd_frost_fist_R", KitMountPoint.RightHand, KitShape.Cube, 0f, 0.02f, 0.03f, 0f, 0f, 0f, 0.10f, 0.10f, 0.08f, 1.15f)
            };

            // B18 芬里：双鬃 + 鬃冠 + 双犄角 + 长尾
            d["canine_mane"] = new KitPartSpec[]
            {
                P("dd_mane_ruff", KitMountPoint.Head, KitShape.Torus, 0f, -0.02f, -0.04f, 0f, 0f, 0f, 0.13f, 0.13f, 0.07f, 0.85f),
                P("dd_mane_crest", KitMountPoint.Head, KitShape.Fin, 0f, 0.14f, -0.06f, 0f, 0f, 0f, 0.04f, 0.16f, 0.10f),
                P("dd_alpha_horn_L", KitMountPoint.Head, KitShape.Horn, -0.07f, 0.12f, -0.01f, -10f, 25f, 0f, 0.045f, 0.14f, 0.045f),
                P("dd_alpha_horn_R", KitMountPoint.Head, KitShape.Horn, 0.07f, 0.12f, -0.01f, -10f, -25f, 0f, 0.045f, 0.14f, 0.045f),
                P("dd_long_tail", KitMountPoint.Hips, KitShape.TailSeg, 0f, -0.01f, -0.16f, -100f, 0f, 0f, 0.065f, 0.30f, 0.065f, 1f, 8f, 1.4f, 3)
            };

            // B19 灰烬刚鬣：背焰鳍 + 双獠牙 + 尾槌
            d["boar_ash"] = new KitPartSpec[]
            {
                P("dd_ash_fin", KitMountPoint.Back, KitShape.Fin, 0f, 0.02f, -0.11f, 0f, 0f, 0f, 0.05f, 0.32f, 0.16f, 1.1f),
                P("dd_ash_tusk_L", KitMountPoint.Head, KitShape.Horn, -0.045f, -0.05f, 0.105f, 60f, -10f, 0f, 0.05f, 0.15f, 0.05f),
                P("dd_ash_tusk_R", KitMountPoint.Head, KitShape.Horn, 0.045f, -0.05f, 0.105f, 60f, 10f, 0f, 0.05f, 0.15f, 0.05f),
                P("dd_tail_club", KitMountPoint.Hips, KitShape.Sphere, 0f, 0f, -0.14f, 0f, 0f, 0f, 0.08f, 0.08f, 0.08f)
            };

            // B20 壁虱后：双大翅 + 胸腔球 + 长螫针
            d["insect_queen"] = new KitPartSpec[]
            {
                P("dd_grand_wing_L", KitMountPoint.Back, KitShape.Wing, -0.12f, 0.05f, -0.11f, 12f, 154f, 14f, 0.65f, 0.40f, 0.045f, 1f, 9f, 2.8f, 3),
                P("dd_grand_wing_R", KitMountPoint.Back, KitShape.Wing, 0.12f, 0.05f, -0.11f, -12f, 26f, 14f, 0.65f, 0.40f, 0.045f, 1f, 9f, 2.8f, 3),
                P("dd_thorax_dome", KitMountPoint.Spine, KitShape.Sphere, 0f, 0.04f, -0.02f, 0f, 0f, 0f, 0.16f, 0.14f, 0.16f, 0.9f),
                P("dd_queen_stinger", KitMountPoint.Hips, KitShape.Horn, 0f, -0.03f, -0.16f, -95f, 0f, 0f, 0.05f, 0.20f, 0.05f)
            };

            // B21 壁虱幼虫：双触须 + 双翅芽 + 尾球
            d["insect_small"] = new KitPartSpec[]
            {
                P("dd_antenna_L", KitMountPoint.Head, KitShape.Horn, -0.045f, 0.15f, 0.04f, 20f, 0f, 20f, 0.035f, 0.12f, 0.035f),
                P("dd_antenna_R", KitMountPoint.Head, KitShape.Horn, 0.045f, 0.15f, 0.04f, 20f, 0f, -20f, 0.035f, 0.12f, 0.035f),
                P("dd_wing_bud_L", KitMountPoint.Back, KitShape.Sphere, -0.09f, 0.03f, -0.02f, 0f, 0f, 0f, 0.06f, 0.05f, 0.08f),
                P("dd_wing_bud_R", KitMountPoint.Back, KitShape.Sphere, 0.09f, 0.03f, -0.02f, 0f, 0f, 0f, 0.06f, 0.05f, 0.08f),
                P("dd_tail_nub", KitMountPoint.Hips, KitShape.Sphere, 0f, 0f, -0.10f, 0f, 0f, 0f, 0.05f, 0.05f, 0.05f)
            };

            // B22 矮人：额前护目 + 双肩球 + 大胡子
            d["dvergr"] = new KitPartSpec[]
            {
                P("dd_visor", KitMountPoint.Head, KitShape.Cube, 0f, 0.01f, 0.11f, 0f, 0f, 0f, 0.16f, 0.05f, 0.04f, 1.05f),
                P("dd_pauldron_L", KitMountPoint.Back, KitShape.Sphere, -0.13f, 0.09f, -0.04f, 0f, 0f, 0f, 0.09f, 0.09f, 0.09f),
                P("dd_pauldron_R", KitMountPoint.Back, KitShape.Sphere, 0.13f, 0.09f, -0.04f, 0f, 0f, 0f, 0.09f, 0.09f, 0.09f),
                P("dd_beard", KitMountPoint.Head, KitShape.Cube, 0f, -0.10f, 0.08f, 0f, 0f, 0f, 0.09f, 0.14f, 0.08f, 0.9f)
            };

            // B23 骨骺蛟龙：骨脊 + 双节骨尾 + 头骨板
            d["serpent_bone"] = new KitPartSpec[]
            {
                P("dd_bone_ridge", KitMountPoint.Back, KitShape.Fin, 0f, 0.02f, -0.11f, 0f, 0f, 0f, 0.05f, 0.38f, 0.15f, 1.05f),
                P("dd_bone_tail_1", KitMountPoint.Hips, KitShape.TailSeg, 0f, -0.02f, -0.14f, -100f, 0f, 0f, 0.07f, 0.22f, 0.07f, 1f, 5f, 1.2f, 3),
                P("dd_bone_tail_2", KitMountPoint.Hips, KitShape.TailSeg, 0f, -0.06f, -0.32f, -110f, 0f, 0f, 0.055f, 0.18f, 0.055f, 1f, 8f, 1.2f, 3),
                P("dd_skull_plate", KitMountPoint.Head, KitShape.Sphere, 0f, 0.05f, 0.04f, 0f, 0f, 0f, 0.10f, 0.09f, 0.12f, 1.05f)
            };

            // B24 厄妖：双竖冰板 + 双寒角 + 冰尾束
            d["brute_frost_elaking"] = new KitPartSpec[]
            {
                P("dd_ice_plate_L", KitMountPoint.Back, KitShape.Fin, -0.12f, 0.12f, -0.06f, 0f, 0f, 0f, 0.05f, 0.20f, 0.10f, 1.15f),
                P("dd_ice_plate_R", KitMountPoint.Back, KitShape.Fin, 0.12f, 0.12f, -0.06f, 0f, 0f, 0f, 0.05f, 0.20f, 0.10f, 1.15f),
                P("dd_cold_horn_L", KitMountPoint.Head, KitShape.Horn, -0.06f, 0.10f, -0.01f, -10f, 25f, 0f, 0.045f, 0.13f, 0.045f, 1.15f),
                P("dd_cold_horn_R", KitMountPoint.Head, KitShape.Horn, 0.06f, 0.10f, -0.01f, -10f, -25f, 0f, 0.045f, 0.13f, 0.045f, 1.15f),
                P("dd_frost_tail", KitMountPoint.Hips, KitShape.TailSeg, 0f, -0.02f, -0.15f, -95f, 0f, 0f, 0.06f, 0.32f, 0.06f, 1.2f, 6f, 1.1f, 3)
            };

            // B25 恶骨：双骨爪 + 双肋环 + 下颌骨
            d["ursine_undead"] = new KitPartSpec[]
            {
                P("dd_bone_claw_L", KitMountPoint.LeftHand, KitShape.Horn, -0.05f, 0f, 0.10f, 90f, -12f, 0f, 0.035f, 0.14f, 0.035f, 1.1f),
                P("dd_bone_claw_R", KitMountPoint.RightHand, KitShape.Horn, 0.05f, 0f, 0.10f, 90f, 12f, 0f, 0.035f, 0.14f, 0.035f, 1.1f),
                P("dd_rib_cage_1", KitMountPoint.Spine, KitShape.Torus, 0f, 0.02f, 0.05f, 20f, 0f, 0f, 0.26f, 0.26f, 0.04f, 1.05f),
                P("dd_rib_cage_2", KitMountPoint.Spine, KitShape.Torus, 0f, -0.06f, 0.05f, 20f, 0f, 0f, 0.22f, 0.22f, 0.035f, 1.05f),
                P("dd_skull_jaw", KitMountPoint.Head, KitShape.Cube, 0f, -0.04f, 0.09f, 0f, 0f, 0f, 0.12f, 0.05f, 0.10f, 1.05f)
            };

            // B26 灰烬之鹫：后掠羽冠 + 双羽翼 + 尾羽扇
            d["avian"] = new KitPartSpec[]
            {
                P("dd_crest", KitMountPoint.Head, KitShape.Fin, 0f, 0.14f, -0.08f, 0f, 0f, 0f, 0.04f, 0.16f, 0.10f),
                P("dd_feather_wing_L", KitMountPoint.Back, KitShape.Wing, -0.12f, 0.05f, -0.11f, 12f, 154f, 14f, 0.70f, 0.42f, 0.045f, 1f, 8f, 2.6f, 3),
                P("dd_feather_wing_R", KitMountPoint.Back, KitShape.Wing, 0.12f, 0.05f, -0.11f, -12f, 26f, 14f, 0.70f, 0.42f, 0.045f, 1f, 8f, 2.6f, 3),
                P("dd_tail_feathers", KitMountPoint.Hips, KitShape.Fin, 0f, 0.02f, -0.13f, 0f, 0f, 0f, 0.04f, 0.22f, 0.12f)
            };

            // B27 灰巨人：双树皮板 + 双根须 + 石冠环
            d["rock_bark"] = new KitPartSpec[]
            {
                P("dd_bark_plate_L", KitMountPoint.Back, KitShape.Cube, -0.12f, 0.02f, -0.06f, 0f, 20f, 0f, 0.16f, 0.18f, 0.06f),
                P("dd_bark_plate_R", KitMountPoint.Back, KitShape.Cube, 0.12f, 0.02f, -0.06f, 0f, -20f, 0f, 0.16f, 0.18f, 0.06f),
                P("dd_root_leg_L", KitMountPoint.Hips, KitShape.TailSeg, -0.08f, -0.02f, -0.12f, -115f, 0f, 0f, 0.05f, 0.24f, 0.05f),
                P("dd_root_leg_R", KitMountPoint.Hips, KitShape.TailSeg, 0.08f, -0.02f, -0.12f, -115f, 0f, 0f, 0.05f, 0.24f, 0.05f),
                P("dd_stone_crown", KitMountPoint.Head, KitShape.Torus, 0f, 0.14f, 0.02f, 0f, 0f, 0f, 0.11f, 0.11f, 0.06f, 0.95f)
            };

            // B28 灰烬僵尸：余烬背棘 + 双焦角 + 焰尾束
            d["undead_charred"] = new KitPartSpec[]
            {
                P("dd_ember_spikes", KitMountPoint.Back, KitShape.Fin, 0f, 0.02f, -0.11f, 0f, 0f, 0f, 0.05f, 0.36f, 0.15f, 1.3f),
                P("dd_charred_horn_L", KitMountPoint.Head, KitShape.Horn, -0.06f, 0.10f, -0.01f, -10f, 25f, 0f, 0.045f, 0.13f, 0.045f),
                P("dd_charred_horn_R", KitMountPoint.Head, KitShape.Horn, 0.06f, 0.10f, -0.01f, -10f, -25f, 0f, 0.045f, 0.13f, 0.045f),
                P("dd_flame_tail", KitMountPoint.Hips, KitShape.TailSeg, 0f, -0.02f, -0.15f, -95f, 0f, 0f, 0.07f, 0.30f, 0.07f, 1.4f, 7f, 1.3f, 3)
            };

            // S01 赤血灵鹿：六叉巨角 + 双雷角 + 鹿尾
            d["boss_stag"] = new KitPartSpec[]
            {
                P("dd_grand_antler_L", KitMountPoint.Head, KitShape.Antler, -0.06f, 0.19f, -0.01f, 18f, 180f, 0f, 0.14f, 0.36f, 0.14f),
                P("dd_grand_antler_R", KitMountPoint.Head, KitShape.Antler, 0.06f, 0.19f, -0.01f, -12f, 0f, 0f, 0.14f, 0.36f, 0.14f),
                P("dd_bolt_horn_L", KitMountPoint.Head, KitShape.Horn, -0.05f, 0.16f, 0.02f, -8f, 15f, 0f, 0.05f, 0.16f, 0.05f, 1.4f),
                P("dd_bolt_horn_R", KitMountPoint.Head, KitShape.Horn, 0.05f, 0.16f, 0.02f, -8f, -15f, 0f, 0.05f, 0.16f, 0.05f, 1.4f),
                P("dd_stag_tail", KitMountPoint.Hips, KitShape.Sphere, 0f, 0.02f, -0.12f, 0f, 0f, 0f, 0.08f, 0.08f, 0.08f)
            };

            // S02 古树长老：双树冠 + 苔藓穹顶 + 双根须
            d["boss_tree"] = new KitPartSpec[]
            {
                P("dd_branch_crown_L", KitMountPoint.Head, KitShape.Antler, -0.06f, 0.19f, -0.01f, 18f, 180f, 0f, 0.13f, 0.34f, 0.13f),
                P("dd_branch_crown_R", KitMountPoint.Head, KitShape.Antler, 0.06f, 0.19f, -0.01f, -12f, 0f, 0f, 0.13f, 0.34f, 0.13f),
                P("dd_moss_dome", KitMountPoint.Head, KitShape.Sphere, 0f, 0.10f, -0.02f, 0f, 0f, 0f, 0.13f, 0.10f, 0.13f, 0.9f),
                P("dd_root_back_L", KitMountPoint.Hips, KitShape.TailSeg, -0.09f, -0.04f, -0.12f, -115f, 0f, 0f, 0.06f, 0.30f, 0.06f),
                P("dd_root_back_R", KitMountPoint.Hips, KitShape.TailSeg, 0.09f, -0.04f, -0.12f, -115f, 0f, 0f, 0.06f, 0.30f, 0.06f)
            };

            // S03 邪骨恶灵：三液冠 + 滴垂棘 + 骨面具
            d["boss_ooze"] = new KitPartSpec[]
            {
                P("dd_slime_crown_1", KitMountPoint.Head, KitShape.Sphere, -0.08f, 0.08f, 0.04f, 0f, 0f, 0f, 0.06f, 0.06f, 0.06f),
                P("dd_slime_crown_2", KitMountPoint.Head, KitShape.Sphere, 0.08f, 0.08f, 0.04f, 0f, 0f, 0f, 0.06f, 0.06f, 0.06f),
                P("dd_slime_crown_3", KitMountPoint.Head, KitShape.Sphere, 0f, 0.14f, 0.03f, 0f, 0f, 0f, 0.07f, 0.07f, 0.07f),
                P("dd_ooze_drips", KitMountPoint.Back, KitShape.Crystal, 0f, 0.02f, -0.06f, 180f, 0f, 0f, 0.16f, 0.13f, 0.14f),
                P("dd_bone_mask", KitMountPoint.Head, KitShape.Cube, 0f, 0f, 0.10f, 0f, 0f, 0f, 0.14f, 0.08f, 0.05f, 1.1f)
            };

            // S04 冰霜龙母：双巨翼 + 冰脊 + 长尾 + 双冰角
            d["boss_drake_frost"] = new KitPartSpec[]
            {
                P("dd_frost_wing_L", KitMountPoint.Back, KitShape.Wing, -0.12f, 0.05f, -0.11f, 12f, 154f, 14f, 0.80f, 0.48f, 0.05f, 1.15f, 8f, 2.6f, 3),
                P("dd_frost_wing_R", KitMountPoint.Back, KitShape.Wing, 0.12f, 0.05f, -0.11f, -12f, 26f, 14f, 0.80f, 0.48f, 0.05f, 1.15f, 8f, 2.6f, 3),
                P("dd_ice_spine", KitMountPoint.Back, KitShape.Fin, 0f, 0.02f, -0.11f, 0f, 0f, 0f, 0.05f, 0.40f, 0.16f, 1.2f),
                P("dd_dragon_tail", KitMountPoint.Hips, KitShape.TailSeg, 0f, -0.04f, -0.18f, -100f, 0f, 0f, 0.09f, 0.34f, 0.09f, 1f, 6f, 1.0f, 3),
                P("dd_frost_crown_L", KitMountPoint.Head, KitShape.Horn, -0.07f, 0.13f, -0.01f, -10f, 30f, 0f, 0.05f, 0.15f, 0.05f, 1.2f),
                P("dd_frost_crown_R", KitMountPoint.Head, KitShape.Horn, 0.07f, 0.13f, -0.01f, -10f, -30f, 0f, 0.05f, 0.15f, 0.05f, 1.2f)
            };

            // S05 亚格鲁斯：王冠环 + 双肩球 + 双手杖刺 + 大胡子
            d["boss_king"] = new KitPartSpec[]
            {
                P("dd_king_crown", KitMountPoint.Head, KitShape.Torus, 0f, 0.16f, 0f, 0f, 0f, 0f, 0.12f, 0.12f, 0.06f, 1.2f),
                P("dd_mantle_L", KitMountPoint.Back, KitShape.Sphere, -0.15f, 0.12f, -0.05f, 0f, 0f, 0f, 0.12f, 0.12f, 0.12f),
                P("dd_mantle_R", KitMountPoint.Back, KitShape.Sphere, 0.15f, 0.12f, -0.05f, 0f, 0f, 0f, 0.12f, 0.12f, 0.12f),
                P("dd_scepter_spike_L", KitMountPoint.LeftHand, KitShape.Horn, 0f, 0.05f, 0.06f, 90f, 0f, 0f, 0.04f, 0.16f, 0.04f, 1.3f),
                P("dd_scepter_spike_R", KitMountPoint.RightHand, KitShape.Horn, 0f, 0.05f, 0.06f, 90f, 0f, 0f, 0.04f, 0.16f, 0.04f, 1.3f),
                P("dd_king_beard", KitMountPoint.Head, KitShape.Cube, 0f, -0.11f, 0.08f, 0f, 0f, 0f, 0.10f, 0.16f, 0.09f, 0.9f)
            };

            // S06 蜂后：双巨翼 + 胸腔球 + 巨型螫针 + 双触须
            d["boss_queen"] = new KitPartSpec[]
            {
                P("dd_queen_wing_L", KitMountPoint.Back, KitShape.Wing, -0.12f, 0.05f, -0.11f, 12f, 154f, 14f, 0.75f, 0.46f, 0.05f, 1f, 10f, 3.2f, 3),
                P("dd_queen_wing_R", KitMountPoint.Back, KitShape.Wing, 0.12f, 0.05f, -0.11f, -12f, 26f, 14f, 0.75f, 0.46f, 0.05f, 1f, 10f, 3.2f, 3),
                P("dd_thorax_dome", KitMountPoint.Spine, KitShape.Sphere, 0f, 0.05f, -0.02f, 0f, 0f, 0f, 0.18f, 0.16f, 0.18f, 0.9f),
                P("dd_giant_stinger", KitMountPoint.Hips, KitShape.Horn, 0f, -0.04f, -0.18f, -95f, 0f, 0f, 0.055f, 0.22f, 0.055f),
                P("dd_antenna_L", KitMountPoint.Head, KitShape.Horn, -0.05f, 0.16f, 0.05f, 20f, 0f, 18f, 0.03f, 0.11f, 0.03f),
                P("dd_antenna_R", KitMountPoint.Head, KitShape.Horn, 0.05f, 0.16f, 0.05f, 20f, 0f, -18f, 0.03f, 0.11f, 0.03f)
            };

            // S07 青焰龙王：双焰翼 + 焰脊 + 双节焰尾 + 双焰角
            d["boss_drake_fire"] = new KitPartSpec[]
            {
                P("dd_fire_wing_L", KitMountPoint.Back, KitShape.Wing, -0.12f, 0.05f, -0.11f, 12f, 154f, 14f, 0.85f, 0.52f, 0.05f, 1.25f, 7f, 2.4f, 3),
                P("dd_fire_wing_R", KitMountPoint.Back, KitShape.Wing, 0.12f, 0.05f, -0.11f, -12f, 26f, 14f, 0.85f, 0.52f, 0.05f, 1.25f, 7f, 2.4f, 3),
                P("dd_fire_spines", KitMountPoint.Back, KitShape.Fin, 0f, 0.02f, -0.11f, 0f, 0f, 0f, 0.05f, 0.40f, 0.16f, 1.3f),
                P("dd_fire_tail_1", KitMountPoint.Hips, KitShape.TailSeg, 0f, -0.03f, -0.16f, -100f, 0f, 0f, 0.10f, 0.26f, 0.10f, 1.2f, 6f, 1.0f, 3),
                P("dd_fire_tail_2", KitMountPoint.Hips, KitShape.TailSeg, 0f, -0.07f, -0.38f, -108f, 0f, 0f, 0.08f, 0.22f, 0.08f, 1.2f, 8f, 1.0f, 3),
                P("dd_flame_horn_L", KitMountPoint.Head, KitShape.Horn, -0.08f, 0.12f, -0.01f, -10f, 35f, 0f, 0.055f, 0.17f, 0.055f, 1.35f),
                P("dd_flame_horn_R", KitMountPoint.Head, KitShape.Horn, 0.08f, 0.12f, -0.01f, -10f, -35f, 0f, 0.055f, 0.17f, 0.055f, 1.35f)
            };

            // S08 冰霜之王（原「冰霜巨人」，m16 随武魂改名）：双冰川冠 + 双肩冰川 + 冰拳 + 背岩板
            d["boss_jotun"] = new KitPartSpec[]
            {
                P("dd_glacier_crown_L", KitMountPoint.Head, KitShape.Crystal, -0.08f, 0.22f, 0f, 0f, 12f, 0f, 0.16f, 0.28f, 0.16f, 1.2f),
                P("dd_glacier_crown_R", KitMountPoint.Head, KitShape.Crystal, 0.08f, 0.22f, 0f, 0f, -12f, 0f, 0.16f, 0.28f, 0.16f, 1.2f),
                P("dd_shoulder_glacier_L", KitMountPoint.Back, KitShape.Crystal, -0.20f, 0.08f, -0.02f, 0f, 15f, 0f, 0.20f, 0.24f, 0.16f, 1.2f),
                P("dd_shoulder_glacier_R", KitMountPoint.Back, KitShape.Crystal, 0.20f, 0.08f, -0.02f, 0f, -15f, 0f, 0.20f, 0.24f, 0.16f, 1.2f),
                P("dd_frost_fist_L", KitMountPoint.LeftHand, KitShape.Sphere, 0f, 0f, 0.03f, 0f, 0f, 0f, 0.12f, 0.12f, 0.12f, 1.2f),
                P("dd_frost_fist_R", KitMountPoint.RightHand, KitShape.Sphere, 0f, 0f, 0.03f, 0f, 0f, 0f, 0.12f, 0.12f, 0.12f, 1.2f),
                P("dd_jotun_back_slab", KitMountPoint.Back, KitShape.Cube, 0f, 0.02f, -0.12f, 0f, 0f, 0f, 0.44f, 0.22f, 0.24f, 1.1f)
            };

            return d;
        }
    }
}
