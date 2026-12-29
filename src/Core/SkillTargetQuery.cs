using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-06 瞄准三层扩展：形状（环形内径 / 中心点）· 过滤层 · 目标排序 · 选目标时机 · 超距 · 环境(G46)
    //
    // 键 → 取值（受 SkillParamSyntax 限制：值只能是小写标识符或有限数字）：
    //   inner_radius     ≥0 数字        环带内径（0/缺省 = 实心，旧行为）
    //   center           self/point/target  圆域中心点（缺省按形态旧口径）
    //   sort_by          nearest/lowest_hp/highest_threat/elite（缺省 nearest = 旧距离序）
    //   hover_unit       0/1            准星单位目标（0/缺省 = 关，走原形态）
    //   map_point        0/1            地图远程选点（0/缺省 = 关，走相机落点）
    //   targeting_phase  cast/channel_start/release（缺省 = 引擎现行为，不改任何既有路径）
    //   over_range       clamp/reject   超距行为（缺省 = 现行为：点选静默钳进）
    //   creature_filter  auto/enemy/friendly/tamed/all（auto = 旧敌/友两分口径）
    //                    + M8-R4-a 追加 monsters 组与 13 个原版派系词（undead/forest_monsters/...，
    //                      真符号取证与单源词表见 Core/SkillCreatureFactionRules.cs）
    //   line_of_sight    0/1            视线遮挡过滤（0/缺省 = 不过滤）
    //   max_height_diff  ≥0 数字        高度差上限（0/缺省 = 不限）
    //   include_players  1/0            含玩家（缺省 = PvP 联动旧行为）
    //   mask             tree/log/rock/rock_big/destructible/all/none 或位掩码数字（break_terrain）
    // ============================================================================================

    /// <summary>目标优先排序策略（G38）。<see cref="Nearest"/> = 旧距离序（缺省，行为零变化）。</summary>
    public enum SkillTargetSort
    {
        Nearest = 0,
        /// <summary>残血优先（血量百分比升序）。</summary>
        LowestHp = 1,
        /// <summary>最高威胁优先（<see cref="TargetCandidate.Threat"/> 降序）。</summary>
        HighestThreat = 2,
        /// <summary>精英优先（原版星级降序，同级按距离升序）。</summary>
        Elite = 3
    }

    /// <summary>
    /// 圆域中心点三态（`center`）。
    /// <see cref="Legacy"/> = 按形态旧口径（点选类用落点、其余用自身锚点），缺省即此值。
    /// </summary>
    public enum SkillTargetCenterMode
    {
        Legacy = 0,
        Self = 1,
        Point = 2,
        Target = 3
    }

    /// <summary>
    /// 生物类别过滤（`creature_filter`，含 G6 驯服第三类）。<see cref="Auto"/> = 旧敌/友两分口径。
    ///
    /// 两个族别（M8-R4-a/C26 扩了第二族）：
    /// <list type="bullet">
    /// <item>**class 人我关系**五词 <see cref="Auto"/>/<see cref="Enemy"/>/<see cref="Friendly"/>/<see cref="Tamed"/>/<see cref="All"/>：
    ///   看「对施法者是不是敌人」，缺省 <see cref="Auto"/> 逐字节旧行为；</item>
    /// <item>**原版派系**词（<see cref="Undead"/> … <see cref="DeepNorth"/>）：看生物**是什么**（`Character.GetFaction()`），
    ///   与人我关系正交 —— 选了派系就只按派系判（友方同派系也会被选中，这是显式选择不是漏洞）；
    ///   另有 <see cref="Monsters"/> 组 = 原版 `Character.IsMonsterFaction` 口径（8 派系 ∪ 且排除驯服）。</item>
    /// </list>
    /// 词表/映射的单源在 <see cref="SkillCreatureFactionRules"/>（本枚举只是档位载体，禁在别处再写名单）。
    /// </summary>
    public enum SkillTargetFilter
    {
        Auto = 0,
        Enemy = 1,
        Friendly = 2,
        /// <summary>驯服生物单独一类（现旧口径下它既非友非敌被整条过滤）。</summary>
        Tamed = 3,
        All = 4,

        // ---- M8-R4-a/C26：原版派系（`Character.Faction` 真符号，逐成员对应，取证见 SkillCreatureFactionRules.cs）----
        // 玩家派系**故意不设档位、不给词**：玩家归 `include_players`（PvP 联动）管，
        // 两套门并存会互相打脸（候选自己的 `DdCreatureFaction.Players` 仍照实携带，只是没有词能选到它）。
        /// <summary>动物/植被派系（野猪、鹿、海鸥…原版名 AnimalsVeg）。</summary>
        AnimalsVeg = 5,
        /// <summary>森林怪（灰矮人一族）。</summary>
        ForestMonsters = 6,
        /// <summary>亡灵（骷髅/尸鬼）。</summary>
        Undead = 7,
        /// <summary>恶魔（焰灵 Surtling 一族）。</summary>
        Demon = 8,
        /// <summary>山地怪（狼、石魔）。</summary>
        MountainMonsters = 9,
        /// <summary>海怪（海蛇一族）。</summary>
        SeaMonsters = 10,
        /// <summary>平原怪（杀人蜂、哥布林）。</summary>
        PlainsMonsters = 11,
        /// <summary>Boss 派系。</summary>
        Boss = 12,
        /// <summary>雾之怪（Seekers 一族）。</summary>
        MistlandsMonsters = 13,
        /// <summary>矮人 Dverger。</summary>
        Dverger = 14,
        /// <summary>玩家召唤物派系。</summary>
        PlayerSpawned = 15,
        /// <summary>训练假人派系。</summary>
        TrainingDummy = 16,
        /// <summary>极北派系。</summary>
        DeepNorth = 17,
        /// <summary>怪物组 = 原版 `Character.IsMonsterFaction` 口径（8 派系，且驯服生物不算）。</summary>
        Monsters = 18
    }

    /// <summary>
    /// G6 候选放行规则（**单源**）：敌 / 友 / 驯服第三类都要进候选快照，
    /// “这一发技能选不选它”交给 <see cref="SkillTargetFilter"/>（auto = 旧敌/友两分）。
    /// 宿主 `SkillTargetProvider.Capture` 必须调本函数；**禁再手写 `!enemy && !friendly` 把驯服丢了**
    /// （refine#2 就是这条断链：纯层测试全绿、真机永远选不到驯服生物）。
    /// </summary>
    public static class TargetAdmission
    {
        public static bool Admit(bool isEnemy, bool isFriendlyNonPvp, bool isTamed)
        {
            return isEnemy || isFriendlyNonPvp || isTamed;
        }
    }

    /// <summary>超距行为（G14③）。<see cref="Clamp"/> = 旧行为（点选静默钳进射程）。</summary>
    public enum SkillOverRangeMode
    {
        Clamp = 0,
        Reject = 1
    }

    /// <summary>
    /// 选目标时机（G5/D10）。<see cref="Unspecified"/> = 引擎现行为，**不得因本字段改变任何既有路径**。
    /// D10 拍板（2026-11-27）：新建技能的缺省种子写 release（释放时重查）。
    /// </summary>
    public enum SkillTargetingPhase
    {
        Unspecified = 0,
        Cast = 1,
        ChannelStart = 2,
        Release = 3
    }

    /// <summary>含玩家开关（`include_players`）。<see cref="Auto"/> = PvP 联动旧行为。</summary>
    public enum SkillPlayerFilter
    {
        Auto = 0,
        Off = 1,
        On = 2
    }

    /// <summary>类别掩码（G9，`break_terrain` 类目）。缺省 <see cref="All"/> = 旧行为（球内全吃）。</summary>
    [Flags]
    public enum SkillTerrainMask
    {
        None = 0,
        Tree = 1,
        Log = 2,
        RockBig = 4,
        Rock = 8,
        Destructible = 16,
        All = Tree | Log | RockBig | Rock | Destructible
    }

    /// <summary>选目标时机的查询点（调用方在哪个时刻问“要不要重选”）。</summary>
    public enum SkillTargetMoment
    {
        CastStart = 0,
        ChannelTick = 1,
        Release = 2
    }

    /// <summary>时机判定结论。<see cref="Defer"/> = 未声明时机 → 交给调用方既有路径（零行为变化）。</summary>
    public enum SkillTargetRefreshVerdict
    {
        Defer = 0,
        Refresh = 1,
        KeepSnapshot = 2
    }

    /// <summary>
    /// 06 新增参数键的词表（线序列名 / 解析 / 回写三件套，计划编译与编辑器下拉共用同一真源）。
    /// </summary>
    public static class SkillTargetVocabulary
    {
        public static readonly IReadOnlyList<string> SortByNames = new[] { "nearest", "lowest_hp", "highest_threat", "elite" };
        /// <summary>中心点词表（`auto` = 按形态旧口径，落种用它；其余为显式三态）。</summary>
        public static readonly IReadOnlyList<string> CenterNames = new[] { "auto", "self", "point", "target" };
        public static readonly IReadOnlyList<string> OverRangeNames = new[] { "clamp", "reject" };
        public static readonly IReadOnlyList<string> TargetingPhaseNames = new[] { "cast", "channel_start", "release" };
        /// <summary>
        /// `creature_filter` 下拉词表（**投影自 <see cref="SkillCreatureFactionRules.PrimaryNames"/>**，别名不进 UI；
        /// 禁在此再手写一份名单）。
        /// </summary>
        public static readonly IReadOnlyList<string> CreatureFilterNames = SkillCreatureFactionRules.PrimaryNames();
        /// <summary>含玩家词表（`auto` = PvP 联动旧行为，落种用它；1/0 为显式强制）。</summary>
        public static readonly IReadOnlyList<string> IncludePlayersNames = new[] { "auto", "1", "0" };

        /// <summary>把词表拼成 `a, b, c`，供报错文案与 tooltip 用。</summary>
        public static string WireList(IReadOnlyList<string> names)
        {
            return SkillVocabularyFormat.Join(names);
        }

        // ---------- 报错文案用：词表 + 解析器实际也认的别名（下拉只显主名，但报错不该让用户猜） ----------

        /// <summary>`center` 报错文案：主名 + 别名（`aim` 等价 `point`，`auto` 等价缺省旧口径）。</summary>
        public static string CenterChoices()
        {
            return WireList(CenterNames) + "（别名 aim = point，auto = 按形态旧口径）";
        }

        /// <summary>`include_players` 报错文案：主名 + 别名（always/on→1，never/off→0，pvp→auto）。</summary>
        public static string IncludePlayersChoices()
        {
            return WireList(IncludePlayersNames) + "（别名 always/on = 1，never/off = 0，pvp = auto）";
        }

        /// <summary>`targeting_phase` 报错文案：主名 + 别名（on_cast→cast，on_release→release）。</summary>
        public static string TargetingPhaseChoices()
        {
            return WireList(TargetingPhaseNames) + "（别名 on_cast = cast，on_release = release）";
        }

        public static bool TryParseSortBy(string raw, out SkillTargetSort sort)
        {
            sort = SkillTargetSort.Nearest;
            if (string.IsNullOrEmpty(raw)) return false;
            switch (raw.Trim())
            {
                case "nearest": sort = SkillTargetSort.Nearest; return true;
                case "lowest_hp": sort = SkillTargetSort.LowestHp; return true;
                case "highest_threat": sort = SkillTargetSort.HighestThreat; return true;
                case "elite": sort = SkillTargetSort.Elite; return true;
                default: return false;
            }
        }

        public static string ToWire(SkillTargetSort sort)
        {
            switch (sort)
            {
                case SkillTargetSort.Nearest: return "nearest";
                case SkillTargetSort.LowestHp: return "lowest_hp";
                case SkillTargetSort.HighestThreat: return "highest_threat";
                case SkillTargetSort.Elite: return "elite";
                default: throw new ArgumentOutOfRangeException("sort");
            }
        }

        public static bool TryParseCenter(string raw, out SkillTargetCenterMode mode)
        {
            mode = SkillTargetCenterMode.Legacy;
            if (string.IsNullOrEmpty(raw)) return false;
            switch (raw.Trim())
            {
                case "auto": mode = SkillTargetCenterMode.Legacy; return true;
                case "self": mode = SkillTargetCenterMode.Self; return true;
                case "point":
                case "aim": mode = SkillTargetCenterMode.Point; return true;
                case "target": mode = SkillTargetCenterMode.Target; return true;
                default: return false;
            }
        }

        public static bool TryParseOverRange(string raw, out SkillOverRangeMode mode)
        {
            mode = SkillOverRangeMode.Clamp;
            if (string.IsNullOrEmpty(raw)) return false;
            switch (raw.Trim())
            {
                case "clamp": mode = SkillOverRangeMode.Clamp; return true;
                case "reject": mode = SkillOverRangeMode.Reject; return true;
                default: return false;
            }
        }

        public static bool TryParseTargetingPhase(string raw, out SkillTargetingPhase phase)
        {
            phase = SkillTargetingPhase.Unspecified;
            if (string.IsNullOrEmpty(raw)) return false;
            switch (raw.Trim())
            {
                case "cast":
                case "on_cast": phase = SkillTargetingPhase.Cast; return true;
                case "channel_start": phase = SkillTargetingPhase.ChannelStart; return true;
                case "release":
                case "on_release": phase = SkillTargetingPhase.Release; return true;
                default: return false;
            }
        }

        /// <summary>
        /// 解析 `creature_filter`：委派给词表单源 <see cref="SkillCreatureFactionRules.TryParse"/>。
        /// class 五词（auto/enemy/friendly/tamed/all）行为不变，新增 `monsters` 组与 13 个原版派系词。
        /// </summary>
        public static bool TryParseCreatureFilter(string raw, out SkillTargetFilter filter)
        {
            return SkillCreatureFactionRules.TryParse(raw, out filter);
        }

        /// <summary>`include_players`：缺省缺省态走 Auto（PvP 联动）；显式 0/1 才改行为。</summary>
        public static bool TryParseIncludePlayers(string raw, out SkillPlayerFilter filter)
        {
            filter = SkillPlayerFilter.Auto;
            if (string.IsNullOrEmpty(raw)) return false;
            string v = raw.Trim();
            if (v == "0" || v == "off" || v == "never") { filter = SkillPlayerFilter.Off; return true; }
            if (v == "1" || v == "on" || v == "always") { filter = SkillPlayerFilter.On; return true; }
            if (v == "auto" || v == "pvp") { filter = SkillPlayerFilter.Auto; return true; }
            return false;
        }
    }

    /// <summary>
    /// 一次选敌的额外输入（中心点目标 / 视线探针 / 地图选点）。
    /// 缺省实例（<see cref="Default"/>）= 旧行为：无中心目标、全可见。
    /// 视线探针用委托注入：宿主真机走 Physics.Linecast，xUnit 用假探针离线锁纯函数。
    /// </summary>
    public sealed class TargetQueryInput
    {
        public static readonly TargetQueryInput Default = new TargetQueryInput();

        /// <summary>`center=target` 时的中心点是否可用。</summary>
        public readonly bool HasCenterPoint;
        public readonly DdVec3 CenterPoint;
        /// <summary>视线探针（施法者→目标）；null = 全可见（缺省）。</summary>
        public readonly Func<DdVec3, DdVec3, bool> LineOfSightProbe;
        /// <summary>G1：调用方是否提供了地图选点（`map_point=1` 且确有选点时才是 true）。</summary>
        public readonly bool HasMapPoint;
        /// <summary>G1：地图选定的世界坐标（<see cref="HasMapPoint"/> 为 false 时不参与运算）。</summary>
        public readonly DdVec3 MapPoint;

        public TargetQueryInput(
            bool hasCenterPoint = false,
            DdVec3 centerPoint = default(DdVec3),
            Func<DdVec3, DdVec3, bool> lineOfSightProbe = null,
            bool hasMapPoint = false,
            DdVec3 mapPoint = default(DdVec3))
        {
            HasCenterPoint = hasCenterPoint;
            CenterPoint = centerPoint;
            LineOfSightProbe = lineOfSightProbe;
            HasMapPoint = hasMapPoint;
            MapPoint = mapPoint;
        }
    }

    /// <summary>
    /// G5/D10 选目标时机纯判定。调用方（施放快照 / 引导每 tick / 释放）拿着自己手上的快照问一句：
    /// 这次该重查、该沿用快照，还是“未声明时机、按你现有路径办”。
    /// D10 拍板（2026-11-27）：新建技能缺省种子 = release（释放时重查）；
    /// 但**未写该键的基线技能**必须得到 <see cref="SkillTargetRefreshVerdict.Defer"/>，旧行为零变化。
    /// </summary>
    public static class SkillTargetingPhaseRules
    {
        public static SkillTargetRefreshVerdict Decide(
            SkillTargetingPhase phase,
            SkillTargetMoment moment,
            bool isFirstChannelTick = false)
        {
            if (phase == SkillTargetingPhase.Unspecified) return SkillTargetRefreshVerdict.Defer;
            if (moment == SkillTargetMoment.CastStart) return SkillTargetRefreshVerdict.Refresh;
            if (moment == SkillTargetMoment.ChannelTick)
            {
                return phase == SkillTargetingPhase.ChannelStart && isFirstChannelTick
                    ? SkillTargetRefreshVerdict.Refresh
                    : SkillTargetRefreshVerdict.KeepSnapshot;
            }
            return phase == SkillTargetingPhase.Release
                ? SkillTargetRefreshVerdict.Refresh
                : SkillTargetRefreshVerdict.KeepSnapshot;
        }
    }

    /// <summary>
    /// G9 类别掩码（`break_terrain`）。缺省 <see cref="SkillTerrainMask.All"/> = 旧行为（球内全吃）。
    /// 取值：命名类目（tree/log/rock/rock_big/destructible/all/none）或位掩码数字（0..31）。
    /// </summary>
    public static class SkillTerrainMaskRules
    {
        public static readonly IReadOnlyList<string> Names =
            new[] { "all", "none", "tree", "log", "rock", "rock_big", "destructible" };

        public static bool TryParse(string raw, out SkillTerrainMask mask)
        {
            mask = SkillTerrainMask.All;
            if (string.IsNullOrEmpty(raw)) return false;
            string v = raw.Trim();
            switch (v)
            {
                case "all": mask = SkillTerrainMask.All; return true;
                case "none": mask = SkillTerrainMask.None; return true;
                case "tree": mask = SkillTerrainMask.Tree; return true;
                case "log": mask = SkillTerrainMask.Log; return true;
                case "rock": mask = SkillTerrainMask.Rock; return true;
                case "rock_big": mask = SkillTerrainMask.RockBig; return true;
                case "destructible": mask = SkillTerrainMask.Destructible; return true;
            }
            float num;
            if (!SkillParamSyntax.TryParseNumber(v, out num)) return false;
            int bits = (int)Math.Round(num, MidpointRounding.AwayFromZero);
            if (bits < 0 || bits > (int)SkillTerrainMask.All) return false;
            mask = (SkillTerrainMask)bits;
            return true;
        }

        /// <summary>掩码是否放行某一类目（<see cref="SkillTerrainMask.None"/> 永不放行）。</summary>
        public static bool Allows(SkillTerrainMask mask, SkillTerrainMask category)
        {
            if (category == SkillTerrainMask.None) return false;
            return (mask & category) == category;
        }
    }

    // ============================================================================================
    // 选敌几何（纯核心层，零 Unity 引用）
    // 口径统一：
    //   * 半径 / 射程 / 距离一律取**水平距离**（XZ 平面）——Valheim 战斗都在地面上发生，
    //     用三维距离会让站在斜坡上的敌人凭空掉出范围；
    //   * 方向判定用水平前向，Y 轴只影响 `world_terrain` 交给宿主的 3D 球形查询；
    //   * `enemy_cone` 的 `angle` 是**总张角**，半角 = angle / 2（旧散装直线伤害用的是半宽，已随工单 12 退场，别混用）。
    // ============================================================================================

    /// <summary>极小的三维向量值类型：只提供选敌几何需要的水平/三维距离、点积与归一化。</summary>
    public readonly struct DdVec3
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public DdVec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static readonly DdVec3 Zero = new DdVec3(0f, 0f, 0f);

        public static DdVec3 operator +(DdVec3 a, DdVec3 b)
        {
            return new DdVec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        }

        public static DdVec3 operator -(DdVec3 a, DdVec3 b)
        {
            return new DdVec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        }

        public static DdVec3 operator *(DdVec3 a, float scalar)
        {
            return new DdVec3(a.X * scalar, a.Y * scalar, a.Z * scalar);
        }

        public bool IsZero
        {
            get { return X == 0f && Y == 0f && Z == 0f; }
        }

        /// <summary>水平（XZ）长度：所有半径/距离判定都用它。</summary>
        public float LengthHorizontal
        {
            get { return MathF.Sqrt(X * X + Z * Z); }
        }

        /// <summary>三维长度：只给球形地形查询与调试输出使用。</summary>
        public float Length3D
        {
            get { return MathF.Sqrt(X * X + Y * Y + Z * Z); }
        }

        public static float HorizontalDistance(DdVec3 a, DdVec3 b)
        {
            float dx = a.X - b.X;
            float dz = a.Z - b.Z;
            return MathF.Sqrt(dx * dx + dz * dz);
        }

        public static float Distance3D(DdVec3 a, DdVec3 b)
        {
            float dx = a.X - b.X;
            float dy = a.Y - b.Y;
            float dz = a.Z - b.Z;
            return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        public static float Dot(DdVec3 a, DdVec3 b)
        {
            return a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        }

        /// <summary>水平归一化；零向量返回 <see cref="Zero"/>（绝不产出 NaN）。</summary>
        public DdVec3 NormalizedHorizontal()
        {
            float len = LengthHorizontal;
            if (len <= 1e-6f) return Zero;
            return new DdVec3(X / len, 0f, Z / len);
        }

        /// <summary>三维归一化；零向量返回 <see cref="Zero"/>（绝不产出 NaN）。</summary>
        public DdVec3 Normalized3D()
        {
            float len = Length3D;
            if (len <= 1e-6f) return Zero;
            return new DdVec3(X / len, Y / len, Z / len);
        }

        public override string ToString()
        {
            return "(" + X.ToString("0.###") + ", " + Y.ToString("0.###") + ", " + Z.ToString("0.###") + ")";
        }
    }

    /// <summary>
    /// 一个候选目标的快照：只有选敌真正需要的四个字段。
    /// 宿主层负责把 `Character` 快照翻译成它，因此几何逻辑不需要认识 Unity 类型。
    /// </summary>
    public readonly struct TargetCandidate
    {
        public readonly int Id;
        public readonly DdVec3 Position;
        public readonly bool IsEnemy;
        /// <summary>友军且非 PvP 敌对（`Core/CoopRules.AreFriendly` 的口径）。</summary>
        public readonly bool IsFriendlyNonPvp;
        /// <summary>玩家（`include_players` 过滤用）。</summary>
        public readonly bool IsPlayer;
        /// <summary>驯服生物（G6 第三类；`creature_filter=tamed` 只选它）。</summary>
        public readonly bool IsTamed;
        /// <summary>血量百分比（0..1）；未知按 1（满血），避免被 `lowest_hp` 误判为残血优先。</summary>
        public readonly float HealthFraction;
        /// <summary>原版星级 `Character.m_level`（0 = 普通，1/2/3 = 一/二/三星）。</summary>
        public readonly int Level;
        /// <summary>
        /// 原版派系（C26）：由宿主 `SkillTargetProvider.MapFaction(Character.GetFaction())` 填。
        /// 缺省 <see cref="DdCreatureFaction.None"/> = 未知（不参与派系词匹配，旧构造路径零变化）。
        /// </summary>
        public readonly DdCreatureFaction Faction;

        public TargetCandidate(int id, DdVec3 position, bool isEnemy, bool isFriendlyNonPvp)
            : this(id, position, isEnemy, isFriendlyNonPvp, false, false, 1f, 0, DdCreatureFaction.None)
        {
        }

        public TargetCandidate(
            int id,
            DdVec3 position,
            bool isEnemy,
            bool isFriendlyNonPvp,
            bool isPlayer,
            bool isTamed,
            float healthFraction,
            int level)
            : this(id, position, isEnemy, isFriendlyNonPvp, isPlayer, isTamed, healthFraction, level, DdCreatureFaction.None)
        {
        }

        public TargetCandidate(
            int id,
            DdVec3 position,
            bool isEnemy,
            bool isFriendlyNonPvp,
            bool isPlayer,
            bool isTamed,
            float healthFraction,
            int level,
            DdCreatureFaction faction)
        {
            Id = id;
            Position = position;
            IsEnemy = isEnemy;
            IsFriendlyNonPvp = isFriendlyNonPvp;
            IsPlayer = isPlayer;
            IsTamed = isTamed;
            HealthFraction = healthFraction;
            Level = level;
            Faction = faction;
        }

        /// <summary>
        /// 威胁度（单源口径）：星级 × 100 + 血量百分比 × 100。
        /// “最高威胁”= 星级高、血厚的优先（残血的不算威胁），供 `sort_by=highest_threat`。
        /// </summary>
        public float Threat
        {
            get { return Level * 100f + HealthFraction * 100f; }
        }
    }

    /// <summary>
    /// 选敌结果。角色目标走 <see cref="Ids"/>；
    /// `world_terrain` 不选角色，改为交出 <see cref="SphereCenter"/> + <see cref="SphereRadius"/> 给宿主的 `Physics.OverlapSphere`。
    /// </summary>
    public sealed class TargetQueryResult
    {
        public static readonly IReadOnlyList<int> NoIds = Array.Empty<int>();

        public readonly IReadOnlyList<int> Ids;
        public readonly bool IsSphereQuery;
        public readonly DdVec3 SphereCenter;
        public readonly float SphereRadius;

        public TargetQueryResult(IReadOnlyList<int> ids, bool isSphereQuery, DdVec3 sphereCenter, float sphereRadius)
        {
            Ids = ids ?? NoIds;
            IsSphereQuery = isSphereQuery;
            SphereCenter = sphereCenter;
            SphereRadius = sphereRadius;
        }

        public static TargetQueryResult Empty
        {
            get { return new TargetQueryResult(NoIds, false, DdVec3.Zero, 0f); }
        }
    }

    /// <summary>
    /// G1 地图远程选点规则（**宿主与 Core 的单一真源**）：
    /// * 只有技能**显式声明** `map_point=1`，且调用方确实拿到了一个地图点时，才用地图点；
    /// * 声明了但没拿到 → 回退相机落点（缺省回退，不空放、不报错）；
    /// * 没声明 → 一律相机落点，即便调用方手里有地图点也不认（防旁路字段漂移）。
    /// 宿主 <c>SkillTargetProvider.SelectTargets</c> 用 <see cref="ShouldUseMapPoint"/> 决定要不要把
    /// 地图点递进 Core；Core 用 <see cref="ResolvePoint"/> 决定最终圆心。两处同一份判定，不各写一套。
    /// </summary>
    public static class SkillMapPointRules
    {
        /// <summary>这一发技能是否应该吃地图点（= 技能声明了 + 调用方有值）。</summary>
        public static bool ShouldUseMapPoint(bool planDeclaresMapPoint, bool hasValue)
        {
            return planDeclaresMapPoint && hasValue;
        }

        /// <summary>
        /// m8-s07-meteor 片 3：按下技能键时是否应该**进入选点武装态**而不是施放。
        /// 判据 = 技能声明了 `map_point=1`（地图选点技）且当前没有落点。
        /// 为什么放在「充能/CD 门之后」而不是施放入口最前面：CD 中按技能键应提示「冷却中」，
        /// 不该顺手把玩家带进选点态（那会让人以为选完点就能放）。
        /// </summary>
        public static bool NeedsArming(bool planDeclaresMapPoint, bool hasMapPoint)
        {
            return planDeclaresMapPoint && !hasMapPoint;
        }

        /// <summary>最终使用的落点：命中规则就用地图点，否则相机落点（未声明时**忽略**传进来的地图点）。</summary>
        public static DdVec3 ResolvePoint(bool planDeclaresMapPoint, bool hasValue, DdVec3 mapPoint, DdVec3 cameraPoint)
        {
            return ShouldUseMapPoint(planDeclaresMapPoint, hasValue) ? mapPoint : cameraPoint;
        }
    }

    /// <summary>八种选敌原语的纯几何实现。</summary>
    public static class SkillTargetQuery
    {
        /// <summary>`enemy_line` 的缺省宽度（米）：2.6m 全宽（旧散装直线伤害的历史口径，工单 12 已退场）。</summary>
        public const float DefaultLineWidth = 2.6f;

        /// <summary>
        /// `enemy_line` 端点靶心半径余量（米）：靶心略微越出走廊终点时按角色体型半径放宽，
        /// 避免端点零容差漏打（撞到即命中）。与 dash 走廊长 movedDistance+1.0 配合，正式施放与试放同受益。
        /// </summary>
        public const float LineEndpointRadiusMargin = 0.5f;

        private const float Epsilon = 1e-4f;

        /// <summary>
        /// 按计划选出目标 id。
        /// </summary>
        /// <param name="plan">选敌计划（null 视为「不选任何人」）。</param>
        /// <param name="origin">施法者位置。</param>
        /// <param name="forward">施法者水平前向（未归一化也可以）。</param>
        /// <param name="point">鼠标指向点（`enemy_circle_point` 的圆心，其余形态忽略）。</param>
        /// <param name="candidates">候选目标快照（null 视为空场景）。</param>
        public static TargetQueryResult Select(
            TargetingPlan plan,
            DdVec3 origin,
            DdVec3 forward,
            DdVec3 point,
            IReadOnlyList<TargetCandidate> candidates)
        {
            return Select(plan, origin, forward, point, candidates, TargetQueryInput.Default);
        }

        /// <summary>
        /// 按计划选出目标 id（带 06 扩展输入：准星单位 / 中心点目标 / 视线探针）。
        /// 缺省输入（<see cref="TargetQueryInput.Default"/>）逐字节等价于旧行为，由 xUnit 锁定。
        /// </summary>
        public static TargetQueryResult Select(
            TargetingPlan plan,
            DdVec3 origin,
            DdVec3 forward,
            DdVec3 point,
            IReadOnlyList<TargetCandidate> candidates,
            TargetQueryInput input)
        {
            if (plan == null) return TargetQueryResult.Empty;
            if (input == null) input = TargetQueryInput.Default;

            DdVec3 dir = forward.NormalizedHorizontal();
            DdVec3 anchor = origin;
            // G1 真读 `map_point`：声明了才吃地图选点，否则一律相机落点（细见 ResolvePointSource）
            DdVec3 resolvedPoint = ResolvePointSource(plan, input, point);

            switch (plan.Kind)
            {
                case SkillTargeting.Self:
                    // 自身增益/护体/自解：不选任何目标
                    return TargetQueryResult.Empty;

                case SkillTargeting.AlliesRadius:
                    return SelectByDistance(ResolveCenter(plan, anchor, resolvedPoint, input), origin, plan, candidates, true, input);

                case SkillTargeting.EnemyFrontSingle:
                {
                    // `angle` 未声明时只要求「在正前方」，声明后按总张角收紧
                    float halfAngle = plan.HasAngle ? plan.Angle * 0.5f : 90f;
                    bool anyAngle = plan.HasAngle;
                    return SelectCone(anchor, origin, dir, plan, candidates, halfAngle, anyAngle, true, input);
                }

                case SkillTargeting.EnemyCone:
                {
                    float halfAngle = plan.Angle * 0.5f;
                    return SelectCone(anchor, origin, dir, plan, candidates, halfAngle, true, false, input);
                }

                case SkillTargeting.EnemyCircleSelf:
                case SkillTargeting.EnemyCirclePoint:
                    return SelectByDistance(ResolveCenter(plan, anchor, resolvedPoint, input), origin, plan, candidates, false, input);

                case SkillTargeting.EnemyLine:
                    return SelectLine(anchor, origin, dir, plan, candidates, input);

                case SkillTargeting.WorldTerrain:
                    // 只交出球形查询参数；破坏与否由 `break_terrain` payload 显式声明（mask 归 payload）
                    return new TargetQueryResult(TargetQueryResult.NoIds, true, ResolveCenter(plan, anchor, resolvedPoint, input), plan.Radius);

                default:
                    return TargetQueryResult.Empty;
            }
        }

        // ---------------- 圆域：按水平距离筛选 ----------------

        private static TargetQueryResult SelectByDistance(DdVec3 anchor, DdVec3 origin, TargetingPlan plan, IReadOnlyList<TargetCandidate> candidates, bool friendly, TargetQueryInput input)
        {
            if (candidates == null || candidates.Count == 0) return TargetQueryResult.Empty;

            var hits = new List<Scored>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                TargetCandidate c = candidates[i];
                if (!PassesClass(plan, c, friendly)) continue;
                float dist = DdVec3.HorizontalDistance(anchor, c.Position);
                if (dist > plan.Radius) continue;
                if (!PassesGeometryFilters(plan, c, origin, dist, input)) continue;
                hits.Add(new Scored(c.Id, dist, i, c));
            }
            return ToResult(hits, plan);
        }

        // ---------------- 扇形：总张角 angle，半角 = angle / 2 ----------------

        private static TargetQueryResult SelectCone(
            DdVec3 anchor,
            DdVec3 origin,
            DdVec3 dir,
            TargetingPlan plan,
            IReadOnlyList<TargetCandidate> candidates,
            float halfAngleDeg,
            bool limitAngle,
            bool singleOnly,
            TargetQueryInput input)
        {
            if (candidates == null || candidates.Count == 0) return TargetQueryResult.Empty;

            float cosLimit = limitAngle ? MathF.Cos(halfAngleDeg * MathF.PI / 180f) : -2f;
            var hits = new List<Scored>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                TargetCandidate c = candidates[i];
                if (!PassesClass(plan, c, false)) continue;

                DdVec3 offsetVec = c.Position - anchor;
                float dist = offsetVec.LengthHorizontal;
                if (plan.Range > 0f && dist > plan.Range) continue;

                if (limitAngle && dist > Epsilon)
                {
                    DdVec3 toTarget = offsetVec.NormalizedHorizontal();
                    if (DdVec3.Dot(dir, toTarget) < cosLimit) continue;
                }
                else if (!limitAngle)
                {
                    // 未声明角度：只看是否在正前方（90° 半角）
                    if (dist > Epsilon && DdVec3.Dot(dir, offsetVec.NormalizedHorizontal()) <= 0f) continue;
                }

                if (!PassesGeometryFilters(plan, c, origin, dist, input)) continue;
                hits.Add(new Scored(c.Id, dist, i, c));
            }

            // 单体族（enemy_front_single）仍强制只取 1 个；排序策略只影响“取那几个”
            return ToResult(hits, plan, singleOnly ? 1 : 0);
        }

        // ---------------- 直线穿透：矩形带（长度 × 宽度） ----------------

        private static TargetQueryResult SelectLine(DdVec3 anchor, DdVec3 origin, DdVec3 dir, TargetingPlan plan, IReadOnlyList<TargetCandidate> candidates, TargetQueryInput input)
        {
            if (candidates == null || candidates.Count == 0) return TargetQueryResult.Empty;

            float halfWidth = plan.Width * 0.5f;
            var hits = new List<Scored>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                TargetCandidate c = candidates[i];
                if (!PassesClass(plan, c, false)) continue;

                DdVec3 offsetVec = c.Position - anchor;
                float along = DdVec3.Dot(offsetVec, dir);
                // 27i：端点加靶半径余量——靶心略越出终点（along > Length 一小段）时按体型半径放宽，撞到即命中
                if (along < 0f || along > plan.Length + LineEndpointRadiusMargin) continue;

                DdVec3 lateral = offsetVec - dir * along;
                if (lateral.LengthHorizontal > halfWidth) continue;

                if (!PassesGeometryFilters(plan, c, origin, along, input)) continue;
                // 直线的「距离」用沿线投影，保证穿透顺序与命中先后一致
                hits.Add(new Scored(c.Id, along, i, c));
            }
            return ToResult(hits, plan);
        }

        // ---------------- 中心点三态（`center`） ----------------

        /// <summary>
        /// G1 点源解析（`map_point` 的真消费点）：
        ///   * `map_point=1` 且调用方给了地图选点 → 用地图点（远程选点语义，不受相机 80m 硬顶约束）；
        ///   * `map_point=1` 但没给地图点 → 回退相机落点（缺省回退，不报错不空放）；
        ///   * `map_point` 未声明/写 0 → **一律相机落点**，即便调用方传了地图点也不认（防“解析≠消费”
        ///     与旁路字段漂移：未声明 map_point 的技能不得被地图点悄悄改行为）。
        /// </summary>
        private static DdVec3 ResolvePointSource(TargetingPlan plan, TargetQueryInput input, DdVec3 cameraPoint)
        {
            bool hasValue = input != null && input.HasMapPoint;
            return SkillMapPointRules.ResolvePoint(plan.MapPoint, hasValue, hasValue ? input.MapPoint : DdVec3.Zero, cameraPoint);
        }

        /// <summary>
        /// 圆域类形态的圆心：`Legacy`（缺省）= 点选类用落点、其余用自身锚点；
        /// `self` = 自身锚点（含 offset）；`point` = 落点（相机/地图，地图选点已由
        /// <see cref="ResolvePointSource"/> 解析进 <paramref name="point"/>）；
        /// `target` = 目标位置（准星单位/调用方给的锁定点），拿不到时回退落点。
        /// 注意：offset 只作用于自身锚点（点/目标中心是显式选定的，不再偏移）。
        /// </summary>
        private static DdVec3 ResolveCenter(TargetingPlan plan, DdVec3 selfAnchor, DdVec3 point, TargetQueryInput input)
        {
            switch (plan.Center)
            {
                case SkillTargetCenterMode.Self:
                    return selfAnchor;
                case SkillTargetCenterMode.Point:
                    return point;
                case SkillTargetCenterMode.Target:
                    return input.HasCenterPoint ? input.CenterPoint : point;
                default:
                    // 旧口径：只有 `enemy_circle_point` 用落点，`world_terrain` 球心一直在自身锚点上
                    return plan.Kind == SkillTargeting.EnemyCirclePoint ? point : selfAnchor;
            }
        }

        // ---------------- 准星单位与过滤闸 ----------------

        /// <summary>
        /// G11 准星单位：在准星所指单位上直接结算（null = 准星不可用 ⇒ 调用方回退原形态）。
        /// 不重复做角度判定（准星本身即方向），但仍过射程/类别/高度/视线/环带闸。
        /// </summary>
        /// <summary>
        /// M8-13c（G3）：服务器侧「目标归属复核」的类别闸单口——判定单个候选能否被该 targeting 计划的
        /// `creature_filter` / `include_players` 过滤可见（友军族口径 = `allies_radius`，与查询路径同源）。
        /// 与 <see cref="PassesClass"/> 同一实现（防「查询过滤一套、服务器复核另一套」的断环）。
        /// </summary>
        public static bool FilterAdmitsTarget(TargetingPlan plan, TargetCandidate c)
        {
            if (plan == null) return false;
            return PassesClass(plan, c, plan.Kind == SkillTargeting.AlliesRadius);
        }

        /// <summary>
        /// 类别闸：`creature_filter`（含 G6 驯服第三类 + M8-R4-a 原版派系族）+ `include_players`。
        /// `friendlyFamily` = 本形态的旧口径属友军族（`allies_radius`），供 `creature_filter=auto` 复用。
        /// 派系族只看「生物是什么」，不看人我关系（`include_players` 闸仍在最前面先拦玩家）。
        /// </summary>
        private static bool PassesClass(TargetingPlan plan, TargetCandidate c, bool friendlyFamily)
        {
            if (plan.IncludePlayers == SkillPlayerFilter.Off && c.IsPlayer) return false;
            // include_players=1：玩家一律按可命中处理（无视 PvP；服主总开关落地后以 14 单为准）
            bool playerAsEnemy = c.IsPlayer && plan.IncludePlayers == SkillPlayerFilter.On;
            bool asEnemy = c.IsEnemy || playerAsEnemy;
            bool asFriendly = c.IsFriendlyNonPvp && !playerAsEnemy;

            switch (plan.CreatureFilter)
            {
                case SkillTargetFilter.Auto:
                    return friendlyFamily ? asFriendly : asEnemy;
                case SkillTargetFilter.Enemy:
                    return asEnemy;
                case SkillTargetFilter.Friendly:
                    return asFriendly;
                case SkillTargetFilter.Tamed:
                    return c.IsTamed;
                case SkillTargetFilter.All:
                    return asEnemy || asFriendly || c.IsTamed;
                case SkillTargetFilter.Monsters:
                    // 原版 IsMonsterFaction 口径：8 个怪物派系，**且驯服生物不算**（原版那条 time 判定的等价形式）
                    return !c.IsTamed && SkillCreatureFactionRules.IsMonsterFaction(c.Faction);
                default:
                {
                    // 派系族：只比派系（未知派系 None 恒不匹配 ⇒ 写错/未取证就选不到，不静默全吃）
                    DdCreatureFaction want = SkillCreatureFactionRules.ToFaction(plan.CreatureFilter);
                    return want != DdCreatureFaction.None && c.Faction == want;
                }
            }
        }

        /// <summary>几何闸：视线遮挡。缺省关。`from` = 施法者位置。</summary>
        private static bool PassesGeometryFilters(
            TargetingPlan plan,
            TargetCandidate c,
            DdVec3 from,
            float dist,
            TargetQueryInput input)
        {
            if (plan.UsesLineOfSight && input.LineOfSightProbe != null)
            {
                if (!input.LineOfSightProbe(from, c.Position)) return false;
            }
            return true;
        }

        // ---------------- 排序与截断 ----------------

        private readonly struct Scored
        {
            public readonly int Id;
            public readonly float Distance;
            public readonly int Index;
            public readonly float HealthFraction;
            public readonly float Threat;
            public readonly int Level;

            public Scored(int id, float distance, int index, TargetCandidate c)
            {
                Id = id;
                Distance = distance;
                Index = index;
                HealthFraction = c.HealthFraction;
                Threat = c.Threat;
                Level = c.Level;
            }
        }

        private static TargetQueryResult ToResult(List<Scored> hits, TargetingPlan plan)
        {
            return ToResult(hits, plan, 0);
        }

        private static TargetQueryResult ToResult(List<Scored> hits, TargetingPlan plan, int maxTargets)
        {
            if (hits.Count == 0) return TargetQueryResult.Empty;

            // List.Sort 不稳定，所有策略都用原始下标作最末级 tiebreak，保证结果可复现
            SkillTargetSort sort = plan != null ? plan.SortBy : SkillTargetSort.Nearest;
            switch (sort)
            {
                case SkillTargetSort.LowestHp:
                    hits.Sort(CompareByLowestHp);
                    break;
                case SkillTargetSort.HighestThreat:
                    hits.Sort(CompareByThreat);
                    break;
                case SkillTargetSort.Elite:
                    hits.Sort(CompareByElite);
                    break;
                default:
                    hits.Sort(CompareScored);
                    break;
            }

            int take = maxTargets > 0 && maxTargets < hits.Count ? maxTargets : hits.Count;
            var ids = new int[take];
            for (int i = 0; i < take; i++) ids[i] = hits[i].Id;
            return new TargetQueryResult(ids, false, DdVec3.Zero, 0f);
        }

        /// <summary>缺省：距离升序（旧行为，逐字节不变）。</summary>
        private static int CompareScored(Scored a, Scored b)
        {
            int byDistance = a.Distance.CompareTo(b.Distance);
            return byDistance != 0 ? byDistance : a.Index.CompareTo(b.Index);
        }

        /// <summary>残血优先：血量百分比升序，同值距离升序，再同值下标。</summary>
        private static int CompareByLowestHp(Scored a, Scored b)
        {
            int byHp = a.HealthFraction.CompareTo(b.HealthFraction);
            if (byHp != 0) return byHp;
            return CompareScored(a, b);
        }

        /// <summary>最高威胁优先：威胁降序（星级×100 + 血量×100），同值距离升序。</summary>
        private static int CompareByThreat(Scored a, Scored b)
        {
            int byThreat = b.Threat.CompareTo(a.Threat);
            if (byThreat != 0) return byThreat;
            return CompareScored(a, b);
        }

        /// <summary>精英优先：星级降序，同级距离升序。</summary>
        private static int CompareByElite(Scored a, Scored b)
        {
            int byLevel = b.Level.CompareTo(a.Level);
            if (byLevel != 0) return byLevel;
            return CompareScored(a, b);
        }
    }

    /// <summary>
    /// 原语内建的伤害缩放规则（不进 CSV，属于引擎固定的原语语义）：
    /// 引导**不再**按目标数缩放（反比缩放已整条退役）、连锁弹射逐跳衰减。
    /// </summary>
    public static class SkillDamageScaling
    {
        /// <summary>连锁弹射每跳衰减比例（默认每跳 -15%）。</summary>
        public const float ChainDecayPerHop = 0.15f;

        /// <summary>连锁弹射的衰减保底（40%）。</summary>
        public const float ChainFloorMultiplier = 0.40f;

        /// <summary>
        /// 引导每个脉冲的伤害倍率：**恒 1.0**（片 4c-1 / Q19 乙：反比缩放整条退役——「目标少单体高、
        /// 目标多集体弱」这个双向旋钮与新口径撞车，且全库只有 2 条 channel_hold 用它且都写 1）。
        /// 敌数缩放（<c>crowd_scale_pct</c>）也已随退役批·R3b 整条删除——本函数恒 1.0，不提供第二套倍率。
        /// 保留本函数（而非在消费点写字面量 1f）是因为它是「引导倍率」的唯一语义入口：
        /// 消费点不自带算术，将来若要重开只能从这里改。
        /// </summary>
        public static float ChannelTargetScale(int targetCount)
        {
            return 1f;
        }

        /// <summary>
        /// 连锁弹射第 <paramref name="hopIndex"/> 跳（0 = 首跳）的伤害倍率：
        /// 每跳 -15%，保底 0.40×；负下标按首跳处理。
        /// </summary>
        public static float ChainHopScale(int hopIndex)
        {
            if (hopIndex <= 0) return 1f;
            float scale = 1f - ChainDecayPerHop * hopIndex;
            return scale < ChainFloorMultiplier ? ChainFloorMultiplier : scale;
        }
    }

    /// <summary>
    /// C27 地牢/区域边界落点域闸（纯判定，xUnit 可直测）。
    ///
    /// 原版取证：`Character.InInterior(Vector3 position)` 就是 `return position.y &gt; 3000f;`
    /// （`assembly_valheim.dll` 反编译 M8-R4-a 复核：char_r4a.cs:4377-4380）——地牢/室内实例被整体抬到
    /// y &gt; 3000 的偏移域，“室内/室外”在原版眼里就是一个高度阈值。
    ///
    /// **单源纪律**：跨域判定直接复用 C31（08 补片）已落地的
    /// <see cref="SkillDashPhysicsRules.IsDomainCrossing"/>，本类**禁**再写一份 y&gt;3000 比较
    /// （xUnit 源码锁：本文件不得出现第二份阈值）。宿主用 `Character.InInterior(point)` 取两个布尔吐进来。
    /// </summary>
    public static class SkillAimDomainRules
    {
        /// <summary>施法者与落点是否分属不同域（室内/室外）。</summary>
        public static bool IsCrossDomain(bool casterInInterior, bool aimPointInInterior)
        {
            return SkillDashPhysicsRules.IsDomainCrossing(casterInInterior, aimPointInInterior);
        }

        /// <summary>
        /// 实际使用的落点：同域 ⇒ 原样返回（旧行为逐字节不变）；跨域 ⇒ **吸附**回施法者自身
        /// （<paramref name="origin"/> 必在施法者所在域，落点不可能再飘到对面域；
        /// 不用 <c>anchor</c>（origin + 前向×offset）是因为 offset 大时它自身就可能已在对面域）。
        ///
        /// 为何选「吸附」而不是「拒绝」：`SkillTargetSelection.BlockedReason` 目前**无消费点**
        /// （08 单统一失败反馈未落地），拒绝会表现为“技能毫无反应”的静默失败；吸附至少保证
        /// 技能在施法者本域内生效，且由 <c>WasDomainSnapped</c> 留下回显位。
        /// </summary>
        /// <param name="snapped">是否发生了跨域吸附（供宿主回显/端内取证）。</param>
        public static DdVec3 Resolve(
            bool casterInInterior,
            bool aimPointInInterior,
            DdVec3 origin,
            DdVec3 aimPoint,
            out bool snapped)
        {
            snapped = IsCrossDomain(casterInInterior, aimPointInInterior);
            return snapped ? origin : aimPoint;
        }
    }
}
