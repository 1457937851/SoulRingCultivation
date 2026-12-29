using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // 魂骨 B 组纯 CLI 化（裁决书 R4.4）：三条 admin 命令（dd_bonedrop / dd_bonepick / dd_bonestore）的
    // **参数解析 / 选择器 / 行拼装** 纯规则层。
    //
    // 职责边界：本文件只回答「一段参数算什么」「多条候选里选中哪一条」「一行输出长什么样」，
    // 零 Unity / 零 BepInEx / 零状态 / 零 IO、**零 catch**（新文件不在 catch 基线 ⇒ Gate b limit 0/0）。
    // 宿主（src/ConsoleCommands.cs 的同名方法）负责取运行时真值并调用原版搬运 API（Player.DropItem /
    // ItemDrop.Interact / Inventory.MoveItemToThis），本文件不碰任何 ItemDrop / Inventory / Container 类型
    // （Core 项目硬约束：禁 UnityEngine / Valheim 引用）。
    //
    // 输出口径：字段序固定、整行可 grep（runbook 判据面）；小数（两位）/ customData（键序数序）/ 图标清单
    // 一律委托 ProbeFormatRules 单源，禁在本文件另写一份格式化。
    // ============================================================================================
    public static class SoulBoneCliRules
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ============================================================================================
        // 一、参数解析（F-3 部位必填 / F-4 年份严格正整数）
        // ============================================================================================

        /// <summary>
        /// 部位参数 → 归一部位键；非法 ⇒ <c>null</c>（宿主判 <c>bad_slot</c>）。
        ///
        /// 口径：去首尾空白后与 <see cref="SoulBoneRules.Slots"/> **序数精确**匹配（不接受大小写变体、不接受
        /// 中文部位名、不提供缺省值）。破坏性命令（丢地/搬箱）禁隐式缺省（裁决 F-3）——缺参由宿主先判用法行，
        /// 这里绝不回落 "head"。
        /// </summary>
        public static string ParseSlot(string raw)
        {
            if (raw == null) return null;
            string slot = raw.Trim();
            if (slot.Length == 0) return null;
            for (int i = 0; i < SoulBoneRules.Slots.Length; i++)
            {
                if (string.Equals(SoulBoneRules.Slots[i], slot, StringComparison.Ordinal)) return SoulBoneRules.Slots[i];
            }
            return null;
        }

        /// <summary>
        /// 年份参数 → 严格正整数（裁决 F-4 单源）：给了年份就必须是合法正整数，禁止
        /// <c>TryParameterInt(…, 0)</c> 那种「解析失败静默回落 = 不过滤」的破坏性语义。
        ///
        /// 口径：去首尾空白后**必须是纯十进制数字串**（逐字符 0-9；显式拒绝 <c>+5</c>/<c>-5</c>/<c>1e5</c> 这类
        /// 「看似能 parse」的写法），再 <c>int.TryParse</c>（InvariantCulture、仅整数样式）且值 &gt; 0；
        /// <c>"0"</c> / 负数 / 非数字 / 空串 / null / 溢出 一律返回 false（宿主判 <c>bad_year</c>）。
        /// 「缺省 = 不过滤」由宿主用「参数位不存在」表达，本函数不把 0 当哨兵（禁两种语义混用）。
        /// </summary>
        public static bool ParseYear(string raw, out int year)
        {
            year = 0;
            if (raw == null) return false;
            string text = raw.Trim();
            if (text.Length == 0) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] < '0' || text[i] > '9') return false;
            }
            int parsed;
            if (!int.TryParse(text, NumberStyles.Integer, Inv, out parsed)) return false;
            if (parsed <= 0) return false;
            year = parsed;
            return true;
        }

        // ============================================================================================
        // 二、选择器（slot + year；候选 ≠ 1 一律拒绝，禁隐式取最好）
        // ============================================================================================

        /// <summary>选择结论：唯一命中 / 一个都没有 / 多候选（宿主分别映射 ok / not_in_* / ambiguous）。</summary>
        public enum BoneSelectOutcome
        {
            Ok,
            NotFound,
            Ambiguous,
        }

        /// <summary>
        /// 在 (部位, 年份) 候选表里选**唯一**命中项，返回其在原表中的下标（非 Ok 时 <c>index = -1</c>）。
        ///
        /// 语义：<paramref name="slot"/> 为 null/空 = 不过滤部位；<paramref name="year"/> ≤0 = 不过滤年份；
        /// 命中 2 条及以上 ⇒ <see cref="BoneSelectOutcome.Ambiguous"/>（**绝不**隐式取年份最好那条——
        /// 丢地/搬箱是破坏性动作，dd_fusebone 的「取最好」语义在此反其道，裁决 R4.0-8）。
        /// 纯函数、零依赖 ⇒ 可离线穷举（穷举真值表 + 影子对照见 tests/SoulBoneCliRulesTests.cs）。
        /// </summary>
        public static BoneSelectOutcome SelectBySlotYear(IList<KeyValuePair<string, int>> candidates, string slot, int year, out int index)
        {
            index = -1;
            if (candidates == null) return BoneSelectOutcome.NotFound;
            int count = 0;
            int first = -1;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (!Matches(candidates[i], slot, year)) continue;
                count++;
                if (count == 1) first = i;
            }
            if (count == 0) return BoneSelectOutcome.NotFound;
            if (count > 1) return BoneSelectOutcome.Ambiguous;
            index = first;
            return BoneSelectOutcome.Ok;
        }

        /// <summary>
        /// 同一 (部位, 年份) 口径下的命中条数（= 输出里的 <c>candidates=N</c>）。
        /// 与 <see cref="SelectBySlotYear"/> 共用 <see cref="Matches"/> 单源，禁第二份过滤写法
        /// （否则「几个候选」与「选不选得中」两处可能分叉）。
        /// </summary>
        public static int CountMatches(IList<KeyValuePair<string, int>> candidates, string slot, int year)
        {
            if (candidates == null) return 0;
            int count = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (Matches(candidates[i], slot, year)) count++;
            }
            return count;
        }

        private static bool Matches(KeyValuePair<string, int> candidate, string slot, int year)
        {
            if (!string.IsNullOrEmpty(slot) && !string.Equals(candidate.Key, slot, StringComparison.Ordinal)) return false;
            if (year > 0 && candidate.Value != year) return false;
            return true;
        }

        // ============================================================================================
        // 三、reason 枚举（全量登记，输出 reason= 只允许取这里的值；新增语义必须先在这里加常量）
        // ============================================================================================

        /// <summary>部位参数非法或缺省（三命令共用）。</summary>
        public const string ReasonBadSlot = "bad_slot";
        /// <summary>年份参数非法（非正整数，裁决 F-4）。</summary>
        public const string ReasonBadYear = "bad_year";
        /// <summary>dd_bonepick 半径参数非法（≤0 或非数字）。</summary>
        public const string ReasonBadDist = "bad_dist";
        /// <summary>dd_bonestore 方向参数非法（非 in/out）。</summary>
        public const string ReasonBadDir = "bad_dir";
        /// <summary>dd_bonestore 箱序号参数非法（负数 / 非数字 / 多余参数）。</summary>
        public const string ReasonBadIdx = "bad_idx";
        /// <summary>背包里没有匹配的魂骨。</summary>
        public const string ReasonNotInInventory = "not_in_inventory";
        /// <summary>容器里没有匹配的魂骨。</summary>
        public const string ReasonNotInBox = "not_in_box";
        /// <summary>同部位同年份（或只给部位）有 2 颗以上魂骨 ⇒ 拒绝搬运，禁隐式取最好。</summary>
        public const string ReasonAmbiguous = "ambiguous";
        /// <summary>魂骨的 m_dropPrefab 为空（防御守卫；正常路径由 JotunnItems 显式自指赋值保证非空）。</summary>
        public const string ReasonNoDropPrefab = "no_drop_prefab";
        /// <summary>任务物品 ⇒ 原版 DropItem 同样拒绝（同判据）。</summary>
        public const string ReasonQuestItem = "quest_item";
        /// <summary>Player.DropItem 返回 false（兜底含异常路径：前置选骨/丢地本身抛异常；丢后 6m 扫描抛异常不归此 ⇒ 降级 dist=none 保 ok=1）。</summary>
        public const string ReasonDropFailed = "drop_failed";
        /// <summary>半径内没有魂骨地面物（Tier-1）。</summary>
        public const string ReasonNotOnGround = "not_on_ground";
        /// <summary>地面骨处于焦油（原版弹提示但返回 true，不预检即为假绿）。</summary>
        public const string ReasonInTar = "in_tar";
        /// <summary>实例图标清单为空（原版 Humanoid.Pickup 静默 false）。</summary>
        public const string ReasonNoIcon = "no_icon";
        /// <summary>0.5s 出生延迟 / owner 未就绪，原版已排队重试（不是失败，等 ≥1s 再核）。</summary>
        public const string ReasonPendingRetry = "pending_retry";
        /// <summary>背包满（pick 侧恒为 <c>noroom</c>，与 store 侧 <c>no_room</c> 逐字区分）。</summary>
        public const string ReasonNoRoomPick = "noroom";
        /// <summary>兜底拒绝（含异常路径）：原版 Interact 返回但物品未入包，且上面各面都不成立。</summary>
        public const string ReasonPickupRefused = "pickup_refused";
        /// <summary>8m 固定半径内没有容器（或箱序号越界）。</summary>
        public const string ReasonNoBox = "no_box";
        /// <summary>容器非本地 owner（非 owner 写入会被 Load 覆盖 ⇒ 拒写）。</summary>
        public const string ReasonNotOwner = "not_owner";
        /// <summary>该魂骨正被装备（UI 点击移动的前置 UnequipItem 命令不复制，此处直接拒绝）。</summary>
        public const string ReasonEquipped = "equipped";
        /// <summary>箱满 ⇒ 骨留背包（原版 MoveItemToThis 的 AddItem 失败即不 RemoveItem）；兜底含异常路径（catch 按方向同样归此 token）。</summary>
        public const string ReasonStoreNoRoom = "no_room";
        /// <summary>背包满 ⇒ 骨留箱；兜底含异常路径（catch 按方向同样归此 token）。</summary>
        public const string ReasonBagFull = "bag_full";

        // ============================================================================================
        // 四、dd_bonedrop 行拼装
        // ============================================================================================

        /// <summary>dd_bonedrop 的输出字段（宿主取运行时真值填入；本结构只做行拼装输入）。</summary>
        public struct BoneDropFields
        {
            /// <summary>部位键（失败行为原始参数原文）。</summary>
            public string Slot;
            /// <summary>年份；0 = 未给/未解析（失败行打印 0）。</summary>
            public int Year;
            /// <summary>堆叠数（成功行 n=）。</summary>
            public int Stack;
            /// <summary>m_dropPrefab.name；null/空 ⇒ prefab=none。</summary>
            public string PrefabName;
            /// <summary>m_shared.m_name（已由产品重建为显示名）。</summary>
            public string ItemName;
            /// <summary>customData 原字典（键序数序由 ProbeFormatRules 单源负责）。</summary>
            public IDictionary<string, string> CustomData;
            /// <summary>是否丢地成功。</summary>
            public bool Ok;
            /// <summary>失败 reason（<see cref="ReasonBadSlot"/> 等常量）。</summary>
            public string Reason;
            /// <summary>ambiguous 时的候选条数；0 = 不输出 candidates=。</summary>
            public int Candidates;
            /// <summary>丢后 6m 内最近匹配地面骨距离；NaN ⇒ dist=none（丢地点不在 6m 内/未采到）。</summary>
            public float Dist;
        }

        /// <summary>
        /// dd_bonedrop 整行（成功/失败两形态，字段序固定）：
        /// 成功 <c>dd: bonedrop slot=&lt;s&gt; year=&lt;y&gt; n=&lt;n&gt; prefab=&lt;…|none&gt; name=&lt;名&gt; {&lt;customData&gt;} ok=1 dist=&lt;x.xx|none&gt;</c>；
        /// 失败 <c>dd: bonedrop slot=&lt;s&gt; year=&lt;y|0&gt; ok=0 reason=&lt;r&gt;[ candidates=N]</c>。
        /// </summary>
        public static string DropLine(BoneDropFields fields)
        {
            if (!fields.Ok)
            {
                var fail = new StringBuilder();
                fail.Append("dd: bonedrop slot=").Append(NoneIfEmpty(fields.Slot))
                    .Append(" year=").Append(fields.Year.ToString(Inv))
                    .Append(" ok=0 reason=").Append(fields.Reason);
                if (fields.Candidates > 0) fail.Append(" candidates=").Append(fields.Candidates.ToString(Inv));
                return fail.ToString();
            }

            var line = new StringBuilder();
            line.Append("dd: bonedrop slot=").Append(NoneIfEmpty(fields.Slot))
                .Append(" year=").Append(fields.Year.ToString(Inv))
                .Append(" n=").Append(fields.Stack.ToString(Inv))
                .Append(" prefab=").Append(NoneIfEmpty(fields.PrefabName))
                .Append(" name=").Append(NoneIfEmpty(fields.ItemName))
                .Append(" {").Append(ProbeFormatRules.CustomDataText(fields.CustomData)).Append('}')
                .Append(" ok=1 dist=").Append(ProbeFormatRules.TwoDecimals(fields.Dist));
            return line.ToString();
        }

        // ============================================================================================
        // 五、dd_bonepick 行拼装（Tier-1 未选中目标 / Tier-2 已选中目标，两形态）
        // ============================================================================================

        /// <summary>dd_bonepick 的输出字段（Tier-2 用；Tier-1 走 <see cref="PickLineTier1"/>）。</summary>
        public struct BonePickFields
        {
            /// <summary>目标魂骨的部位键（取自地面物 customData，非参数原文）。</summary>
            public string Slot;
            /// <summary>目标魂骨年份。</summary>
            public int Year;
            /// <summary>目标到玩家的欧氏距离。</summary>
            public float Dist;
            /// <summary>本次半径上限（缺省 6.0）。</summary>
            public float MaxDist;
            /// <summary>ItemDrop.InTar()（原版弹提示即返回 true ⇒ 不预检就是假绿）。</summary>
            public bool InTar;
            /// <summary>实例图标清单长度（0 ⇒ 原版 Pickup 静默失败面）。</summary>
            public int Icons;
            /// <summary>ItemDrop.CanPickup()（0.5s 出生延迟 / owner 判定）。</summary>
            public bool CanPickup;
            /// <summary>Inventory.HaveEmptySlot()（覆盖满包静默失败面）。</summary>
            public bool BagSpace;
            /// <summary>Player.IsTeleporting()（原版 Humanoid.Pickup 静默 false 面）。</summary>
            public bool Teleporting;
            /// <summary>ItemDrop.Interact 返回值（原版 true 不保证入包，故另看 inbag=）。</summary>
            public bool Ret;
            /// <summary>inv.ContainsItem(预捕获的 m_itemData 引用) —— 真正的成败判据。</summary>
            public bool Inbag;
            /// <summary>已排队重试（未入包且前置 CanPickup 为假）。</summary>
            public bool Pending;
            /// <summary>= <see cref="Inbag"/>。</summary>
            public bool Ok;
            /// <summary>m_shared.m_name。</summary>
            public string ItemName;
            /// <summary>失败 reason（ok=1 时整个 reason= 段不输出）。</summary>
            public string Reason;
        }

        /// <summary>
        /// Tier-1（没选中任何目标就已失败）：
        /// <c>dd: bonepick ok=0 reason=&lt;not_on_ground|bad_slot|bad_year|bad_dist&gt; slot=&lt;s|any&gt; year=&lt;y|any&gt; maxDist=&lt;x.xx&gt;</c>。
        /// </summary>
        public static string PickLineTier1(string slot, int year, float maxDist, string reason)
        {
            return "dd: bonepick ok=0 reason=" + reason
                + " slot=" + (string.IsNullOrEmpty(slot) ? "any" : slot)
                + " year=" + (year > 0 ? year.ToString(Inv) : "any")
                + " maxDist=" + ProbeFormatRules.TwoDecimals(maxDist);
        }

        /// <summary>
        /// Tier-2（选中了目标，成败同形，字段序固定）：
        /// <c>dd: bonepick slot=&lt;s&gt; year=&lt;y&gt; dist=&lt;x.xx&gt; maxDist=&lt;x.xx&gt; intar=&lt;0|1&gt; icons=&lt;n&gt;
        /// canPickup=&lt;0|1&gt; bagSpace=&lt;0|1&gt; teleporting=&lt;0|1&gt; ret=&lt;0|1&gt; inbag=&lt;0|1&gt; pending=&lt;0|1&gt;
        /// ok=&lt;0|1&gt; name=&lt;名&gt;[ reason=&lt;r&gt;]</c>（ok=1 无 reason 后缀）。
        /// 布尔一律 <see cref="ProbeFormatRules.BoolToken"/>（1/0），禁宿主内联三元。
        /// </summary>
        public static string PickLine(BonePickFields fields)
        {
            var line = new StringBuilder();
            line.Append("dd: bonepick slot=").Append(NoneIfEmpty(fields.Slot))
                .Append(" year=").Append(fields.Year.ToString(Inv))
                .Append(" dist=").Append(ProbeFormatRules.TwoDecimals(fields.Dist))
                .Append(" maxDist=").Append(ProbeFormatRules.TwoDecimals(fields.MaxDist))
                .Append(" intar=").Append(ProbeFormatRules.BoolToken(fields.InTar))
                .Append(" icons=").Append(fields.Icons.ToString(Inv))
                .Append(" canPickup=").Append(ProbeFormatRules.BoolToken(fields.CanPickup))
                .Append(" bagSpace=").Append(ProbeFormatRules.BoolToken(fields.BagSpace))
                .Append(" teleporting=").Append(ProbeFormatRules.BoolToken(fields.Teleporting))
                .Append(" ret=").Append(ProbeFormatRules.BoolToken(fields.Ret))
                .Append(" inbag=").Append(ProbeFormatRules.BoolToken(fields.Inbag))
                .Append(" pending=").Append(ProbeFormatRules.BoolToken(fields.Pending))
                .Append(" ok=").Append(ProbeFormatRules.BoolToken(fields.Ok))
                .Append(" name=").Append(NoneIfEmpty(fields.ItemName));
            if (!fields.Ok) line.Append(" reason=").Append(fields.Reason);
            return line.ToString();
        }

        // ============================================================================================
        // 六、dd_bonestore 行拼装
        // ============================================================================================

        /// <summary>dd_bonestore 的输出字段。</summary>
        public struct BoneStoreFields
        {
            /// <summary>方向原文（in/out；失败行可能为非法原文）。</summary>
            public string Dir;
            /// <summary>部位键（失败行为原始参数原文）。</summary>
            public string Slot;
            /// <summary>年份；0 = 未给/未解析（失败行打印 0）。</summary>
            public int Year;
            /// <summary>容器名（m_name 为空时回落 gameObject.name）。</summary>
            public string BoxName;
            /// <summary>容器到玩家的距离。</summary>
            public float BoxDist;
            /// <summary>容器在「近→远」排序里的序号。</summary>
            public int BoxIdx;
            /// <summary>是否本地 owner（拒写非 owner 容器）。</summary>
            public bool Owner;
            /// <summary>m_shared.m_name。</summary>
            public string ItemName;
            /// <summary>堆叠数。</summary>
            public int Stack;
            /// <summary>customData 原字典。</summary>
            public IDictionary<string, string> CustomData;
            /// <summary>图标名清单（builder 内委托 ProbeFormatRules.IconCsv，空 ⇒ none）。</summary>
            public IList<string> IconNames;
            /// <summary>m_dropPrefab.name；null/空 ⇒ prefab=none。</summary>
            public string PrefabName;
            /// <summary>是否搬运成功（判据 = 目标容器 ContainsItem 翻转，不信 void 返回值）。</summary>
            public bool Ok;
            /// <summary>失败 reason（常量见本类 <c>Reason*</c>）。</summary>
            public string Reason;
            /// <summary>ambiguous 时的候选条数；0 = 不输出 candidates=。</summary>
            public int Candidates;
        }

        /// <summary>
        /// dd_bonestore 整行（成功/失败两形态，字段序固定）：
        /// 成功 <c>dd: bonestore dir=&lt;in|out&gt; box=&lt;名&gt; boxDist=&lt;x.xx&gt; boxIdx=&lt;i&gt; owner=1 slot=&lt;s&gt;
        /// year=&lt;y&gt; name=&lt;名&gt; x&lt;n&gt; {&lt;customData&gt;} icon=&lt;csv|none&gt; prefab=&lt;…|none&gt; ok=1</c>；
        /// 失败 <c>dd: bonestore dir=&lt;d&gt; slot=&lt;s&gt; year=&lt;y|0&gt; ok=0 reason=&lt;r&gt;[ candidates=N]</c>。
        /// </summary>
        public static string StoreLine(BoneStoreFields fields)
        {
            if (!fields.Ok)
            {
                var fail = new StringBuilder();
                fail.Append("dd: bonestore dir=").Append(NoneIfEmpty(fields.Dir))
                    .Append(" slot=").Append(NoneIfEmpty(fields.Slot))
                    .Append(" year=").Append(fields.Year.ToString(Inv))
                    .Append(" ok=0 reason=").Append(fields.Reason);
                if (fields.Candidates > 0) fail.Append(" candidates=").Append(fields.Candidates.ToString(Inv));
                return fail.ToString();
            }

            var line = new StringBuilder();
            line.Append("dd: bonestore dir=").Append(fields.Dir)
                .Append(" box=").Append(NoneIfEmpty(fields.BoxName))
                .Append(" boxDist=").Append(ProbeFormatRules.TwoDecimals(fields.BoxDist))
                .Append(" boxIdx=").Append(fields.BoxIdx.ToString(Inv))
                .Append(" owner=").Append(ProbeFormatRules.BoolToken(fields.Owner))
                .Append(" slot=").Append(NoneIfEmpty(fields.Slot))
                .Append(" year=").Append(fields.Year.ToString(Inv))
                .Append(" name=").Append(NoneIfEmpty(fields.ItemName))
                .Append(" x").Append(fields.Stack.ToString(Inv))
                .Append(" {").Append(ProbeFormatRules.CustomDataText(fields.CustomData)).Append('}')
                .Append(" icon=").Append(ProbeFormatRules.IconCsv(fields.IconNames))
                .Append(" prefab=").Append(NoneIfEmpty(fields.PrefabName))
                .Append(" ok=1");
            return line.ToString();
        }

        // ============================================================================================
        // 七、内部
        // ============================================================================================

        /// <summary>空串/null ⇒ none（探针红线：空态显式标记，禁静默空输出）。</summary>
        private static string NoneIfEmpty(string value)
        {
            return ProbeFormatRules.NoneIfEmpty(value);
        }
    }
}
