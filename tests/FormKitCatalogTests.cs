using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 工单 02 整改切片 R2：FormKitCatalog 全量 36 kit 部件规格的强力离线几何门禁。
    // 只消费 Core（纯数据）+ System.Numerics 四元数（不依赖 UnityEngine / 游戏运行时），
    // 用 Unity 左手系 Z-X-Y 内旋序复刻 Quaternion.Euler(rx, ry, rz) = Qy(ry) * Qx(rx) * Qz(rz)，
    // 把「尾巴绝不再插两腿之间、双翼绝对向左右展开、背鳍绝不横穿肚脐」锁成不可回退的数学不变量。
    public sealed class FormKitCatalogTests
    {
        private const float Deg2Rad = (float)(Math.PI / 180.0);

        // 注意：System.Numerics 的 CreateFromYawPitchRoll 合成序是 Qz·Qx·Qy（D3D 序），
        // 与 Unity Euler 的 Qy·Qx·Qz 不同，不能直接套用；这里按轴角四元数同序相乘精确复刻。
        private static Vector3 UnityRotate(Vector3 v, float rxDeg, float ryDeg, float rzDeg)
        {
            Quaternion q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, ryDeg * Deg2Rad)
                * Quaternion.CreateFromAxisAngle(Vector3.UnitX, rxDeg * Deg2Rad)
                * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, rzDeg * Deg2Rad);
            return Vector3.Transform(v, q);
        }

        // 锁定左手系欧拉约定本身：任何一条断言若与此矛盾，说明复刻方向写反了。
        [Fact]
        public void UnityEulerConvention_SanityLocks()
        {
            Vector3 f = UnityRotate(Vector3.UnitY, 90f, 0f, 0f);
            Assert.True(Math.Abs(f.X) < 1e-4f && Math.Abs(f.Y) < 1e-4f && f.Z > 0.99f,
                "+RotX(90) 必须把 +Y 转向 +Z（前方）: " + f);

            Vector3 b = UnityRotate(Vector3.UnitY, -90f, 0f, 0f);
            Assert.True(Math.Abs(b.X) < 1e-4f && Math.Abs(b.Y) < 1e-4f && b.Z < -0.99f,
                "-RotX(90) 必须把 +Y 转向 -Z（后方）: " + b);

            Vector3 r = UnityRotate(Vector3.UnitZ, 0f, 90f, 0f);
            Assert.True(r.X > 0.99f && Math.Abs(r.Y) < 1e-4f && Math.Abs(r.Z) < 1e-4f,
                "Euler(0,+90,0) 必须把 +Z（前）转向 +X（右）: " + r);
        }

        // 旧枚举必须永久退场：KitShape 只能是这 10 个闭合集合。
        [Fact]
        public void KitShapeEnum_IsClosedSetOfTen_OldShapesRetired()
        {
            string[] expected = { "Capsule", "Sphere", "Cube", "Torus", "Antler", "Wing", "Fin", "Horn", "Crystal", "TailSeg" };
            string[] actual = Enum.GetNames(typeof(KitShape));
            Assert.Equal(expected.OrderBy(n => n, StringComparer.Ordinal),
                actual.OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void All36BeastAndBossWuhuns_HaveKnownKit_WithAtLeastTwoSpecs()
        {
            int beastBossCount = 0;
            foreach (var def in WuhunData.Embedded)
            {
                if (def.Category != "beast" && def.Category != "boss") continue;
                beastBossCount++;

                Assert.False(string.IsNullOrEmpty(def.FormKit), def.Id + " 的 form_kit 为空");
                Assert.True(FormKitCatalog.IsKnownKit(def.FormKit), def.Id + " 的 form_kit '" + def.FormKit + "' 不在白名单");

                KitPartSpec[] specs = FormKitCatalog.SpecsFor(def.FormKit);
                Assert.NotNull(specs);
                Assert.True(specs.Length >= 2, def.Id + "/" + def.FormKit + " 部件数 " + specs.Length + " < 2");
            }
            Assert.Equal(36, beastBossCount);
        }

        // 尺寸上限门禁：非 Wing 部件全部 ScaleX/Y/Z ∈ (0.01, 0.50]；Wing 部件
        // ScaleX <= 0.90、ScaleY <= 0.60、ScaleZ <= 0.08（全部 > 0.01）。
        [Fact]
        public void AllKitParts_RespectWorldMeterSizeGates()
        {
            Assert.Equal(36, FormKitCatalog.KnownKits.Count);

            foreach (var kit in FormKitCatalog.KnownKits)
            {
                KitPartSpec[] specs = FormKitCatalog.SpecsFor(kit);
                Assert.NotNull(specs);
                Assert.True(specs.Length >= 2, kit + " 部件数 " + specs.Length + " < 2");

                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var s in specs)
                {
                    Assert.False(string.IsNullOrEmpty(s.PartName), kit + " 存在空部件名");
                    Assert.True(names.Add(s.PartName), kit + " 内部件同名冲突: " + s.PartName);

                    if (s.Shape == KitShape.Wing)
                    {
                        Assert.True(s.ScaleX > 0.01f && s.ScaleX <= 0.90f, kit + "/" + s.PartName + " Wing ScaleX 越界: " + s.ScaleX);
                        Assert.True(s.ScaleY > 0.01f && s.ScaleY <= 0.60f, kit + "/" + s.PartName + " Wing ScaleY 越界: " + s.ScaleY);
                        Assert.True(s.ScaleZ > 0.01f && s.ScaleZ <= 0.08f, kit + "/" + s.PartName + " Wing ScaleZ 越界: " + s.ScaleZ);
                    }
                    else
                    {
                        Assert.True(s.ScaleX > 0.01f && s.ScaleX <= 0.50f, kit + "/" + s.PartName + " ScaleX 越界: " + s.ScaleX);
                        Assert.True(s.ScaleY > 0.01f && s.ScaleY <= 0.50f, kit + "/" + s.PartName + " ScaleY 越界: " + s.ScaleY);
                        Assert.True(s.ScaleZ > 0.01f && s.ScaleZ <= 0.50f, kit + "/" + s.PartName + " ScaleZ 越界: " + s.ScaleZ);
                    }

                    Assert.True(s.BrightnessMult > 0f && float.IsFinite(s.BrightnessMult),
                        kit + "/" + s.PartName + " BrightnessMult 必须 > 0 且有限");
                    Assert.True(float.IsFinite(s.OffsetX) && float.IsFinite(s.OffsetY) && float.IsFinite(s.OffsetZ),
                        kit + "/" + s.PartName + " 偏移必须有限");
                    Assert.True(float.IsFinite(s.RotX) && float.IsFinite(s.RotY) && float.IsFinite(s.RotZ),
                        kit + "/" + s.PartName + " 旋转必须有限");
                    Assert.True(s.SwayAmpDeg >= 0f && float.IsFinite(s.SwayAmpDeg),
                        kit + "/" + s.PartName + " SwayAmpDeg 必须 >= 0");
                    Assert.True(s.SwayFreq >= 0f && float.IsFinite(s.SwayFreq),
                        kit + "/" + s.PartName + " SwayFreq 必须 >= 0");
                    Assert.InRange(s.SwayAxis, 0, 3);
                }
            }
        }

        // 位置范围门禁：Head 不越过颅顶/下巴、Back 不穿进胸腔前壁、Hips 必在臀后绝不插前腹。
        [Fact]
        public void AllKitParts_RespectMountOffsetGates()
        {
            foreach (var kit in FormKitCatalog.KnownKits)
            {
                foreach (var s in FormKitCatalog.SpecsFor(kit))
                {
                    switch (s.Mount)
                    {
                        case KitMountPoint.Head:
                            Assert.True(Math.Abs(s.OffsetY) <= 0.25f && s.OffsetY >= -0.15f,
                                kit + "/" + s.PartName + " Head OffsetY 越界: " + s.OffsetY);
                            Assert.True(Math.Abs(s.OffsetX) <= 0.16f,
                                kit + "/" + s.PartName + " Head OffsetX 越界: " + s.OffsetX);
                            break;
                        case KitMountPoint.Back:
                            Assert.True(s.OffsetZ >= -0.30f && s.OffsetZ <= 0.08f,
                                kit + "/" + s.PartName + " Back OffsetZ 越界: " + s.OffsetZ);
                            Assert.True(Math.Abs(s.OffsetX) <= 0.26f,
                                kit + "/" + s.PartName + " Back OffsetX 越界: " + s.OffsetX);
                            break;
                        case KitMountPoint.Hips:
                            Assert.True(s.OffsetZ <= -0.08f,
                                kit + "/" + s.PartName + " Hips OffsetZ 必须 <= -0.08（臀后）: " + s.OffsetZ);
                            break;
                    }
                }
            }
        }

        // 四元数真实朝向门禁（核心防呆）：凡 TailSeg 或挂在 Hips 的尾部 Horn，
        // 其局部 +Y 经 Rot 旋转后世界 Z 分量必须 < -0.35（绝对向玩家正后方 -Z 延伸，
        // 绝不可能再朝 +Z 前方或正下直插地面/两腿之间）。
        [Fact]
        public void AllTailParts_PointBackwardNeverBetweenLegs()
        {
            int checkedCount = 0;
            foreach (var kit in FormKitCatalog.KnownKits)
            {
                foreach (var s in FormKitCatalog.SpecsFor(kit))
                {
                    bool isTail = s.Shape == KitShape.TailSeg
                        || (s.Mount == KitMountPoint.Hips && s.Shape == KitShape.Horn);
                    if (!isTail) continue;
                    checkedCount++;
                    Vector3 d = UnityRotate(Vector3.UnitY, s.RotX, s.RotY, s.RotZ);
                    Assert.True(d.Z < -0.35f,
                        kit + "/" + s.PartName + " 尾部 +Y 旋转后世界 Z=" + d.Z.ToString("0.000")
                        + " 必须 < -0.35（绝对朝 -Z 正后方）");
                }
            }
            Assert.True(checkedCount > 0, "全表应至少有一个尾部部件，否则门禁失守");
        }

        // 四元数真实朝向门禁（核心防呆）：凡 Wing，右翼（OffsetX > 0）局部 +X 旋转后
        // 世界 X 必须 > 0.4（向右展开）且 Z <= 0.1；左翼（OffsetX < 0）必须 X < -0.4 且 Z <= 0.1。
        [Fact]
        public void AllWingParts_SpreadSidewaysNeverForward()
        {
            int checkedCount = 0;
            foreach (var kit in FormKitCatalog.KnownKits)
            {
                foreach (var s in FormKitCatalog.SpecsFor(kit))
                {
                    if (s.Shape != KitShape.Wing) continue;
                    checkedCount++;
                    Vector3 d = UnityRotate(Vector3.UnitX, s.RotX, s.RotY, s.RotZ);
                    if (s.OffsetX > 0f)
                    {
                        Assert.True(d.X > 0.4f,
                            kit + "/" + s.PartName + " 右翼 +X 旋转后世界 X=" + d.X.ToString("0.000") + " 必须 > 0.4");
                        Assert.True(d.Z <= 0.1f,
                            kit + "/" + s.PartName + " 右翼 +X 旋转后世界 Z=" + d.Z.ToString("0.000") + " 必须 <= 0.1");
                    }
                    else if (s.OffsetX < 0f)
                    {
                        Assert.True(d.X < -0.4f,
                            kit + "/" + s.PartName + " 左翼 +X 旋转后世界 X=" + d.X.ToString("0.000") + " 必须 < -0.4");
                        Assert.True(d.Z <= 0.1f,
                            kit + "/" + s.PartName + " 左翼 +X 旋转后世界 Z=" + d.Z.ToString("0.000") + " 必须 <= 0.1");
                    }
                    else
                    {
                        Assert.Fail(kit + "/" + s.PartName + " Wing 不得挂在 OffsetX=0（左右必须分明）");
                    }
                }
            }
            Assert.True(checkedCount > 0, "全表应至少有一个 Wing 部件，否则门禁失守");
        }

        // 四元数真实朝向门禁（核心防呆）：凡 Fin，旋转后局部 -Z 仍向后（worldDir(-Z).z < -0.5）
        // 且 +Y 大致竖直（|worldDir(+Y).y| > 0.7），竖直立于后背，绝不横穿肚脐。
        [Fact]
        public void AllFinParts_StandVerticalBackwardNeverBelly()
        {
            int checkedCount = 0;
            foreach (var kit in FormKitCatalog.KnownKits)
            {
                foreach (var s in FormKitCatalog.SpecsFor(kit))
                {
                    if (s.Shape != KitShape.Fin) continue;
                    checkedCount++;
                    Vector3 back = UnityRotate(-Vector3.UnitZ, s.RotX, s.RotY, s.RotZ);
                    Vector3 up = UnityRotate(Vector3.UnitY, s.RotX, s.RotY, s.RotZ);
                    Assert.True(back.Z < -0.5f,
                        kit + "/" + s.PartName + " Fin -Z 旋转后世界 Z=" + back.Z.ToString("0.000") + " 必须 < -0.5（脊峰仍向后）");
                    Assert.True(Math.Abs(up.Y) > 0.7f,
                        kit + "/" + s.PartName + " Fin +Y 旋转后 |Y|=" + Math.Abs(up.Y).ToString("0.000") + " 必须 > 0.7（竖直立于后背）");
                }
            }
            Assert.True(checkedCount > 0, "全表应至少有一个 Fin 部件，否则门禁失守");
        }

        // _L/_R 对称组件对：OffsetX 互为相反数，Y/Z 偏移一致，且左右成对齐全。
        [Fact]
        public void AllLeftRightPairs_HaveMirroredOffsets()
        {
            foreach (var kit in FormKitCatalog.KnownKits)
            {
                var byBase = new Dictionary<string, KitPartSpec>(StringComparer.Ordinal);
                foreach (var s in FormKitCatalog.SpecsFor(kit))
                {
                    string n = s.PartName;
                    bool left = n.EndsWith("_L", StringComparison.Ordinal);
                    bool right = n.EndsWith("_R", StringComparison.Ordinal);
                    if (!left && !right) continue;
                    string baseName = n.Substring(0, n.Length - 2);
                    if (left)
                    {
                        byBase[baseName] = s;
                    }
                    else
                    {
                        if (!byBase.TryGetValue(baseName, out var l))
                        {
                            Assert.Fail(kit + " 存在 " + n + " 却缺同名 _L 部件");
                            continue;
                        }
                        Assert.True(Math.Abs(l.OffsetX + s.OffsetX) < 1e-5f,
                            kit + "/" + baseName + " _L/_R OffsetX 必须互为相反数: " + l.OffsetX + " vs " + s.OffsetX);
                        Assert.True(Math.Abs(l.OffsetY - s.OffsetY) < 1e-5f,
                            kit + "/" + baseName + " _L/_R OffsetY 必须一致: " + l.OffsetY + " vs " + s.OffsetY);
                        Assert.True(Math.Abs(l.OffsetZ - s.OffsetZ) < 1e-5f,
                            kit + "/" + baseName + " _L/_R OffsetZ 必须一致: " + l.OffsetZ + " vs " + s.OffsetZ);
                        Assert.True(l.Shape == s.Shape, kit + "/" + baseName + " _L/_R 图元必须一致");
                        byBase.Remove(baseName);
                    }
                }
                foreach (var kv in byBase)
                {
                    Assert.Fail(kit + " 存在 " + kv.Key + "_L 却缺同名 _R 部件");
                }
            }
        }

        // 36 套 kit 的（挂点 × 图元）多重集指纹必须两两不同，绝不“千兽一面”。
        [Fact]
        public void All36Kits_HaveDistinctMountShapeFingerprints()
        {
            var fingerprints = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kit in FormKitCatalog.KnownKits)
            {
                var pairs = new List<string>();
                foreach (var s in FormKitCatalog.SpecsFor(kit))
                {
                    pairs.Add(s.Mount.ToString() + ":" + s.Shape.ToString());
                }
                pairs.Sort(StringComparer.Ordinal);
                string fp = string.Join("|", pairs.ToArray());
                Assert.True(fingerprints.Add(fp), kit + " 与其它 kit 指纹重复: " + fp);
            }
            Assert.Equal(36, fingerprints.Count);
        }

        // 语义抽查（R2 新图元）：鹿必有 Antler（三叉鹿角）、幼龙必有 Wing（膜翼）+ Hips 尾节、
        // 蛇必有 Fin（背鳍）、岩石必有 Left/RightHand 拳部挂点。
        [Fact]
        public void RepresentativeKits_HaveExpectedSemanticShapes()
        {
            Assert.Contains(FormKitCatalog.SpecsFor("cervid"), s => s.Shape == KitShape.Antler);
            Assert.Contains(FormKitCatalog.SpecsFor("drake_whelp"), s => s.Shape == KitShape.Wing);
            Assert.Contains(FormKitCatalog.SpecsFor("drake_whelp"), s => s.Mount == KitMountPoint.Hips && s.Shape == KitShape.TailSeg);
            Assert.Contains(FormKitCatalog.SpecsFor("serpent"), s => s.Shape == KitShape.Fin);
            Assert.Contains(FormKitCatalog.SpecsFor("rock"), s => s.Mount == KitMountPoint.LeftHand);
            Assert.Contains(FormKitCatalog.SpecsFor("rock"), s => s.Mount == KitMountPoint.RightHand);
        }

        [Fact]
        public void SpecsFor_UnknownOrEmptyKit_ReturnsEmpty()
        {
            Assert.Empty(FormKitCatalog.SpecsFor(null));
            Assert.Empty(FormKitCatalog.SpecsFor(""));
            Assert.Empty(FormKitCatalog.SpecsFor("  "));
            Assert.Empty(FormKitCatalog.SpecsFor("canin"));          // 打错名
            Assert.Empty(FormKitCatalog.SpecsFor("CANINE"));         // 大小写变体
            Assert.Empty(FormKitCatalog.SpecsFor("nonexistent_kit"));
        }

        // ---------- DisplayName：kit → 中文显示名（36 套全覆盖，供 UI 避免枚举名裸露） ----------

        [Fact]
        public void DisplayName_All36KnownKits_HaveNonEmptyChineseName()
        {
            Assert.Equal(36, FormKitCatalog.KnownKits.Count);
            foreach (var kit in FormKitCatalog.KnownKits)
            {
                string name = FormKitCatalog.DisplayName(kit);
                Assert.False(string.IsNullOrEmpty(name), kit + " 缺少中文显示名");
            }
        }

        [Fact]
        public void DisplayName_SpecificKits_MatchWuhunName()
        {
            Assert.Equal("霜龙", FormKitCatalog.DisplayName("drake_whelp"));
            Assert.Equal("疾风狼", FormKitCatalog.DisplayName("canine"));
            Assert.Equal("芬里", FormKitCatalog.DisplayName("canine_mane"));
            Assert.Equal("灰烬之鹫", FormKitCatalog.DisplayName("avian"));
            Assert.Equal("冰霜之王", FormKitCatalog.DisplayName("boss_jotun"));
            Assert.Equal("青焰龙王", FormKitCatalog.DisplayName("boss_drake_fire"));
        }

        [Fact]
        public void DisplayName_UnknownOrEmpty_ReturnsEmpty()
        {
            Assert.Equal("", FormKitCatalog.DisplayName(null));
            Assert.Equal("", FormKitCatalog.DisplayName(""));
            Assert.Equal("", FormKitCatalog.DisplayName("  "));
            Assert.Equal("", FormKitCatalog.DisplayName("canin"));
            Assert.Equal("", FormKitCatalog.DisplayName("DRAKE_WHELP")); // 大小写变体不回退
        }
    }
}
