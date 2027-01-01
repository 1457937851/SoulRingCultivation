using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DouluoDalu
{
    public static class ConsoleCommands
    {
        private static void RegisterReadOnly(string name, string desc, Terminal.ConsoleEvent handler)
        {
            new Terminal.ConsoleCommand(name, desc, handler,
                false, false, false, false, false, false, null, false, false, false);
        }

        private static void RegisterAdminCheat(string name, string desc, Terminal.ConsoleEvent handler)
        {
            Terminal.ConsoleEvent guarded = delegate (Terminal.ConsoleEventArgs args)
            {
                bool devEnabled = Terminal.m_cheat;
                bool isServer = ZNet.instance == null || ZNet.instance.IsServer();
                string reason;
                if (!ConsoleAccessRules.CanExecute(true, devEnabled, isServer, out reason))
                {
                    if (args != null && args.Context != null) args.Context.AddString(reason);
                    return;
                }
                handler(args); WorldAdminCommandHost.AfterWorldDataCommand(name);
            };
            new Terminal.ConsoleCommand(name, desc, guarded,
                true, false, false, false, false, true, null, false, false, false);
        }

        public static void Register()
        {
            try
            {
                RegisterReadOnly("dd_state", "DouluoDalu：显示魂力状态", DdState);
                RegisterAdminCheat("dd_xp", "DouluoDalu：dd_xp <数值> 增加经验", DdXp);
                RegisterAdminCheat("dd_absorb", "DouluoDalu：dd_absorb <年份> 吸收魂环（调试）", DdAbsorb);
                RegisterAdminCheat("dd_selftest", "DouluoDalu：重新运行自检", DdSelfTest);
                RegisterReadOnly("dd_hud", "DouluoDalu：HUD 状态", DdHud);
                RegisterAdminCheat("dd_awaken", "DouluoDalu：dd_awaken [random|beast|weapon]", DdAwaken);
                RegisterAdminCheat("dd_reroll", "DouluoDalu：dd_reroll [random|beast|weapon]", DdReroll);
                RegisterAdminCheat("dd_mastery", "DouluoDalu：dd_mastery <数值> 设置契合度", DdMastery);
                RegisterAdminCheat("dd_tune", "DouluoDalu：dd_tune <技能id> <效果段> [CD段] ｜ dd_tune <技能id> reset ｜ dd_tune list（效果段按类型=伤害/距离/治疗量；脱战 + Rested + 契合度 100% 才可调）", DdTune);
                RegisterAdminCheat("dd_tuneui", "DouluoDalu：打开/关闭精调面板（魂力投入，默认热键 T）", DdTuneUi);
                RegisterAdminCheat("dd_give", "DouluoDalu：dd_give <物品> <数量>（测试用，绕过作弊限制）", DdGive);
                RegisterAdminCheat("dd_ring", "DouluoDalu：dd_ring <年份> 在脚下生成魂环", DdRing);
                RegisterAdminCheat("dd_absorbring", "DouluoDalu：立即吸收背包里的魂环", DdAbsorbRing);
                RegisterReadOnly("dd_nearest", "DouluoDalu：查看最近怪物的年份", DdNearest);
                RegisterReadOnly("dd_labels", "DouluoDalu：标签渲染状态", DdLabels);
                RegisterAdminCheat("dd_setyear", "DouluoDalu：dd_setyear <年份> [elite] 改最近怪物的年份（测试配色）", DdSetYear);
                RegisterReadOnly("dd_ringitems", "DouluoDalu：列出附近魂环物品掉落物与光环状态", DdRingItems);
                RegisterAdminCheat("dd_dropring", "DouluoDalu：dd_dropring <年> 在脚下掉落魂环物品（测物品模式外观）", DdDropRing);
                RegisterAdminCheat("dd_charsheet", "DouluoDalu：背包属性面板调试信息", DdCharSheet);
                RegisterReadOnly("dd_passives", "DouluoDalu: show passive bonus totals", DdPassives);
                RegisterAdminCheat("dd_moveskill", "DouluoDalu: swap two skill slots", DdMoveSkill);
                RegisterAdminCheat("dd_spiritfull", "DouluoDalu: fill spirit", DdSpiritFull);
                RegisterAdminCheat("dd_animui", "DouluoDalu: toggle animation browser", DdAnimUi);
                RegisterAdminCheat("dd_animplay", "DouluoDalu: dd_animplay <trigger>", DdAnimPlay);
                RegisterAdminCheat("dd_skilllib", "DouluoDalu：打开技能库治理面板（仅房主/管理员）", DdSkillLib);
                RegisterAdminCheat("dd_animscale", "DouluoDalu: dd_animscale [0.4-1.3]", DdAnimScale);
                RegisterAdminCheat("dd_animdump", "DouluoDalu: dump Animator parameters to dev/baselines/anim_triggers_baseline.json", DdAnimDump);
                RegisterAdminCheat("dd_learnbyname", "DouluoDalu: dd_learnbyname <wuhunId> <skillName>", DdLearnByName);
                RegisterAdminCheat("dd_weaponforce", "DouluoDalu: dd_weaponforce", DdWeaponForce);
                RegisterAdminCheat("dd_weaponon", "DouluoDalu: force activate soul weapon", DdWeaponOn);
                RegisterReadOnly("dd_action", "DouluoDalu: dd_action <wuhunId> <skillName>", DdAction);
                RegisterReadOnly("dd_actions", "DouluoDalu: action override count", DdActions);
                RegisterAdminCheat("dd_castrelease", "DouluoDalu: dd_castrelease <slot>", DdCastRelease);
                RegisterAdminCheat("dd_castcancel", "DouluoDalu: cancel active channeled skill", DdCastCancel);
                RegisterReadOnly("dd_buffinfo", "DouluoDalu: show custom buffs", DdBuffInfo);
                RegisterAdminCheat("dd_buffadd", "DouluoDalu: dd_buffadd <id>", DdBuffAdd);
                RegisterReadOnly("dd_buffdefs", "DouluoDalu: list buff ids", DdBuffDefs);
                RegisterAdminCheat("dd_buffclear", "DouluoDalu: clear custom buffs", DdBuffClear);
                RegisterAdminCheat("dd_soundui", "DouluoDalu: toggle sound browser", DdSoundUi);
                RegisterAdminCheat("dd_soundplay", "DouluoDalu: dd_soundplay <prefab>", DdSoundPlay);
                RegisterAdminCheat("dd_soundscale", "DouluoDalu: dd_soundscale [v]", DdSoundScale);
                RegisterAdminCheat("dd_soundreload", "DouluoDalu: reload skill presentation sound table", DdSoundReload);
                RegisterReadOnly("dd_soundmap", "DouluoDalu: dd_soundmap <wuhun> <skill>", DdSoundMap);
                RegisterReadOnly("dd_soundlist", "DouluoDalu: list sound mappings", DdSoundMapList);
                RegisterAdminCheat("dd_clearcd", "DouluoDalu: clear skill cooldowns", DdClearCd);
                RegisterAdminCheat("dd_actionreload", "DouluoDalu: reload skill presentation action table", DdActionReload);
                RegisterAdminCheat("dd_setspirit", "DouluoDalu: dd_setspirit <n>", DdSetSpirit);
                RegisterReadOnly("dd_atkspeed", "DouluoDalu: report anim/attack speed info", DdAtkSpeed);
                RegisterReadOnly("dd_pos", "DouluoDalu: print player position", DdPos);
                RegisterReadOnly("dd_channelstate", "DouluoDalu: channel/root state", DdChannelState);
                RegisterReadOnly("dd_speed", "DouluoDalu: move speed + status effects", DdSpeed);
                RegisterAdminCheat("dd_invopen", "DouluoDalu：打开原版背包界面（测试属性面板）", DdInvOpen);
                RegisterAdminCheat("dd_invclose", "DouluoDalu：关闭原版背包界面", DdInvClose);
                RegisterAdminCheat("dd_dropringitem", "DouluoDalu：dd_dropringitem <年> 强制以物品形式掉落魂环（回归测试）", DdDropRingItem);
                RegisterAdminCheat("dd_killnearest", "DouluoDalu：以玩家身份击杀最近怪物（测试掉落）", DdKillNearest);
                RegisterReadOnly("dd_items", "DouluoDalu：列出附近地面物品（含魂环年份）", DdItems);
                RegisterAdminCheat("dd_affix", "DouluoDalu：dd_affix <id,id> 设置最近怪物词缀", DdAffix);
                RegisterReadOnly("dd_resist", "DouluoDalu：显示词缀继承的抗性/加成", DdResist);
                RegisterReadOnly("dd_resistcap", "DouluoDalu：以真实防御管道试算当前武魂单系抗性封顶（60%/70%）", DdResistCap);
                RegisterReadOnly("dd_skills", "DouluoDalu：列出已学魂技", DdSkills);
                RegisterAdminCheat("dd_cast", "DouluoDalu：dd_cast <槽位> 施放魂技", DdCast);
                RegisterAdminCheat("dd_truebody", "DouluoDalu：开启武魂真身", DdTrueBody);
                RegisterReadOnly("dd_trueinput", "DouluoDalu：真身输入映射只读探针（兽=普攻键轮播整池/游标/CD；Boss=普攻键轮播整池/游标/CD＋保留槽/退役键；滑翔/飞行）", DdTrueInput);
                // P2-R1：真身攻击模板危险旗标只读探针（每件武器每招一行 + ⚠DANGER 标记；不改任何字段、不 Instantiate）
                RegisterReadOnly("dd_atkflags", "DouluoDalu：真身攻击模板危险旗标只读探针 dd_atkflags <soulId|prefab> | all", DdAtkFlags);
                RegisterReadOnly("dd_camprobe", "DouluoDalu：真身相机只读探针（反射相机字段/相机与眼位坐标/克隆体 AABB/算出 lift·back）", DdCamProbe);
                RegisterAdminCheat("dd_camtune", "DouluoDalu：dd_camtune <lift> <back> | off —— 端内临时覆盖真身相机抬高/后撤（退出世界自动清）", DdCamTune);
                RegisterAdminCheat("dd_fly", "DouluoDalu：真身飞行态探针/旁路（无参=切换，dd_fly on|off 显式起飞/降落）", DdFly);
                RegisterAdminCheat("dd_mappoint", "DouluoDalu：地图选点探针/旁路（无参=打印当前落点；dd_mappoint <x> <z> 直接设点；arm/clear）", DdMapPoint);
                RegisterAdminCheat("dd_bossmechanic", "DouluoDalu：Boss 机制垄断只读探针（soulId/垄断维/各槽 MechanicKey/幻影/障碍/齐射落点）+ cast <key> 触发", DdBossMechanic);
                RegisterReadOnly("dd_weakness", "DouluoDalu：真身结束虚弱只读探针（快照/剖面/生效键/剩余秒/机制flag）", DdWeakness);
                RegisterAdminCheat("dd_weapon", "DouluoDalu：召唤武魂武器/附体", DdWeapon);
                RegisterAdminCheat("dd_bone", "DouluoDalu：dd_bone <部位> [年份] [词缀] [来源token] [被动id] 生成魂骨", DdBone);
                RegisterReadOnly("dd_weaponinfo", "DouluoDalu：当前武魂武器档位信息", DdWeaponInfo);
                RegisterAdminCheat("dd_setsoul", "DouluoDalu：dd_setsoul <武魂ID> 直接设置武魂（测试）", DdSetSoul);
                RegisterAdminCheat("dd_clearsoul", "DouluoDalu：dd_clearsoul 清回未觉醒态（测试/管理用：清武魂+环+魂技+魂骨+精调，等价新角色）", DdClearSoul);
                RegisterReadOnly("dd_inv", "DouluoDalu：列出背包物品与自定义数据", DdInv);
                RegisterAdminCheat("dd_unequipbone", "DouluoDalu：dd_unequipbone <head|torso|armL|armR|legL|legR>", DdUnequipBone);
                RegisterReadOnly("dd_bonestate", "DouluoDalu：查看魂骨已装备/背包情况", DdBoneState);
                RegisterAdminCheat("dd_fusebone", "DouluoDalu：dd_fusebone <部位|all> 从背包融合魂骨", DdRegisterBone);
                RegisterReadOnly("dd_buffs", "DouluoDalu：列出当前身上的状态效果", DdVanillaBuffs);
                RegisterReadOnly("dd_yearstat", "DouluoDalu：dd_yearstat <biome> <n> 统计年份分布", DdYearStat);
                RegisterAdminCheat("dd_learnskill", "DouluoDalu：dd_learnskill <n> [active|passive] 学习魂技（测试，上限 9）", DdLearnSkill);
                RegisterAdminCheat("dd_clearskills", "DouluoDalu：清空已学魂技（测试 9 主动 / 9 被动等极端情况）", DdClearSkills);
                RegisterAdminCheat("dd_beastform", "DouluoDalu：dd_beastform [on|off|status|toggle]", DdBeastForm);
                RegisterAdminCheat("dd_clearinv", "DouluoDalu：清空背包（保留武魂装备，测试用）", DdClearInv);
                RegisterReadOnly("dd_ammo", "DouluoDalu：检查箭/弩箭 prefab 与弹药键（弓弩排查用）", DdAmmo);
                RegisterReadOnly("dd_shotrate", "DouluoDalu：显示等级+魂环加成后的射速/弩间隔/魂力持续射速", DdShotRate);
                RegisterReadOnly("dd_ballistics", "DouluoDalu：只读诊断当前武器弹道字段+真身态+最近弹道速度/寿命/穿透", DdBallistics);
                RegisterAdminCheat("dd_schemacheck", "DouluoDalu：只读校验世界档案 live 状态并自检 purge/initProfile/corruptReadOnly", DdSchemaCheck);
                RegisterAdminCheat("dd_spawndummy", "DouluoDalu：dd_spawndummy [hp] 生成测试靶怪", DdSpawnDummy);
                RegisterReadOnly("dd_dummyhp", "DouluoDalu：读取测试靶怪血量", DdDummyHp);
                // J 片（伤害对照）：端内 goto/tp 被本地服务器位置权威挡掉 ⇒ 自备「移动玩家 + 读靶距」两条
                RegisterAdminCheat("dd_approach", "DouluoDalu：dd_approach [米] 沿当前朝向前进到目标点（缺省 1.5，夹 0..20，地面吸附，走原版 Player.TeleportTo）", DdApproach);
                // 起点稳健化（2026-12-27 尘拍板 B）：回归每轮开场从固定陆地坐标开始（不再沿朝向漂移进水）
                RegisterAdminCheat("dd_tp", "DouluoDalu：dd_tp <x> <y> <z> 传送到固定坐标（回归起点稳健化；distant=false，走原版 Player.TeleportTo）", DdTp);
                RegisterReadOnly("dd_dummydist", "DouluoDalu：只读到测试靶怪的水平距离/高度差/血量（伤害对照用）", DdDummyDist);
                // K 片（隐藏手持槽验收）：精确复现原版「上工作台/上床/游泳/进食」把两手持物搬进隐藏槽那一刻
                RegisterAdminCheat("dd_hidehands", "DouluoDalu：dd_hidehands [on|onright|off|status] 模拟/复原原版隐藏手持槽（工作台/床/游泳/进食）", DdHideHands);
                // ---------------- 探针波 B（剩余缺口收口）：控制递减账本（只读） ----------------
                RegisterReadOnly("dd_controldr", "DouluoDalu：只读输出控制递减账本（targets= + 每目标 kind/skill/count/ratio/window/nextFactor/immuneAt/nextImmune/age）", DdControlDr);
                RegisterReadOnly("dd_fields", "DouluoDalu：只读输出活跃域/投射物（fields= + 每条 kind/tag/skill/owner/lifetime/whileChanneling/expireIn）", DdFields);
                RegisterReadOnly("dd_box", "DouluoDalu：dd_box [dist] 只读列出最近容器逐格 name/customData/icon（默认 8m，B6 容器魂骨）", DdBox);
                RegisterReadOnly("dd_bonewalls", "DouluoDalu：只读查看当前场景中物理骨墙数量、最近水平距离与血量", DdBoneWalls);
                RegisterAdminCheat("dd_cleardummy", "DouluoDalu：清理测试靶怪", DdClearDummy);
                RegisterAdminCheat("dd_testshield", "DouluoDalu：dd_testshield <amount> 添加 ShieldHP 护盾测试值", DdTestShield);
                RegisterAdminCheat("dd_testincoming", "DouluoDalu：dd_testincoming <dmg> 模拟受击走完整防御与护盾管道", DdTestIncoming);
                RegisterReadOnly("dd_killcount", "DouluoDalu：查看战斗死亡结算计数", DdKillCount);
                RegisterReadOnly("dd_combatinfo", "DouluoDalu：查看当前状态账本/爪击/护盾状态", DdCombatInfo);
                RegisterReadOnly("dd_adminaudit", "DouluoDalu：审计全部配置项 IsAdminOnly 房主规则锁", DdAdminAudit);
                RegisterReadOnly("dd_zdocheck", "DouluoDalu：查看本地玩家 ZDO 视觉镜像与身周魂环实体数", DdZdoCheck);
                // ---------------- 切片七：M7-05 虚影（武魂拟态）探针（只读） ----------------
                RegisterReadOnly("dd_phantom", "DouluoDalu：武魂拟态（虚影替身）逐玩家状态探针（mode/phase/alpha/相机距离/相机因子/锚点/世界高/缩放/部件数）", DdPhantom);
                // ---------------- 切片十a：M7-05 shader 探针 + 透明/rim 选型（只读） ----------------
                RegisterReadOnly("dd_shaderprobe", "DouluoDalu：shader 探针——枚举已加载 shader + Shader.Find 候选 + 透明/rim 选型（结构化 [ShaderProbe] 日志，bridge 可读）", DdShaderProbe);
                // ---------------- 工单 03：M4 真身动画驱动黑盒探针（只读） ----------------
                RegisterReadOnly("dd_trueanim", "DouluoDalu：真身动画驱动诊断 [dump|mb|src|trigger <name>|events]", DdTrueAnim);
                // ---------------- 工单 09：M3 端内回归黑盒探针（只读查看用 RegisterReadOnly，改变世界/模拟行为用 RegisterAdminCheat） ----------------
                RegisterReadOnly("dd_shieldbar", "DouluoDalu：只读查看原版血条金黄 ShieldHP 覆盖层显隐/宽度/文本", DdShieldBar);
                RegisterReadOnly("dd_hover", "DouluoDalu：dd_hover [real|otherOwner|otherOccupy] 查看最近地面魂环/魂骨真实悬停或合成三态", DdHover);
                RegisterReadOnly("dd_absorbstate", "DouluoDalu：只读查看两段式吸收状态机阶段/占用锁/回合", DdAbsorbState);
                RegisterAdminCheat("dd_absorbpress", "DouluoDalu：模拟一次吸收键按下（走真实 HandleAbsorbKeyPress）", DdAbsorbPress);
                RegisterAdminCheat("dd_absorbcancel", "DouluoDalu：模拟取消/超距打断吸收（走真实 TickAbsorbMachine 强制中断）", DdAbsorbCancel);
                RegisterAdminCheat("dd_modaltest", "DouluoDalu：dd_modaltest [open|esc|status|clean] 打开警示弹窗、模拟 Esc 触发 Menu.Show() 验证阻断与关闭栈顶、或只读查询/清理模态栈与菜单状态", DdModalTest);
                RegisterReadOnly("dd_orbit", "DouluoDalu：只读查看身周魂环三段式演出时间轴状态（elapsed/高度/半径/点亮/偏航）", DdOrbit);
                RegisterReadOnly("dd_lootinfo", "DouluoDalu：查看附近地面唯一掉落物的归属保护/占用锁/消散状态", DdLootInfo);
                RegisterAdminCheat("dd_packageground", "DouluoDalu：对最近地面魂环尝试容器封装（测试聚环瓶/储环器优先级）", DdPackageGround);
                RegisterAdminCheat("dd_setdespawn", "DouluoDalu：dd_setdespawn <sec> 临时调整地面魂环自动消散秒数", DdSetDespawn);
                RegisterReadOnly("dd_altarcheck", "DouluoDalu：只读查验天然觉醒祭坛、StartTemple 位置与地图标点", DdAltarCheck);
                RegisterReadOnly("dd_rerollcheck", "DouluoDalu：只读查验洗练环数/木石校验与热键配置值（不扣材料）", DdRerollCheck);
                RegisterReadOnly("dd_panelfocus", "DouluoDalu：只读探针——觉醒面板开关态/EventSystem 与输入模块/光标锁定/canvas 层序/各按钮中心射线首命中（不触发任何回调）", DdPanelFocus);
                RegisterReadOnly("dd_uiprobe", "DouluoDalu：只读探针——17 面板键的 present/built/shown/stacked/cfg/sort/root/scr 面板行 + 元素键解析 + 层序/生命周期/元素计数对账（不触发任何回调）", DdUiProbe);
                RegisterAdminCheat("dd_dropdowndiag", "DouluoDalu：只读诊断——魂技工坊下拉浮层：trigger 实例 ID / 浮层与 backdrop 开关态 / 自上次读取以来 Close-Open 调用次数与末次帧号（读后清零，不改任何状态）", DdDropdownDiag);
                // [r38 临时调试钩子 — 验证后必删] 端内换皮回归：合成输入被环境吞掉，用反射直开独立面板
                RegisterAdminCheat("dd_panelclick", "DouluoDalu：测试用（非只读）——dd_panelclick <card0|card1|card2|reroll|confirm|cancel|result|close> 用 ExecuteEvents 向指定按钮合成一次点击，区分输入链路断与回调断", DdPanelClick);
                RegisterAdminCheat("dd_awakenpanel", "DouluoDalu：测试用（非只读）——无需祭坛直接打开觉醒面板，以玩家位置为锚点并禁用离坛自动关闭（阵亡/Esc/关闭仍生效）", DdAwakenPanel);
                RegisterReadOnly("dd_skillcalc", "DouluoDalu：dd_skillcalc <dmg_scale> [year=1000] [coeff=1] 试算当前武魂魂技伤害", DdSkillCalc);
                RegisterAdminCheat("dd_equip", "DouluoDalu：dd_equip <prefab|soulbound> 穿戴/手持背包物品（走原版 EquipItem 门禁，测试用）", DdEquip);
                RegisterAdminCheat("dd_unequip", "DouluoDalu：dd_unequip <prefab|soulbound|all> 卸下当前装备到背包（不删除，测试用）", DdUnequip);
                RegisterAdminCheat("dd_w16test", "DouluoDalu：dd_w16test [wood] [stone] [iron] 端内验证建造省材实耗记账与拆毁等量返还", DdW16Test);
                RegisterAdminCheat("dd_w16ally", "DouluoDalu：dd_w16ally [wood] [stone] [iron] 注入模拟队友省材 buff 验证非 W16 玩家建造真实减料（离线断链探针）", DdW16AllyTest);
                RegisterAdminCheat("dd_primitive", "DouluoDalu：dd_primitive <targeting> <target_params|-> <delivery> <delivery_params|-> <payloads> [handler] 执行一条原语计划", DdPrimitive);
                RegisterReadOnly("dd_testyear", "DouluoDalu：dd_testyear <biome> [count] [prefab] 采样普通/精英年份最小最大值区间（带 prefab 时按怪种锚点合并）", DdTestYear);
                RegisterReadOnly("dd_bonewallprobe", "DouluoDalu：只读射线探针验证骨墙 Collider 碰撞阻挡与 layer", DdBoneWallProbe);
                RegisterAdminCheat("dd_bonewallhit", "DouluoDalu：dd_bonewallhit <dmg> 构造真实 HitData 走 Destructible.Damage 验证骨墙可被击破", DdBoneWallHit);
                RegisterReadOnly("dd_w22probe", "DouluoDalu：只读探测 W22 灵肴鼎持杯/格挡门禁状态", DdW22Probe);
                RegisterAdminCheat("dd_attack", "DouluoDalu：真实调用 StartAttack 验证 W22 酒杯禁平砍门禁", DdAttack);
                RegisterReadOnly("dd_foodinfo", "DouluoDalu：dd_foodinfo [recipeId] 只读汇总魂肴双轨/占栏/卖价/保质期/独立冷却/蜜酒互斥/食物栏", DdFoodInfo);
                RegisterAdminCheat("dd_fooduse", "DouluoDalu：dd_fooduse <recipeId> 走真实 Player.ConsumeItem 食用魂肴", DdFoodUse);
                RegisterAdminCheat("dd_fooddrop", "DouluoDalu：dd_fooddrop <recipeId> [n] 走真实 DropItem 丢地分享魂肴", DdFoodDrop);
                RegisterAdminCheat("dd_foodpickup", "DouluoDalu：dd_foodpickup <recipeId> 拾取最近地面魂肴（丢地分享验证）", DdFoodPickup);
                RegisterAdminCheat("dd_foodage", "DouluoDalu：dd_foodage <recipeId> <seconds> 回拨魂肴出生时刻验世界时间保质期过期拦截", DdFoodAge);
                RegisterAdminCheat("dd_foodmead", "DouluoDalu：dd_foodmead [prefab] 饮用一瓶原版蜜酒验证与特饮双向互斥", DdFoodMead);
                RegisterAdminCheat("dd_clearfood", "DouluoDalu：dd_clearfood 清空食物栏/魂肴 active-meals/炖菜魂力抗性（测试隔离用）", DdClearFood);
                RegisterReadOnly("dd_quickbar", "DouluoDalu：只读探针食物/箭矢快捷栏 6 槽现状 + 选中箭槽 + 容器持久化串（放入/吃/切箭/数量/持久化回归断言用）", DdQuickbar);
                RegisterReadOnly("dd_shockstatus", "DouluoDalu：查看灵魂震荡会话轮次/来源与玩家生死状态", DdShockStatus);
                RegisterAdminCheat("dd_respawn", "DouluoDalu：死亡后干净复活（走 Game.RequestRespawn 原版管道）", DdRespawn);
                RegisterAdminCheat("dd_trimrings", "DouluoDalu：dd_trimrings <n> 裁剪超出测试数的魂环并同步上限（测试回归收尾用）", DdTrimRings);
                // ---------------- 工单 09：自绘图标解析表与 ObjectDB 图标扫描（只读） ----------------
                RegisterReadOnly("dd_icons", "DouluoDalu：自绘图标清单解析表（键数以 IconCatalog 为准）+ ObjectDB 本 mod 物品图标扫描（dd_icons [probe <key>]）", DdIcons);
                // ---------------- 探针波 A（高 ROI 子集）：定义库 / 开关态 / 施法队列 / 施放态 / 词缀采样（全只读） ----------------
                RegisterReadOnly("dd_skilldef", "DouluoDalu：dd_skilldef [id] 只读输出运行时定义库单条定义（JSON 全文 + 关键子键展平；无参列全部 id）", DdSkillDef);
                RegisterReadOnly("dd_togglestate", "DouluoDalu：只读输出开关技在册状态（states= + skillId/order/onSeconds/activatedAt/cdRemaining/drainChargedSeconds）+ 最近退出记录 lastExit", DdToggleState);
                RegisterReadOnly("dd_caststate", "DouluoDalu：只读输出最近一次施放结果（reportSerial/lastFailure/lastCastOk/segment/planDigest）", DdCastState);
                RegisterReadOnly("dd_affixstat", "DouluoDalu：dd_affixstat <year> <n> [elite] 采样词缀条数区间（min/max/avg + 逐只值）", DdAffixStat);
                RegisterAdminCheat("dd_bonedrop", "DouluoDalu：dd_bonedrop <部位> [年份] 把背包魂骨丢到脚前（走原版 Player.DropItem，等价 UI 拖出丢地）", DdBoneDrop);
                RegisterAdminCheat("dd_bonepick", "DouluoDalu：dd_bonepick [部位] [年份] [半径] 拾取最近地面魂骨（走原版 ItemDrop.Interact，等价对准按 E）", DdBonePick);
                RegisterAdminCheat("dd_bonestore", "DouluoDalu：dd_bonestore <in|out> <部位> [年份] [#箱序号] 魂骨背包↔最近容器（走原版 Inventory.MoveItemToThis，等价点击移动）", DdBoneStore);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("Console command registration failed: " + e.Message);
            }
        }

        private static void DdState(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var s = SoulState.Ensure(p);
            // 超限强吸溢出波：只剩“溢出年份→魂力上限”的加成读数（仅 >0 时追加，避免噪声）——
            // 端内验证时需要能一眼区分“溢出加成生效”与“只靠基础/魂骨/Buff”。
            string overflowNote = s.RingOverflowSpiritFlat > 0f
                ? " 溢出+" + s.RingOverflowSpiritFlat.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
                : "";
            t.AddString(string.Format(
                "dd: {0} Lv.{1}  经验 {2:0}/{3:0}  魂环 {4}/{10}  上限Lv.{5}  可吸魂环≤{6:0}年（第{7}环）  魂力 {8:0}/{9:0}{14}  武魂 {11}（{12}）契合{13:0.#}%",
                SoulState.Title(s.Level), s.Level, s.Exp, SoulMath.Need(s.Level), s.RingsAbsorbed,
                s.LevelCap, s.AbsorbCapWithBonus, s.AbsorbSlot, s.Spirit, s.SpiritMax,
                SkillSlotRules.MaxSlots, s.SoulName,
                s.IsAwakened ? s.SoulCategory : "none", s.Mastery, overflowNote));
            t.AddString("dd: [Coop] " + CoopSyncManager.NetworkStatusLine());
        }

        private static void DdAwaken(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            string cat = args.Length > 1 ? args.Args[1] : "random";
            var s = SoulState.Ensure(p);
            var def = s.Awaken(cat);
            if (def != null) t.AddString("dd: 觉醒 -> " + def.Id + " " + def.Name + " (" + def.Category + ")");
        }

        private static void DdReroll(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            string cat = args.Length > 1 ? args.Args[1] : "random";
            var s = SoulState.Ensure(p);
            bool ok = s.Reroll(cat);
            t.AddString(ok ? "dd: 洗练 -> " + s.SoulId + " " + s.SoulName + " 契合" + s.Mastery.ToString("0.#") : "dd: 洗练失败（材料不足）");
        }

        private static void DdMastery(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            float v = args.TryParameterFloat(1, 0f);
            var s = SoulState.Ensure(p);
            s.Mastery = Mathf.Clamp(v, 0f, 100f);
            s.Save();
            t.AddString("dd: 契合度 = " + s.Mastery.ToString("0.#"));
        }

        // 单 C2：精调（魂力投入）临时入口 —— C3 面板做好后可直接保留（调试/回归探针用）。
        // 规则单源：上限/倍率/消耗算术在 Core TuneInvestmentRules，条件闸（脱战+Rested+契合 100%）与落盘在
        // TuneInvestmentRuntime；本方法只负责「参数 → 调用 → 回显」，禁在此另算一份系数。
        // 两段口径（2026-12-07）：<效果段> 必填，[CD段] 缺省 = 不改 CD 段；`reset` = 两段一起归零。
        // P1：效果段的含义按技能类型走（伤害/距离/治疗量，未支持类型不生效），命令只负责转交，不解释类型。
        private static void DdTune(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var s = SoulState.Ensure(p);
            string sub = args.Length > 1 ? (args.Args[1] ?? "").Trim() : "";
            if (sub.Length == 0)
            {
                t.AddString("dd: 用法 dd_tune <技能id> <效果段> [CD段] ｜ dd_tune <技能id> reset ｜ dd_tune list（效果段：伤害技=伤害 / 位移技=距离 / 治疗技=治疗量；脱战 + Rested + 契合度 100% 才能改）");
                return;
            }
            if (string.Equals(sub, "list", StringComparison.OrdinalIgnoreCase)) { DdTuneList(t, s); return; }
            if (args.Length < 3) { t.AddString("dd: 缺少投入数值：dd_tune " + sub + " <效果段> [CD段]"); return; }

            string message;
            string raw = (args.Args[2] ?? "").Trim();
            if (string.Equals(raw, "reset", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length > 3) { t.AddString("dd: reset 不接受额外参数（两段一起归零）"); return; }
                bool r = TuneInvestmentRuntime.TryReset(s, p, sub, out message);
                t.AddString((r ? "dd: " : "dd: 拒绝 —— ") + message);
                return;
            }

            int damage = args.TryParameterInt(2, -1);
            if (damage < 0) { t.AddString("dd: 效果段必须是 ≥0 的整数魂力"); return; }
            if (!TuneInvestmentRuntime.TrySetDamage(s, p, sub, damage, out message))
            {
                t.AddString("dd: 拒绝 —— " + message);
                return;
            }
            t.AddString("dd: " + message);

            if (args.Length < 4) return;   // 没给 CD 段 ⇒ 不改它（只有效果段生效）
            int cooldown = args.TryParameterInt(3, -1);
            if (cooldown < 0) { t.AddString("dd: CD 段必须是 ≥0 的整数魂力（效果段已写入）"); return; }
            if (!TuneInvestmentRuntime.TrySetCooldown(s, p, sub, cooldown, out message))
            {
                t.AddString("dd: CD 段拒绝 —— " + message + "（效果段已写入）");
                return;
            }
            t.AddString("dd: " + message);
        }

        // 只读回显：存储值（存档原文）与有效值（按当前环年份/魂力上限再钳）分开列，便于端内对照钳制是否生效。
        // 两段口径：存储/有效/上限都按「效果段 / CD 段」成对输出。
        private static void DdTuneList(Terminal t, SoulState s)
        {
            var p = Player.m_localPlayer;
            t.AddString("dd: 精调表「" + (string.IsNullOrEmpty(s.TuneTable) ? "空" : s.TuneTable) + "」"
                + " 魂力 " + s.Spirit.ToString("0") + "/" + s.SpiritMax.ToString("0")
                + " 契合 " + s.Mastery.ToString("0.#") + "%"
                + " 脱战=" + PassiveRuntime.IsOutOfCombat(p, s)
                + " Rested=" + TuneInvestmentRuntime.IsRested(p));

            var learned = SkillSystem.ParseLearned(s.LearnedSkills);
            if (learned.Count == 0) { t.AddString("dd: 尚无魂技"); return; }

            // 存储列只看存档原文（不经 learned/tunable 过滤），才能把「脏条目」如实报出来；
            // 有效列走运行时单口（已过滤 + 已按当前环年份/魂力上限再钳）。
            var rawTable = TuneInvestmentRules.ParseTable(s.TuneTable);
            int total = 0;
            for (int i = 0; i < learned.Count; i++)
            {
                var k = learned[i];
                TuneEntry storedEntry = TuneInvestmentRules.Get(rawTable, k.SkillId);
                if (!TuneInvestmentRuntime.IsTunable(k))
                {
                    t.AddString("dd: 槽" + k.Slot + " 「" + k.DisplayName + "」[" + k.SkillId + "] 不可精调（被动/真身）"
                        + (!storedEntry.IsEmpty ? " —— 存档里有 " + storedEntry.Damage + "/" + storedEntry.Cooldown + " 点脏条目，下次清理丢弃" : ""));
                    continue;
                }
                int year = TuneInvestmentRuntime.RingYearOf(s, k);
                int maxDamage = TuneInvestmentRuntime.MaxDamageInvestable(s, k);
                int maxCooldown = TuneInvestmentRuntime.MaxCooldownInvestable(s, k);
                TuneEntry eff = TuneInvestmentRuntime.EntryOf(s, k);
                total += eff.Total;
                // P1：类型列（效果段对伤害/位移/治疗/未支持，词表单源 Core.KindLabel）—— 端内验证分类用。
                TuneSkillKind kind = TuneInvestmentRuntime.KindOf(k);
                t.AddString("dd: 槽" + k.Slot + " 「" + k.DisplayName + "」[" + k.SkillId + "]"
                    + " kind=" + TuneInvestmentRules.KindLabel(kind)
                    + " " + TuneInvestmentRules.RingLabel(year) + " 系数" + ArchetypeRules.RingYearCoefficient(year).ToString("0.000")
                    + " 上限" + maxDamage + "/" + maxCooldown
                    + " 存储" + storedEntry.Damage + "/" + storedEntry.Cooldown
                    + " 有效" + eff.Damage + "/" + eff.Cooldown
                    + " → 效果×" + TuneInvestmentRules.DamageMultiplier(eff.Damage).ToString("0.000")
                    + (TuneInvestmentRules.HasEffectSegment(kind) ? "" : "（效果段不生效）")
                    + " CD×" + TuneInvestmentRules.CooldownMultiplier(eff.Cooldown).ToString("0.000")
                    + " 单发魂力+" + eff.Total);
            }
            t.AddString("dd: 合计有效投入 " + total + " 点（每个技能的单发魂力 = 自己的基础消耗 + 自己两段之和）");

            // 没有对应已学技能的残留条目（孤儿）：读侧已不让它生效，这里只如实列出，便于端内看清理时机。
            string orphans = "";
            foreach (var kv in rawTable)
            {
                if (TuneInvestmentRuntime.FindLearned(s, kv.Key) != null) continue;
                orphans += (orphans.Length > 0 ? "," : "") + kv.Key + ":" + kv.Value.Damage + ":" + kv.Value.Cooldown;
            }
            if (orphans.Length > 0) t.AddString("dd: 孤儿条目（不生效，下次读档/吸环/换魂/洗练自动清）：" + orphans);
        }

        private static void DdXp(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            float amount = args.TryParameterFloat(1, 5000f);
            var s = SoulState.Ensure(p);
            s.AddExp(amount);
            t.AddString("dd: +" + amount + " 经验 -> " + s.Level + " 级");
        }

        private static void DdAbsorb(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            int year = args.TryParameterInt(1, 500);
            var s = SoulState.Ensure(p);
            // 如实回报：DebugAbsorbRing 有三道闸（只读/满环/震荡中），被拒时不得静默无输出
            //（等级闸波 advisory①：震荡中 dd_absorb 必须可见地被拒，否则调试会误以为已生效）
            if (!s.DebugAbsorbRing(year))
            {
                t.AddString("dd: 吸收被拒（原因见屏幕提示：只读保护 / 魂环槽已满 / 灵魂震荡中）");
            }
        }

        private static void DdSelfTest(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            SelfTest.Run();
            t.AddString("dd: 自检完成，结果见 BepInEx 日志 [SelfTest]");
        }

        private static void DdHud(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (DouluoHud.Instance == null)
            {
                t.AddString("dd: HUD 未创建");
            }
            else
            {
                t.AddString("dd: HUD 已创建，visible=" + DouluoHud.Instance.IsVisible);
            }
            // 探针波 B（§七#7 HUD 一位小数）：原两行逐字保留，只追加槽位渲染文本快照。
            DdHudSlots(args);
        }

        // 探针波 B：槽位渲染文本快照（只读）。状态与冷却文本一律调 Core HudViewModel.ComputeSlot
        // （一位小数等格式化单源，禁探针自拼）；输入装配镜像 DouluoHud.RefreshSkills 的**非真身**分支，
        // 真身期/真身槽（slot7）显式标 state=truebody 而不伪装成普通槽（倒计时文本归真身面板既有判据）。
        private static void DdHudSlots(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: hud slots=none 原因=不在世界中"); return; }
            var soul = SoulState.Ensure(p);
            var learned = SkillSystem.ParseLearned(soul.LearnedSkills);
            bool soulActive = soul.IsAwakened && SkillSystem.IsSoulActive(soul, p);
            float cdrPct = DdBuffs.Get(soul, StatusStat.CooldownPct);
            float spirit = soul.Spirit;
            bool trueBody = TrueBodyInput.IsActive;
            t.AddString("dd: hud slots=" + SkillSlotRules.MaxSlots + " truebody=" + (trueBody ? "1" : "0"));
            for (int slot = 1; slot <= SkillSlotRules.MaxSlots; slot++)
            {
                LearnedSkill found = null;
                for (int k = 0; k < learned.Count; k++)
                {
                    if (learned[k].Slot == slot) { found = learned[k]; break; }
                }
                // G44 层 1：HUD 与 Cast 同源走槽重绑解析（与 RefreshSkills 同一单源，防「槽显示 A、按下去放 B」）
                if (found != null && SkillSlotRebindRuntime.TryResolve(soul, slot, out LearnedSkill rebound))
                {
                    found = rebound;
                }
                if (trueBody || (found != null && SkillSlotRules.IsTrueBodySlot(slot, found.Type)))
                {
                    t.AddString("dd: hud slot=" + slot + " state=truebody cdText=none");
                    continue;
                }
                var input = new HudSkillSlotInput
                {
                    Slot = slot,
                    KeyLabel = SkillSystem.KeyForSlot(slot)
                };
                // 探针波 B 微补（J-1）：输入装配与 HUD 渲染**同一单源**（HudSlotInputBuilder），
                // 探针只负责取值 + 打印 view（格式化仍 100% 走 Core HudViewModel.ComputeSlot）。
                HudSlotInputBuilder.FillNormalSlot(input, soul, found, soulActive, cdrPct, spirit);
                var view = HudViewModel.ComputeSlot(input);
                t.AddString("dd: hud slot=" + slot
                    + " state=" + view.State
                    + " name=" + ProbeFormatRules.NoneIfEmpty(view.SkillName)
                    + " cdText=" + ProbeFormatRules.NoneIfEmpty(view.CooldownText)
                    + " cdFill=" + ProbeFormatRules.TwoDecimals(view.CooldownFill)
                    + " rem=" + ProbeFormatRules.TwoDecimals(input.RemainingCd));
            }
        }

        private static void DdGive(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            if (args.Length < 2) { t.AddString("dd: 用法 dd_give <物品> [数量]"); return; }
            string name = args.Args[1];
            int amount = args.TryParameterInt(2, 1);
            if (amount <= 0) { t.AddString("dd: 数量必须 > 0"); return; }
            try
            {
                var prefab = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab(name) : null;
                if (prefab == null)
                {
                    t.AddString("dd: 无法添加 " + name + "（未找到物品）");
                    return;
                }
                var inv = p.GetInventory();
                if (inv == null || !inv.CanAddItem(prefab, amount))
                {
                    t.AddString("dd: 无法添加 " + name + "（背包空间不足）");
                    return;
                }
                var item = inv.AddItem(name, amount, 1, 0, 0L, "dd", new Vector2i(-1, -1), true, true, false);
                t.AddString(item != null ? ("dd: 获得 " + name + " ×" + amount) : ("dd: 无法添加 " + name));
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[dd_give] 给予失败: " + e.Message); t.AddString("dd: 给予失败 " + e.Message); }
        }

        private static void DdRing(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            int year = args.TryParameterInt(1, 423);
            try
            {
                var inv = p.GetInventory();
                var item = inv.AddItem(JotunnItems.ItemPrefabName(false), 1, 1, 0, 0L, "dd", true, true);
                if (item == null) item = inv.AddItem("Amber", 1, 1, 0, 0L, "dd", true, true);
                if (item == null) { t.AddString("dd: 背包已满"); return; }
                SoulSaveCodec.WriteRingItemData(item.m_customData, year, "");
                SoulRing.TryRebuildItemVisual(item); // 视觉定制单源（名字/图标），与载入路径同一函数
                t.AddString("dd: 获得 " + year + " 年魂环");
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[dd_ring] 生成魂环失败: " + e.Message); t.AddString("dd: 生成魂环失败 " + e.Message); }
        }

        private static void DdAbsorbRing(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var s = SoulState.Ensure(p);
            string mode = args.Length > 1 ? args.Args[1] : "";
            var ring = SoulRing.FindRing(p);
            var ground = SoulRing.FindNearestGroundRing(p.transform.position, 8f);
            var bone = SkillSystem.FindBone(p);

            if (mode == "bone" && bone != null)
            {
                string msgB;
                bool okB = SkillSystem.AbsorbBone(s, bone, out msgB);
                t.AddString(okB ? ("dd: " + msgB + "（当前 " + SoulBone.Parse(s.Bones).Count + "/6）") : ("dd: " + msgB));
                return;
            }
            if (mode == "ground" && ground != null)
            {
                int yr = SoulRing.RingYear(ground.m_itemData);
                // 统一占用锁契约（工单 03）：AbsorbGroundDrop 内部已 TryBeginOccupy + WriteLootState；
                // 震荡会话持有 s_shockGroundDrop / s_shockGroundPeerId，完成/中断即释放并写回 ZDO。
                bool okG = SoulRing.AbsorbGroundDrop(p, s, ground);
                t.AddString(okG
                    ? (SoulRing.IsShocking
                        ? GroundShockReport(ground, yr)
                        : ("dd: 吸收地面魂环 " + yr + " 年 -> 第" + s.RingsAbsorbed + "环"))
                    : "dd: 地面魂环吸收失败");
                return;
            }

            if (ring != null)
            {
                int year = SoulRing.RingYear(ring);
                bool ok = SoulRing.Absorb(p, s, ring);
                t.AddString(ok
                    ? (SoulRing.IsShocking
                        ? ("dd: " + year + " 年魂环越级 → 已开始 4 轮灵魂震荡（扛过才吸收）")
                        : ("dd: 吸收 " + year + " 年魂环成功 -> 第" + s.RingsAbsorbed + "环"))
                    : ("dd: 吸收失败（年份 " + year + "）"));
                return;
            }
            if (ground != null)
            {
                int yr = SoulRing.RingYear(ground.m_itemData);
                bool ok = SoulRing.AbsorbGroundDrop(p, s, ground);
                t.AddString(ok
                    ? (SoulRing.IsShocking
                        ? GroundShockReport(ground, yr)
                        : ("dd: 吸收地面魂环 " + yr + " 年 -> 第" + s.RingsAbsorbed + "环"))
                    : "dd: 地面魂环吸收失败");
                return;
            }
            if (bone != null)
            {
                string msg;
                bool ok = SkillSystem.AbsorbBone(s, bone, out msg);
                t.AddString(ok ? ("dd: " + msg + "（当前 " + SoulBone.Parse(s.Bones).Count + "/6）") : ("dd: " + msg));
                return;
            }
            t.AddString("dd: 背包/附近没有魂环或魂骨");
        }

        // 地面震荡启动后的统一占用锁报告（工单 03）：occ=1 证明已挂锁（回归断言与悬停文本共用契约）
        private static string GroundShockReport(ItemDrop ground, int year)
        {
            string occ = "occ=0";
            try
            {
                var sm = SoulRing.ReadLootState(ground);
                if (sm.OccupiedByPeerId != 0L) occ = "occ=1";
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] ground shock occ report failed: " + e.Message);
            }
            return "dd: 地面魂环 " + year + " 年越级 → 已开始 4 轮灵魂震荡（扛过才吸收） " + occ;
        }

        private static void DdUnequipBone(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            if (args.Length < 2) { t.AddString("dd: 用法 dd_unequipbone head"); return; }
            var s = SoulState.Ensure(p);
            string slot = args.Args[1];
            string msg;
            bool ok = SoulBone.Unequip(s, slot, out msg);
            float cd = SoulBone.SlotCooldown(slot);
            if (ok)
            {
                t.AddString("dd: " + msg + "，剩余 " + SoulBone.Parse(s.Bones).Count + "/6，锁定 " + cd.ToString("0.0") + " 秒");
            }
            else
            {
                t.AddString("dd: " + (string.IsNullOrEmpty(msg) ? (slot + " 槽位没有魂骨") : msg));
            }
        }

        private static void DdVanillaBuffs(Terminal.ConsoleEventArgs args)        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            try
            {
                var sem = p.GetSEMan();
                var list = sem != null ? sem.GetStatusEffects() : null;
                if (list == null || list.Count == 0) { t.AddString("dd: 当前没有状态效果"); return; }
                for (int i = 0; i < list.Count; i++)
                {
                    var se = list[i];
                    if (se == null) continue;
                    t.AddString("dd: 状态 " + se.name + " (" + se.m_name + ") ttl=" + se.m_ttl.ToString("0.0"));
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[dd_vanillabuffs] 读取状态失败: " + e.Message); t.AddString("dd: 读取状态失败 " + e.Message); }
        }

        private static void DdYearStat(Terminal.ConsoleEventArgs args)        {
            var t = args.Context;
            string name = args.Length > 1 ? args.Args[1] : "Meadows";
            int n = 1000;
            if (args.Length > 2) int.TryParse(args.Args[2], out n);
            if (n <= 0) n = 1000;
            Heightmap.Biome biome;
            if (!Enum.TryParse<Heightmap.Biome>(name, true, out biome)) { t.AddString("dd: 未知地区 " + name); return; }
            int emin, emax;
            var range = MonsterYear.Range(biome, out emin, out emax);
            var years = new List<int>();
            int eliteCount = 0;
            for (int i = 0; i < n; i++)
            {
                bool elite;
                int y = MonsterYear.RollYear(biome, out elite);
                years.Add(y);
                if (elite) eliteCount++;
            }
            years.Sort();
            float sum = 0f;
            for (int i = 0; i < years.Count; i++) sum += years[i];
            t.AddString("dd: " + name + " 区间 " + range[0] + "-" + range[1] + "（精英 " + emin + "-" + emax + "） 偏移 " + DouluoPlugin.CfgYearSkew.Value.ToString("0.0"));
            t.AddString("dd: 样本 " + n + " 精英 " + eliteCount + " (" + (100f * eliteCount / n).ToString("0.0") + "%)");
            t.AddString("dd: 最小 " + years[0] + " p10 " + years[(int)(n * 0.1f)] + " 中位 " + years[n / 2] + " p90 " + years[(int)(n * 0.9f)] + " 最大 " + years[n - 1] + " 平均 " + (sum / n).ToString("0"));
            int low = 0, high = 0;
            int mid = (range[0] + range[1]) / 2;
            for (int i = 0; i < years.Count; i++) { if (years[i] <= mid) low++; else high++; }
            t.AddString("dd: 低于区间中点 " + low + " 只 / 高于 " + high + " 只");
        }

        // dd_clearskills：清空已学魂技（测试 9 主/9 被等极端情况）
        private static void DdClearSkills(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var s = SoulState.Ensure(p);
            s.LearnedSkills = "";
            s.Cooldowns.Clear();
            s.RefreshPassiveBonus();
            s.Save();
            t.AddString("dd: 已清空魂技（0/" + SkillSlotRules.MaxSlots + "）");
        }

        private static void DdLearnSkill(Terminal.ConsoleEventArgs args)        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            int n = args.TryParameterInt(1, 5);
            if (n <= 0) n = 5;
            string force = args.Length > 2 ? args.Args[2] : null;
            if (force != "active" && force != "passive") force = null;
            string affix = args.Length > 3 ? args.Args[3] : "";   // 词缀 id（flame/frost/thunder/poison）
            var soul = SoulState.Ensure(p);
            if (!soul.IsAwakened) { t.AddString("dd: 尚未觉醒武魂"); return; }
            var got = new List<string>();
            for (int i = 0; i < n; i++)
            {
                if (SkillSystem.ParseLearned(soul.LearnedSkills).Count >= SkillSystem.MaxSkills) break;
                var s = SkillSystem.GrantFromRing(soul, affix, force);
                if (s == null) break;
                var r = SkillSystem.Resolve(s);
                // 只有 passive 行才有 `passive_skill_defs.csv` 的 effects；truebody（槽7 真身）无被动行，不附加成标签
                string bonusType = s.Type == "passive" ? DescribePassiveBonus(s, affix) : "";
                got.Add(s.Type + "「" + r.DisplayName + "」[" + r.School + "/" + r.EffectId
                    + (string.IsNullOrEmpty(s.Element) ? "" : "/" + s.Element)
                    + (string.IsNullOrEmpty(bonusType) ? "" : "/" + bonusType) + "#" + s.AffixCount + "]");
            }
            soul.Save(); t.AddString("dd: 本轮学会 " + got.Count + " 个：" + string.Join("，", got.ToArray()));
            t.AddString("dd: 魂技位 " + soul.ActiveSkillCount + " 主动 / " + soul.PassiveSkillCount + " 被动（合计上限 " + SkillSystem.MaxSkills + "）"
                + " → 生命+" + DdBuffs.GetPassive(soul, StatusStat.MaxHpPct).ToString("0.0") + "% 伤害+" + DdBuffs.GetPassive(soul, StatusStat.DamagePct).ToString("0.0") + "% 全抗+" + DdBuffs.GetPassive(soul, StatusStat.ResAllPct).ToString("0.0") + "%"
                    + " 冰抗+" + DdBuffs.GetPassive(soul, StatusStat.FrostResPct).ToString("0.0") + "% 火抗+" + DdBuffs.GetPassive(soul, StatusStat.FireResPct).ToString("0.0") + "%"
                    + " 雷抗+" + DdBuffs.GetPassive(soul, StatusStat.LightningResPct).ToString("0.0") + "% 毒抗+" + DdBuffs.GetPassive(soul, StatusStat.PoisonResPct).ToString("0.0") + "%"
                    + " 魂力+" + DdBuffs.GetPassive(soul, StatusStat.SpiritMaxFlat).ToString("0") + " 吸血+" + DdBuffs.GetPassive(soul, StatusStat.LifestealPct).ToString("0.0") + "%");
        }

        /// <summary>
        /// 被动加成展示（展示层归一）：读 `passive_skill_defs.csv` 的真实 `effects` 首键（如 `hp_max_pct` / `damage_pct`），
        /// 多维度时追加 `+N`；缺行或无 effects 时退回旧「词缀 id → 加成类型」标签并标 `旧:`——
        /// 旧映射只看传入词缀（`Affix.PassiveBonusOf`）、不看该行真实效果，仅作参考不可当真。
        /// </summary>
        private static string DescribePassiveBonus(LearnedSkill skill, string affixCsv)
        {
            PassiveSkillRowV2 row;
            if (skill != null && PassiveRuntime.TryGetRow(skill, out row) && row != null
                && row.Effects != null && !row.Effects.IsEmpty)
            {
                var keys = new List<string>(row.Effects.Keys);
                if (keys.Count > 0)
                {
                    return keys.Count > 1 ? keys[0] + "+" + (keys.Count - 1) : keys[0];
                }
            }
            string legacy = Affix.PassiveBonusOf(affixCsv);
            return legacy.Length > 0 ? "旧:" + legacy : "";
        }

        private static void DdClearInv(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var inv = p.GetInventory();
            var items = new System.Collections.Generic.List<ItemDrop.ItemData>(inv.GetAllItems());
            int n = 0;
            foreach (var it in items)
            {
                if (it == null) continue;
                if (it.m_customData != null && it.m_customData.ContainsKey("dd_soulbound")) continue;
                try { inv.RemoveItem(it, it.m_stack); n++; } catch { }
            }
            t.AddString("dd: 已清空 " + n + " 件物品（保留武魂装备）");
        }

        private static void DdBeastForm(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var s = SoulState.Ensure(p);
            string sub = args.Length > 1 ? (args.Args[1] ?? "").Trim().ToLowerInvariant() : "toggle";
            switch (sub)
            {
                case "status":
                    break;
                case "on":
                    // 卫生债⑩：on 与 U 键同走 Toggle 门禁（InCooldown 拒绝+提示），不再直调 Enter 绕过双向 CD。
                    if (!BeastForm.Active)
                    {
                        BeastForm.Toggle(p, s);
                    }
                    break;
                case "off":
                    // 卫生债⑩：off 与 U 键同走 Toggle 门禁（InCooldown 拒绝+提示），不再直调 Exit 绕过双向 CD。
                    if (BeastForm.Active)
                    {
                        BeastForm.Toggle(p, s);
                    }
                    break;
                case "toggle":
                case "":
                    BeastForm.Toggle(p, s);
                    break;
                default:
                    t.AddString("dd: 用法 dd_beastform [on|off|status|toggle]");
                    return;
            }
            // 下面这处 `BeastForm.EndsAt - Time.time` 内联式是**终端显示专用**（只给 dd_beastform 打印剩余秒数），
            // 勿抄去用于加值重算：重算时长必须走 Core 单源 BeastFormRules.RemainingDuration(EndsAt, now)
            // （永久附体 EndsAt = float.MaxValue 的映射、已到期钳 0 不取负，全部在那边钉住；
            // 点数池清尾波已把宿主重算路径的内联式上提，见 tests/SoulGrowthRulesTests 的
            // SourceLock_BeastRecomputePassesRemainingDurationNotFullDuration）。本处保持原样不改逻辑。
            string remainText = !BeastForm.Active
                ? "0.0s"
                : (BeastForm.EndsAt >= float.MaxValue * 0.5f ? "常驻" : Mathf.Max(0f, BeastForm.EndsAt - Time.time).ToString("0.0") + "s");
            // M4 工单 02 切片 B1：追加逐兽套件探针（kit / 部件数 / 挂点摘要），无附体时 kit=none parts=0 mounts=none
            string kit = BeastMorph.ActiveKitFor(p);
            int partCount = BeastMorph.PartCountFor(p);
            string mounts = BeastMorph.MountSummaryFor(p);
            t.AddString("dd: 附体=" + BeastForm.Active
                + " 剩余=" + remainText
                + " 冷却=" + Mathf.Max(0f, BeastForm.ReadyAt - Time.time).ToString("0.0") + "s"
                + " scale=" + p.transform.localScale.x.ToString("0.00")
                + " kit=" + (string.IsNullOrEmpty(kit) ? "none" : kit)
                + " parts=" + partCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " mounts=" + (string.IsNullOrEmpty(mounts) ? "none" : mounts));
        }

        private static void DdNearest(Terminal.ConsoleEventArgs args)        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            Character best = null;
            float bestDist = float.MaxValue;
            var chars = Character.GetAllCharacters();
            for (int i = 0; i < chars.Count; i++)
            {
                var c = chars[i];
                if (c == null || c is Player || c.IsDead()) continue;
                float d = Vector3.Distance(c.transform.position, p.transform.position);
                if (d < bestDist) { bestDist = d; best = c; }
            }
            if (best == null) { t.AddString("dd: 附近没有怪物"); return; }
            var info = best.GetComponent<DdMonsterInfo>();
            // 探针波 A：追加生物**真实**词缀数据与体型（词缀条数判据 + 精英 ×1.15 体型判据的数据源）。
            // scale 取目标生物 transform.localScale（不是 dd_combatinfo 的玩家体型，两者不得混源）。
            t.AddString("dd: 最近怪物 " + best.m_name + " 距离 " + bestDist.ToString("0.0") + "m "
                + (info != null ? ("年份 " + info.Year + (info.Elite ? "（精英）" : "")) : "年份未初始化")
                + " affixCount=" + ProbeFormatRules.AffixCount(info != null ? info.AffixCsv : null)
                + " affixCsv=" + ProbeFormatRules.AffixCsvText(info != null ? info.AffixCsv : null)
                + " scale=" + ProbeFormatRules.Scale(best.transform.localScale.x));
        }

        private static void DdLabels(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            string near = "-";
            try
            {
                var c = FindNearestMonster(p, 60f);
                if (c != null)
                {
                    var info = c.GetComponent<DdMonsterInfo>();
                    if (info != null && info.Year > 0) near = c.GetHoverName();
                }
            }
            catch { }
            t.AddString("dd: 标签=原版血条(EnemyHud) 开关[魂环]头顶年份标签=" + DouluoPlugin.CfgRingLabels.Value
                + " 最近怪物血条文本=[" + near + "]");
        }

        // 找最近一只带年份的怪物
        private static Character FindNearestMonster(Player p, float maxDist)
        {
            Character best = null;
            float bestD = maxDist;
            try
            {
                var chars = Character.GetAllCharacters();
                Vector3 origin = p.transform.position;
                for (int i = 0; i < chars.Count; i++)
                {
                    var c = chars[i];
                    if (c == null || c is Player || c.IsDead()) continue;
                    var info = c.GetComponent<DdMonsterInfo>();
                    if (info == null || info.Year <= 0) continue;
                    float d = Vector3.Distance(c.transform.position, origin);
                    if (d < bestD) { bestD = d; best = c; }
                }
            }
            catch { }
            return best;
        }

        // dd_bonestate：魂骨状态（已装备 + 背包魂骨）
        private static void DdBoneState(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var s = SoulState.Ensure(p);
            var list = SoulBone.Parse(s.Bones);
            for (int i = 0; i < SoulBone.Slots.Length; i++)
            {
                var b = SoulBone.Get(list, SoulBone.Slots[i]);
                t.AddString("dd: " + SoulBone.SlotNames[i] + " = " + (b == null ? "空" : (b.Year + " 年 生命+" + b.HpPct.ToString("0") + "% 伤害+" + b.DmgPct.ToString("0") + "%" + (string.IsNullOrEmpty(b.Affix) ? "" : " 特殊:" + BoneSpecial.DisplayCsv(b.Affix, b.Year)))));
            }
            t.AddString("dd: 合计 生命+" + SoulBone.TotalHp(list).ToString("0") + "% 伤害+" + SoulBone.TotalDmg(list).ToString("0") + "%");
            // 工单 09：8 种 BoneSpecial 实际生效聚合值（RefreshBoneBonus 与战斗管道同口径，元素四条现为百分比放大+定值追加定值，两者共用同一数值）
            s.RefreshBoneBonus();
            t.AddString(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "dd: boneFx lifesteal={0:0.###} resAll={1:0.###} spirit={2:0.###} move={3:0.###} fire={4:0.###} frost={5:0.###} lightning={6:0.###} poison={7:0.###}",
                s.BoneLifesteal, s.BoneResAll, s.BoneSpiritFlat, s.BoneMovePct, s.BoneFireFlat, s.BoneFrostFlat, s.BoneLightningFlat, s.BonePoisonFlat));
            int n = 0;
            for (int i = 0; i < SoulBone.Slots.Length; i++)
            {
                var inv = SoulBone.InventoryBones(p, SoulBone.Slots[i]);
                if (inv.Count == 0) continue;
                t.AddString("dd: 背包 " + SoulBone.SlotNames[i] + " ×" + inv.Count + " 最好 " + SoulBone.ItemYear(inv[0]) + " 年");
                n += inv.Count;
            }
            t.AddString("dd: 背包魂骨共 " + n + " 颗");
        }

        // dd_fusebone <部位|all>：从背包融合魂骨
        private static void DdRegisterBone(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var s = SoulState.Ensure(p);
            string slot = args.Length > 1 ? args.Args[1] : "all";
            if (slot == "all")
            {
                string msg;
                int n = SoulBone.RegisterAll(p, s, out msg);
                t.AddString("dd: " + msg + "（融合 " + n + " 件）");
                return;
            }
            if (!System.Array.Exists(SoulBone.Slots, delegate (string x) { return x == slot; }))
            {
                t.AddString("dd: 部位用 head/torso/armL/armR/legL/legR 或 all");
                return;
            }
            string m;
            int y = SoulBone.RegisterSlot(p, s, slot, out m);
            t.AddString("dd: " + (string.IsNullOrEmpty(m) ? ("融合 " + SoulBone.SlotName(slot) + " 失败") : m));
        }

        // dd_setyear <年份> [elite]：把最近一只怪的年份/精英状态改掉（测试配色与档位用）
        private static void DdSetYear(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            int year = args.TryParameterInt(1, 5000);
            bool elite = args.Length > 2 && (args.Args[2] == "elite" || args.Args[2] == "1");
            var c = FindNearestMonster(p, 80f);
            if (c == null) { t.AddString("dd: 附近没有带年份的怪物"); return; }
            var info = c.GetComponent<DdMonsterInfo>();
            if (info == null) { t.AddString("dd: 该怪物没有年份数据"); return; }
            info.Year = Mathf.Max(1, year);
            info.Elite = elite;
            info.RefreshCache();
            info.RefreshHudText();
            try
            {
                var nv = c.GetComponent<ZNetView>();
                if (nv != null && nv.IsValid())
                {
                    var zdo = nv.GetZDO();
                    if (zdo != null) { zdo.Set("dd_year", info.Year); zdo.Set("dd_elite", info.Elite); }
                }
            }
            catch { }
            t.AddString("dd: " + c.name + " 年份改为 " + MonsterYear.YearText(info.Year, info.Elite)
                + " 血条文本=[" + c.GetHoverName() + "]");
        }

        // dd_ringitems：列出附近的魂环物品掉落物 & 光环挂载情况
        private static void DdRingItems(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            try
            {
                var items = UnityEngine.Object.FindObjectsByType<ItemDrop>(FindObjectsSortMode.None);
                int n = 0;
                for (int i = 0; i < items.Length; i++)
                {
                    var it = items[i];
                    if (it == null) continue;
                    float d = Vector3.Distance(it.transform.position, p.transform.position);
                    if (d > 60f) continue;
                    var data = it.m_itemData;
                    bool hasYear = data != null && data.m_customData != null && data.m_customData.ContainsKey(SoulRing.YearKey);
                    if (!hasYear) continue;
                    bool hasModel = it.transform.Find("dd_soul_ring_model") != null;
                    bool hasOldHalo = it.transform.Find("dd_ring_halo") != null;
                    t.AddString("dd: item " + it.name + " dist=" + d.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " year=" + data.m_customData[SoulRing.YearKey]
                        + " model=" + hasModel + " oldHalo=" + hasOldHalo);
                    n++;
                    if (n >= 12) break;
                }
                t.AddString("dd: 附近魂环物品 " + n + " 个；全部 ItemDrop=" + items.Length);
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[dd_ringitems] ringitems 失败: " + e.Message); t.AddString("dd: ringitems 失败 " + e.Message); }
        }

        private static void DdDropRing(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            int year = args.TryParameterInt(1, 423);
            // 工单 09：第 3 参 feet 时丢在脚边（两段式 H 越级确认需 <= 2.5m 起吸距离）；其余保持旧词缀语义
            string mode = args.Length > 2 ? args.Args[2] : "";
            string affix = mode == "feet" ? "" : mode;
            long peer = CoopSyncManager.PeerIdOf(p);
            Vector3 dropPos = mode == "feet"
                ? p.transform.position + Vector3.up * 0.3f
                : p.transform.position + p.transform.forward * 4.5f + Vector3.up * 0.3f;
            SoulRing.DropRing(year, dropPos, affix, peer, p.GetPlayerName());
            t.AddString("dd: 掉落 " + year + " 年魂环" + (affix.Length > 0 ? ("（" + affix + "）") : "") + (mode == "feet" ? "（feet 脚边模式）" : ""));
        }

        private static void DdKillNearest(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            Character best = null;
            float bestDist = float.MaxValue;
            var chars = Character.GetAllCharacters();
            for (int i = 0; i < chars.Count; i++)
            {
                var c = chars[i];
                if (c == null || c is Player || c.IsDead()) continue;
                float d = Vector3.Distance(c.transform.position, p.transform.position);
                if (d < bestDist) { bestDist = d; best = c; }
            }
            if (best == null) { t.AddString("dd: 附近没有怪物"); return; }
            var info = best.GetComponent<DdMonsterInfo>();
            var hit = new HitData();
            hit.m_damage.m_damage = 99999f;
            hit.SetAttacker(p);
            best.Damage(hit);
            t.AddString("dd: 击杀 " + best.m_name + "（" + bestDist.ToString("0.0") + "m，年份 " + (info != null ? info.Year.ToString() : "?") + "）");
        }

        private static void DdItems(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var drops = UnityEngine.Object.FindObjectsByType<ItemDrop>(UnityEngine.FindObjectsSortMode.None);
            int shown = 0;
            for (int i = 0; i < drops.Length && shown < 12; i++)
            {
                var d = drops[i];
                if (d == null || d.gameObject == null) continue;
                float dist = Vector3.Distance(d.transform.position, p.transform.position);
                if (dist > 8f) continue;
                string name = d.m_itemData != null && d.m_itemData.m_shared != null ? d.m_itemData.m_shared.m_name : d.gameObject.name;
                int year = SoulRing.RingYear(d.m_itemData);
                t.AddString("dd: 物品 " + name + " x" + (d.m_itemData != null ? d.m_itemData.m_stack : 0) + " 距离 " + dist.ToString("0.0") + "m" + (year > 0 ? (" 魂环年份 " + year) : ""));
                shown++;
            }
            if (shown == 0) t.AddString("dd: 8m 内没有地面物品");
        }

        private static void DdAffix(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            if (args.Length < 2)
            {
                // 探针波 A：无参 = 只读回显（写模式仍需参数）。用法行保留给人工自解释，回显行给机器断言。
                t.AddString("dd: 用法 dd_affix stout,sharp");
                Character near = FindNearestNonPlayer(p);
                if (near == null) { t.AddString("dd: affix 回显 affixCount=0 affixCsv=none scale=none"); return; }
                var nearInfo = near.GetComponent<DdMonsterInfo>();
                t.AddString("dd: affix 回显 affixCount=" + ProbeFormatRules.AffixCount(nearInfo != null ? nearInfo.AffixCsv : null)
                    + " affixCsv=" + ProbeFormatRules.AffixCsvText(nearInfo != null ? nearInfo.AffixCsv : null)
                    + " scale=" + ProbeFormatRules.Scale(near.transform.localScale.x));
                return;
            }
            Character best = FindNearestNonPlayer(p);
            if (best == null) { t.AddString("dd: 附近没有怪物"); return; }
            var info = best.GetComponent<DdMonsterInfo>();
            if (info == null) { t.AddString("dd: 怪物没有 DdMonsterInfo"); return; }
            info.AffixCsv = args.Args[1];
            var nv = best.GetComponent<ZNetView>();
            if (nv != null && nv.GetZDO() != null) nv.GetZDO().Set("dd_affix", info.AffixCsv);
            t.AddString("dd: 设置词缀 " + Affix.Display(info.AffixCsv) + "（HP x" + Affix.HpMultiplier(info.AffixCsv).ToString("0.00") + "）");
        }

        private static void DdResist(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var s = SoulState.Ensure(p);
            t.AddString("dd: " + s.BonusText());
            t.AddString("dd: 生命 " + p.GetHealth().ToString("0") + "/" + p.GetMaxHealth().ToString("0"));
        }

        // dd_resistcap：把 100 点钝击送进真实防御管道（ApplyDefenseMitigationBeforeShield），
        // 用管道出口的钝击剩余量验证当前武魂的单系抗性封顶（常规 60% → 剩 40；W11~W13/W18 70% → 剩 30）。
        // m8-flatmitigation 起管道步骤 1（弹反全清之后）多一步「固定减伤」：甲类/盾武魂开着时出口 = (100 − flat) × (1 − cap)，
        // 因此同时打印 flat 值——读数不稳定时先看 flat（没有甲/盾武魂时 flat=0，读数与旧口径一致）。
        private static void DdResistCap(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            try
            {
                var soul = SoulState.Ensure(p);
                var profile = CombatDefenseProfiles.BuildLocalPlayerDefenseProfile(p, soul);
                var packet = new IncomingDamagePacket { Blunt = 100f };
                bool parried;
                float counterDmg;
                var mitigated = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                    packet, soul.Ledger, profile, false, Time.time, out parried, out counterDmg,
                    // C 波 S3（C8）：**只读探针不得吃层** —— 免伤层是本管道里唯一有副作用的步骤，
                    // 若不禁，一条「看看我抗性封顶多少」的调试命令就会白扣玩家一层保命。
                    consumeHitImmune: false);
                t.AddString("dd: resistcap soul=" + (soul.SoulId ?? "none")
                    + " cap=" + profile.ResistCapPct.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
                    + " flat=" + soul.Ledger.GetStat(StatusStat.DamageTakenFlat, Time.time).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
                    + " blunt100->" + mitigated.Blunt.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[dd] resistcap failed: " + e.Message);
                t.AddString("dd: resistcap failed " + e.Message);
            }
        }

        private static void DdSkills(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var s = SoulState.Ensure(p);
            var list = SkillSystem.ParseLearned(s.LearnedSkills);
            if (list.Count == 0) { t.AddString("dd: 尚无魂技"); return; }
            for (int i = 0; i < list.Count; i++)
            {
                var k = list[i];
                var r = SkillSystem.Resolve(k);
                string cdTxt = k.Type == "active" ? (" 剩余CD " + s.GetCooldown(k.Order).ToString("0.0") + "s") : "";
                string tag = "槽" + k.Slot + " " + (k.Type == "active" ? "主动" : "被动");
                // 探针波 B（W2b#5）：原字段逐字保留，只追加 empower=<剩余>/<上限>（未配置 ⇒ empower=none）。
                t.AddString("dd: " + tag + " " + r.DisplayName + " [" + r.School + "] " + r.EffectId
                    + "｜" + SkillSystem.RingYearLabel(SkillSystem.EffectiveRingYear(s, k)) + " ×" + SkillSystem.SkillYearMultiplier(s, k).ToString("0.00")
                    + " CD" + r.Cd.ToString("0") + " 魂力" + r.Spirit.ToString("0") + cdTxt
                    + EmpowerProbeText(p.GetInstanceID(), r, Time.time));
            }
            t.AddString("dd: 魂技位 " + (s.ActiveSkillCount + s.PassiveSkillCount) + "/" + SkillSystem.MaxSkills
                + "（主动 " + s.ActiveSkillCount + " · 被动 " + s.PassiveSkillCount + "）");
            t.AddString("dd: 真身 Lv70=" + CharSheetRules.IsTrueBodyUnlocked(s.Level) + "（当前 Lv." + s.Level
                + " 环" + s.RingsAbsorbed + "/" + SkillSlotRules.MaxSlots + "） 冷却=" + Mathf.Max(0f, s.TrueBodyReady - Time.time).ToString("0") + "s");
        }

        // 探针波 B（W2b#5）：单个魂技的赋能窗口回显（` empower=<剩余>/<上限>` / ` empower=none`）。
        // 剩余次数取运行时账本 SkillEmpowerRuntime.TryPeek（懒回收过期条目，与 HUD/命中钩子同一读口）；
        // 上限取定义库当前配置（账本不存原上限）；文本口径单源在 Core ProbeFormatRules.EmpowerText（有值锁）。
        private static string EmpowerProbeText(int ownerId, ResolvedSkill resolved, float now)
        {
            // S4（全面工坊化 · 波 0）：回查含内置（否则内置技的 empower 窗口恒显示 none，W4 探针读不到真实值）。
            SkillDefV3 def = resolved != null && !string.IsNullOrEmpty(resolved.SkillId)
                ? SkillDefinitionLookup.Find(resolved.SkillId) : null;
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(def != null ? def.Empower : null);
            if (!spec.Enabled) return " empower=none";
            SkillEmpowerState state;
            bool armed = SkillEmpowerRuntime.TryPeek(ownerId, resolved.SkillId, now, out state);
            bool countLimited = armed ? state.CountLimited : spec.CountLimited;
            int remaining = armed ? state.Remaining : -1;
            return " empower=" + ProbeFormatRules.EmpowerText(armed, countLimited, remaining, spec.WindowCount);
        }

        private static void DdCast(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            int slot = args.TryParameterInt(1, 1);
            var s = SoulState.Ensure(p);
            // 快照失败上报序号：用于区分「本次施放真的报了失败原因」与「静默失败（如落点重按守卫）」——
            // 后者不弹任何 Report，LastReportRawReason 仍是上一次施放的陈旧值，不能误读成这次的 reason。
            int serialBefore = SkillCastFailureFeedback.ReportSerial;
            bool ok = SkillSystem.Cast(s, p, slot);
            if (ok)
            {
                t.AddString("dd: cast slot=" + slot + " ok=True");
            }
            else
            {
                var act = SkillSystem.EvaluateActivation(s, p);
                string reason;
                if (!act.Allowed)
                {
                    // 激活门拒：沿用本地化键（skill_need_soul / skill_need_holdweapon / skill_need_beastform / skill_need_weararmor）。
                    reason = string.IsNullOrEmpty(act.DenyReasonKey)
                        ? SoulActivationRules.ReasonNeedSoul
                        : act.DenyReasonKey;
                }
                else if (SkillCastFailureFeedback.ReportSerial > serialBefore && SkillCastFailureFeedback.HasLastReportRaw)
                {
                    // 激活门已放行、CastSkill 仍拒（如 C 片技能粒度施法门 skill_need_holdweapon）：透传真实失败原因，
                    // 不再回退成模糊的 other（此前把「有件但没拿在手上」误报成 other，诊断缺陷）。
                    reason = SkillCastFailureRules.ReasonKey(SkillCastFailureFeedback.LastReportRawReason);
                }
                else
                {
                    reason = "other";
                }
                t.AddString("dd: cast slot=" + slot + " ok=False allowed=" + act.Allowed + " reason=" + reason);
            }
        }

        private static void DdTrueBody(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var s = SoulState.Ensure(p);
            bool unlocked = CharSheetRules.IsTrueBodyUnlocked(s.Level);
            bool ok = SkillSystem.TrueBody(s, p);
            // M5-03 S5：追加 hp（进身瞬间满血）与 allcd（真身结束全 CD 后各主动槽最早剩余）只读回显。
            float hp = p.GetHealth();
            float hpMax = p.GetMaxHealth();
            float allCd = 0f;
            var learned = SkillSystem.ParseLearned(s.LearnedSkills);
            for (int i = 0; i < learned.Count; i++)
            {
                var k = learned[i];
                if (k == null || k.Type != "active") continue;
                float rem = s.GetCooldown(k.Order);
                if (rem > 0f && (allCd <= 0f || rem < allCd)) allCd = rem;
            }
            // 只读状态回显（不新增任何后门命令、也绕过任何权限）
            t.AddString("dd: truebody ok=" + ok + " unlocked=" + unlocked
                + " lv=" + s.Level + " rings=" + s.RingsAbsorbed + "/" + SkillSlotRules.MaxSlots
                + " active=" + (Time.time < s.TrueBodyUntil)
                + " remain=" + Mathf.Max(0f, s.TrueBodyUntil - Time.time).ToString("0") + "s"
                + " cd=" + Mathf.Max(0f, s.TrueBodyReady - Time.time).ToString("0") + "s"
                + " hp=" + hp.ToString("0") + "/" + hpMax.ToString("0")
                + " allcd=" + allCd.ToString("0.0")
                + " scale=" + p.transform.localScale.x.ToString("0.00"));
            // 兽系真身攻击模板（P2）：普攻键轮播整池到底按什么顺序出招（尘端内核对 HUD/轮播用）。
            // B9（P3/M-4）：兽真身只剩鼠标左键（中键/槽键已废，K1）⇒ 旧 `L=`/`R=` 按左右键的池下标回显已无意义，
            // 改按池下标 0..n-1 逐条列「轮播[i]=英文原名(中文短名)」（顺序＝执行侧游标顺序）。
            // 只读：读池命中缓存时只是一次字典查询；非兽 / 回退开关关闭一律不打印，旧路径零噪音。
            if (TrueBodyInput.UseTemplateAttacks && MonsterAttackTemplateRules.AppliesTo(s.SoulId))
            {
                var pool = BeastAttackPool.Get(s.SoulId);
                if (pool != null && pool.Count > 0)
                {
                    t.AddString("dd:   atkpool prefab=" + ProbeFormatRules.NoneIfEmpty(pool.PrefabName)
                        + " n=" + pool.Count + " src=" + pool.SourcesWire
                        + " " + MonsterAttackTimingRules.BeastAttackKeyLabel + " " + PoolCarouselText(pool));
                }
            }
        }

        // 池招名回显（越界/无招 → "-"）：直接按**池下标**取（B9/P3/M-4：兽真身只剩普攻键轮播整池，逐条按下标列出；
        // 旧的「左右键→池下标」换算（SlotIndexForKey）在兽侧已无任何活消费点，本处不再调它）。
        // 中文短名跟在原名后的括号里（`troll_punch(重拳)`）：端内核对时一眼看出“英文原名 → HUD 实际显示”
        // 对不对；映射不到就只打原名，零噪音。
        private static string PoolMoveName(BeastAttackPoolSet pool, int index)
        {
            if (pool == null) return "-";
            var tpl = MonsterAttackTemplateRules.ResolveForSlot(pool.Templates, index);
            if (tpl == null || string.IsNullOrEmpty(tpl.Value.SourceName)) return "-";
            string src = tpl.Value.SourceName;
            string cn = MonsterAttackCnNameRules.ToCnName(src);
            return cn == null ? src : src + "(" + cn + ")";
        }

        // B9（T-04/P3）：轮播整池回显（池下标 0..count-1 逐条「轮播[i]=英文原名(中文短名)」）。
        // 招序＝池 Templates 序＝执行侧游标序（同一游标同时决定播哪个动作与用哪条判定，K3）。
        // dd_truebody（atkpool 行）与 dd_trueinput（兽真身分支）共用本函数，禁两处各拼一份。
        private static string PoolCarouselText(BeastAttackPoolSet pool)
        {
            if (pool == null || pool.Count <= 0) return "轮播=(无)";
            var parts = new List<string>();
            for (int i = 0; i < pool.Count; i++)
            {
                parts.Add("轮播[" + i + "]=" + PoolMoveName(pool, i));
            }
            return string.Join(" ", parts.ToArray());
        }

        // m18 真身相机抬高：只读探针——反射读出原版相机字段 + 相机/眼位世界坐标 + 克隆体 AABB min/max Y
        // + 按 CameraLiftRules 算出 lift/back。纯只读（不写任何相机字段、不改变换），调参前先看数。
        private static void DdCamProbe(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var cam = GameCamera.instance;
            var p = Player.m_localPlayer;
            if (cam == null) { t.AddString("dd: 当前没有 GameCamera（不在世界中？）"); return; }
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var distanceField = typeof(GameCamera).GetField("m_distance",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            object raw = distanceField != null ? distanceField.GetValue(cam) : null;
            if (!(raw is float))
            {
                t.AddString("dd: camprobe 失败：GameCamera.m_distance 反射字段缺失（相机抬高补丁会按降级路径不抬升）");
                return;
            }
            float distance = (float)raw;
            t.AddString("dd: camprobe distance=" + CamNum(distance) + "m min=" + CamNum(cam.m_minDistance)
                + "m max=" + CamNum(cam.m_maxDistance) + "m"
                + (distance <= CameraLiftRules.FpsDistanceThreshold ? " (第一人称)" : ""));
            t.AddString("dd:   offset 3rd=" + CamVec(cam.m_3rdOffset)
                + " 3rdCombat=" + CamVec(cam.m_3rdCombatOffset)
                + " fps=" + CamVec(cam.m_fpsOffset));
            Vector3 eye = p.m_eye != null ? p.m_eye.position : p.transform.position;
            t.AddString("dd:   camera=" + CamVec(cam.transform.position) + " eye=" + CamVec(eye));

            GameObject clone = BeastMorph.TrueFormCloneOf(p);
            bool hasHeight = BeastMorph.TryGetTrueFormWorldHeight(p, out float height);
            if (clone == null)
            {
                t.AddString("dd:   clone=none worldH=" + (hasHeight ? CamNum(height) + "m" : "-") + " ⇒ 无克隆体，不抬升");
            }
            else
            {
                // 包围盒单源：与 BeastMorph 世界高/嘴部兜底用同一份收集（禁在这里再手写一份 AABB 循环）
                Bounds b;
                bool any = BeastMorph.TryRendererBounds(clone, out b);
                t.AddString("dd:   clone=" + clone.name + " worldH=" + (hasHeight ? CamNum(height) + "m" : "-")
                    + " aabbY=" + (any ? CamNum(b.min.y) + ".." + CamNum(b.max.y) + " (span=" + CamNum(b.size.y) + "m)" : "无渲染器"));
            }

            float lift = hasHeight ? CameraLiftRules.LiftMeters(height) : 0f;
            float back = hasHeight ? CameraLiftRules.BackMeters(height) : 0f;
            float gate = CameraLiftRules.DistanceGate(distance);
            // 合成后撤走 Core 单源（G1 严格下限 max(back, fpsGate)）：探针显示的必须是运行时真用的那个数
            float backTotal = CameraLiftRules.ComposedBackMeters(hasHeight ? height : 0f, distance);
            t.AddString("dd:   computed lift=" + CamNum(lift) + "m back=" + CamNum(back) + "m fpsGate=" + CamNum(gate)
                + "m => backTotal=" + CamNum(backTotal) + "m (=max(back,fpsGate)) suppressed=" + CameraLiftRules.SuppressedCount
                + " tune=" + (CameraLiftRules.TuneActive
                    ? CamNum(CameraLiftRules.TuneLift) + "/" + CamNum(CameraLiftRules.TuneBack)
                    : "off"));
        }

        // m18 真身相机抬高：端内临时覆盖 lift/back（非 cfg；仅真身期生效；退出世界由 ResetOnExitWorld 自动清）。
        // 回归期调参须先征询监工，不擅自改 CameraLiftRules 默认常量。
        private static void DdCamTune(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (args.Length < 2 || string.Equals(args.Args[1], "show", StringComparison.OrdinalIgnoreCase))
            {
                t.AddString("dd: camtune " + (CameraLiftRules.TuneActive
                    ? "active lift=" + CamNum(CameraLiftRules.TuneLift) + " back=" + CamNum(CameraLiftRules.TuneBack)
                    : "off（默认公式 lift=" + CamNum(CameraLiftRules.LiftPerHeight) + "H−"
                        + CamNum(CameraLiftRules.LiftBaseMeters) + " / back=" + CamNum(CameraLiftRules.BackPerHeight)
                        + "H−" + CamNum(CameraLiftRules.BackBaseMeters) + "，FPS 严格下限 "
                        + CamNum(CameraLiftRules.MinFpsBackMeters) + "m）"));
                return;
            }
            if (string.Equals(args.Args[1], "off", StringComparison.OrdinalIgnoreCase)
                || string.Equals(args.Args[1], "clear", StringComparison.OrdinalIgnoreCase)
                || string.Equals(args.Args[1], "reset", StringComparison.OrdinalIgnoreCase))
            {
                CameraLiftRules.ClearTune();
                t.AddString("dd: camtune 已清除（回默认公式）");
                return;
            }
            if (args.Length < 3)
            {
                t.AddString("dd: 用法 dd_camtune <lift> <back> | off | show（米；仅真身期生效，退世界自动清）");
                return;
            }
            float lift, back;
            if (!float.TryParse(args.Args[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out lift)
                || !float.TryParse(args.Args[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out back))
            {
                t.AddString("dd: 坏数值（需两个数字：dd_camtune <lift> <back>）");
                return;
            }
            if (!CameraLiftRules.TrySetTune(lift, back))
            {
                t.AddString("dd: 取值无效（需 0–" + CamNum(CameraLiftRules.MaxTuneMeters) + " 的有限数）");
                return;
            }
            t.AddString("dd: camtune 已设置 lift=" + CamNum(lift) + " back=" + CamNum(back)
                + "（仅真身期生效，退世界自动清；dd_camtune off 恢复默认）");
        }

        private static string CamNum(float v)
        {
            return v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string CamVec(Vector3 v)
        {
            return "(" + CamNum(v.x) + "," + CamNum(v.y) + "," + CamNum(v.z) + ")";
        }

        // dd_atkflags：只读探针 — 真身攻击模板的危险旗标（每件武器每招一行）。
        // 实现体在 BeastAttackFlagsProbe（单独文件：只读、零写入、不 Instantiate），这里只做注册转发。
        private static void DdAtkFlags(Terminal.ConsoleEventArgs args)
        {
            BeastAttackFlagsProbe.Run(args);
        }

        // dd_trueinput：只读探针 — 当前武魂真身输入映射 + 运行时 CD + 缺口项 + 滑翔态。
        // B9（P3/M-4）：兽真身只剩普攻键轮播整池（中键/槽键已废，K1）⇒ 兽侧改「普攻键/游标/轮播逐条/CD」回显；
        // Boss 侧（AppliesTo 恒 false）、池空回落（B04 老档等）与回退开关关的「左/右/槽1-6/CD/缺口」回显逐字保留（P4）。
        // 真身（兽/Boss）期映射生效；器/辅助武魂无映射回显「无真身输入映射」。纯只读，不改任何状态。
        private static void DdTrueInput(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var s = SoulState.Ensure(p);
            string soulId = s.SoulId ?? "";
            var map = TrueBodyInputRules.MappingFor(soulId);
            // T5-pre（真身左键出伤 P0）：门判据只读回显。为什么不新增命令：dd_trueinput 已是「真身输入面」的
            // 唯一只读探针，门判据与它同一批事实（active / 本键绑定 / 手持件），分开放会变成两份口径。
            // 字段：bare=手持件是否就是原版徒手件（引用比较）；gate = 三态 wire 名（Core 单源，**按魂**判）。
            // 端内判读：B01 空手 ⇒ gate=allow_unarmed（修复生效）；持械 ⇒ block（禁武器不变）；
            // 非 empower 魂（如 B16）/无映射 ⇒ block/pass（= 与修复前逐字节同行为）。
            bool trueBodyActive = TrueBodyInput.IsActive;
            bool bareHanded = PatchSoulAttackGate.IsHoldingVanillaUnarmed(p);
            t.AddString("dd: trueinput soulId=" + soulId
                + " active=" + trueBodyActive
                + " bare=" + (bareHanded ? "1" : "0")
                // K9（T-11）：探针独立重算，必须与 Prefix 同源把第二参改恒 false（否则会说谎）；gate=/bare=/ToWire 形态不变。
                + " gate=" + TrueBodyAttackGateRules.ToWire(TrueBodyAttackGateRules.Decide(
                    trueBodyActive, false, bareHanded))
                + " winged=" + TrueBodyInputRules.IsWinged(soulId)
                + " gliding=" + TrueBodyGlide.IsGliding(p)
                // M8 真身飞行波：飞行态只读回显（flying=本 tick 是否飞 / flyMode=三态 / orphan=孤儿降落 / maxAir=降落缓冲基准）
                // 片 1.2 修正 C：y=当前高度、hp=当前血量/血量上限 —— 端内验「零摔伤」的唯一客观手段
                //（两次采样看 y 下降而 hp 不变；只有 maxAir 趋势 + 血条肉眼看不出摔伤）。
                + " flying=" + TrueBodyFlight.IsFlying(p)
                + " flyMode=" + TrueBodyFlight.ModeOf(p)
                + " orphan=" + TrueBodyFlight.IsOrphaned(p)
                + " maxAir=" + TrueBodyFlight.MaxAirAltitude(p).ToString("0.0")
                // m8-s07-meteor 片 4：真身槽 3 = 陨石天降（两步：选点→俯冲）。演出阶段与武装态
                // 是端内验证这条新入口的**唯一客观手段**（阶段字符串单源仍走 MeteorDescentRules.ToWire）。
                + " meteor=" + MeteorDescentRules.ToWire(MeteorDescentRuntime.Phase)
                + " mappointArmed=" + MapPointPickRuntime.IsArmed
                + " y=" + p.transform.position.y.ToString("0.0")
                + " hp=" + p.GetHealth().ToString("0") + "/" + p.GetMaxHealth().ToString("0"));
            if (map == null)
            {
                t.AddString("dd: trueinput 无真身输入映射");
                return;
            }
            // B9（P3/M-4）：兽真身轮播回显（三重门与执行侧/HUD 同源：ShowsPoolName(回退开关, AppliesTo, 池条数)）。
            // 命中 ⇒ 兽只剩普攻键（鼠标左键，轮播整池）：游标 N/M ＋ 池招按池下标逐条 ＋ 普攻键剩余 CD；
            // 不命中（Boss / 池空回落 / 回退开关关）⇒ 落下方旧回显（左/右/槽1-6/CD/缺口 原句一律不动）。
            bool appliesBeast = MonsterAttackTemplateRules.AppliesTo(soulId);
            BeastAttackPoolSet beastPool = appliesBeast ? BeastAttackPool.Get(soulId) : null;
            int beastPoolCount = beastPool != null ? beastPool.Count : 0;
            // BA8（T-B08／规格 §2.4.2）：Boss 第三形态回显——左键轮播（游标/CD）＋保留槽键（仍叫「槽N」）
            // ＋退役键 no-op 标记（中键退役：不再叫重击键）。门与执行侧同源（回退开关 ∧ AppliesTo ∧ 池非空 ∧ Boss）；
            // 不命中（兽/池空回落/回退开关关）⇒ 落下方旧回显（回退口径原句一律不动）。
            if (HudTrueBodyAttackSlotRules.IsBossThirdForm(
                    HudTrueBodyAttackSlotRules.ShowsPoolName(TrueBodyInput.UseTemplateAttacks, appliesBeast, beastPoolCount),
                    soulId))
            {
                t.AddString("dd: trueinput " + MonsterAttackTimingRules.BossAttackKeyLabel
                    + " 游标=" + HudBeastCarouselRules.NormalizedOrdinal(TrueBodyInput.ComboNextIndex, beastPoolCount)
                    + "/" + beastPoolCount);
                t.AddString("dd: trueinput " + PoolCarouselText(beastPool));
                t.AddString("dd: trueinput cd " + MonsterAttackTimingRules.BossAttackKeyLabel
                    + "=" + TrueBodyInput.LeftAttackCdRemaining.ToString("0.0"));
                var keptParts = new List<string>();
                var retiredParts = new List<string>();
                for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
                {
                    var b = map.Slots[slot - 1];
                    string slotText = "槽" + slot + "=" + (b.IsMechanic ? MechanicBindText(b) : TrueInputBindingText(b));
                    if (HudTrueBodyAttackSlotRules.BossRetainedSlotFilter(soulId, slot))
                    {
                        keptParts.Add(slotText);
                    }
                    else
                    {
                        retiredParts.Add(slotText + "(no-op)");
                    }
                }
                t.AddString("dd: trueinput 保留槽 " + (keptParts.Count == 0 ? "(无)" : string.Join(" ", keptParts.ToArray())));
                t.AddString("dd: trueinput 退役键=" + BossTrueBodyProbeRules.RetiredKeyCount(soulId)
                    + " " + BossTrueBodyProbeRules.MiddleKeyRetiredText
                    + (retiredParts.Count == 0 ? "" : " " + string.Join(" ", retiredParts.ToArray())));
                return;
            }
            if (HudTrueBodyAttackSlotRules.ShowsPoolName(TrueBodyInput.UseTemplateAttacks, appliesBeast, beastPoolCount))
            {
                t.AddString("dd: trueinput " + MonsterAttackTimingRules.BeastAttackKeyLabel
                    + " 游标=" + HudBeastCarouselRules.NormalizedOrdinal(TrueBodyInput.ComboNextIndex, beastPoolCount)
                    + "/" + beastPoolCount);
                t.AddString("dd: trueinput " + PoolCarouselText(beastPool));
                t.AddString("dd: trueinput cd " + MonsterAttackTimingRules.BeastAttackKeyLabel
                    + "=" + TrueBodyInput.LeftAttackCdRemaining.ToString("0.0"));
                return;
            }
            t.AddString("dd: trueinput 左=" + TrueInputBindingText(map.Left)
                + " 右=" + TrueInputBindingText(map.Right));
            var slotParts = new List<string>();
            var gapSlots = new List<int>();
            for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
            {
                var b = map.Slots[slot - 1];
                // M5-04 S6：IsMechanic 优先于 IsGap —— 机制位（含借用 CSV 载体）不算缺口；缺口汇总只计真 null 位。
                if (b.IsGap && !b.IsMechanic)
                {
                    // m14 微补（G5/V4）：不再写死上界 3 —— 槽 4 已被机制位占用（S04 槽4 龙吼），
                    // 缺口汇总按 MonsterSlotCount 全上界统计（语义缺口=任何真 null 位），不另设魔数。
                    gapSlots.Add(slot);
                    slotParts.Add("槽" + slot + "=缺口");
                }
                else
                {
                    slotParts.Add("槽" + slot + "=" + TrueInputBindingText(b));
                }
            }
            t.AddString("dd: trueinput " + string.Join(" ", slotParts.ToArray()));
            var cdParts = new List<string>();
            for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
            {
                cdParts.Add("槽" + slot + "=" + TrueBodyInput.RemainingCdSeconds(slot).ToString("0.0"));
            }
            t.AddString("dd: trueinput cd " + string.Join(" ", cdParts.ToArray()));
            string gapText = "无";
            if (gapSlots.Count > 0)
            {
                var g = new List<string>();
                for (int i = 0; i < gapSlots.Count; i++) g.Add("槽" + gapSlots[i]);
                gapText = string.Join(",", g.ToArray());
            }
            t.AddString("dd: trueinput 缺口=" + gapText);
        }

        // dd_fly：真身飞行态探针/旁路（m8-truebodyflight 片 1 唯一的触发口；片 2 接键位后仍留作端内自动化旁路）。
        // 无参 = 切换（None→Flying / Flying→Descending / Descending+真身还在→打断降落重新起飞 / 孤儿降落→拒绝）；on = 强制起飞；off = 强制降落（走缓冲，零摔伤）。
        // 全程只改本地运行时态，不碰 ZDO/RPC/存档；未挂载（非可飞真身）时拒绝并如实回显。
        private static void DdFly(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            bool ok;
            string action;
            if (args.Length > 1)
            {
                string a = (args.Args[1] ?? "").Trim().ToLowerInvariant();
                if (a == "on") { action = "on"; ok = TrueBodyFlight.TakeOff(p); }
                else if (a == "off") { action = "off"; ok = TrueBodyFlight.Land(p); }
                else { t.AddString("dd: 用法 dd_fly [on|off]"); return; }
            }
            else
            {
                action = "toggle";
                ok = TrueBodyFlight.Toggle(p);
            }
            t.AddString("dd: fly " + action + " ok=" + ok
                + " mounted=" + TrueBodyFlight.IsMounted(p)
                + " flying=" + TrueBodyFlight.IsFlying(p)
                + " flyMode=" + TrueBodyFlight.ModeOf(p)
                + " orphan=" + TrueBodyFlight.IsOrphaned(p)
                + " maxAir=" + TrueBodyFlight.MaxAirAltitude(p).ToString("0.0")
                + " y=" + p.transform.position.y.ToString("0.0")
                + " hp=" + p.GetHealth().ToString("0") + "/" + p.GetMaxHealth().ToString("0")
                + " onGround=" + p.IsOnGround());
        }

        // dd_mappoint：陨石天降地图选点的探针/旁路（m8-s07-meteor 片 1）。无参 = 打印当前落点与武装态；
        // "<x> <z>" = 直接写落点（端内自动化旁路，键鼠被占租约时也能走命令）；"arm" = 武装选点（片 2 接技能键前的
        // 等价入口，端内验中键时用）；"clear" = 清落点 + 解武装。本片无技能消费方（预期，片 2 接上）。
        private static void DdMapPoint(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            string sub = args.Length > 1 ? (args.Args[1] ?? "").Trim().ToLowerInvariant() : "";

            if (sub == "arm")
            {
                MapPointPickRuntime.Arm();
                t.AddString("dd: mappoint armed=" + MapPointPickRuntime.IsArmed
                    + " patched=" + MapPointPickRuntime.IsInstalled + "（打开大地图后中键点地面）");
                return;
            }
            if (sub == "clear")
            {
                SkillTargetProvider.SetMapPoint(null);
                MapPointPickRuntime.Disarm();
                t.AddString("dd: mappoint cleared（落点已清、武装态已解除）");
                return;
            }
            if (args.Length >= 3)
            {
                float x, z;
                bool okX = float.TryParse(args.Args[1], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out x);
                bool okZ = float.TryParse(args.Args[2], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out z);
                if (!okX || !okZ)
                {
                    t.AddString("dd: 用法 dd_mappoint [<x> <z> | arm | clear]（无参=打印当前落点）");
                    return;
                }
                SkillTargetProvider.SetMapPoint(new Vector3(x, 0f, z));
                t.AddString("dd: mappoint set x=" + FmtMapCoord(x) + " z=" + FmtMapCoord(z) + "（y=0，高度归传送链补算）");
                return;
            }
            if (sub.Length > 0)
            {
                t.AddString("dd: 用法 dd_mappoint [<x> <z> | arm | clear]（无参=打印当前落点）");
                return;
            }

            Vector3? cur = SkillTargetProvider.MapPoint;
            string curText = cur.HasValue
                ? "x=" + FmtMapCoord(cur.Value.x) + " z=" + FmtMapCoord(cur.Value.z)
                : "未设置";
            // 片 3：meteor= 演出阶段（None|Teleporting|Flying|Landing|Recovering）——
            // 端内验证陨石时序的**唯一客观手段**（Teleporting=传送在途、Flying=垂直砸落、Landing=落地演出，比盯屏幕看可靠）。
            // 片 6：Ascending（旧的「从原位置升空」）改名 Teleporting（传送先行后那一段就是「等原版传送落定」）。
            // 片 3.1（红队 A-7）：`reject=` 读 SkillCastFailureFeedback 的落点类拒绝记忆——
            // 让 ctx.RejectReason 有真实消费方（否则就是只写不读的死字段）。
            // 片 6.2 可诊断性：`lastReject=<原因码>` = 最近一次落点类拒绝的枚举码（end-to-end 复现时不用猜）。
            // 与 `reject=` 同一份记忆，只是把「从没拒过」写成 `none` 而不是 `-`（两个字段并存不冲突：
            // reject= 是既有端内脚本在读的老字段，保持原样；lastReject= 是新加的显式诊断位）。
            t.AddString("dd: mappoint " + curText + " armed=" + MapPointPickRuntime.IsArmed
                + " patched=" + MapPointPickRuntime.IsInstalled
                + " meteor=" + MeteorDescentRules.ToWire(MeteorDescentRuntime.Phase)
                + " reject=" + (SkillCastFailureFeedback.HasMarkedPointReject
                    ? SkillCastFailureFeedback.LastMarkedPointReject.ToString()
                    : "-")
                + " lastReject=" + (SkillCastFailureFeedback.HasMarkedPointReject
                    ? SkillCastFailureFeedback.LastMarkedPointReject.ToString()
                    : "none")
                + " pointsCleared=" + SkillCastFailureFeedback.MarkedPointClearCount);
        }

        private static string FmtMapCoord(float v)
        {
            return v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string TrueInputBindingText(TrueBodyInputBinding b)
        {
            if (b.IsMechanic) return MechanicBindText(b); // 机制位（含借用 CSV 载体）显示机制名而非缺口
            if (b.IsGap) return "缺口";
            return b.SkillId + ":" + b.ActionName + (b.IsApproximate ? "(近似)" : "");
        }

        // dd_bossmechanic：Boss 机制垄断探针（4 条兽缺口机制已按 P8 甲（B8）废除，现只查 S01~S08）。无参=纯只读（当前 Boss soulId /
        // 垄断维清单 / 各槽 MechanicKey / 幻影存活数 / 障碍存活数 / 最近齐射落点数）；cast <key> = AdminCheat 测试钩子，按 MechanicKey 直接分派
        // （f32 回归触发 S02 右键根须地刺用，绕过无右键控制台命令的限制）。
        private static void DdBossMechanic(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }

            if (args.Length > 1 && args.Args[1] == "cast")
            {
                if (args.Length < 3) { t.AddString("dd: 用法 dd_bossmechanic cast <mechanicKey>"); return; }
                string key = args.Args[2];
                var soul = SoulState.Ensure(p);
                SkillPrimitivePlan volleyPlan = ResolveMechanicVolleyPlan(soul.SoulId, key);
                bool ok = BossMechanicRuntime.DispatchByKey(p, soul, key, volleyPlan);
                // BA8（T-B08／Q6乙）：cast 调试旁路保留；退役键仍触发但回显必须明说「已退役键，仅调试」（禁静默）。
                t.AddString("dd: bossmechanic cast " + key + " ok=" + ok
                    + (BossTrueBodyProbeRules.IsRetiredMechanicKey(soul.SoulId, key)
                        ? " " + BossTrueBodyProbeRules.RetiredCastMark
                        : ""));
                return;
            }

            var s = SoulState.Ensure(p);
            string soulId = s.SoulId ?? "";
            bool monopoly = BossMechanicRules.HasMonopoly(soulId);
            IReadOnlyList<BossMechanicSpec> specs = BossMechanicRules.MechanicFor(soulId);
            var kindParts = new List<string>();
            for (int i = 0; i < specs.Count; i++) kindParts.Add(specs[i].Kind.ToString());
            t.AddString("dd: bossmechanic soulId=" + soulId
                + " monopoly=" + monopoly
                + " kinds=" + (kindParts.Count == 0 ? "(无)" : string.Join("|", kindParts.ToArray())));

            var map = TrueBodyInputRules.MappingFor(soulId);
            var bindParts = new List<string>();
            if (map == null)
            {
                bindParts.Add("无真身输入映射");
            }
            else
            {
                bindParts.Add("左=" + MechanicBindText(map.Left));
                bindParts.Add("右=" + MechanicBindText(map.Right));
                for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
                {
                    bindParts.Add("槽" + slot + "=" + MechanicBindText(map.Slots[slot - 1]));
                }
            }
            t.AddString("dd: bossmechanic bind " + string.Join(" ", bindParts.ToArray()));
            // BA8（T-B08）：机制键逐条标「保留／已退役」（K-B13 清单；29 条机制键全覆盖，禁静默）。
            var retireParts = new List<string>();
            for (int i = 0; i < specs.Count; i++)
            {
                retireParts.Add(specs[i].Key + "=" + BossTrueBodyProbeRules.KeyStatusMark(soulId, specs[i].Key));
            }
            t.AddString("dd: bossmechanic 退役标记 " + (retireParts.Count == 0 ? "(无)" : string.Join(" ", retireParts.ToArray())));

            t.AddString("dd: bossmechanic live phantom=" + BossMechanicRuntime.ActivePhantomCount
                + " unit=" + BossSummonUnitRuntime.ActiveUnitCount
                + " obstacle=" + BossMechanicRuntime.ActiveObstacleCount
                + " volley=" + BossMechanicRuntime.LastVolleyPointCount
                // m14 S04 片 2：冰障存活数（端内验收「生成/可破坏/TTL 无残留」的只读探针口径）
                + " iceblocker=" + DragonIceBlockerRuntime.ActiveBlockerCount);
        }

        // 机制位绑定回显：机制位=MechanicKey:动作名，CSV=SkillId:动作名，缺口=缺口。
        private static string MechanicBindText(TrueBodyInputBinding b)
        {
            if (b.IsMechanic) return b.MechanicKey + ":" + b.ActionName;
            if (b.IsGap) return "缺口";
            return b.SkillId + ":" + b.ActionName;
        }

        // Volley 机制借映射 skill_id 解析落点伤害计划（仿 TrueBodyInput.CastMonsterMechanic）；Obstacle/Summon/Zone 无需计划返回 null。
        private static SkillPrimitivePlan ResolveMechanicVolleyPlan(string soulId, string mechanicKey)
        {
            var map = TrueBodyInputRules.MappingFor(soulId);
            if (map == null || string.IsNullOrEmpty(mechanicKey)) return null;
            if (map.Right.IsMechanic && string.Equals(map.Right.MechanicKey, mechanicKey, StringComparison.Ordinal)
                && !string.IsNullOrEmpty(map.Right.SkillId))
            {
                SkillPrimitivePlan plan;
                if (SkillPrimitiveRunner.TryGetPlan(map.Right.SkillId, out plan)) return plan;
            }
            for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
            {
                var b = map.Slots[slot - 1];
                if (b.IsMechanic && string.Equals(b.MechanicKey, mechanicKey, StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(b.SkillId))
                {
                    SkillPrimitivePlan plan;
                    if (SkillPrimitiveRunner.TryGetPlan(b.SkillId, out plan)) return plan;
                }
            }
            return null;
        }

        // dd_weakness：只读探针 — 进身快照 soulId / 虚弱剖面 / 生效账本键（form:weak:）/ 剩余秒 / 机制 flag。
        // 纯只读，不改任何状态。
        private static void DdWeakness(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var s = SoulState.Ensure(p);
            string snapshotId = TrueBodyWeakness.SnapshotSoulId ?? "";
            string cached = TrueBodyWeakness.LastWeaknessProfile ?? "";
            string profile;
            if (!string.IsNullOrEmpty(cached))
                profile = cached;
            else if (string.IsNullOrEmpty(snapshotId))
                profile = "(无快照)";
            else
            {
                var def = WuhunData.ById(snapshotId);
                profile = def == null ? "(无快照)" : (string.IsNullOrEmpty(def.WeaknessProfile) ? "(空)" : def.WeaknessProfile);
            }
            t.AddString("dd: weakness snapshot=" + (string.IsNullOrEmpty(snapshotId) ? "(无)" : snapshotId)
                + " profile=" + profile
                + " remaining=" + TrueBodyWeakness.RemainingSeconds.ToString("0.0") + "s"
                + " mechanic=" + TrueBodyWeakness.ActiveMechanic);
            var entries = s.Ledger.GetHudEntries(Time.time);
            var parts = new List<string>();
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e.SourceKey != null && e.SourceKey.StartsWith(TrueBodyWeaknessRules.SourcePrefix, StringComparison.Ordinal))
                {
                    parts.Add(e.SourceKey + "=" + e.Value.ToString("0") + "(" + StatusGridFormatter.SecondsTextFor(e) + "s)");
                }
            }
            t.AddString("dd: weakness keys " + (parts.Count == 0 ? "(无)" : string.Join(" ", parts.ToArray())));
        }

        private static void DdWeapon(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            SkillSystem.ActivateSoulWeapon(SoulState.Ensure(p), p);
        }

        // dd_charsheet：m_crafting 五页签挂载与当前激活页签状态（只读黑盒探针）
        // 工单 09 子命令：tab <Craft|Upgrade|Overview|Rings|Bones> / text / badge / swap <a b>
        // 工单 04 第 0 步子命令（只读排版探针）：rect / sprite / tmpl / layers
        private static void DdCharSheet(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            string sub = args.Length > 1 ? args.Args[1] : "";
            if (sub == "tab")
            {
                string name = args.Length > 2 ? args.Args[2] : "";
                t.AddString("dd: charsheet " + CraftingTabHost.ProbeSwitchTab(name));
                return;
            }
            if (sub == "text")
            {
                string full = CraftingTabHost.ProbeExportText();
                EmitCharsheetChunks(t, "Text", full);
                return;
            }
            if (sub == "badge")
            {
                t.AddString("dd: charsheet badge " + CraftingTabHost.ProbeBadgeInfo());
                return;
            }
            if (sub == "swap")
            {
                int a = args.TryParameterInt(2, -1);
                int b = args.TryParameterInt(3, -1);
                t.AddString("dd: charsheet " + CraftingTabHost.ProbeSwap(a, b));
                return;
            }
            if (sub == "rect")
            {
                EmitCharsheetChunks(t, "Rect", CraftingTabHost.ProbeRects());
                return;
            }
            if (sub == "sprite")
            {
                EmitCharsheetChunks(t, "Sprite", CraftingTabHost.ProbeSprites());
                return;
            }
            if (sub == "tmpl")
            {
                EmitCharsheetChunks(t, "Tmpl", CraftingTabHost.ProbeSlotTemplate());
                return;
            }
            if (sub == "layers")
            {
                EmitCharsheetChunks(t, "Layers", CraftingTabHost.ProbePlayerVisualLayers());
                return;
            }
            t.AddString("dd: " + CraftingTabHost.DebugInfo());
        }

        private const int MaxCharsheetChunkLen = 360;

        // 只读排版探针长输出分块回显（按 <=360 字符的最后一个 '|' 分隔符切块，单段超长时按长度兜底，端内断言在拼接后的整段文本上匹配）
        private static void EmitCharsheetChunks(Terminal t, string tag, string full)
        {
            if (t == null || string.IsNullOrEmpty(full)) return;
            int chunk = 0;
            int i = 0;
            while (i < full.Length)
            {
                int remaining = full.Length - i;
                int len;
                if (remaining <= MaxCharsheetChunkLen)
                {
                    len = remaining;
                }
                else
                {
                    int pipeIdx = full.LastIndexOf('|', i + MaxCharsheetChunkLen, MaxCharsheetChunkLen + 1);
                    len = pipeIdx > i ? (pipeIdx - i) : MaxCharsheetChunkLen;
                }
                t.AddString("dd: chars" + tag + " chunk" + chunk + "=" + full.Substring(i, len));
                i += len;
                chunk++;
            }
        }

        // dd_passives: 打印被动魂技的合计加成（测试用）
        // 被动单源化（记债①）：改读账本 passive:perm:* 实时值（DdBuffs.GetPassive），与实效同源；
        // 账本被 dd_buffclear 等单独清空后探针自然归 0，不再出现「探针有值、实际无加成」假象。
        private static void DdPassives(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            var s = SoulState.Ensure(p);
            t.AddString("dd: passive hp+" + DdBuffs.GetPassive(s, StatusStat.MaxHpPct).ToString("0.00") + "% dmg+" + DdBuffs.GetPassive(s, StatusStat.DamagePct).ToString("0.00")
                + "% resAll+" + DdBuffs.GetPassive(s, StatusStat.ResAllPct).ToString("0.00") + "% spirit+" + DdBuffs.GetPassive(s, StatusStat.SpiritMaxFlat).ToString("0.0")
                + " lifesteal+" + DdBuffs.GetPassive(s, StatusStat.LifestealPct).ToString("0.00") + "%");
            // blunt/slash/pierce/chop 四物理细分抗无独立被动槽位（引擎只有 phys_res_pct 综合通道），
            // 旧镜像字段从未被写入、恒打印 0.00；保持输出形状不变。
            t.AddString("dd: res blunt+0.00 slash+0.00 pierce+0.00 chop+0.00"
                + " fire+" + DdBuffs.GetPassive(s, StatusStat.FireResPct).ToString("0.00") + " frost+" + DdBuffs.GetPassive(s, StatusStat.FrostResPct).ToString("0.00")
                + " lightning+" + DdBuffs.GetPassive(s, StatusStat.LightningResPct).ToString("0.00") + " poison+" + DdBuffs.GetPassive(s, StatusStat.PoisonResPct).ToString("0.00"));
            if (s.PassiveV2Active)
            {
                t.AddString("dd: passive_v2 hpFlat+" + DdBuffs.GetPassive(s, StatusStat.MaxHpFlat).ToString("0")
                    + " spiritRegen+" + DdBuffs.GetPassive(s, StatusStat.SpiritRegen).ToString("0.00") + "/s"
                    + " hpRegen+" + DdBuffs.GetPassive(s, StatusStat.HpRegen).ToString("0.00") + "/s"
                    + " crit+" + DdBuffs.GetPassive(s, StatusStat.CritChancePct).ToString("0.0") + "%/dmg+" + DdBuffs.GetPassive(s, StatusStat.CritDamagePct).ToString("0.0") + "%"
                    + " atkSpd+" + DdBuffs.GetPassive(s, StatusStat.AttackSpeedPct).ToString("0.0") + "% move+" + DdBuffs.GetPassive(s, StatusStat.MoveSpeedPct).ToString("0.0") + "%"
                    + " cdr+" + DdBuffs.GetPassive(s, StatusStat.CooldownPct).ToString("0.0") + "%"
                    + " armor+" + DdBuffs.GetPassive(s, StatusStat.ArmorFlat).ToString("0") + "(+" + DdBuffs.GetPassive(s, StatusStat.ArmorPct).ToString("0.0") + "%)"
                    + " block+" + DdBuffs.GetPassive(s, StatusStat.BlockValueFlat).ToString("0") + "/red+" + DdBuffs.GetPassive(s, StatusStat.BlockReducePct).ToString("0.0") + "%"
                    + " stam+" + DdBuffs.GetPassive(s, StatusStat.StaminaMax).ToString("0") + "/cost" + DdBuffs.GetPassive(s, StatusStat.StaminaCostPct).ToString("0.0") + "%"
                    + " carry+" + DdBuffs.GetPassive(s, StatusStat.CarryWeight).ToString("0") + " swim+" + DdBuffs.GetPassive(s, StatusStat.SwimSpeedPct).ToString("0.0") + "%"
                    + " stagger+" + DdBuffs.GetPassive(s, StatusStat.StaggerPct).ToString("0.0") + "% knock+" + DdBuffs.GetPassive(s, StatusStat.KnockbackPct).ToString("0.0") + "%"
                    + " affinity+" + DdBuffs.GetPassive(s, StatusStat.AffinityGainPct).ToString("0.0") + "% fallRed+" + DdBuffs.GetPassive(s, StatusStat.FallDmgReducePct).ToString("0.0") + "%"
                    + " shield+" + DdBuffs.GetPassive(s, StatusStat.ShieldHP).ToString("0"));
            }
        }

        // dd_moveskill <from> <to>: 交换两个魂技位（例如把第 8 魂技换到第 2 位）
        private static void DdMoveSkill(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            int from = args.TryParameterInt(1, 0);
            int to = args.TryParameterInt(2, 0);
            if (from < 1 || from > SkillSystem.MaxSkills || to < 1 || to > SkillSystem.MaxSkills) { t.AddString("dd: usage dd_moveskill <1-" + SkillSystem.MaxSkills + "> <1-" + SkillSystem.MaxSkills + ">"); return; }
            var soul = SoulState.Ensure(p);
            if (SkillSystem.SwapSlots(soul, from, to))
                t.AddString("dd: swapped skill slot " + from + " <-> " + to);
            else
                t.AddString("dd: swap failed (empty slot?)");
        }

        // dd_spiritfull: fill spirit for skill testing
        private static void DdSpiritFull(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            var s = SoulState.Ensure(p);
            s.Spirit = s.SpiritMax;
            s.Save();
            t.AddString("dd: spirit=" + s.Spirit.ToString("0") + "/" + s.SpiritMax.ToString("0"));
        }

        // dd_tuneui：打开/关闭精调面板（单 C3；面板内容全走 TuneInvestmentRuntime，本方法只做开关 + 回显）。
        private static void DdTuneUi(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (TunePanel.Instance == null) { t.AddString("dd: TunePanel not ready"); return; }
            TunePanel.Instance.Toggle();
            t.AddString("dd: tune panel " + (TunePanel.Instance.IsShown ? "opened" : "closed"));
        }

        // dd_animui: open/close animation browser panel
        private static void DdAnimUi(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (AnimBrowser.Instance == null) { t.AddString("dd: AnimBrowser not ready"); return; }
            AnimBrowser.Instance.Toggle();
            t.AddString("dd: anim browser " + (AnimBrowser.Instance.IsShown ? "opened" : "closed"));
        }

        // dd_animplay <trigger>: play one animator action on local player (for testing)
        private static void DdAnimPlay(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (args.Length < 2) { t.AddString("dd: usage dd_animplay <trigger>"); return; }
            string res;
            AnimBrowser.PlayOnPlayer(args.Args[1], out res);
            t.AddString("dd: play " + args.Args[1] + " -> " + res);
        }

        private static void DdSkillLib(Terminal.ConsoleEventArgs args)
        {
            // M8-14e：面板兜底入口（门禁在面板内，fail-closed；非房主/管理员会在屏上提示）
            SkillLibraryAdminPanel.OpenForConsole();
        }

        // dd_animscale [0.4-1.3]: adjust animation browser panel scale without restart
        private static void DdAnimScale(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (AnimBrowser.Instance == null) { t.AddString("dd: AnimBrowser not ready"); return; }
            if (args.Length >= 2)
            {
                float sc = 1f;
                float.TryParse(args.Args[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sc);
                AnimBrowser.Instance.SetScale(sc);
            }
            t.AddString("dd: anim browser scale = " + AnimBrowser.Instance.GetScale().ToString("0.00"));
        }

        // dd_animdump: 把本地玩家 Animator 全部参数按 name|type 导出 dev/baselines/anim_triggers_baseline.json
        private static void DdAnimDump(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            Animator anim = p.GetComponentInChildren<Animator>();
            if (anim == null) { t.AddString("dd: no animator"); return; }

            AnimatorControllerParameter[] ps = anim.parameters;
            if (ps == null || ps.Length == 0) { t.AddString("dd: no animator parameters"); return; }

            // 仓库根定位：开发者机器的游戏根（BepInEx.Paths.GameRootPath）下的 DouluoDaluMod dev 仓。
            // 仅开发者机器存在该目录；好友联机侧不跑 dd_animdump，不需要此路径。
            string gameRoot = BepInEx.Paths.GameRootPath;
            string outPath = string.IsNullOrEmpty(gameRoot)
                ? null
                : Path.Combine(gameRoot, "DouluoDaluMod", "dev", "baselines", "anim_triggers_baseline.json");

            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"Version\": 1,\n");
            sb.Append("  \"Parameters\": [\n");
            int count = 0;
            for (int i = 0; i < ps.Length; i++)
            {
                if (string.IsNullOrEmpty(ps[i].name)) continue;
                sb.Append("    { \"Name\": ").Append(JsonString(ps[i].name))
                  .Append(", \"Type\": \"").Append(ps[i].type.ToString()).Append("\" }");
                if (i < ps.Length - 1) sb.Append(',');
                sb.Append('\n');
                count++;
            }
            sb.Append("  ]\n");
            sb.Append("}\n");

            if (outPath == null)
            {
                t.AddString("dd: 无法定位游戏根（BepInEx.Paths.GameRootPath 为空），未写盘。请手动搬运下方 JSON 到 <仓库>/dev/baselines/anim_triggers_baseline.json（UTF-8 无 BOM + LF），参数总数=" + count.ToString());
                return;
            }

            try
            {
                string dir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
                t.AddString("dd: 已导出 " + count.ToString() + " 个 Animator 参数 -> " + outPath);
                t.AddString("dd: 搬运提示：确认该文件落在仓库 dev/baselines/ 后 git 提交；若 GameRootPath 定位异常，手动复制到 <仓库>/dev/baselines/anim_triggers_baseline.json");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[dd_animdump] write failed: " + e.Message);
                t.AddString("dd: 写盘失败: " + e.Message + "；请手动搬运到 <仓库>/dev/baselines/anim_triggers_baseline.json（UTF-8 无 BOM + LF）");
            }
        }

        private static string JsonString(string s)
        {
            var sb = new StringBuilder();
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        // dd_learnbyname <wuhunId> <skillName>: learn an exact skill by name (testing custom skills)
        private static void DdLearnByName(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            if (args.Length < 3) { t.AddString("dd: usage dd_learnbyname W01 破甲刺"); return; }
            var soul = SoulState.Ensure(p);
            var got = SkillSystem.LearnSpecific(soul, args.Args[1], args.Args[2]);
            if (got == null) t.AddString("dd: learn failed (not found / full / already learned)");
            else
            {
                if (args.Length >= 4)
                {
                    int ry;
                    if (int.TryParse(args.Args[3], out ry) && ry > 0)
                    {
                        var list = SkillSystem.ParseLearned(soul.LearnedSkills);
                        for (int i = 0; i < list.Count; i++)
                        {
                            if (list[i].Order == got.Order && list[i].Slot == got.Slot)
                            {
                                list[i].RingYear = ry;
                                break;
                            }
                        }
                        got.RingYear = ry;
                        soul.LearnedSkills = SkillSystem.SaveLearned(list);
                        soul.RefreshPassiveBonus();
                        soul.Save();
                    }
                }
                t.AddString("dd: learned " + got.WuhunId + " " + got.Name + " slot=" + got.Slot + " order=" + got.Order + " type=" + got.Type + " ringYear=" + SkillSystem.EffectiveRingYear(soul, got) + " x" + SkillSystem.SkillYearMultiplier(soul, got).ToString("0.00"));
            }
        }

        // dd_weaponforce：确保器武魂在身上（不会像 dd_weapon 那样切换）
        private static void DdWeaponForce(Terminal.ConsoleEventArgs args)
        {
            var p = Player.m_localPlayer;
            if (p == null) { args.Context.AddString("dd: no player"); return; }
            var soul = SoulState.Ensure(p);
            if (!soul.IsAwakened) { args.Context.AddString("dd: not awakened"); return; }
            // N1 修单：改「无在手则重装」——HasSoulbound 只查背包（会假绿），须读手持真值；
            // 背包有武魂但没拿在手上时重走装备路径（含反射兜底）。
            if (!SkillSystem.HasSoulbound(p))
            {
                try { SkillSystem.ActivateSoulWeapon(soul, p); } catch { }
            }
            else if (!SkillSystem.IsSoulWeaponHeld(p))
            {
                try { SkillSystem.ReequipSoulWeapon(soul, p); }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("dd: weaponforce reequip failed: " + e.Message); }
            }
            args.Context.AddString("dd: weapon active=" + SkillSystem.IsSoulWeaponHeld(p)
                + " hasSoulbound=" + SkillSystem.HasSoulbound(p));
        }

        // dd_weaponon: force-activate soul weapon/beast (for testing; dd_weapon toggles)
        private static void DdWeaponOn(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            var soul = SoulState.Ensure(p);
            if (!soul.IsAwakened) { t.AddString("dd: not awakened"); return; }
            try
            {
                if (soul.SoulCategory == "weapon")
                {
                    if (!SkillSystem.HasSoulbound(p)) SkillSystem.ActivateSoulWeapon(soul, p);
                }
                else
                {
                    if (!SkillSystem.ClawsActive) SkillSystem.ActivateSoulWeapon(soul, p);
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[dd_weaponon] weaponon failed: " + e.Message); t.AddString("dd: weaponon failed " + e.Message); return; }
            t.AddString("dd: soul active=" + SkillSystem.IsSoulActive(soul, p));
        }

        // dd_action <wuhunId> <skillName>: print resolved action spec (debug)
        private static void DdAction(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (args.Length < 3) { t.AddString("dd: usage dd_action W01 破甲刺"); return; }
            var spec = SkillCustomActions.GetAction(args.Args[1], args.Args[2]);
            if (spec == null) { t.AddString("dd: no override, using code default"); return; }
            t.AddString("dd: action raw=" + spec.Raw + " t1=" + spec.Trigger1 + " t2=" + spec.Trigger2
                + " dash=" + spec.Dash.ToString("0.0") + " block=" + spec.BlockSeconds.ToString("0.0") + " delay=" + spec.Delay.ToString("0.0"));
        }

        // dd_actions: count loaded action overrides
        private static void DdActions(Terminal.ConsoleEventArgs args)
        {
            args.Context.AddString("dd: action overrides loaded = " + SkillCustomActions.Count);
        }

        // dd_castrelease <slot>: release a channeled skill (debug)
        private static void DdCastRelease(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            int slot = args.TryParameterInt(1, 1);
            var soul = SoulState.Ensure(p);
            bool ok = SkillSystem.CastRelease(soul, p, slot);
            t.AddString("dd: castrelease slot=" + slot + " ok=" + ok);
        }

        // dd_castcancel: cancel active channeled skill (debug)
        private static void DdCastCancel(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            bool wasCharging = SkillProjectiles.IsCharging;
            SkillSystem.CancelChannel();
            t.AddString("dd: castcancel ok=" + wasCharging + " charging=" + SkillProjectiles.IsCharging);
        }

        // dd_buffinfo: show active custom buffs/debuffs (batch 3)
        private static void DdBuffInfo(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            var soul = SoulState.Ensure(p);
            string d = DdBuffs.Describe(soul, true);
            t.AddString(string.IsNullOrEmpty(d) ? "dd: no custom buffs" : "dd: " + d.Replace("\n", " | "));
        }

        // dd_buffadd <id> [value]: apply a custom buff (debug)
        private static void DdBuffAdd(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            if (args.Length < 2) { t.AddString("dd: usage dd_buffadd crit [value]"); return; }
            var soul = SoulState.Ensure(p);
            // 可选第二参数：显式指定数值（不再乘魂力倍率），供抗性封顶等端内实测精确造值
            float? overrideValue = args.Length >= 3 ? args.TryParameterFloat(2, -1f) : (float?)null;
            if (overrideValue.HasValue && overrideValue.Value < 0f) overrideValue = null;
            var b = DdBuffs.Apply(soul, args.Args[1], "debug", overrideValue);
            t.AddString(b == null ? "dd: unknown buff id" : ("dd: buff " + args.Args[1] + " value=" + b.EffectiveValue.ToString("0") + " remaining=" + b.Remaining(Time.time).ToString("0") + "s"));
        }

        // dd_buffdefs: list buff ids
        private static void DdBuffDefs(Terminal.ConsoleEventArgs args)
        {
            string s = "";
            foreach (var d in DdBuffs.Defs) s += d.Id + "(" + d.NameZh + ") ";
            args.Context.AddString("dd: buffs " + s);
        }

        // dd_buffclear
        private static void DdBuffClear(Terminal.ConsoleEventArgs args)
        {
            var p = Player.m_localPlayer;
            if (p == null) return;
            DdBuffs.Clear(SoulState.Ensure(p));
            args.Context.AddString("dd: custom buffs cleared");
        }

        // dd_soundui: toggle sound browser panel
        private static void DdSoundUi(Terminal.ConsoleEventArgs args)
        {
            if (SoundBrowser.Instance == null) { args.Context.AddString("dd: sound browser not ready"); return; }
            SoundBrowser.Instance.Toggle();
            args.Context.AddString("dd: sound browser " + (SoundBrowser.Instance.IsShown ? "shown" : "hidden"));
        }

        // dd_soundplay <prefabName>: play a sound prefab on the player
        private static void DdSoundPlay(Terminal.ConsoleEventArgs args)
        {
            if (args.Length < 2) { args.Context.AddString("dd: usage dd_soundplay sfx_sword_hit"); return; }
            bool ok = SoundBrowser.PlaySound(args.Args[1]);
            args.Context.AddString("dd: soundplay " + args.Args[1] + " ok=" + ok);
        }

        // dd_soundscale [v]: set sound browser scale
        private static void DdSoundScale(Terminal.ConsoleEventArgs args)
        {
            if (SoundBrowser.Instance == null) { args.Context.AddString("dd: not ready"); return; }
            float v = args.Length >= 2 ? args.TryParameterFloat(1, 1f) : SoundBrowser.Instance.GetScale();
            SoundBrowser.Instance.SetScale(v);
            args.Context.AddString("dd: sound browser scale=" + v.ToString("0.00"));
        }

        // dd_soundreload: reload presentation sound table (no restart)
        private static void DdSoundReload(Terminal.ConsoleEventArgs args)
        {
            SkillSounds.Reload();
            args.Context.AddString("dd: skill sounds reloaded, entries=" + SkillSounds.MapBySkillId.Count);
        }

        // dd_soundmap <wuhunId> <skillName>: show effective sound spec
        private static void DdSoundMap(Terminal.ConsoleEventArgs args)
        {
            if (args.Length < 3) { args.Context.AddString("dd: usage dd_soundmap W01 剑意护体"); return; }
            var spec = SkillSounds.Resolve("", args.Args[1], args.Args[2], "");
            if (spec == null) { args.Context.AddString("dd: no mapping (uses code default if any)"); return; }
            args.Context.AddString("dd: sound " + spec.Kind + " name=" + spec.Name + " vol=" + spec.Volume.ToString("0.0") + " pitch=" + spec.Pitch.ToString("0.0"));
        }

        // dd_sounds: list mappings
        private static void DdSoundMapList(Terminal.ConsoleEventArgs args)
        {
            string s = "";
            int n = 0;
            foreach (var kv in SkillSounds.MapBySkillId) { s += kv.Key + "=" + kv.Value.Raw + "  "; n++; if (n >= 20) break; }
            args.Context.AddString("dd: sounds(" + SkillSounds.MapBySkillId.Count + ") " + s);
        }

        // dd_clearcd: clear all skill cooldowns + truebody + beastform 收放 CD now
        private static void DdClearCd(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var p = Player.m_localPlayer;
            if (p == null) { args.Context.AddString("dd: no player"); return; }
            var soul = SoulState.Ensure(p);
            soul.Cooldowns.Clear();
            soul.TrueBodyReady = 0f;
            soul.Save();
            // 卫生债c：扩清 BeastForm 收放 CD（ReadyAt 置 0），调试连切便利 + 回归节奏。
            BeastForm.ClearCooldown();
            args.Context.AddString("dd: cooldowns cleared (incl. truebody + beastform)");
        }

        // dd_actionreload: reload presentation action table (for anim_spec edits)
        private static void DdActionReload(Terminal.ConsoleEventArgs args)
        {
            SkillCustomActions.Reload();
            args.Context.AddString("dd: action presentation reloaded, overrides=" + SkillCustomActions.Count);
        }

        // dd_setspirit <n>: set current spirit (debug auto-release etc.)
        private static void DdSetSpirit(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var p = Player.m_localPlayer;
            if (p == null) { args.Context.AddString("dd: no player"); return; }
            if (args.Length < 2) { args.Context.AddString("dd: usage dd_setspirit 40"); return; }
            var soul = SoulState.Ensure(p);
            float v = args.TryParameterFloat(1, soul.Spirit);
            soul.Spirit = Mathf.Clamp(v, 0f, soul.SpiritMax);
            soul.Save();
            args.Context.AddString("dd: spirit=" + soul.Spirit.ToString("0") + "/" + soul.SpiritMax.ToString("0"));
        }

        // dd_trueanim: 真身克隆动画驱动只读探针（M4 工单 03 路线甲原型切片，零 catch：全部判空早退）
        private static void DdTrueAnim(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var driver = BeastMorph.TrueFormDriver(p);
            if (driver == null) { t.AddString("dd: 当前无活跃真身动画驱动"); return; }
            string sub = args.Length > 1 ? args.Args[1] : "";
            if (sub == "dump")
            {
                var lines = driver.DumpParameters();
                for (int i = 0; i < lines.Length; i++) t.AddString("dd: " + lines[i]);
                return;
            }
            if (sub == "mb")
            {
                var lines = driver.DumpMonoBehaviours();
                for (int i = 0; i < lines.Length; i++) t.AddString("dd: " + lines[i]);
                return;
            }
            if (sub == "src")
            {
                t.AddString(driver.GetSourceSnapshot());
                return;
            }
            if (sub == "events")
            {
                // B7（P9甲·规格 §2.5）：只读回显当前状态 clip 的 events（函数名＋时刻），零 catch
                var evLines = driver.DumpCurrentClipEvents();
                for (int i = 0; i < evLines.Length; i++) t.AddString("dd: " + evLines[i]);
                return;
            }
            if (sub == "trigger")
            {
                string name = args.Length > 2 ? args.Args[2] : "";
                if (string.IsNullOrEmpty(name)) { t.AddString("dd: usage: dd_trueanim trigger <name>"); return; }
                bool fired = driver.TryTestTrigger(name);
                t.AddString("dd: trigger " + name + (fired ? " fired" : " not-a-trigger-on-clone"));
                return;
            }
            t.AddString(driver.GetSummaryLine());
        }

        // dd_atkspeed: report animator speed + current weapon attack info (debug why soul weapon feels faster)
        private static void DdAtkSpeed(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            var anim = p.GetComponentInChildren<Animator>();
            var w = p.GetCurrentWeapon();
            string weaponName = w != null && w.m_shared != null ? w.m_shared.m_name : "none";
            string animName = "";
            float animSpeed = -1f;
            try { animSpeed = anim != null ? anim.speed : -1f; } catch { }
            try { if (anim != null) { var st = anim.GetCurrentAnimatorStateInfo(0); animName = "hash=" + st.shortNameHash + " len=" + st.length.ToString("0.00") + " speed=" + st.speed.ToString("0.00"); } } catch { }
            string atk = "";
            try
            {
                var a = w != null && w.m_shared != null ? w.m_shared.m_attack : null;
                if (a != null)
                {
                    var fi = a.GetType().GetFields();
                    for (int i = 0; i < fi.Length; i++)
                    {
                        string n = fi[i].Name;
                        if (n.IndexOf("anim", System.StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("time", System.StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("speed", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                        object v = null;
                        try { v = fi[i].GetValue(a); } catch { }
                        if (v == null) continue;
                        atk += n + "=" + v.ToString() + " ";
                    }
                }
            }
            catch { }
            t.AddString("dd: atkspeed anim.speed=" + animSpeed.ToString("0.00") + " state[" + animName + "] weapon=" + weaponName);
            if (atk.Length > 0) t.AddString("dd: attack " + atk);
            // 对比原版 SwordIron 的 attack 数据
            try
            {
                var vgo = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab("SwordIron") : null;
                var vd = vgo != null ? vgo.GetComponent<ItemDrop>() : null;
                var va = vd != null && vd.m_itemData != null && vd.m_itemData.m_shared != null ? vd.m_itemData.m_shared.m_attack : null;
                if (va != null)
                {
                    string vs = "";
                    var fi2 = va.GetType().GetFields();
                    for (int i = 0; i < fi2.Length; i++)
                    {
                        string n = fi2[i].Name;
                        if (n.IndexOf("anim", System.StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("time", System.StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("speed", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                        object v = null;
                        try { v = fi2[i].GetValue(va); } catch { }
                        if (v == null) continue;
                        vs += n + "=" + v.ToString() + " ";
                    }
                    t.AddString("dd: vanilla SwordIron " + vs);
                }
            }
            catch { }
        }

        // dd_ballistics：M5-11 切片 C 只读诊断（当前武器弹道字段 + 真身态 + 最近本地弹道 m_vel/m_ttl/穿透），不改状态
        private static void DdBallistics(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            try
            {
                // —— 当前武器弹道字段（§H 弹数+1 需 m_projectiles 原值+1 且 m_destroyPreviousProjectile=false） ——
                var w = p.GetCurrentWeapon();
                string weaponLine;
                if (w == null || w.m_shared == null)
                {
                    weaponLine = "weapon=none";
                }
                else
                {
                    var atk = w.m_shared.m_attack;
                    if (atk == null)
                    {
                        weaponLine = "weapon=" + (w.m_shared.m_name ?? "") + " attack=null";
                    }
                    else
                    {
                        weaponLine = "weapon=" + (w.m_shared.m_name ?? "")
                            + " m_projectiles=" + atk.m_projectiles
                            + " m_destroyPreviousProjectile=" + (atk.m_destroyPreviousProjectile ? "true" : "false")
                            + " m_attackProjectile=" + (atk.m_attackProjectile != null ? atk.m_attackProjectile.name : "null");
                    }
                }
                t.AddString("dd: ballistics " + weaponLine);

                // —— 真身态 + 辅助食物档 ——
                var soul = SoulState.Local;
                string tbLine;
                if (soul == null)
                {
                    tbLine = "soul=none";
                }
                else
                {
                    bool active = soul.TrueBodyUntil > 0f && Time.time < soul.TrueBodyUntil;
                    bool food = TrueBodyRules.FoodSpecFor(soul.SoulId, soul.SoulCategory).HasValue;
                    tbLine = "soul=" + soul.SoulId + "/" + soul.SoulCategory
                        + " truebody=" + (active ? "active" : "off")
                        + " remain=" + Mathf.Max(0f, soul.TrueBodyUntil - Time.time).ToString("0") + "s"
                        + " foodSpec=" + (food ? "W22(+25%)" : "none");
                }
                t.AddString("dd: ballistics " + tbLine);

                // —— 最近本地玩家弹道（m_vel/m_owner 私有走反射；存活弹道中 ttl 最高 = 最近发射） ——
                var velF = typeof(Projectile).GetField("m_vel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var ownerF = typeof(Projectile).GetField("m_owner", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var projectiles = UnityEngine.Object.FindObjectsByType<Projectile>(FindObjectsSortMode.None);
                Projectile best = null;
                float bestTtl = -1f;
                for (int i = 0; i < projectiles.Length; i++)
                {
                    var proj = projectiles[i];
                    if (proj == null) continue;
                    object owner = ownerF != null ? ownerF.GetValue(proj) : null;
                    if (!ReferenceEquals(owner, p)) continue;
                    if (proj.m_ttl > bestTtl) { bestTtl = proj.m_ttl; best = proj; }
                }
                string projLine;
                if (best == null)
                {
                    projLine = "recentProjectile=none";
                }
                else
                {
                    float velMag = 0f;
                    if (velF != null)
                    {
                        var v = (Vector3)velF.GetValue(best);
                        velMag = v.magnitude;
                    }
                    int pierce = -1;
                    if (best.TryGetComponent<DdProjectilePierce>(out var pc)) pierce = pc.Remaining;
                    projLine = "recentProjectile m_vel=" + velMag.ToString("0.00")
                        + " m_ttl=" + best.m_ttl.ToString("0.00")
                        + " pierceRemain=" + pierce;
                }
                t.AddString("dd: ballistics " + projLine);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Console] dd_ballistics failed: " + e.Message);
                }
                t.AddString("dd: ballistics read-failed(" + e.Message + ")");
            }
        }

        // dd_pos: print local player position (test channel root)
        private static void DdPos(Terminal.ConsoleEventArgs args)
        {
            var p = Player.m_localPlayer;
            if (p == null) { args.Context.AddString("dd: no player"); return; }
            var v = p.transform.position;
            args.Context.AddString("dd: pos " + v.x.ToString("0.00") + "," + v.y.ToString("0.00") + "," + v.z.ToString("0.00"));
        }

        // dd_channelstate: print channel/root state
        // 探针波 B（W2b#1）：原四字段逐字保留，**只追加**扣魂曲线四字段（drainPerSec/drainMul/drainBase/spentTotal/tickInterval）。
        private static void DdChannelState(Terminal.ConsoleEventArgs args)
        {
            args.Context.AddString("dd: channel charging=" + SkillProjectiles.IsCharging + " slot=" + SkillProjectiles.CurrentSlot
                + " rooting=" + SkillProjectiles.IsRooting
                + " blockedInput=" + SkillProjectiles.RootBlockedInput
                + " blockedMoveDir=" + SkillProjectiles.RootBlockedMoveDir
                + ChannelDrainProbeText());
        }

        // 探针波 B：引导扣魂曲线的只读回显后缀。取值全在运行时段（SpentSpirit / TryGetDrainProbe），
        // 换算单源在 Core（ProbeFormatRules.ChannelDrainPerSecond，有值锁）。无引导/无扣魂曲线 ⇒ 四字段显式 0.00。
        private static string ChannelDrainProbeText()
        {
            DdChannelBase channel;
            float baseCost = 0f, mul = 0f, interval = 0f;
            bool hasDrain = SkillProjectiles.TryGetActiveChannel(out channel)
                && channel.TryGetDrainProbe(out baseCost, out mul, out interval);
            if (!hasDrain) { baseCost = 0f; mul = 0f; interval = 0f; }
            float spent = channel != null ? channel.SpentSpirit : 0f;
            return " drainPerSec=" + ProbeFormatRules.ChannelDrainPerSecText(baseCost, mul, interval)
                + " drainMul=" + ProbeFormatRules.TwoDecimals(mul)
                + " drainBase=" + ProbeFormatRules.TwoDecimals(baseCost)
                + " spentTotal=" + ProbeFormatRules.TwoDecimals(spent)
                + " tickInterval=" + ProbeFormatRules.TwoDecimals(interval);
        }

        // dd_speed: print current move speed + active status effect names (test channel root)
        private static void DdSpeed(Terminal.ConsoleEventArgs args)
        {
            var p = Player.m_localPlayer;
            if (p == null) { args.Context.AddString("dd: no player"); return; }
            string speed = "?";
            try
            {
                var fld = typeof(Character).GetField("m_body", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var rb = fld != null ? fld.GetValue(p) as Rigidbody : null;
                if (rb != null) speed = rb.linearVelocity.magnitude.ToString("0.00");
            }
            catch { }
            string ses = "";
            try
            {
                var list = p.GetSEMan().GetStatusEffects();
                for (int i = 0; i < list.Count; i++)
                {
                    var se = list[i];
                    if (se == null) continue;
                    ses += (string.IsNullOrEmpty(se.m_name) ? se.name : se.m_name) + " ";
                }
            }
            catch { }
            args.Context.AddString("dd: speed=" + speed + " rooting=" + SkillProjectiles.IsRooting + " ses=[" + ses.Trim() + "]");
        }

        // dd_invopen / dd_invclose：程序化开关原版背包界面（测试 Tab 界面里的属性面板）
        private static void DdInvOpen(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            try
            {
                if (InventoryGui.instance == null) { t.AddString("dd: InventoryGui 未就绪"); return; }
                InventoryGui.instance.Show(null, 0);
                t.AddString("dd: 已打开背包界面");
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[dd_invopen] invopen 失败: " + e.Message); t.AddString("dd: invopen 失败 " + e.Message); }
        }

        private static void DdInvClose(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            try
            {
                if (InventoryGui.instance != null) InventoryGui.instance.Hide();
                t.AddString("dd: 已关闭背包界面");
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[dd_invclose] invclose 失败: " + e.Message); t.AddString("dd: invclose 失败 " + e.Message); }
        }

        // dd_dropringitem <年>：强制以物品形式在当前脚边 4.5m 掉落魂环（回归测试用）
        private static void DdDropRingItem(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            int year = args.TryParameterInt(1, 8000);
            SoulRing.DropRingItem(year, p.transform.position + p.transform.forward * 4.5f + Vector3.up * 0.3f, "");
            t.AddString("dd: 已强制掉落魂环物品 " + year + " 年");
        }

        private static void DdBone(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            string slot = args.Length > 1 ? args.Args[1] : "head";
            int year = args.TryParameterInt(2, 20000);
            string slotZh = SoulBone.SlotName(slot);
            if (slotZh == slot && slot != "head") slot = "head";
            try
            {
                var inv = p.GetInventory();
                string bonePrefabName = JotunnItems.ItemPrefabName(true);
                var item = inv.AddItem(bonePrefabName, 1, 1, 0, 0L, "dd", true, true);
                if (item == null) item = inv.AddItem("Amber", 1, 1, 0, 0L, "dd", true, true);
                if (item == null) { t.AddString("dd: 背包已满"); return; }
                string sp = args.Length > 3 ? args.Args[3] : "";
                if (string.IsNullOrEmpty(sp)) sp = BoneSpecial.Roll("", year);
                // 2026-12-30（端内验证用）：可选第 5/6 参 source（同源 token，如 $enemy_greyling）/ passive（自带被动 skill_id）；
                // 「-」占位 = 空串（便于只给 passive 不给 source，如 dd_bone head 20000 fire - W01_P05）。
                string source = args.Length > 4 ? args.Args[4] : "";
                if (source == "-") source = "";
                string passive = args.Length > 5 ? args.Args[5] : "";
                if (passive == "-") passive = "";
                if (item.m_customData == null) item.m_customData = new Dictionary<string, string>();
                SoulSaveCodec.WriteBoneItemData(item.m_customData, slot, year, sp, source, passive);
                // 视觉定制（名字 + 部位图标）收进单源，且必须在上一行写 customData 之后：
                // 单源读 customData 出名字，写反则直接早退，玩家拿到模板名「魂骨」。
                SoulBone.TryRebuildItemVisual(item);
                string echo = "dd: 获得魂骨 " + SoulBone.SlotName(slot) + "（" + year + " 年，" + BoneSpecial.DisplayCsv(sp, year) + "）";
                if (source.Length > 0) echo += " 来源=" + source + "（" + BonePassiveRuntime.ResolveSourceDisplayName(source) + "）";
                if (passive.Length > 0) echo += " 被动=" + passive;
                t.AddString(echo);
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[dd_bone] 生成魂骨失败: " + e.Message); t.AddString("dd: 生成魂骨失败 " + e.Message); }
        }

        // 工单 09：自绘图标清单解析表（键数以 IconCatalog 为准）+ ObjectDB 本 mod 物品 prefab 图标扫描 + 单键探测（只读）。
        // ---------------- 魂骨 B 组纯 CLI 化（裁决书 R4.1/R4.2/R4.3）：dd_bonedrop / dd_bonepick / dd_bonestore ----------------
        // 手段替代（changelog §十八）：三条命令调用的就是 UI 那一行的原版方法——Player.DropItem（拖出丢地）/
        // ItemDrop.Interact（按 E 拾取）/ Inventory.MoveItemToThis（点击存箱），只把触发器从鼠标键盘换成控制台，
        // 不是平行实现（等价性强于已批的 cli_teleport，那个至少换了方法）。
        // 窄口径：只认 SoulBone.IsBoneItem（dd_bone 键）⇒ 结构上处置不到树脂/魂环/家当，不靠执行者自觉。
        // 破坏性纪律：部位必填（禁隐式缺省）、年份严格正整数、候选 ≠1 一律拒绝（禁隐式取最好）。
        // 输出只作执行确认，不作验收证据（验收一律走 dd_inv/dd_box/dd_hover 等既有只读探针，防自证）。
        // 单一消费点 + 禁别名（G27 教训）：搬运 API 每条恰 1 处调用，禁手工 AddItem+RemoveItem 两段（绕过魂绑守卫）。

        // dd_bonedrop <部位> [年份]：把背包里该部位的魂骨丢到脚前（F-1：DropItem 返回 bool ⇒ 丢后 6m 扫描取 dist）。
        private static void DdBoneDrop(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            if (args.Length < 2) { t.AddString("dd: 用法 dd_bonedrop <head|torso|armL|armR|legL|legR> [年份]"); return; }
            var fields = new SoulBoneCliRules.BoneDropFields();
            fields.Slot = args.Args[1];
            fields.Dist = float.NaN;
            string slot = SoulBoneCliRules.ParseSlot(args.Args[1]);
            if (slot == null)
            {
                fields.Reason = SoulBoneCliRules.ReasonBadSlot;
                t.AddString(SoulBoneCliRules.DropLine(fields));
                return;
            }
            fields.Slot = slot;
            if (args.Length > 2)
            {
                int parsedYear;
                if (!SoulBoneCliRules.ParseYear(args.Args[2], out parsedYear))
                {
                    fields.Reason = SoulBoneCliRules.ReasonBadYear;
                    t.AddString(SoulBoneCliRules.DropLine(fields));
                    return;
                }
                fields.Year = parsedYear;
            }
            try
            {
                var inv = p.GetInventory();
                var bones = SoulBone.InventoryBones(p, slot);
                var pairs = new List<KeyValuePair<string, int>>(bones.Count);
                for (int i = 0; i < bones.Count; i++)
                {
                    pairs.Add(new KeyValuePair<string, int>(SoulBone.ItemSlot(bones[i]), SoulBone.ItemYear(bones[i])));
                }
                int index;
                var outcome = SoulBoneCliRules.SelectBySlotYear(pairs, slot, fields.Year, out index);
                if (outcome != SoulBoneCliRules.BoneSelectOutcome.Ok)
                {
                    if (outcome == SoulBoneCliRules.BoneSelectOutcome.NotFound)
                    {
                        fields.Reason = SoulBoneCliRules.ReasonNotInInventory;
                    }
                    else
                    {
                        // 多候选拒绝：两颗头骨靠年份区分（head 20000 vs 100000），不给年份就搬错东西。
                        fields.Reason = SoulBoneCliRules.ReasonAmbiguous;
                        fields.Candidates = SoulBoneCliRules.CountMatches(pairs, slot, fields.Year);
                    }
                    t.AddString(SoulBoneCliRules.DropLine(fields));
                    return;
                }
                var it = bones[index];
                // 预捕获：DropItem 之后物品离包，名字/堆叠/customData/prefab 必须先取下来。
                fields.Year = SoulBone.ItemYear(it);
                fields.Stack = it.m_stack;
                fields.ItemName = it.m_shared != null ? it.m_shared.m_name : null;
                fields.CustomData = it.m_customData;
                fields.PrefabName = it.m_dropPrefab != null ? it.m_dropPrefab.name : null;
                if (it.m_dropPrefab == null)
                {
                    // 防御守卫：正常路径 JotunnItems 对魂骨模板显式自指赋值 m_dropPrefab（Amber 兜底载体自带），
                    // 只有载体链真断时才到这里——必须留日志，否则端内看到 reason 无法归因。
                    DouluoPlugin.Log.LogWarning("[Bone] dd_bonedrop 目标魂骨缺 m_dropPrefab slot=" + slot + " year=" + fields.Year);
                    fields.Reason = SoulBoneCliRules.ReasonNoDropPrefab;
                    t.AddString(SoulBoneCliRules.DropLine(fields));
                    return;
                }
                if (it.m_shared != null && it.m_shared.m_questItem)
                {
                    fields.Reason = SoulBoneCliRules.ReasonQuestItem;
                    t.AddString(SoulBoneCliRules.DropLine(fields));
                    return;
                }
                bool ok = p.DropItem(inv, it, it.m_stack);
                if (!ok)
                {
                    fields.Reason = SoulBoneCliRules.ReasonDropFailed;
                    t.AddString(SoulBoneCliRules.DropLine(fields));
                    return;
                }
                fields.Ok = true;
                // 扫描异常在辅助方法内降级为 NaN（dist=none），不翻这里的 ok——见 NearestGroundBoneDistance 异常纪律。
                fields.Dist = NearestGroundBoneDistance(p, slot, fields.Year, 6f);
                t.AddString(SoulBoneCliRules.DropLine(fields));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Bone] dd_bonedrop failed: " + e.Message);
                fields.Ok = false;
                fields.Reason = SoulBoneCliRules.ReasonDropFailed;
                t.AddString(SoulBoneCliRules.DropLine(fields));
            }
        }

        // dd_bonepick [部位] [年份] [半径]：拾取半径内最近的**地面魂骨**（走原版 ItemDrop.Interact，等价对准按 E）。
        // 三条静默失败面（icons / CanPickup / 满包）与两条补充面（焦油 / 传送中）都读运行时真值写进输出，禁黑盒。
        // 措辞订正：焦油有独立 reason=in_tar（真·前置门控）；传送中只读 Teleporting 输出、无门控无独立 token，
        // 传送中失败并不单独成 token，实际落在 reason=pickup_refused（别指望按 teleporting 字段找门控）。
        private static void DdBonePick(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            string slot = null;
            int year = 0;
            float maxDist = 6f;
            if (args.Length > 1)
            {
                slot = SoulBoneCliRules.ParseSlot(args.Args[1]);
                if (slot == null)
                {
                    t.AddString(SoulBoneCliRules.PickLineTier1(null, 0, maxDist, SoulBoneCliRules.ReasonBadSlot));
                    return;
                }
            }
            if (args.Length > 2)
            {
                if (!SoulBoneCliRules.ParseYear(args.Args[2], out year))
                {
                    t.AddString(SoulBoneCliRules.PickLineTier1(slot, 0, maxDist, SoulBoneCliRules.ReasonBadYear));
                    return;
                }
            }
            if (args.Length > 3)
            {
                float parsedDist;
                if (!float.TryParse(args.Args[3], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out parsedDist) || !(parsedDist > 0f))
                {
                    t.AddString(SoulBoneCliRules.PickLineTier1(slot, year, maxDist, SoulBoneCliRules.ReasonBadDist));
                    return;
                }
                maxDist = parsedDist;
            }
            var fields = new SoulBoneCliRules.BonePickFields();
            fields.MaxDist = maxDist;
            fields.Dist = float.NaN;
            try
            {
                var drops = UnityEngine.Object.FindObjectsByType<ItemDrop>(FindObjectsSortMode.None);
                ItemDrop best = null;
                float bestDist = maxDist;
                Vector3 pPos = p.transform.position;
                for (int i = 0; i < drops.Length; i++)
                {
                    var d = drops[i];
                    if (d == null || d.m_itemData == null) continue;
                    // 窄口径（授权边界）：只认魂骨，环/魂肴/家当永不入选。
                    if (!SoulBone.IsBoneItem(d.m_itemData)) continue;
                    if (slot != null && SoulBone.ItemSlot(d.m_itemData) != slot) continue;
                    if (year > 0 && SoulBone.ItemYear(d.m_itemData) != year) continue;
                    float dist = Vector3.Distance(d.transform.position, pPos);
                    if (dist > bestDist) continue;
                    bestDist = dist;
                    best = d;
                }
                if (best == null)
                {
                    t.AddString(SoulBoneCliRules.PickLineTier1(slot, year, maxDist, SoulBoneCliRules.ReasonNotOnGround));
                    return;
                }
                var inv = p.GetInventory();
                // Load 是 deserialize 进同一实例、不换引用（ItemDrop.Load → ItemData.Load）⇒ 入包判定可用预捕获引用。
                var data = best.m_itemData;
                fields.Slot = SoulBone.ItemSlot(data);
                fields.Year = SoulBone.ItemYear(data);
                fields.Dist = bestDist;
                fields.ItemName = data.m_shared != null ? data.m_shared.m_name : null;
                fields.InTar = best.InTar();
                fields.Icons = data.m_shared != null && data.m_shared.m_icons != null ? data.m_shared.m_icons.Length : 0;
                fields.CanPickup = best.CanPickup();
                fields.BagSpace = inv != null && inv.HaveEmptySlot();
                fields.Teleporting = p.IsTeleporting();
                if (fields.InTar)
                {
                    // 焦油里的掉落物原版会弹提示但 Interact 返回 true ⇒ 不预检就是假绿。
                    fields.Reason = SoulBoneCliRules.ReasonInTar;
                    t.AddString(SoulBoneCliRules.PickLine(fields));
                    return;
                }
                if (fields.Icons == 0)
                {
                    // 图标清单为空时原版 Humanoid.Pickup 静默 false（icons 门），先拦住并给出可读 reason。
                    fields.Reason = SoulBoneCliRules.ReasonNoIcon;
                    t.AddString(SoulBoneCliRules.PickLine(fields));
                    return;
                }
                fields.Ret = best.Interact(p, false, true);
                fields.Inbag = inv != null && inv.ContainsItem(data);
                fields.Ok = fields.Inbag;
                fields.Pending = !fields.Inbag && !fields.CanPickup;
                if (!fields.Ok)
                {
                    if (fields.Pending) fields.Reason = SoulBoneCliRules.ReasonPendingRetry;
                    else if (fields.CanPickup && !fields.BagSpace) fields.Reason = SoulBoneCliRules.ReasonNoRoomPick;
                    else fields.Reason = SoulBoneCliRules.ReasonPickupRefused;
                }
                t.AddString(SoulBoneCliRules.PickLine(fields));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Bone] dd_bonepick failed: " + e.Message);
                fields.Ok = false;
                fields.Inbag = false;
                fields.Reason = SoulBoneCliRules.ReasonPickupRefused;
                t.AddString(SoulBoneCliRules.PickLine(fields));
            }
        }

        // dd_bonestore <in|out> <部位> [年份] [#箱序号]：背包 ↔ 8m 内最近容器（走原版 Inventory.MoveItemToThis，等价点击移动）。
        // 2 参重载返回 void ⇒ 成败判定用目标容器 ContainsItem 翻转（AddItem 成功才 RemoveItem，箱满自动留袋）。
        private const float BoneStoreBoxRadius = 8f;

        private static void DdBoneStore(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            if (args.Length < 3) { t.AddString("dd: 用法 dd_bonestore <in|out> <head|torso|armL|armR|legL|legR> [年份] [#箱序号]"); return; }
            var fields = new SoulBoneCliRules.BoneStoreFields();
            string dir = args.Args[1];
            fields.Dir = dir;
            fields.Slot = args.Args[2];
            fields.BoxDist = float.NaN;
            if (dir != "in" && dir != "out")
            {
                fields.Reason = SoulBoneCliRules.ReasonBadDir;
                t.AddString(SoulBoneCliRules.StoreLine(fields));
                return;
            }
            string slot = SoulBoneCliRules.ParseSlot(args.Args[2]);
            if (slot == null)
            {
                fields.Reason = SoulBoneCliRules.ReasonBadSlot;
                t.AddString(SoulBoneCliRules.StoreLine(fields));
                return;
            }
            fields.Slot = slot;
            int year = 0;
            int boxIdx = 0;
            int at = 3;
            if (at < args.Length)
            {
                string token = args.Args[at];
                if (token.StartsWith("#", StringComparison.Ordinal))
                {
                    if (!TryParseBoxIndex(token, out boxIdx))
                    {
                        fields.Reason = SoulBoneCliRules.ReasonBadIdx;
                        t.AddString(SoulBoneCliRules.StoreLine(fields));
                        return;
                    }
                    at++;
                }
                else
                {
                    if (!SoulBoneCliRules.ParseYear(token, out year))
                    {
                        fields.Reason = SoulBoneCliRules.ReasonBadYear;
                        t.AddString(SoulBoneCliRules.StoreLine(fields));
                        return;
                    }
                    at++;
                    if (at < args.Length)
                    {
                        if (!TryParseBoxIndex(args.Args[at], out boxIdx))
                        {
                            fields.Reason = SoulBoneCliRules.ReasonBadIdx;
                            t.AddString(SoulBoneCliRules.StoreLine(fields));
                            return;
                        }
                        at++;
                    }
                }
            }
            if (at < args.Length)
            {
                // 多余参数不静默忽略（位置式参数错位最容易搬错东西）。
                fields.Reason = SoulBoneCliRules.ReasonBadIdx;
                t.AddString(SoulBoneCliRules.StoreLine(fields));
                return;
            }
            fields.Year = year;
            try
            {
                var containers = UnityEngine.Object.FindObjectsByType<Container>(FindObjectsSortMode.None);
                var near = new List<KeyValuePair<float, Container>>(8);
                Vector3 pPos = p.transform.position;
                for (int i = 0; i < containers.Length; i++)
                {
                    var box = containers[i];
                    if (box == null || box.gameObject == null) continue;
                    float dist = Vector3.Distance(box.transform.position, pPos);
                    if (dist > BoneStoreBoxRadius) continue;
                    near.Add(new KeyValuePair<float, Container>(dist, box));
                }
                if (near.Count == 0)
                {
                    fields.Reason = SoulBoneCliRules.ReasonNoBox;
                    t.AddString(SoulBoneCliRules.StoreLine(fields));
                    return;
                }
                // 近→远（与 dd_box 同范式）；同距并列 Sort 非稳定 ⇒ 报告一律以 box= 名字自证。
                near.Sort((a, b) => a.Key.CompareTo(b.Key));
                if (boxIdx >= near.Count)
                {
                    fields.Reason = SoulBoneCliRules.ReasonNoBox;
                    t.AddString(SoulBoneCliRules.StoreLine(fields));
                    return;
                }
                var target = near[boxIdx].Value;
                fields.BoxName = !string.IsNullOrEmpty(target.m_name) ? target.m_name : target.gameObject.name;
                fields.BoxDist = near[boxIdx].Key;
                fields.BoxIdx = boxIdx;
                if (!target.IsOwner())
                {
                    // 非 owner 写入会被 Container.Load（DataRevision 早退）覆盖 ⇒ 拒写，不做第二次尝试。
                    fields.Reason = SoulBoneCliRules.ReasonNotOwner;
                    t.AddString(SoulBoneCliRules.StoreLine(fields));
                    return;
                }
                fields.Owner = true;
                var boxInv = target.GetInventory();
                if (boxInv == null)
                {
                    fields.Reason = SoulBoneCliRules.ReasonNoBox;
                    t.AddString(SoulBoneCliRules.StoreLine(fields));
                    return;
                }
                var bagInv = p.GetInventory();
                var chosen = new List<ItemDrop.ItemData>();
                Inventory src;
                Inventory dest;
                if (dir == "in")
                {
                    chosen = SoulBone.InventoryBones(p, slot);
                    src = bagInv;
                    dest = boxInv;
                }
                else
                {
                    var all = boxInv.GetAllItems();
                    for (int i = 0; i < all.Count; i++)
                    {
                        var candidate = all[i];
                        if (candidate == null || !SoulBone.IsBoneItem(candidate)) continue;
                        if (SoulBone.ItemSlot(candidate) != slot) continue;
                        chosen.Add(candidate);
                    }
                    src = boxInv;
                    dest = bagInv;
                }
                var pairs = new List<KeyValuePair<string, int>>(chosen.Count);
                for (int i = 0; i < chosen.Count; i++)
                {
                    pairs.Add(new KeyValuePair<string, int>(SoulBone.ItemSlot(chosen[i]), SoulBone.ItemYear(chosen[i])));
                }
                int index;
                var outcome = SoulBoneCliRules.SelectBySlotYear(pairs, slot, year, out index);
                if (outcome != SoulBoneCliRules.BoneSelectOutcome.Ok)
                {
                    if (outcome == SoulBoneCliRules.BoneSelectOutcome.NotFound)
                    {
                        fields.Reason = dir == "in" ? SoulBoneCliRules.ReasonNotInInventory : SoulBoneCliRules.ReasonNotInBox;
                    }
                    else
                    {
                        fields.Reason = SoulBoneCliRules.ReasonAmbiguous;
                        fields.Candidates = SoulBoneCliRules.CountMatches(pairs, slot, year);
                    }
                    t.AddString(SoulBoneCliRules.StoreLine(fields));
                    return;
                }
                var it = chosen[index];
                if (dir == "in" && p.IsItemEquiped(it))
                {
                    // UI 点击移动的前置是 UnequipItem（命令不复制该前置）⇒ 已装备件一律拒绝，不静默搬走。
                    fields.Reason = SoulBoneCliRules.ReasonEquipped;
                    t.AddString(SoulBoneCliRules.StoreLine(fields));
                    return;
                }
                // 预捕获：搬运成功后物品已在目标容器，名字/堆叠/customData/图标/prefab 先取下来。
                fields.Year = SoulBone.ItemYear(it);
                fields.Stack = it.m_stack;
                fields.ItemName = it.m_shared != null ? it.m_shared.m_name : null;
                fields.CustomData = it.m_customData;
                fields.PrefabName = it.m_dropPrefab != null ? it.m_dropPrefab.name : null;
                fields.IconNames = BoneIconNames(it);
                dest.MoveItemToThis(src, it);
                fields.Ok = dest.ContainsItem(it);
                if (!fields.Ok) fields.Reason = dir == "in" ? SoulBoneCliRules.ReasonStoreNoRoom : SoulBoneCliRules.ReasonBagFull;
                t.AddString(SoulBoneCliRules.StoreLine(fields));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Bone] dd_bonestore failed: " + e.Message);
                fields.Ok = false;
                fields.Reason = dir == "in" ? SoulBoneCliRules.ReasonStoreNoRoom : SoulBoneCliRules.ReasonBagFull;
                t.AddString(SoulBoneCliRules.StoreLine(fields));
            }
        }

        // dd_bonedrop 的 dist 后扫描（F-1）：DropItem 只返回 bool、拿不到落地物引用 ⇒ 丢后扫 6m 内最近匹配。
        // 只统计不搬运；找不到 ⇒ NaN（输出 dist=none，不影响 ok=）。同部位同年份的旧地面骨也会被算进来（登记边界）。
        // 异常纪律（Spec N-1）：扫描跑在 DropItem **已成功之后**，是只读补充信息 ⇒ 自身吞异常降级 NaN（dist=none），
        // 绝不让它冒泡到命令体的 catch 把既成事实 ok=1 翻成 reason=drop_failed。异常必留日志（Gate b 不许静默）。
        private static float NearestGroundBoneDistance(Player p, string slot, int year, float radius)
        {
            try
            {
                float best = float.NaN;
                float bestDist = radius;
                Vector3 pPos = p.transform.position;
                var drops = UnityEngine.Object.FindObjectsByType<ItemDrop>(FindObjectsSortMode.None);
                for (int i = 0; i < drops.Length; i++)
                {
                    var d = drops[i];
                    if (d == null || d.m_itemData == null) continue;
                    if (!SoulBone.IsBoneItem(d.m_itemData)) continue;
                    if (SoulBone.ItemSlot(d.m_itemData) != slot) continue;
                    if (SoulBone.ItemYear(d.m_itemData) != year) continue;
                    float dist = Vector3.Distance(d.transform.position, pPos);
                    if (dist > bestDist) continue;
                    bestDist = dist;
                    best = dist;
                }
                return best;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Bone] dd_bonedrop 6m 扫描失败（降级 dist=none，不动 ok）: " + e.Message);
                return float.NaN;
            }
        }

        // 实例级图标名清单（m_shared.m_icons → texture.name），与 dd_inv/dd_box 同源口径；空清单交 IconCsv 出 none。
        private static List<string> BoneIconNames(ItemDrop.ItemData it)
        {
            var names = new List<string>();
            if (it == null || it.m_shared == null) return names;
            var icons = it.m_shared.m_icons;
            if (icons == null) return names;
            for (int n = 0; n < icons.Length; n++)
            {
                var icon = icons[n];
                names.Add(icon == null ? null : (icon.texture != null ? icon.texture.name : icon.name));
            }
            return names;
        }

        // 箱序号 token：接受 `#<n>` 与裸 `<n>`，必须 int ≥0（缺省 0 由调用方给）。
        private static bool TryParseBoxIndex(string token, out int index)
        {
            index = 0;
            if (string.IsNullOrEmpty(token)) return false;
            string text = token.StartsWith("#", StringComparison.Ordinal) ? token.Substring(1) : token;
            if (text.Length == 0) return false;
            int parsed;
            if (!int.TryParse(text, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out parsed)) return false;
            if (parsed < 0) return false;
            index = parsed;
            return true;
        }

        private static void DdIcons(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (args.Length > 1 && args.Args[1] == "probe" && args.Length > 2)
            {
                string key = args.Args[2];
                string path = DataPaths.IconFile(key);
                bool fileOk = !string.IsNullOrEmpty(path) && File.Exists(path);
                ProcAssets.Resolve(key, () => ProcAssets.CreateIcon(true, Color.white));
                string src; int w; int h;
                ProcAssets.TryGetIconSource(key, out src, out w, out h);
                t.AddString("dd: probe " + key + " file=" + (fileOk ? "ok" : "missing") + " src=" + src + " size=" + w + "x" + h);
                return;
            }

            try
            {
                t.AddString("dd: icons " + IconCatalog.IconKeys.Length + " keys");
                foreach (string key in IconCatalog.IconKeys)
                {
                    string path = DataPaths.IconFile(key);
                    bool fileOk = !string.IsNullOrEmpty(path) && File.Exists(path);
                    ProcAssets.Resolve(key, () => ProcAssets.CreateIcon(true, Color.white));
                    string src; int w; int h;
                    ProcAssets.TryGetIconSource(key, out src, out w, out h);
                    t.AddString("  " + key + " file=" + (fileOk ? "ok" : "missing") + " src=" + src + " size=" + w + "x" + h);
                }

                if (ObjectDB.instance != null && ObjectDB.instance.m_items != null)
                {
                    int scanned = 0;
                    foreach (var item in ObjectDB.instance.m_items)
                    {
                        if (item == null || item.name == null) continue;
                        if (!item.name.StartsWith("Dd", StringComparison.Ordinal)) continue;
                        var drop = item.GetComponent<ItemDrop>();
                        if (drop == null || drop.m_itemData == null || drop.m_itemData.m_shared == null) continue;
                        var icons = drop.m_itemData.m_shared.m_icons;
                        if (icons == null || icons.Length == 0 || icons[0] == null) continue;
                        var sp = icons[0];
                        string texName = sp.texture != null ? sp.texture.name : "null";
                        string dims = sp.texture != null ? (sp.texture.width + "x" + sp.texture.height) : "0x0";
                        t.AddString("  prefab " + item.name + " icon=" + texName + " size=" + dims);
                        scanned++;
                    }
                    t.AddString("  prefabs scanned=" + scanned);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("dd: 图标扫描失败 " + e.Message);
                t.AddString("dd: 图标扫描失败 " + e.Message);
            }
        }

        private static void DdWeaponInfo(Terminal.ConsoleEventArgs args)        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var s = SoulState.Ensure(p);
            if (s.SoulCategory != "weapon")
            {
                t.AddString("dd: 当前武魂不是器武魂（" + s.SoulName + "）");
                return;
            }
            string want = SkillSystem.TierPrefab(s);
            if (string.IsNullOrEmpty(want)) want = SkillSystem.ArmorPrefab(s);
            bool wantArmor = SkillSystem.ArmorPrefab(s) != null;
            string have = "无";
            try
            {
                var items = p.GetInventory().GetAllItems();
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it != null && it.m_customData != null && it.m_customData.ContainsKey("dd_soulbound"))
                    {
                        bool isArmor = it.m_shared != null && (it.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Helmet
                            || it.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Chest
                            || it.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Legs);
                        if (isArmor != wantArmor) continue;
                        have = it.m_dropPrefab != null ? it.m_dropPrefab.name : "?";
                        have += "（" + (it.m_shared != null ? it.m_shared.m_name : "?") + "）";
                        if (it.m_shared != null)
                        {
                            if (it.m_shared.m_armor > 0f)
                            {
                                have += " 护甲 " + it.m_shared.m_armor.ToString("0");
                            }
                            if (it.m_shared.m_blockPower > 0f)
                            {
                                have += " 格挡=" + it.m_shared.m_blockPower.ToString("0.0");
                            }
                            var d = it.m_shared.m_damages;
                            have += " 伤害 钝" + d.m_blunt.ToString("0") + "/斩" + d.m_slash.ToString("0") + "/刺" + d.m_pierce.ToString("0")
                                + "/火" + d.m_fire.ToString("0") + "/冰" + d.m_frost.ToString("0") + "/雷" + d.m_lightning.ToString("0") + "/毒" + d.m_poison.ToString("0")
                                + "/灵" + d.m_spirit.ToString("0");
                            have += " 弹药类型=" + (it.m_shared.m_ammoType ?? "");
                            have += " 类型=" + it.m_shared.m_itemType;
                            var wdef = WuhunData.ById(s.SoulId);
                            if (wdef != null) have += " 双手=" + wdef.TwoHanded + " 面板x" + wdef.BasePanelMult.ToString("0.00") + " 成长x" + wdef.GrowthMult.ToString("0.00");
                            if (it.m_shared.m_attack != null)
                            {
                                have += " 装填=" + it.m_shared.m_attack.m_requiresReload + "/" + it.m_shared.m_attack.m_reloadTime.ToString("0.0");
                                have += " Eitr=" + it.m_shared.m_attack.m_attackEitr.ToString("0.0");
                            }
                        }
                        break;
                    }
                }
            }
            catch { }
            t.AddString("dd: 武魂 " + SoulModels.CurrentName(s) + " Lv." + s.Level + " 模型档位 " + SoulModels.EffectiveTier(s) + " 目标 " + (want ?? "无") + " 当前 " + have);
            if (s.SoulId == "W07" || s.SoulId == "W08")
            {
                var proj = SkillSystem.SpiritProjectilePrefab(s.SoulId);
                string projText;
                if (proj == null) projText = "未找到（魂力弹道会失败）";
                else
                {
                    projText = proj.name + (proj.GetComponent<Projectile>() != null ? "（含 Projectile 组件）" : "（缺 Projectile 组件！）");
                }
                t.AddString("dd: 魂力弹道 prefab=" + projText
                    + "  真实箭=" + SkillSystem.HasAmmoType(p, "$ammo_arrows")
                    + "  真实弩箭=" + SkillSystem.HasAmmoType(p, "$ammo_bolts")
                    + "  每次魂力=" + PerShotSpiritCost(s).ToString("0"));
            }
        }

        private static void DdSetSoul(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            if (args.Length < 2) { t.AddString("dd: 用法 dd_setsoul B18"); return; }
            var def = WuhunData.ById(args.Args[1]);
            if (def == null) { t.AddString("dd: 找不到武魂 " + args.Args[1]); return; }
            var s = SoulState.Ensure(p);
            // M5-03 S2 拍板 3：真身期禁切魂（避免真身态跨武魂残留；先等真身结束）。
            if (Time.time < s.TrueBodyUntil)
            {
                t.AddString("dd: 真身期间无法切换武魂（先等真身结束）");
                return;
            }
            // 工单 09：可选第 3 参 [tier] 确定性构造档位（如 dd_setsoul W21 0/1）；不传则维持觉醒随机档位
            int tier = args.TryParameterInt(2, -1);
            if (!string.Equals(s.SoulId, def.Id, StringComparison.Ordinal))
            {
                // 工单 01 拍板⑥：换魂 = 技能+魂环全清，统一走共享核心原子序列
                // （退附体→收魂绑装备→结束真身→清槽重绑→改 SoulId→Save 一次收尾）；任一步失败停机补偿，禁半态。
                int modelTier;
                if (def.Category == "weapon")
                {
                    if (tier >= 0)
                    {
                        int n = SoulModels.Count(def.Id);
                        modelTier = n > 1 ? Mathf.Clamp(tier, 0, n - 1) : 0;
                    }
                    else
                    {
                        modelTier = SoulModels.RollModelTier(def.Id);
                    }
                }
                else
                {
                    modelTier = 0;
                }

                string prevId = s.SoulId;
                string prevCategory = s.SoulCategory;
                int prevTier = s.ModelTier;
                float prevMastery = s.Mastery;
                int prevLevel = s.Level;
                float prevExp = s.Exp;
                string prevSkills = s.LearnedSkills;
                // 单 C2：精调表进回滚快照（清孤儿会改写 TuneTable，序列失败必须一并还原）
                string prevTune = s.TuneTable;
                List<AbsorbedRingRecord> prevRings = s.Rings;
                Dictionary<int, float> prevCooldowns = s.Cooldowns;
                // 成长路线批 B2（spec §2.5）：异武魂换魂清空当前路线（预设保留）；失败补偿时原样写回。
                string prevGrowthRoute = GrowthRouteRuntime.SnapshotRouteWire(s);

                var plan = SoulResetRules.BuildPlan(SoulResetRules.Variant.FullClear);
                var actions = new SoulResetRules.DelegateActions
                {
                    // 退附体（含 30s 兽魂爪硬还原）
                    DetachBeastHandler = () =>
                    {
                        try
                        {
                            if (BeastForm.Active) BeastForm.Exit(p, "");
                            SkillSystem.RestoreClaws(p);
                            return true;
                        }
                        catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[dd_setsoul] 退附体失败：" + e.Message); return false; }
                    },
                    // 收魂绑装备
                    CollectSoulboundGearHandler = () =>
                    {
                        try { SkillSystem.RemoveSoulboundGear(p); return true; }
                        catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[dd_setsoul] 收魂绑装备失败：" + e.Message); return false; }
                    },
                    // 结束真身：撤销真身残留（账本/武器因子/视觉），冷却 TrueBodyReady 保留（工单 06 切片 F）
                    EndTrueBodyHandler = () =>
                    {
                        try { SkillSystem.EndTrueBody(s, p); return true; }
                        catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[dd_setsoul] 结束真身失败：" + e.Message); return false; }
                    },
                    // G44（12 单 c 片）：换魂清槽重绑（替身身份随武魂定义走，换魂后残留无意义）
                    // G24 C4-3：连招窗口账本同一失效点，同步清（本地计时态不跨身份泄漏）
                    ClearSlotRebindsHandler = () =>
                    {
                        try
                        {
                            SkillSlotRebindRuntime.Clear(s);
                            // 片 4c-3（A-new-3 / B-4）：换魂链的域活性清场（v4 真 toggle 恒空 ⇒ TickToggles 的
                            // SoulId 比对链已灭，18 条无限域 + W16 工坊 + W13 平台必须在这里显式清）。
                            // 顺序拍死：先按域账本逐技 RecallOwnedBy（触发域结束清理），再清剩余钩子条目。
                            SkillSystem.ClearSkillOwnedStateForSoulChange(p, s);
                            return true;
                        }
                        catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[dd_setsoul] 清槽重绑失败：" + e.Message); return false; }
                    },
                    // 改 SoulId + 全清落地：清项按核心 plan.Scope 分支（MIN-1 单源闭环，禁宿主另写清项清单）；
                    // 契合度/魂力不动；等级按 MAJ-1 尘拍板同步降级（环清零→上限回落，防读档静默钳级不可逆）。
                    ApplySoulIdentityHandler = () =>
                    {
                        s.SoulId = def.Id;
                        s.SoulCategory = def.Category;
                        s.ModelTier = modelTier;
                        // 成长路线批 B2（spec §2.5）：换魂成功分支清当前路线、保留预设（同武魂重置分支不触发）
                        GrowthRouteRuntime.OnSoulIdentityChanged(s);
                        if ((plan.Scope & SoulResetRules.ClearScope.Skills) != 0) s.LearnedSkills = "";
                        if ((plan.Scope & SoulResetRules.ClearScope.Rings) != 0) s.Rings = new List<AbsorbedRingRecord>();
                        if ((plan.Scope & SoulResetRules.ClearScope.Cooldowns) != 0) s.Cooldowns = new Dictionary<int, float>();
                        // MAJ-1 尘拍板：环清零后按 dd_trimrings 口径当场同步降级（等级钳到新上限、Exp 清零），
                        // 必须留审计日志；Reroll 保留环变体无此步（环保留→上限不变，不受影响）。
                        if ((plan.Scope & SoulResetRules.ClearScope.Rings) != 0)
                        {
                            int levelBefore = s.Level;
                            if (SoulResetRules.SyncLevelAfterFullClear(s.Level, s.Exp, SoulState.ConfiguredMaxLevel, out int newLevel, out float newExp))
                            {
                                s.Level = newLevel;
                                s.Exp = newExp;
                                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[dd_setsoul] 换魂全清：环清零等级上限回落，同步降级 Lv" + levelBefore + " -> Lv" + s.Level + "（Exp 清零，与 dd_trimrings 同口径）");
                            }
                        }
                        s.RefreshAffixBonus();
                        s.RefreshPassiveBonus();
                        return true;
                    },
                    // 全清变体无补发钩子（核心序列不含 preserved_rings_hook 步；防御性 false）
                    OnPreservedRingsHandler = () => false,
                    // 落盘收尾一次（不逐步骤存）
                    SaveHandler = () =>
                    {
                        try
                        {
                            // 单 C2：换魂后技能集合已变 ⇒ 落盘前清精调孤儿条目
                            TuneInvestmentRuntime.PruneOrphans(s);
                            s.Save();
                            return true;
                        }
                        catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[dd_setsoul] 保存失败：" + e.Message); return false; }
                    },
                    // 停机补偿：还原换魂前字段（apply 前失败时字段本就未动，还原幂等无害；等级/Exp 亦一并还原）
                    CompensateHandler = (failedStep) =>
                    {
                        s.SoulId = prevId;
                        s.SoulCategory = prevCategory;
                        s.ModelTier = prevTier;
                        s.Mastery = prevMastery;
                        s.LearnedSkills = prevSkills;
                        s.TuneTable = prevTune;
                        s.Rings = prevRings;
                        s.Cooldowns = prevCooldowns;
                        s.Level = prevLevel;
                        s.Exp = prevExp;
                        // 成长路线批 B2：补偿时一并还原被清的当前路线
                        GrowthRouteRuntime.RestoreRouteWire(s, prevGrowthRoute);
                        s.RefreshAffixBonus();
                        s.RefreshPassiveBonus();
                    }
                };
                var result = SoulResetRules.Execute(plan, actions, new SoulResetAuditLog());
                if (!result.Success)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogError("[dd_setsoul] 换魂序列失败（步骤 " + result.FailedStep + "），已停机补偿，未落盘");
                    t.AddString("dd: 换魂失败（" + result.FailedStep + "），已回滚，未保存");
                    return;
                }
            }
            else
            {
                // 同武魂重设（非换魂）：维持旧行为——仅档位重设，不清技能/环/冷却
                s.SoulId = def.Id;
                s.SoulCategory = def.Category;
                if (def.Category == "weapon")
                {
                    if (tier >= 0)
                    {
                        int n = SoulModels.Count(def.Id);
                        s.ModelTier = n > 1 ? Mathf.Clamp(tier, 0, n - 1) : 0;
                    }
                    else
                    {
                        s.ModelTier = SoulModels.RollModelTier(def.Id);
                    }
                }
                else
                {
                    s.ModelTier = 0;
                }
                s.RefreshAffixBonus();
                s.RefreshPassiveBonus();
                s.Save();
            }
            // R-s2 s2d：主名用基础武魂名（wuhun.csv 的「剑」），与工坊 wuhun_id 下拉同口径；档位名（s.SoulName）
            // 是「当前外观」，仅器武魂并列提示——同屏两个名字（剑 vs 黑金属剑）是「武魂名 vs 当前外观档位名」，
            // 两名都对，改回显口径而非数据。
            t.AddString("dd: 武魂设为 " + def.Id + " " + def.Name + "（" + def.Category + "，模型档位 " + s.ModelTier + " 固定" + (tier >= 0 ? "，tier 参数指定" : "") + (def.Category == "weapon" ? "，当前外观：" + s.SoulName : "") + "）");
        }

        // 清回未觉醒态（测试/管理用）：端内回归反复验收「三卡觉醒流」的前置，也是管理员重置手段。
        // 后端不另写：直接复用 SoulResetRules.FullClear 全清变体（实读 src/Core/SoulResetRules.cs:74，
        // ClearScope = Skills|Rings|Cooldowns ⇒ 该变体清环，不存在「保留环」口径），与 dd_setsoul 换魂序列同机；
        // 清项一律按 plan.Scope 分支落地，禁在本方法里另写清项清单。
        // 本命令在 apply 步的额外单点（核心 ClearScope 只覆盖 dd_skills/dd_rings/dd_cd 三键）：
        //   ① 身份字段归零（SoulId/SoulCategory/ModelTier/Mastery/RerollCount）——dd_setsoul 是换成另一个武魂，本命令是回到无武魂；
        //   ② 魂骨装备态（s.Bones 登记簿）清空——无武魂承载魂骨，等价新角色；背包里的魂骨物品不动（是玩家财产，删除不可逆）。
        // 等级口径与 dd_setsoul / dd_trimrings 一致：环清零 ⇒ 上限回落 ⇒ 同步降级（不重置到 Lv1，防清环外的额外破坏）。
        private static void DdClearSoul(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var s = SoulState.Ensure(p);
            if (s.IsReadOnly) { t.AddString("dd: 只读保护模式（存档版本过高），拒绝清魂"); return; }
            // 与 dd_setsoul 同口径：真身期禁操作（先等真身结束，避免真身态跨身份残留）
            if (Time.time < s.TrueBodyUntil)
            {
                t.AddString("dd: 真身期间无法清魂（先等真身结束）");
                return;
            }

            string prevId = s.SoulId;
            string prevCategory = s.SoulCategory;
            int prevTier = s.ModelTier;
            float prevMastery = s.Mastery;
            int prevRerolls = s.RerollCount;
            int prevLevel = s.Level;
            float prevExp = s.Exp;
            string prevSkills = s.LearnedSkills;
            string prevBones = s.Bones;
            // 单 C2 同源：精调表也进回滚快照（序列失败必须一并还原，不留半态）
            string prevTune = s.TuneTable;
            List<AbsorbedRingRecord> prevRings = s.Rings;
            Dictionary<int, float> prevCooldowns = s.Cooldowns;
            // 成长路线批 B2（spec §2.5）：dd_clearsoul 归零 SoulId ⇒ 清空当前路线（预设保留）；失败补偿原样写回。
            string prevGrowthRoute = GrowthRouteRuntime.SnapshotRouteWire(s);

            bool wasAwakened = s.IsAwakened;
            int ringsBefore = s.RingsAbsorbed;
            string prevSoulName = s.SoulName;

            var plan = SoulResetRules.BuildPlan(SoulResetRules.Variant.FullClear);
            var actions = new SoulResetRules.DelegateActions
            {
                // 退附体（含 30s 兽魂爪硬还原）
                DetachBeastHandler = () =>
                {
                    try
                    {
                        if (BeastForm.Active) BeastForm.Exit(p, "");
                        SkillSystem.RestoreClaws(p);
                        return true;
                    }
                    catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[dd_clearsoul] 退附体失败：" + e.Message); return false; }
                },
                // 收魂绑装备（清魂前把武魂武器/魂绑物收回，不留绑定孤儿）
                CollectSoulboundGearHandler = () =>
                {
                    try { SkillSystem.RemoveSoulboundGear(p); return true; }
                    catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[dd_clearsoul] 收魂绑装备失败：" + e.Message); return false; }
                },
                // 结束真身：撤销真身残留（账本/武器因子/视觉）
                EndTrueBodyHandler = () =>
                {
                    try { SkillSystem.EndTrueBody(s, p); return true; }
                    catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[dd_clearsoul] 结束真身失败：" + e.Message); return false; }
                },
                // G44 / G24 C4-3：槽重绑账本 + 连招窗口账本同步清（本地计时态不跨身份泄漏）
                ClearSlotRebindsHandler = () =>
                {
                    try
                    {
                        SkillSlotRebindRuntime.Clear(s);
                        // 片 4c-3（A-new-3 / B-4）：域活性清场（同 dd_setsoul 口径；先拆域再清剩余条目）
                        SkillSystem.ClearSkillOwnedStateForSoulChange(p, s);
                        return true;
                    }
                    catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[dd_clearsoul] 清槽重绑失败：" + e.Message); return false; }
                },
                // 身份归零 + 全清落地：清项按核心 plan.Scope 分支（单源闭环，禁宿主另写清项清单）
                ApplySoulIdentityHandler = () =>
                {
                    s.SoulId = "";
                    s.SoulCategory = "";
                    s.ModelTier = 0;
                    s.Mastery = 0f;
                    s.RerollCount = 0;
                    // 成长路线批 B2（spec §2.5）：dd_clearsoul（SoulId 清空）与换魂同口径清当前路线、保留预设
                    GrowthRouteRuntime.OnSoulIdentityChanged(s);
                    if ((plan.Scope & SoulResetRules.ClearScope.Skills) != 0) s.LearnedSkills = "";
                    if ((plan.Scope & SoulResetRules.ClearScope.Rings) != 0) s.Rings = new List<AbsorbedRingRecord>();
                    if ((plan.Scope & SoulResetRules.ClearScope.Cooldowns) != 0) s.Cooldowns = new Dictionary<int, float>();
                    // 魂骨装备态：无武魂承载魂骨 ⇒ 登记簿清空（不动背包里的魂骨物品）
                    s.Bones = "";
                    s.RefreshBoneBonus();
                    // 环清零 ⇒ 等级上限回落 ⇒ 当场同步降级（防读档静默钳级不可逆）；降级必留审计日志
                    if ((plan.Scope & SoulResetRules.ClearScope.Rings) != 0)
                    {
                        int levelBefore = s.Level;
                        if (SoulResetRules.SyncLevelAfterFullClear(s.Level, s.Exp, SoulState.ConfiguredMaxLevel, out int newLevel, out float newExp))
                        {
                            s.Level = newLevel;
                            s.Exp = newExp;
                            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[dd_clearsoul] 清魂全清：环清零等级上限回落，同步降级 Lv" + levelBefore + " -> Lv" + s.Level + "（Exp 清零，与 dd_trimrings 同口径）");
                        }
                    }
                    s.RefreshAffixBonus();
                    s.RefreshPassiveBonus();
                    return true;
                },
                // 全清变体无补发钩子（核心序列不含 preserved_rings_hook 步；防御性 false）
                OnPreservedRingsHandler = () => false,
                // 落盘收尾一次（不逐步骤存；技能集合已清空 ⇒ 先清精调孤儿条目）
                SaveHandler = () =>
                {
                    try
                    {
                        TuneInvestmentRuntime.PruneOrphans(s);
                        s.Save();
                        return true;
                    }
                    catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[dd_clearsoul] 保存失败：" + e.Message); return false; }
                },
                // 停机补偿：还原清魂前全部字段（apply 前失败时字段未动，还原幂等无害）
                CompensateHandler = (failedStep) =>
                {
                    s.SoulId = prevId;
                    s.SoulCategory = prevCategory;
                    s.ModelTier = prevTier;
                    s.Mastery = prevMastery;
                    s.RerollCount = prevRerolls;
                    s.LearnedSkills = prevSkills;
                    s.Bones = prevBones;
                    s.TuneTable = prevTune;
                    s.Rings = prevRings;
                    s.Cooldowns = prevCooldowns;
                    s.Level = prevLevel;
                    s.Exp = prevExp;
                    // 成长路线批 B2：补偿时一并还原被清的当前路线
                    GrowthRouteRuntime.RestoreRouteWire(s, prevGrowthRoute);
                    s.RefreshAffixBonus();
                    s.RefreshBoneBonus();
                    s.RefreshPassiveBonus();
                }
            };
            var result = SoulResetRules.Execute(plan, actions, new SoulResetAuditLog());
            if (!result.Success)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogError("[dd_clearsoul] 清魂序列失败（步骤 " + result.FailedStep + "），已停机补偿，未落盘");
                t.AddString("dd: 清魂失败（" + result.FailedStep + "），已回滚，未保存");
                return;
            }
            t.AddString("dd: 已清回未觉醒态" + (wasAwakened ? "（原武魂 " + prevSoulName + "，清掉 " + ringsBefore + " 环）" : "")
                + "：武魂/契合度/洗练次数已归零，魂技·魂环·冷却已清，魂骨装备态已清（背包里的魂骨物品未动），已保存，可重新觉醒");
        }

        private static void DdInv(Terminal.ConsoleEventArgs args)        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            try
            {
                var items = p.GetInventory().GetAllItems();
                int shown = 0;
                for (int i = 0; i < items.Count && shown < 40; i++)
                {
                    var it = items[i];
                    if (it == null || it.m_shared == null) continue;
                if (it.m_shared.m_name != null && it.m_shared.m_name.StartsWith("武魂·")) continue;
                    string extra = "";
                    if (it.m_customData != null && it.m_customData.Count > 0)
                    {
                        foreach (var kv in it.m_customData) extra += kv.Key + "=" + kv.Value + " ";
                    }
                    // 探针波 A：实例级图标（魂骨图标是 instance clone 的 m_icons，见 SoulBone.TryRebuildItemVisual；
                    // ObjectDB 模板扫描证明不了实例图标，故必须读 it.m_shared.m_icons 的 texture.name）。
                    var iconNames = new List<string>();
                    var icons = it.m_shared.m_icons;
                    if (icons != null)
                    {
                        for (int k = 0; k < icons.Length; k++)
                        {
                            var icon = icons[k];
                            iconNames.Add(icon == null ? null : (icon.texture != null ? icon.texture.name : icon.name));
                        }
                    }
                    t.AddString("dd: " + (it.m_equipped ? "[E] " : "") + it.m_shared.m_name + " x" + it.m_stack
                        + (extra.Length > 0 ? (" {" + extra + "}") : "")
                        + " icon=" + ProbeFormatRules.IconCsv(iconNames));
                    shown++;
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[dd_inv] 背包读取失败: " + e.Message); t.AddString("dd: 背包读取失败 " + e.Message); }
        }

        // 弓/弩射速：等级 + 魂环加成后的拉弓时间 / 弩射击间隔 / 魂力持续射速
        private static void DdShotRate(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            try
            {
                var s = SoulState.Ensure(p);
                if (!s.IsAwakened) { t.AddString("dd: 尚未觉醒武魂"); return; }
                float haste = SkillSystem.BowHaste(s);
                float baseDraw = 0f;
                string prefab = SkillSystem.TierPrefab(s);
                if (!string.IsNullOrEmpty(prefab) && ObjectDB.instance != null)
                {
                    GameObject go = ObjectDB.instance.GetItemPrefab(prefab);
                    var drop = go != null ? go.GetComponent<ItemDrop>() : null;
                    if (drop != null && drop.m_itemData != null && drop.m_itemData.m_shared != null && drop.m_itemData.m_shared.m_attack != null)
                        baseDraw = drop.m_itemData.m_shared.m_attack.m_drawDurationMin;
                }
                float drawFactor = s.SoulId == "W07" ? DouluoPlugin.CfgBowDrawFactor.Value : 1f;
                float draw = Mathf.Max(0.40f, baseDraw * drawFactor / (1f + haste));
                float interval = SkillSystem.CrossbowInterval(s);
                float cost = PerShotSpiritCost(s);
                float regen = s.SpiritRegenPerSecond;
                float sustain = cost > 0f ? regen / cost : 99f;
                t.AddString("dd: 射速 " + s.SoulId + " Lv." + s.Level + " 魂环" + s.RingsAbsorbed
                    + " 加成+" + (haste * 100f).ToString("0") + "%"
                    + " | 弓拉弓=" + draw.ToString("0.00") + "s"
                    + " | 弩间隔=" + interval.ToString("0.00") + "s"
                    + " | 魂力回复=" + regen.ToString("0.0") + "/s 每发=" + cost.ToString("0")
                    + " 持续射速=" + sustain.ToString("0.00") + "发/s"
                    + " 满魂力=" + (cost > 0f ? (s.SpiritMax / cost).ToString("0") + "发" : "∞"));
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[dd_shotrate] 射速检查失败: " + e.Message); t.AddString("dd: 射速检查失败 " + e.Message); }
        }

        // 弓/弩排查：弹药物品的 prefab/弹药键/投射物组件、ObjectDB 里的箭与弩箭
        private static void DdAmmo(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            try
            {
                var items = p.GetInventory().GetAllItems();
                int n = 0;
                for (int i = 0; i < items.Count && n < 30; i++)
                {
                    var it = items[i];
                    if (it == null || it.m_shared == null) continue;
                    string ammo = it.m_shared.m_ammoType;
                    if (string.IsNullOrEmpty(ammo)) continue;
                    string prefabName = it.m_dropPrefab != null ? it.m_dropPrefab.name : "?";
                    t.AddString("dd: 弹药 " + prefabName + " 键=" + ammo + " x" + it.m_stack + " " + it.m_shared.m_name);
                    n++;
                }
                if (n == 0) t.AddString("dd: 背包里没有弹药类物品");
                for (int k = 0; k < 2; k++)
                {
                    string prefabName = k == 0 ? "ArrowWood" : "BoltIron";
                    GameObject go = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab(prefabName) : null;
                    if (go == null)
                    {
                        t.AddString("dd: " + prefabName + " ObjectDB 未找到");
                        continue;
                    }
                    bool hasProj = go.GetComponent<Projectile>() != null;
                    string atkProj = "无";
                    var drop = go.GetComponent<ItemDrop>();
                    if (drop != null && drop.m_itemData != null && drop.m_itemData.m_shared != null && drop.m_itemData.m_shared.m_attack != null && drop.m_itemData.m_shared.m_attack.m_attackProjectile != null)
                        atkProj = drop.m_itemData.m_shared.m_attack.m_attackProjectile.name;
                    var resolved = SkillSystem.SpiritProjectilePrefab(k == 0 ? "W07" : "W08");
                    t.AddString("dd: " + prefabName + " 有Projectile=" + hasProj + " 攻击投射物=" + atkProj
                        + " 解析结果=" + (resolved != null ? resolved.name : "无"));
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[dd_ammo] 弹药检查失败: " + e.Message); t.AddString("dd: 弹药检查失败 " + e.Message); }
        }

        private static void DdSchemaCheck(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }

            try
            {
                // B8（spec §9.5）重写：权威态改读世界档案（B4 写点改造后角色侧已无魂键；旧 live=OK(ver=3) 读角色侧
                // 的语义已作废，D23 登记的 live=OK→FAIL 过渡态由本重写收口）。
                //   ① live：本地玩家的世界档案条目存在 ∧ 角色侧已打 dd_legacy_purged ∧ 无 LegacyRemovedKeys 残留；
                //   ② purge：LegacyCharacterPurgeRules 行为自检（取代旧 legacyReset / v1Migrate）；
                //   ③ initProfile：世界档案不存在时建初始档（取代旧 futureReadOnly / upgradeModal）；
                //   ④ corruptReadOnly：P12-a 损坏档 fail-closed（.bak + 只读 + 内存文档 null，禁按空档跑）。
                // 判据与回显格式单源在 Core WorldSchemaCheckRules；本方法只喂事实 + AddString（零自算判据）。
                // regression 断言改写归 B10（本批禁碰 dev/regression.ps1）。
                SoulState.Ensure(p);
                bool worldProfileExists = false;
                string localKey = WorldProfileRuntime.LocalProfileKey;
                if (!string.IsNullOrEmpty(localKey) && WorldProfileStore.IsInitialized)
                {
                    worldProfileExists = WorldProfileStore.FindProfile(localKey) != null;
                }
                bool characterPurged = LegacyCharacterPurgeRules.IsPurged(p.m_customData);
                int legacyCount = WorldSchemaCheckRules.CountLegacyRemovedKeys(p.m_customData);
                bool purgeOk = WorldSchemaCheckRules.PurgeSelfCheck();
                bool initProfileOk = WorldSchemaCheckRules.InitProfileSelfCheck();
                bool corruptOk = WorldSchemaCheckRules.CorruptReadOnlySelfCheck();
                t.AddString(WorldSchemaCheckRules.Format(
                    worldProfileExists, characterPurged, legacyCount, SoulSaveCodec.CurrentSchemaVersion,
                    purgeOk, initProfileOk, corruptOk));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("dd_schemacheck failed: " + e.Message);
                t.AddString("dd: schemacheck FAIL " + e.Message);
            }
        }

        private static Character s_testDummy;

        private static void DdSpawnDummy(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            if (s_testDummy != null)
            {
                try { ZNetScene.instance.Destroy(s_testDummy.gameObject); }
                catch (Exception de) { DouluoPlugin.Log.LogWarning("[Dummy] destroy old failed: " + de.Message); }
                s_testDummy = null;
            }
            float hp = args.Length >= 2 ? args.TryParameterFloat(1, 500f) : 500f;
            var prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab("Greyling") : null;
            if (prefab == null) { t.AddString("dd: Greyling prefab not found"); return; }
            Vector3 fwd = p.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 chest = p.transform.position + Vector3.up * 1.15f;
            int nearMask = LayerMask.GetMask("terrain", "static_solid", "piece", "Default");
            int farMask = LayerMask.GetMask("static_solid", "piece", "Default");
            bool blockedNear = nearMask != 0 && Physics.SphereCast(chest, 0.25f, fwd, out _, 5f, nearMask, QueryTriggerInteraction.Ignore);
            bool blockedFar = farMask != 0 && Physics.SphereCast(chest, 0.22f, fwd, out _, 13f, farMask, QueryTriggerInteraction.Ignore);
            if (blockedNear || blockedFar)
            {
                Vector3 bestDir = fwd;
                bool foundFar = false;
                bool foundNear = false;
                for (int step = 1; step <= 24; step++)
                {
                    float deg = (step % 2 == 1 ? 1f : -1f) * ((step + 1) / 2) * 15f;
                    Vector3 cand = Quaternion.AngleAxis(deg, Vector3.up) * fwd;
                    bool nBlk = nearMask != 0 && Physics.SphereCast(chest, 0.25f, cand, out _, 5f, nearMask, QueryTriggerInteraction.Ignore);
                    if (nBlk) continue;
                    bool fBlk = farMask != 0 && Physics.SphereCast(chest, 0.22f, cand, out _, 13f, farMask, QueryTriggerInteraction.Ignore);
                    if (!fBlk)
                    {
                        bestDir = cand;
                        foundFar = true;
                        break;
                    }
                    if (!foundNear)
                    {
                        bestDir = cand;
                        foundNear = true;
                    }
                }
                if (foundFar || foundNear)
                {
                    fwd = bestDir;
                    p.SetLookDir(fwd, 0f);
                    p.FaceLookDirection();
                    DouluoPlugin.Log.LogInfo("[Dummy] turned player to clear sight dir=" + fwd.ToString("0.00") + " clear13m=" + foundFar);
                }
            }
            Vector3 pos = p.transform.position + fwd * 4f + Vector3.up * 0.2f;
            if (nearMask != 0 && Physics.Raycast(pos + Vector3.up * 3f, Vector3.down, out RaycastHit ghHit, 10f, nearMask, QueryTriggerInteraction.Ignore))
            {
                pos.y = ghHit.point.y + 0.1f;
            }
            else if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(pos, out float gh))
            {
                pos.y = gh + 0.1f;
            }
            var go = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity);
            var ch = go.GetComponent<Character>();
            if (ch == null) { t.AddString("dd: spawned object has no Character"); return; }
            var ai = go.GetComponent<MonsterAI>();
            if (ai != null) ai.enabled = false;
            // 净化必须先于设血（怪物年份二期 issue 02，时序由 SourceLock_PurgeBeforeSetHealth 钉死）：
            // 年份是 Instantiate 内 Awake 就已掷好并写进 ZDO 的，净化后 GetMaxHealth 不再乘 HpMult，
            // 回显面板才真的是 hp/hp；否则出现「指定 500、面板 800」的靶怪。（同一步也挡掉掉环/头顶标签/1.15 体型）
            MonsterYear.PurgeYearForDebugDummy(ch);
            ch.SetMaxHealth(hp);
            ch.SetHealth(hp);
            s_testDummy = ch;
            t.AddString("dd: dummy spawned hp=" + ch.GetHealth().ToString("0.0") + "/" + ch.GetMaxHealth().ToString("0.0"));
        }

        private static void DdDummyHp(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (s_testDummy == null) { t.AddString("dd: dummy=none"); return; }
            float atkSlow = DdAttackSlow.GetActiveSlowPct(s_testDummy);
            var anim = s_testDummy.GetComponentInChildren<Animator>();
            float animSpeed = anim != null ? anim.speed : -1f;
            bool stunned = s_testDummy.GetComponent<DdEnemyStun>() != null;
            // 探针波 B（W2b#2）：原字段逐字保留，只追加 stunLeft（剩余眩晕秒；无眩晕 0.00）。
            t.AddString("dd: dummy hp=" + s_testDummy.GetHealth().ToString("0.0") + "/" + s_testDummy.GetMaxHealth().ToString("0.0")
                + " dead=" + s_testDummy.IsDead()
                + " atkSlow=" + atkSlow.ToString("0") + "%"
                + " animSpeed=" + animSpeed.ToString("0.00")
                + " stunned=" + stunned
                + " stunLeft=" + ProbeFormatRules.TwoDecimals(DdEnemyStun.RemainingSeconds(s_testDummy)));
        }

        // J 片（伤害对照）：端内 goto / tp 被本地服务器（同进程 server:true）的位置权威挡掉——回显报成功，
        // dd_pos 的坐标一动不动 ⇒「附体增伤只在空手生效」这类判据做不成同距离对照。本地玩家自己就是权威，
        // Player.TeleportTo 是唯一走得通的位移通路（distant:true = 原版自带区块等待/落地吸附），
        // 所以由模组算好目标点 + 吸附地面 + 发起传送；距离夹取与回显文本全在 Core（DdProbeRules）里可单测。
        private static void DdApproach(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            float raw = DdProbeRules.ApproachDefaultMeters;
            if (args.Length >= 2 && !DdProbeRules.TryParseApproachMeters(args.Args[1], out raw))
            {
                t.AddString("dd: approach bad meters=" + ProbeFormatRules.NoneIfEmpty(args.Args[1])
                    + "（需 0..20 的数字，例：dd_approach 3.5；不写参数 = 1.5）");
                return;
            }
            float meters = DdProbeRules.ClampApproach(raw);
            string notice = DdProbeRules.ApproachClampNotice(raw, meters);
            if (notice != null) t.AddString(notice);

            Vector3 from = p.transform.position;
            Vector3 fwd = p.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 target = from + fwd * meters;
            // 地面吸附（与 dd_spawndummy 同四层）：目标点上方 3m 向下打，命中取面 y + 0.1；
            // 打空退 ZoneSystem.GetGroundHeight（heightmap 级）；两者都没有就保持原 y（不猜高度）。
            int groundMask = LayerMask.GetMask("terrain", "static_solid", "piece", "Default");
            if (groundMask != 0 && Physics.Raycast(target + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 10f, groundMask, QueryTriggerInteraction.Ignore))
            {
                target.y = hit.point.y + 0.1f;
            }
            else if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(target, out float gh))
            {
                target.y = gh + 0.1f;
            }

            // 移动前一行 → 发起传送 → 目标点一行（ok= 受理 / pending= 仍在途，落地在 UpdateTeleport 后续帧）
            t.AddString(DdProbeRules.ApproachFromLine(from.x, from.y, from.z));
            bool started = p.TeleportTo(target, p.transform.rotation, true);
            t.AddString(DdProbeRules.ApproachTargetLine(target.x, target.y, target.z, meters, started, p.IsTeleporting()));
            if (!started)
            {
                t.AddString("dd: approach refused（上一次传送还没收尾或 2s 传送冷却，等一秒再试）");
            }
        }

        // 起点稳健化（2026-12-27 尘拍板 B）：回归每轮开场从固定陆地坐标开始，不用 dd_approach（沿朝向走会多轮漂移进水）。
        // distant=false：Player.UpdateTeleport 在 timer>2s 瞬移到位，且 distant=false 时 IsAreaReady 过了就收尾，
        // 不进入 8s distant 态；TeleportTo 需 m_teleportCooldown>=2 && !IsTeleporting()，否则返回 false（回显 refused）。
        private static void DdTp(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            if (args.Length < 4
                || !DdProbeRules.TryParseTpCoords(args.Args[1], args.Args[2], args.Args[3], out float x, out float y, out float z))
            {
                t.AddString("dd: tp bad coords=" + ProbeFormatRules.NoneIfEmpty(args.Length >= 2 ? args.Args[1] : "")
                    + "," + ProbeFormatRules.NoneIfEmpty(args.Length >= 3 ? args.Args[2] : "")
                    + "," + ProbeFormatRules.NoneIfEmpty(args.Length >= 4 ? args.Args[3] : "")
                    + "（需 3 个数字，例：dd_tp -65.56 33.24 11.41）");
                return;
            }

            Vector3 from = p.transform.position;
            Vector3 target = new Vector3(x, y, z);
            // 移动前一行 → 发起传送 → 目标点一行（ok= 受理 / pending= 仍在途，落地在 UpdateTeleport 后续帧）
            t.AddString(DdProbeRules.TpFromLine(from.x, from.y, from.z));
            bool started = p.TeleportTo(target, p.transform.rotation, false);
            t.AddString(DdProbeRules.TpTargetLine(target.x, target.y, target.z, started, p.IsTeleporting()));
            if (!started)
            {
                t.AddString("dd: tp refused（上一次传送还没收尾或 2s 传送冷却，等一秒再试）");
            }
        }

        // J 片（伤害对照）：纯只读——同距离对照要在同一刻读到「距靶怪多远」与靶血，便于把伤害与距离对上。
        // dist 只取 XZ（坡上/台上不干扰），hdist = |Δy|；口径与文本模板在 DdProbeRules.DummyDistanceLine。
        private static void DdDummyDist(Terminal.ConsoleEventArgs args)
        {
            var d = s_testDummy;
            if (d == null)
            {
                args.Context.AddString(DdProbeRules.DummyDistanceLine(false, 0f, 0f, 0f, 0f));
                return;
            }
            var p = Player.m_localPlayer;
            if (p == null) { args.Context.AddString("dd: no player"); return; }
            Vector3 pp = p.transform.position;
            Vector3 dp = d.transform.position;
            float dx = dp.x - pp.x;
            float dz = dp.z - pp.z;
            args.Context.AddString(DdProbeRules.DummyDistanceLine(true,
                Mathf.Sqrt(dx * dx + dz * dz), Mathf.Abs(dp.y - pp.y), d.GetHealth(), d.GetMaxHealth()));
        }

        // K 片（隐藏手持槽验收）：原版在「上工作台 / 上床 / 游泳 / 进食」时把两手持物搬进隐藏槽并清空手持槽
        // （Humanoid.HideHandItems:1938 / ShowHandItems:1965，ilspy 反编译已核）。留包波 C 片施法门与 G 片 HUD 的
        // 「手持」判据刻意**含隐藏槽**（SkillSystem.IsHoldingSoulboundHandItem 逐槽引用比较，不用 GetCurrentWeapon），
        // 所以端内要验收「隐藏槽不瞬灰、不误拒施法」，就得能精确复现那一刻——跑步进出工作台太脏（会夹带换装 /
        // 建造 / 进食 buff / 位置漂移），本命令只做「搬槽」这一件事。
        // 硬约束：**只调原版方法**，绝不直写 m_hidden* 字段——直写会绕过 UnequipItem / SetupVisEquipment /
        // equip_hip 动画，测出来的是假路径；四槽回显只读反射（GetValue），不写任何字段。
        private static readonly System.Reflection.FieldInfo s_hiddenRightProbeField =
            HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_hiddenRightItem");
        private static readonly System.Reflection.FieldInfo s_hiddenLeftProbeField =
            HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_hiddenLeftItem");

        private static void DdHideHands(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            string raw = args.Length >= 2 ? args.Args[1] : null;
            var mode = DdProbeRules.ParseHideHands(raw);
            if (mode == DdHideHandsMode.Bad) { t.AddString(DdProbeRules.HideHandsBadLine(raw)); return; }
            bool result = true;
            if (mode == DdHideHandsMode.On)
            {
                result = p.HideHandItems(false, false);      // animation=false：端内看的是槽位，不演 equip_hip
            }
            else if (mode == DdHideHandsMode.OnRight)
            {
                result = p.HideHandItems(true, false);       // 原版「吃东西只收右手」：左手留在手里
            }
            else if (mode == DdHideHandsMode.Off)
            {
                // ShowHandItems 是 protected（Humanoid:1965）⇒ 只能反射；取不到方法就明确报不可用，不抛
                var show = HarmonyLib.AccessTools.Method(typeof(Humanoid), "ShowHandItems", new[] { typeof(bool), typeof(bool) });
                result = show != null;
                if (show != null) show.Invoke(p, new object[] { false, false });
                else t.AddString(DdProbeRules.HideHandsShowMissingLine());
            }
            // 四槽：隐藏右/左（原版搬走的那两个）+ 手持右/左（搬走之后才该是空的）；
            // 手持槽复用 PatchSoulAttackGate.GetRightItem/GetLeftItem（与 C 片施法门同一份反射单源）
            t.AddString(DdProbeRules.HideHandsResultLine(mode, result,
                HideHandsSlotName(s_hiddenRightProbeField, p),
                HideHandsSlotName(s_hiddenLeftProbeField, p),
                HideHandsItemName(PatchSoulAttackGate.GetRightItem(p)),
                HideHandsItemName(PatchSoulAttackGate.GetLeftItem(p))));
        }

        // 槽引用 → 显示名：null / 无名 ⇒ null（由 Core 统一回退 <none>，宿主不拼文本）
        private static string HideHandsSlotName(System.Reflection.FieldInfo field, Humanoid h)
        {
            return HideHandsItemName(field != null ? field.GetValue(h) as ItemDrop.ItemData : null);
        }

        private static string HideHandsItemName(ItemDrop.ItemData item)
        {
            return item != null && item.m_shared != null ? item.m_shared.m_name : null;
        }

        private static void DdBoneWalls(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            var walls = UnityEngine.Object.FindObjectsByType<DdBoneWallBehaviour>(FindObjectsSortMode.None);
            int count = 0; int gone = 0;
            float minDist = float.MaxValue;
            float maxDist = float.MinValue;
            float minHp = float.MaxValue;
            float minTtl = float.MaxValue;
            Vector3 pPos = p.transform.position;
            for (int i = 0; i < walls.Length; i++)
            {
                var w = walls[i];
                if (w == null || w.gameObject == null || !w.gameObject.activeInHierarchy) continue;
                var dest = w.GetComponent<Destructible>();
                float ttl = -1f;
                var nv = w.GetComponent<ZNetView>();
                // 血量真源是 ZDO 的 health 键（Destructible.RPC_Damage 只回写 ZDO，m_health 只剩初始化值）。
                // ZDO 失效 ⇒ 墙已销毁/待销毁（ZNetScene.Destroy 立即 ResetZDO、GameObject 帧尾才删）⇒ 由 Core 判据排除出存活统计并记 gone，绝不回退陈旧 m_health 计入 count。
                bool zdoValid = nv != null && nv.IsValid() && nv.GetZDO() != null;
                var zdoHp = zdoValid ? nv.GetZDO() : null;
                float hp = dest != null ? dest.m_health : 0f;
                if (zdoHp != null) hp = zdoHp.GetFloat("health", hp);
                var entry = BoneWallProbeRules.ResolveWallPresence(zdoValid, zdoValid ? hp : 0f);
                if (!entry.Alive) { if (entry.Gone) gone++; continue; }
                hp = entry.Hp;
                count++;
                Vector3 wp = w.transform.position;
                float dx = wp.x - pPos.x;
                float dz = wp.z - pPos.z;
                float dist = Mathf.Sqrt(dx * dx + dz * dz);
                if (dist < minDist) minDist = dist;
                if (dist > maxDist) maxDist = dist;
                if (hp < minHp) minHp = hp;
                if (nv != null && nv.IsValid())
                {
                    var zdo = nv.GetZDO();
                    if (zdo != null)
                    {
                        float expire = zdo.GetFloat(BoneWallRuntime.ZdoExpireNetKey, 0f);
                        if (expire > 0f) ttl = expire - SoulRing.NetNow();
                    }
                }
                if (ttl >= 0f && ttl < minTtl) minTtl = ttl;
            }
            if (count == 0)
            {
                t.AddString("dd: bonewalls count=0 minDist=0.00 maxDist=0.00 minHp=0 minTtl=0.0 lastPushedOut=" + BoneWallRuntime.LastPushedOut + " lastClamped=" + BoneWallRuntime.LastClamped + " gone=" + gone);
                return;
            }
            t.AddString(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "dd: bonewalls count={0} minDist={1:0.00} maxDist={2:0.00} minHp={3:0} minTtl={4:0.0} lastPushedOut={5} lastClamped={6} gone={7}",
                count, minDist, maxDist, minHp, minTtl, BoneWallRuntime.LastPushedOut, BoneWallRuntime.LastClamped, gone));
        }

        private static void DdClearDummy(Terminal.ConsoleEventArgs args)
        {
            if (s_testDummy != null)
            {
                try { ZNetScene.instance.Destroy(s_testDummy.gameObject); }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("[Dummy] clear failed: " + e.Message); }
                s_testDummy = null;
            }
            args.Context.AddString("dd: dummy cleared");
        }

        private static void DdTestShield(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            float amt = args.Length >= 2 ? args.TryParameterFloat(1, 150f) : 150f;
            var soul = SoulState.Ensure(p);
            DdBuffs.ApplyShield(soul, p, "test:shield", "测试魂盾", amt, 30f);
            float curShield = DdBuffs.Get(soul, StatusStat.ShieldHP);
            t.AddString("dd: testshield shield=" + curShield.ToString("0.0") + " hp=" + p.GetHealth().ToString("0.0"));
        }

        private static void DdTestIncoming(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            float dmg = args.Length >= 2 ? args.TryParameterFloat(1, 50f) : 50f;
            var soul = SoulState.Ensure(p);
            float hpBefore = p.GetHealth();
            float shieldBefore = DdBuffs.Get(soul, StatusStat.ShieldHP);
            var hit = new HitData();
            hit.m_damage.m_blunt = dmg;
            hit.m_point = p.transform.position + Vector3.up * 1.0f;
            hit.m_dir = -p.transform.forward;
            hit.m_hitType = HitData.HitType.EnemyHit;
            p.Damage(hit);
            float hpAfter = p.GetHealth();
            float shieldAfter = DdBuffs.Get(soul, StatusStat.ShieldHP);
            t.AddString("dd: incoming dmg=" + dmg.ToString("0.0")
                + " shield=" + shieldBefore.ToString("0.0") + "->" + shieldAfter.ToString("0.0")
                + " hp=" + hpBefore.ToString("0.0") + "->" + hpAfter.ToString("0.0"));
        }

        private static void DdKillCount(Terminal.ConsoleEventArgs args)
        {
            args.Context.AddString("dd: killcount=" + CombatStats.DeathSettlementCount + " last=" + CombatStats.LastDeathVictim);
        }

        private static void DdCombatInfo(Terminal.ConsoleEventArgs args)
        {
            var p = Player.m_localPlayer;
            if (p == null) { args.Context.AddString("dd: no player"); return; }
            var soul = SoulState.Ensure(p);
            float shield = DdBuffs.Get(soul, StatusStat.ShieldHP);
            float dmgPct = DdBuffs.Get(soul, StatusStat.DamagePct);
            float blockVal = DdBuffs.Get(soul, StatusStat.BlockValueFlat);
            // 工单 07：真实面板与乘率探针（仅末尾追加，不改动原有字段名与顺序）。
            // maxstamina/maxhp 走真实面板（PatchPassiveMaxStamina / PatchGetMaxHealth 收口管道），
            // hpRegenMult/stamRegenMult 经原版 SEMan 管道验证 Harmony Postfix 乘率生效，spiritRegen 验魂力回复放大。
            float maxStam = p.GetMaxStamina();
            float maxHp = p.GetMaxHealth();
            var seMan = p.GetSEMan();
            float hpRegenMult = 1f;
            if (seMan != null) seMan.ModifyHealthRegen(ref hpRegenMult);
            float stamRegenMult = 1f;
            if (seMan != null) seMan.ModifyStaminaRegen(ref stamRegenMult);
            float spiritRegen = soul != null ? soul.SpiritRegenPerSecond : 0f;
            args.Context.AddString("dd: combat claws=" + SkillSystem.ClawsActive + " beastActive=" + BeastForm.Active
                + " truebody=" + (Time.time < soul.TrueBodyUntil) + " scale=" + p.transform.localScale.x.ToString("0.00")
                + " shield=" + shield.ToString("0.0") + " dmgBuffPct=" + dmgPct.ToString("0.0")
                + " block=" + blockVal.ToString("0.0") + " hp=" + p.GetHealth().ToString("0.0")
                + " eitr=" + p.GetEitr().ToString("0.0") + "/" + p.GetMaxEitr().ToString("0.0")
                + string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    " stamina={0:0}/{1:0} maxhp={2:0} hpRegenMult={3:0.00} stamRegenMult={4:0.00} spiritRegen={5:0.00}",
                    p.GetStamina(), maxStam, maxHp, hpRegenMult, stamRegenMult, spiritRegen));
        }

        private static void DdAdminAudit(Terminal.ConsoleEventArgs args)
        {
            var cfg = DouluoPlugin.Instance != null ? DouluoPlugin.Instance.Config : null;
            if (cfg == null) { args.Context.AddString("dd: adminaudit config=null"); return; }
            int total = 0, adminCount = 0, localCount = 0, missingAttr = 0;
            bool labelsAdmin = false;
            bool absorbLocal = false;
            // 反查映射表（单一真源），不硬编码中文节/键名——改名漏改会静默假阴性
            string labelsFullKey = ConfigLocalizationRules.NewFullKeyOf("Rings", "ShowLabels");
            string absorbFullKey = ConfigLocalizationRules.NewFullKeyOf("Controls", "AbsorbKey");
            foreach (var kv in cfg)
            {
                total++;
                var tags = kv.Value.Description != null ? kv.Value.Description.Tags : null;
                ConfigurationManagerAttributes attr = null;
                if (tags != null)
                {
                    for (int i = 0; i < tags.Length; i++)
                    {
                        attr = tags[i] as ConfigurationManagerAttributes;
                        if (attr != null) break;
                    }
                }
                if (attr == null) missingAttr++;
                else if (attr.IsAdminOnly) adminCount++;
                else localCount++;

                if (labelsFullKey != null && string.Equals(kv.Key.ToString(), labelsFullKey, StringComparison.Ordinal) && attr != null) labelsAdmin = attr.IsAdminOnly;
                if (absorbFullKey != null && string.Equals(kv.Key.ToString(), absorbFullKey, StringComparison.Ordinal) && attr != null) absorbLocal = !attr.IsAdminOnly;
            }
            bool isAdmin = Jotunn.Managers.SynchronizationManager.Instance != null && Jotunn.Managers.SynchronizationManager.Instance.PlayerIsAdmin;
            args.Context.AddString(string.Format(
                "dd: adminaudit total={0} admin={1} local={2} missingAttr={3} labelsAdmin={4} absorbLocal={5} playerIsAdmin={6}",
                total, adminCount, localCount, missingAttr, labelsAdmin, absorbLocal, isAdmin));
        }

        private static void DdZdoCheck(Terminal.ConsoleEventArgs args)
        {
            var p = Player.m_localPlayer;
            if (p == null) { args.Context.AddString("dd: no player"); return; }
            var soul = SoulState.Ensure(p);
            // 只读探针：不触发镜像写入，读到的必须是真实主循环 WriteLocalVisualZdo 落盘的 ZDO 值
            //（回归脚本在形态切换后等待 >= 350ms，保证 0.25s 节流的 TickVisualMirror 已写入）。
            var st = CoopSyncManager.ReadVisualZdo(p, soul);
            int orbit = CoopSyncManager.OrbitRingCountFor(p);
            long peer = CoopSyncManager.PeerIdOf(p);
            string scaleStr = st.ScaleByte > 0
                ? PlayerVisualZdoCodec.DequantizeScale(st.ScaleByte).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                : "1.00";
            string tintStr = st.TintPacked > 0 ? BeastTint.FromColor24(st.TintPacked).ToHexRgb() : "-";
            bool tintSkin, tintColor;
            BeastTintFx.ProbeBodyTintProperties(p, out tintSkin, out tintColor);
            args.Context.AddString(string.Format(
                "dd: zdocheck peer={0} active={1} morph={2} rings={3} orbitEntities={4} rpc={5} fp={6} visScale={7} visScaleRaw={8} visTint={9} visTintRaw={10} tintSkin={11} tintColor={12}",
                peer, st.SoulActive, st.MorphMode, st.RingYears.Length, orbit, CoopSyncManager.WorldRpcsRegistered, CoopSyncManager.LocalFingerprintShort,
                scaleStr, st.ScaleByte, tintStr, st.TintPacked, tintSkin, tintColor));
        }

        // dd_phantom：武魂拟态（虚影替身）逐玩家状态探针（切片七，只读）。
        // 输出：mode / phase(渐入/驻留/渐出) / 状态机 alpha / 最终应用 alpha / 首个材质 _Color.a（切片八同帧取证）/
        //       相机到包围盒中心距离（切片十f）/ 相机因子 / 锚点世界坐标 / 虚影世界高 / 缩放 k / 视觉部件数。用于淡出曲线端内定量验证 + 锚点调试。
        private static void DdPhantom(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            // 精修r2：dd_phantom tune <soulId> dy=<米> scale=<倍> | tune show | tune reset <soulId>|all（每兽 dy/scale override 实时调参）
            if (args.Length > 1 && string.Equals(args.Args[1], "tune", StringComparison.OrdinalIgnoreCase))
            {
                DdPhantomTune(args);
                return;
            }
            t.AddString("dd: phantom mode=" + SpiritPhantom.CurrentMode + " enabled=" + SpiritPhantom.Enabled);
            List<SpiritPhantom.PhantomProbeInfo> lines;
            try
            {
                lines = SpiritPhantom.Probe();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_phantom probe failed: " + e.Message);
                t.AddString("dd: 探针失败 " + e.Message);
                return;
            }
            if (lines == null || lines.Count == 0)
            {
                t.AddString("dd: 无虚影");
                return;
            }
            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                t.AddString(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "dd: [{0}] soul={1} phase={2} alpha={3:0.00} final={4:0.00} matA={13:0.00} camDist={5:0.00}m camFactor={6:0.00} anchor=({7:0.00},{8:0.00},{9:0.00}) spawnBottom={14:0.00} worldH={10:0.00}m k={11:0.00} parts={12}",
                    l.PlayerName, l.SoulId, l.Phase, l.Alpha, l.FinalAlpha, l.CamDistance, l.CamFactor,
                    l.AnchorX, l.AnchorY, l.AnchorZ, l.WorldHeight, l.ScaleK, l.PartsCount, l.MatAlpha, l.SpawnBottomY));
                // 切片九：虚影根节点 + 前 3 个 Renderer 渲染诊断（渲染根因 A/B 定位：近纯白/侧视全灭）
                t.AddString(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "dd:   root activeInHierarchy={0} lossyScale=({1:0.00},{2:0.00},{3:0.00})",
                    l.RootActiveInHierarchy ? "on" : "off", l.RootScaleX, l.RootScaleY, l.RootScaleZ));
                var rs = l.Renderers;
                if (rs != null)
                {
                    for (int j = 0; j < rs.Count; j++)
                    {
                        var r = rs[j];
                        t.AddString(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "dd:   r{0} [{1}] vis={2} shader={3} queue={4} colA={5:0.00} skinA={6:0.00} emit={7} bounds=c({8:0.00},{9:0.00},{10:0.00})/s({11:0.00},{12:0.00},{13:0.00})",
                            j, r.Name, r.Visible ? "on" : "off", r.Shader, r.Queue, r.ColA, r.SkinA, r.Emission ? "开" : "关",
                            r.BoundsCenter.x, r.BoundsCenter.y, r.BoundsCenter.z,
                            r.BoundsSize.x, r.BoundsSize.y, r.BoundsSize.z));
                    }
                }
            }
        }

        // dd_phantom tune：每兽虚影 dy/scale override 实时调参（精修r2）。
        //   dd_phantom tune <soulId> dy=<米> scale=<倍>   — 立即作用当前活跃虚影（soul 匹配）+ 持久化；
        //   dd_phantom tune show                          — 列全部 override；
        //   dd_phantom tune reset <soulId>|all            — 清除 override（回落默认）。
        // dy 钳制 ±10m、scale 钳制 0.2~5（真源 PhantomRules 常量）；非法/未知武魂/坏参数拒绝+提示。
        private static void DdPhantomTune(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (args.Length < 3)
            {
                t.AddString("dd: 用法 dd_phantom tune <soulId> dy=<米> scale=<倍> | show | reset <soulId>|all");
                return;
            }
            string sub = args.Args[2];

            if (string.Equals(sub, "show", StringComparison.OrdinalIgnoreCase))
            {
                var list = PhantomTuningStore.Snapshot();
                if (list.Count == 0) { t.AddString("dd: 无 override（全默认 dy=0 scale=1）"); return; }
                for (int i = 0; i < list.Count; i++)
                {
                    t.AddString("dd: [" + list[i].Key + "] " + list[i].Value.ToString());
                }
                return;
            }

            if (string.Equals(sub, "reset", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 4)
                {
                    t.AddString("dd: 用法 dd_phantom tune reset <soulId>|all");
                    return;
                }
                string target = args.Args[3];
                if (string.Equals(target, "all", StringComparison.OrdinalIgnoreCase))
                {
                    var before = PhantomTuningStore.Snapshot();
                    PhantomTuningStore.ResetAll();
                    for (int i = 0; i < before.Count; i++) SpiritPhantom.ApplyTuneToLive(before[i].Key, 0f, 1f);
                    t.AddString("dd: 已清除 " + before.Count + " 条 override（活跃虚影已拨回默认）");
                    return;
                }
                string soul = NormalizeSoulIdForTune(target);
                if (soul == null) { t.AddString("dd: 未知武魂 " + target + "（已知 B01~B28 / S01~S08）"); return; }
                bool removed = PhantomTuningStore.Reset(soul);
                SpiritPhantom.ApplyTuneToLive(soul, 0f, 1f);
                t.AddString("dd: " + (removed ? "已清除 " : "无 override（本就默认）") + " " + soul);
                return;
            }

            // 设置：dd_phantom tune <soulId> dy=<米> scale=<倍>
            string soulId = NormalizeSoulIdForTune(sub);
            if (soulId == null)
            {
                t.AddString("dd: 未知武魂 " + sub + "（已知 B01~B28 / S01~S08）");
                return;
            }
            float? dy = null, scale = null;
            for (int i = 3; i < args.Length; i++)
            {
                string arg = args.Args[i];
                if (arg == null) continue;
                int eq = arg.IndexOf('=');
                if (eq < 0) { t.AddString("dd: 坏参数 " + arg + "（需 dy=<米> 或 scale=<倍>）"); return; }
                string key = arg.Substring(0, eq).Trim();
                string valStr = arg.Substring(eq + 1).Trim();
                float v;
                if (!float.TryParse(valStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v))
                {
                    t.AddString("dd: 坏数值 " + valStr + "（需数字）");
                    return;
                }
                if (string.Equals(key, "dy", StringComparison.OrdinalIgnoreCase))
                {
                    if (!PhantomRules.IsValidTuneDy(v)) { t.AddString("dd: dy 越界 " + valStr + "（允许 ±10m）"); return; }
                    dy = v;
                }
                else if (string.Equals(key, "scale", StringComparison.OrdinalIgnoreCase))
                {
                    if (!PhantomRules.IsValidTuneScale(v)) { t.AddString("dd: scale 越界 " + valStr + "（允许 0.2~5）"); return; }
                    scale = v;
                }
                else
                {
                    t.AddString("dd: 未知参数 " + key + "（仅 dy/scale）");
                    return;
                }
            }
            if (!dy.HasValue && !scale.HasValue)
            {
                t.AddString("dd: 未提供 dy 或 scale；当前 " + soulId + " = " + PhantomTuningStore.Get(soulId).ToString());
                return;
            }
            PhantomTune next = PhantomTuningStore.Set(soulId, dy, scale);
            int live = SpiritPhantom.ApplyTuneToLive(soulId, next.Dy, next.Scale);
            t.AddString("dd: " + soulId + " -> " + next.ToString()
                + (live > 0 ? "（作用于 " + live + " 个活跃虚影）" : "（当前无活跃虚影，下次开魂生效）"));
        }

        // 归一化武魂 ID：trim + 大写；非已知武魂（无分类映射）返回 null。
        private static string NormalizeSoulIdForTune(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return null;
            string key = soulId.Trim().ToUpperInvariant();
            return PhantomRules.Classify(key) != null ? key : null;
        }

        // dd_shaderprobe：shader 探针 + 透明/rim 选型（切片十a，只读）。
        // 详细输出走 DouluoPlugin.Log（bridge 可读 [ShaderProbe] 行），控制台仅回显选型结论。
        private static void DdShaderProbe(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            // 卫生债⑫：单查名用 ArgsAll 整串 + quoted 解析（Args 按空格切分会截断含空格 shader 名，如 "Standard (Specular setup)"）。
            string single = null;
            if (args.Length > 1)
            {
                string raw = args.ArgsAll ?? "";
                string unquoted = ConsoleArgsRules.Unquote(raw);
                if (!string.IsNullOrEmpty(unquoted)) single = unquoted;
            }
            try
            {
                var sel = SpiritPhantom.ShaderProbe(single);
                if (sel == null)
                {
                    t.AddString("dd: 单查模式完成，详细见 [ShaderProbe] 日志");
                    return;
                }
                t.AddString("dd: shaderprobe body=[" + (sel.RecommendedBodyShader ?? "null") + "]"
                    + " usable=" + (sel.HasUsableTransparentShader ? 1 : 0)
                    + " rim=[" + string.Join(",", sel.RimCandidates.ToArray()) + "]");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_shaderprobe failed: " + e.Message);
                t.AddString("dd: 探针失败 " + e.Message);
            }
        }

        private static void DdLootInfo(Terminal.ConsoleEventArgs args)
        {
            var p = Player.m_localPlayer;
            if (p == null) { args.Context.AddString("dd: no player"); return; }
            var g = SoulRing.FindNearestGroundRing(p.transform.position, 15f);
            if (g == null) { args.Context.AddString("dd: lootinfo groundRing=none"); return; }
            var sm = SoulRing.ReadLootState(g);
            float now = SoulRing.NetNow();
            args.Context.AddString(string.Format(
                "dd: lootinfo year={0} owner={1} protectRem={2:0.0} occ={3} elapsed={4:0.0}/{5:0}",
                SoulRing.RingYear(g.m_itemData), sm.OwnerPeerId, sm.ProtectionRemainingSeconds(now),
                sm.OccupiedByPeerId, sm.ElapsedGroundSeconds, sm.DespawnSeconds));
        }

        private static void DdPackageGround(Terminal.ConsoleEventArgs args)
        {
            var p = Player.m_localPlayer;
            if (p == null) { args.Context.AddString("dd: no player"); return; }
            var g = SoulRing.FindNearestGroundRing(p.transform.position, 8f);
            if (g == null) { args.Context.AddString("dd: packageground none"); return; }
            bool ok = SoulRing.TryPackageGroundRing(p, g);
            args.Context.AddString("dd: packageground ok=" + ok);
        }

        private static void DdSetDespawn(Terminal.ConsoleEventArgs args)
        {
            if (DouluoPlugin.CfgRingDespawnSeconds == null) return;
            float sec = args.Length >= 2 ? args.TryParameterFloat(1, 120f) : 120f;
            DouluoPlugin.CfgRingDespawnSeconds.Value = Mathf.Max(1f, sec);
            // N1：读失败会话内配置不落盘。正常路径由 SaveOnConfigSet 自动落盘，这里仅借 TryPersistConfig 在读失败时打日志明示。
            DouluoPlugin.TryPersistConfig();
            args.Context.AddString("dd: despawn=" + DouluoPlugin.CfgRingDespawnSeconds.Value.ToString("0"));
        }

        // ---------------- Ticket 06：觉醒祭坛 / 洗练 / W16 建造记账 ----------------

        private static void DdAltarCheck(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            try
            {
                bool spawned = DdAwakenAltar.EnsureNaturalStartTempleAltar();
                t.AddString("dd: altarcheck spawn=" + (spawned ? "OK" : "WAIT") + " " + DdAwakenAltar.DescribeState(p));
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Altar] altarcheck failed: " + e.Message); t.AddString("dd: altarcheck 失败 " + e.Message); }
        }

        private static void DdRerollCheck(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            try
            {
                var soul = SoulState.Ensure(p);
                bool allowAfterRing = DouluoPlugin.CfgAllowRerollAfterRing != null && DouluoPlugin.CfgAllowRerollAfterRing.Value;
                var inv = p.GetInventory();
                int wood = inv != null ? SoulState.CountPrefab(inv, AwakenRerollRules.RerollWoodPrefab) : 0;
                int stone = inv != null ? SoulState.CountPrefab(inv, AwakenRerollRules.RerollStonePrefab) : 0;

                string reason;
                bool can = AwakenRerollRules.CanReroll(soul.IsAwakened, soul.IsReadOnly, soul.RingsAbsorbed, allowAfterRing, wood, stone, out reason);
                t.AddString("dd: rerollcheck awakened=" + soul.IsAwakened + " rings=" + soul.RingsAbsorbed
                    + " allowAfterRing=" + allowAfterRing + " wood=" + wood + " stone=" + stone
                    + " can=" + can + " reason=" + (string.IsNullOrEmpty(reason) ? "(none)" : reason)
                    + " cost=" + AwakenRerollRules.CostTextZh);

                // 边界自检（纯规则重算，不改任何状态）：0 环可洗 / 有环默认不可洗 / 房主放宽后可洗 / 材料不足不可洗
                string probeReason;
                bool freshOk = AwakenRerollRules.CanReroll(true, soul.IsReadOnly, 0, allowAfterRing, AwakenRerollRules.RerollWoodCost, AwakenRerollRules.RerollStoneCost, out probeReason);
                bool ringBlocked = !AwakenRerollRules.CanReroll(true, soul.IsReadOnly, 1, false, 999, 999, out probeReason);
                bool ringUnlocked = AwakenRerollRules.CanReroll(true, soul.IsReadOnly, 1, true, 999, 999, out probeReason);
                bool poorBlocked = !AwakenRerollRules.CanReroll(true, soul.IsReadOnly, 0, allowAfterRing, 9, 10, out probeReason);
                t.AddString("dd: rerollrules freshOk=" + freshOk + " ringBlocked=" + ringBlocked
                    + " ringUnlocked=" + ringUnlocked + " poorBlocked=" + poorBlocked);

                var labels = new List<string>();
                for (int i = 0; i < DouluoPlugin.CfgSkillSlotKeys.Length; i++) labels.Add(ShortcutInput.Label(DouluoPlugin.CfgSkillSlotKeys[i]));
                t.AddString("dd: hotkeys slots=" + string.Join(",", labels.ToArray())
                    + " soul=" + ShortcutInput.Label(DouluoPlugin.CfgSoulActivateKey)
                    + " absorb=" + ShortcutInput.Label(DouluoPlugin.CfgAbsorbKey)
                    + " abandon=" + ShortcutInput.Label(DouluoPlugin.CfgAbandonLootKey));
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Reroll] rerollcheck failed: " + e.Message); t.AddString("dd: rerollcheck 失败 " + e.Message); }
        }

        // ============================ 觉醒面板输入链路探针 ============================
        // dd_panelfocus：严格只读（RegisterReadOnly）。面板开/关态、EventSystem 与输入模块状态、
        // 光标锁定、鼠标坐标、canvas 层序、GraphicRaycaster，并对三卡/洗练/确认/取消/结果各按钮
        // 中心做 GraphicRaycaster 命中测试报告首命中与被谁挡。绝不触发 onClick / 任何回调。
        private static void DdPanelFocus(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            try
            {
                var panel = AwakenPanel.Instance;
                bool esNull = UnityEngine.EventSystems.EventSystem.current == null;
                var es = UnityEngine.EventSystems.EventSystem.current;
                string moduleInfo = "none";
                bool esActive = false;
                if (es != null)
                {
                    esActive = es.isActiveAndEnabled;
                    var mods = es.GetComponents<UnityEngine.EventSystems.BaseInputModule>();
                    var parts = new List<string>();
                    for (int i = 0; i < mods.Length; i++)
                    {
                        if (mods[i] == null) { parts.Add("null"); continue; }
                        parts.Add(mods[i].GetType().Name + "(enabled=" + mods[i].isActiveAndEnabled + ")");
                    }
                    moduleInfo = parts.Count == 0 ? "none" : string.Join(",", parts.ToArray());
                }

                Vector3 mp = Input.mousePosition;
                t.AddString("dd: panelfocus panel=" + (panel == null ? "null" : "present")
                    + " shown=" + (panel != null && panel.ProbeShown)
                    + " view=" + (panel == null ? "none" : panel.ProbeViewName)
                    + " confirmPending=" + (panel != null && panel.ProbeConfirmPending)
                    + " confirmOverlay=" + (panel != null && panel.ProbeConfirmOverlayActive));
                t.AddString("dd: panelfocus eventSystemNull=" + esNull + " esActive=" + esActive
                    + " modules=" + moduleInfo);
                t.AddString("dd: panelfocus cursorVisible=" + Cursor.visible + " lockState=" + Cursor.lockState
                    + " mouse=" + ((int)mp.x) + "," + ((int)mp.y));

                var canvas = panel != null ? panel.ProbeCanvas : null;
                var raycaster = panel != null ? panel.ProbeRaycaster : null;
                t.AddString("dd: panelfocus canvas=" + (canvas == null ? "null" : "present")
                    + " sortingOrder=" + (canvas == null ? -1 : canvas.sortingOrder)
                    + " canvasActive=" + (canvas != null && canvas.gameObject.activeSelf)
                    + " raycaster=" + (raycaster == null ? "null" : (raycaster.enabled ? "on" : "off")));

                if (panel == null)
                {
                    t.AddString("dd: panelfocus 面板未创建（未进世界或插件未完成 Awake）");
                    return;
                }

                string[] names = { "card0", "card1", "card2", "reroll", "confirm", "cancel", "result", "close" };
                for (int i = 0; i < names.Length; i++)
                {
                    t.AddString("dd: panelfocus btn=" + names[i] + " " + ProbeButtonReport(panel, raycaster, names[i]));
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_panelfocus failed: " + e.Message);
                t.AddString("dd: panelfocus 失败 " + e.Message);
            }
        }

        // 单个按钮的命中报告（纯读取）：act=存在且可见 interactable，screen=屏幕坐标，hitTarget=首命中是否落在该按钮，
        // blockedBy=首命中若不是该按钮则报阻断者路径。两层命中并行（均只做几何射线，不派发事件）：
        //   es    = EventSystem.RaycastAll 跨 canvas 真顶层（能暴露「高层 overlay 压住面板」，即根因 C-5）
        //   panel = 面板自身 GraphicRaycaster 局部顶层（区分「面板内部谁压住按钮」）
        private static string ProbeButtonReport(AwakenPanel panel, UnityEngine.UI.GraphicRaycaster raycaster, string name)
        {
            try
            {
                var btn = panel.ProbeButton(name);
                if (btn == null) return "absent";
                var rt = btn.transform as RectTransform;
                if (rt == null) return "noRect";

                bool visible = btn.gameObject.activeInHierarchy && rt.gameObject.activeSelf;
                Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, rt.position);
                string head = "act=" + visible + " interactable=" + btn.interactable
                    + " screen=" + ((int)screen.x) + "," + ((int)screen.y);

                var ped = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current);
                ped.position = screen;

                string esPart = "es=unavailable";
                var es = UnityEngine.EventSystems.EventSystem.current;
                if (es != null)
                {
                    var global = new List<UnityEngine.EventSystems.RaycastResult>();
                    es.RaycastAll(ped, global);
                    esPart = DescribeTopHit(btn, global, "es");
                }

                if (raycaster == null || !raycaster.enabled) return head + " " + esPart + " panel=noRaycaster";

                var results = new List<UnityEngine.EventSystems.RaycastResult>();
                raycaster.Raycast(ped, results);
                return head + " " + esPart + " " + DescribeTopHit(btn, results, "panel");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[dd_panelfocus] ProbeButtonReport 失败 (" + name + "): " + e.Message); return "probeFailed(" + e.Message + ")";
            }
        }

        // 统一描述一组射线结果的首命中（prefix=es/panel）：HitCount / Hit / HitTarget / BlockedBy（阻断者路径）。
        private static string DescribeTopHit(UnityEngine.UI.Button btn, List<UnityEngine.EventSystems.RaycastResult> results, string prefix)
        {
            if (results == null || results.Count == 0) return prefix + "Hit=none " + prefix + "BlockedBy=(nothing)";
            var top = results[0];
            bool onTarget = top.gameObject != null
                && (top.gameObject == btn.gameObject || top.gameObject.transform.IsChildOf(btn.transform));
            return prefix + "HitCount=" + results.Count
                + " " + prefix + "Hit=" + (top.gameObject != null ? top.gameObject.name : "null")
                + " " + prefix + "HitTarget=" + onTarget
                + (onTarget ? "" : " " + prefix + "BlockedBy=" + GameObjectPath(top.gameObject));
        }

        private static string GameObjectPath(GameObject go)
        {
            if (go == null) return "null";
            var sb = new StringBuilder();
            var tr = go.transform;
            while (tr != null)
            {
                if (sb.Length > 0) sb.Insert(0, "/");
                sb.Insert(0, tr.name);
                tr = tr.parent;
            }
            return sb.ToString();
        }

        // ============================ 下拉开关事件诊断 dd_dropdowndiag（D-19 阶段1，只读） ============================
        // 用途：一次点击内 CloseDropdown / OpenEnumDropdown 的调用次数与末次帧号，端内判别
        // 「backdrop 先关 + 同一次点击的触发器再开」（double-event）vs「触发器实例被替换」（instance-change）。
        // 纪律：只读快照 + 读后清零；零点击 / 零注入 / 零 SetActive / 零改判定。计数源 = SkillForgePanel 的四个
        // 诊断计数器（唯一读取点 ReadAndResetDropdownDiag；零判定消费锁在 tests/FixBatch2UiSmallLockTests.cs）。
        // 计数器口径 = **自上次读取以来**（dd_dropdowndiag 读后清零），不是「仅本帧」；帧号给时位定位，
        // close_seq / open_seq 给**亚帧先后**（同帧两个事件的唯一可辨面：open_seq > close_seq 且浮层开着 ⇒ 关后重开）。
        private static void DdDropdownDiag(Terminal.ConsoleEventArgs args)
        {
            if (args == null || args.Context == null) return;
            SkillForgePanel.DropdownDiagSnapshot diag = SkillForgePanel.ReadAndResetDropdownDiag();
            args.Context.AddString(string.Format(
                "dd: dropdowndiag trigger_id={0} trigger_alive={1} overlay_self={2} overlay_act={3} backdrop_act={4} close_calls={5} open_calls={6} last_close_frame={7} last_open_frame={8} close_seq={9} open_seq={10} now_frame={11}",
                diag.TriggerInstanceId, diag.TriggerAlive ? 1 : 0, diag.OverlayActiveSelf ? 1 : 0,
                diag.OverlayActiveInHierarchy ? 1 : 0, diag.BackdropActiveInHierarchy ? 1 : 0,
                diag.CloseCalls, diag.OpenCalls, diag.LastCloseFrame, diag.LastOpenFrame, diag.CloseSeq, diag.OpenSeq,
                diag.NowFrame));
        }

        // ============================ UI 结构探针 dd_uiprobe（规格 ui-probe-wave-spec.md §1–§6） ============================
        // 严格只读（RegisterReadOnly）：只读面板/元素的结构真值；绝不触发 onClick / 任何回调、绝不改状态。
        // 分层纪律（§6.1/§6.3）：解析、判定、行拼装、token 化全部在 Core（UiProbeRules / UiProbeCatalog）；
        // 本文件只负责取 Unity 真值（Instance / Canvas / RectTransform / 各宿主内部可见态）并调 Core 拼行——
        // 禁自拼行前缀、禁自带格式化、禁第二份解析、禁缓存 Button 引用（D-7）。
        // 批次边界（§10 B2）：17 键面板级 + 8 子命令分派；元素级访问器本体属 B3/B4/B5（见 DdUiProbeElementPresent）。

        /// <summary>单面板本轮取到的宿主级事实（只读快照；不保留任何引用做缓存）。</summary>
        private struct UiProbePanelFacts
        {
            public GameObject Root;
            public Canvas Canvas;
            public bool Built;
            public bool Shown;
            public int Attempted;
            public bool StaleRef;
            public int Rebuild;
            public float? Width;
            public string Text;
        }

        /// <summary>元素探测三态（Absent = 真 null 从未创建；Stale = 伪 null 已销毁（Button 键）；Present = 存活）。</summary>
        private enum UiProbeElementState
        {
            Absent,
            Stale,
            Present,
        }

        /// <summary>元素访问器解析结果（Button 键与 Rect 键二选一；原始引用原样返回，伪 null 保留）。</summary>
        private struct UiProbeElementAccess
        {
            public UnityEngine.UI.Button Button;
            public RectTransform Rect;
        }

        /// <summary>四角世界坐标复用缓冲（GetWorldCorners 需要 Vector3[4]；单线程调用，避免每次分配）。</summary>
        private static readonly Vector3[] s_uiProbeCorners = new Vector3[4];

        private static void DdUiProbe(Terminal.ConsoleEventArgs args)
        {
            if (args == null || args.Context == null) return;
            var t = args.Context;
            try
            {
                string[] argv = args.Args ?? new string[0];
                int count = args.Length;
                // 缺玩家/未进世界：一行结构化失败行（§1.3-4），不抛异常。
                if (Player.m_localPlayer == null)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonNoPlayer }));
                    return;
                }
                string rawSub = count > 1 ? argv[1] : null;
                UiProbeRules.UiProbeSub sub = rawSub == null ? UiProbeRules.UiProbeSub.Panels : UiProbeRules.ParseSub(rawSub);
                switch (sub)
                {
                    case UiProbeRules.UiProbeSub.Panel: DdUiProbePanel(t, argv, count); return;
                    case UiProbeRules.UiProbeSub.Els: DdUiProbeEls(t, argv, count); return;
                    case UiProbeRules.UiProbeSub.El: DdUiProbeEl(t, argv, count); return;
                    case UiProbeRules.UiProbeSub.Path: DdUiProbePath(t, argv, count); return;
                    case UiProbeRules.UiProbeSub.Layers: DdUiProbeLayers(t, argv, count); return;
                    case UiProbeRules.UiProbeSub.Lifecycle: DdUiProbeLifecycle(t, argv, count); return;
                    case UiProbeRules.UiProbeSub.Census: DdUiProbeCensus(t, argv, count); return;
                    case UiProbeRules.UiProbeSub.Panels: DdUiProbePanels(t, argv, count); return;
                    default:
                        // §1.2：未知名 ⇒ bad_sub + 用法行；§1.4：显式 usage ⇒ 只回用法行（不带 ok=0）。
                        if (!IsExplicitUsage(rawSub))
                        {
                            t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadSub }));
                        }
                        t.AddString(UiProbeRules.UsageText);
                        return;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_uiprobe failed: " + e.Message);
            }
        }

        private static bool IsExplicitUsage(string raw)
        {
            return raw != null && string.Equals(raw.Trim(), UiProbeRules.ReasonUsage, StringComparison.OrdinalIgnoreCase);
        }

        // panels：17 键各一行（16 宿主 + 1 别名），顺序 = 目录顺序。禁多余参数（§1.2）。
        private static void DdUiProbePanels(Terminal t, string[] argv, int count)
        {
            try
            {
                if (count > 2)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadArgs }));
                    return;
                }
                var panels = UiProbeCatalog.Panels;
                var summary = new UiProbeRules.UiProbePanelsSummaryFields();
                summary.Total = panels.Count;
                for (int i = 0; i < panels.Count; i++)
                {
                    t.AddString(UiProbePanelLine(panels[i]));
                    var facts = CollectPanelFacts(panels[i]);
                    if (facts.Root != null) summary.Present++;
                    if (facts.Built) summary.Built++;
                    if (facts.Shown) summary.Shown++;
                    if (UiProbeAbsent(panels[i], facts) != ProbeFormatRules.NoneToken) summary.Absent++;
                }
                t.AddString(UiProbeRules.PanelsSummaryLine(summary));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_uiprobe panels failed: " + e.Message);
            }
        }

        // panel <panelKey>：1 行面板行。
        private static void DdUiProbePanel(Terminal t, string[] argv, int count)
        {
            try
            {
                if (count < 3)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadSub }));
                    t.AddString(UiProbeRules.UsageText);
                    return;
                }
                if (count > 3)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadArgs }));
                    return;
                }
                var spec = ResolvePanelSpec(t, argv[2]);
                if (spec == null) return;
                t.AddString(UiProbePanelLine(spec));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_uiprobe panel failed: " + e.Message);
            }
        }

        // lifecycle <panelKey>：present/built/attempted/shown/rebuild/absent 快照。
        private static void DdUiProbeLifecycle(Terminal t, string[] argv, int count)
        {
            try
            {
                if (count < 3)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadSub }));
                    t.AddString(UiProbeRules.UsageText);
                    return;
                }
                if (count > 3)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadArgs }));
                    return;
                }
                var spec = ResolvePanelSpec(t, argv[2]);
                if (spec == null) return;
                var facts = CollectPanelFacts(spec);
                var fields = new UiProbeRules.UiProbeLifecycleFields();
                fields.Key = spec.Key;
                fields.Present = facts.Root != null;
                fields.Built = facts.Built;
                fields.Attempted = facts.Attempted;
                fields.Shown = facts.Shown;
                fields.Rebuild = facts.Rebuild;
                fields.Absent = UiProbeAbsent(spec, facts);
                t.AddString(UiProbeRules.LifecycleLine(fields));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_uiprobe lifecycle failed: " + e.Message);
            }
        }

        // census <panelKey>：注册表预期 vs 实取到 vs 缺号清单（§3.5 防假绿第一道）。
        private static void DdUiProbeCensus(Terminal t, string[] argv, int count)
        {
            try
            {
                if (count < 3)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadSub }));
                    t.AddString(UiProbeRules.UsageText);
                    return;
                }
                if (count > 3)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadArgs }));
                    return;
                }
                var spec = ResolvePanelSpec(t, argv[2]);
                if (spec == null) return;
                string panelKey = spec.AliasKey ?? spec.Key;
                int maxSlots = SkillSlotRules.MaxSlots;
                var expected = UiProbeCatalog.ElementsOf(panelKey);
                var missing = new List<string>();
                var extra = new List<string>();
                int found = 0;
                for (int i = 0; i < expected.Count; i++)
                {
                    var element = expected[i];
                    // 波 2（§2.3 MAJ-6）：census 的 found/missing 只统计 Presence=Always 子集
                    // （G 与运行族既不进 expect 也不进 found ⇒ 健康面板 expect==found 成立）。
                    if (element.Presence != UiProbePresence.Always) continue;
                    if (element.IsFamily)
                    {
                        int baseIndex = element.IndexBase;
                        int familyCount = ResolveFamilyCount(element, maxSlots, true);
                        for (int k = 0; k < familyCount; k++)
                        {
                            string key = UiProbeElementKey(element, baseIndex + k);
                            if (DdUiProbeElementPresent(panelKey, key)) found++;
                            else missing.Add(key);
                        }
                    }
                    else if (DdUiProbeElementPresent(panelKey, element.Key))
                    {
                        found++;
                    }
                    else
                    {
                        missing.Add(element.Key);
                    }
                }
                var fields = new UiProbeRules.UiProbeCensusFields();
                fields.Key = spec.Key;
                fields.Expect = UiProbeCatalog.ExpectedElementCount(panelKey, maxSlots);
                fields.Found = found;
                fields.Missing = missing;
                fields.Extra = extra;
                t.AddString(UiProbeRules.CensusLine(fields));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_uiprobe census failed: " + e.Message);
            }
        }

        // els <panelKey> [all|cats]：该面板元素逐行。
        // 批次边界：元素行的取数与判据需要各宿主 ProbeElement/ProbeElementRect（规格 §10 归 B3/B4/B5），
        // 本批（B2）只接「键校验 + 逐键探测调用点」；访问器未接线时 DdUiProbeElementPresent 恒 false ⇒ 零行。
        private static void DdUiProbeEls(Terminal t, string[] argv, int count)
        {
            try
            {
                if (count < 3)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadSub }));
                    t.AddString(UiProbeRules.UsageText);
                    return;
                }
                if (count > 4)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadArgs }));
                    return;
                }
                var spec = ResolvePanelSpec(t, argv[2]);
                if (spec == null) return;
                string mode = argv.Length > 3 && argv[3] != null ? argv[3].Trim().ToLowerInvariant() : "all";
                if (count == 4 && mode != "all" && mode != "cats")
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadArgs }));
                    return;
                }
                string panelKey = spec.AliasKey ?? spec.Key;
                int maxSlots = SkillSlotRules.MaxSlots;
                var expected = UiProbeCatalog.ElementsOf(panelKey);
                if (mode == "cats")
                {
                    // cats：每有元素的类别一行（§1.3 / R4-5），只出 n>0 的类别；与 all 只差「出类别计数、不出元素行」。
                    var nCount = new int[8];
                    var okCount = new int[8];
                    var badCount = new int[8];
                    var naCount = new int[8];
                    for (int i = 0; i < expected.Count; i++)
                    {
                        var element = expected[i];
                        if (element.IsFamily)
                        {
                            int baseIndex = element.IndexBase;
                            int familyCount = ResolveFamilyCount(element, maxSlots, false);
                            for (int k = 0; k < familyCount; k++)
                                CountCatsElement(spec, element, UiProbeElementKey(element, baseIndex + k), baseIndex + k, nCount, okCount, badCount, naCount);
                        }
                        else
                        {
                            CountCatsElement(spec, element, element.Key, -1, nCount, okCount, badCount, naCount);
                        }
                    }
                    for (int c = 0; c < 8; c++)
                    {
                        if (nCount[c] <= 0) continue;
                        var cf = new UiProbeRules.UiProbeCatsFields();
                        cf.Key = spec.Key;
                        cf.Category = (UiProbeCategory)c;
                        cf.N = nCount[c];
                        cf.Ok = okCount[c];
                        cf.Bad = badCount[c];
                        cf.Na = naCount[c];
                        t.AddString(UiProbeRules.CatsLine(cf));
                    }
                    return;
                }
                // all（默认）：逐元素行。
                for (int i = 0; i < expected.Count; i++)
                {
                    var element = expected[i];
                    if (element.IsFamily)
                    {
                        int baseIndex = element.IndexBase;
                        int familyCount = ResolveFamilyCount(element, maxSlots, false);
                        for (int k = 0; k < familyCount; k++) DdUiProbeEmitElement(t, spec, element, baseIndex + k, false);
                    }
                    else
                    {
                        DdUiProbeEmitElement(t, spec, element, -1, false);
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_uiprobe els failed: " + e.Message);
            }
        }

        // el <panelKey> <elKey>：单元素一行。elKey 必须写目录全键形（相对形直接 bad_el，§1.2）。
        private static void DdUiProbeEl(Terminal t, string[] argv, int count)
        {
            try
            {
                if (count < 4)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadSub }));
                    t.AddString(UiProbeRules.UsageText);
                    return;
                }
                if (count > 4)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadArgs }));
                    return;
                }
                var spec = ResolvePanelSpec(t, argv[2]);
                if (spec == null) return;
                string panelKey = spec.AliasKey ?? spec.Key;
                string rawKey = argv[3];
                string family;
                int index;
                bool indexed;
                if (!UiProbeCatalog.TryParseElementKey(rawKey, out family, out index, out indexed))
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields
                    {
                        Reason = UiProbeRules.ReasonBadEl,
                        Panel = spec.Key,
                        El = rawKey,
                    }));
                    return;
                }
                int maxSlots = SkillSlotRules.MaxSlots;
                // 波 2（§6.4 MAJ-5）：运行族越界判据必须带宿主报数，否则 FamilyCount==0 ⇒ 任何下标都误判
                // family_overflow；回显 max= 与判据同源（FamilyIndexMax 三参）。
                int hostCount = indexed ? ProbeHostFamilyCount(panelKey, family) : -1;
                if (indexed && !UiProbeCatalog.IsFamilyIndexInRange(family, index, maxSlots, hostCount))
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields
                    {
                        Reason = UiProbeRules.ReasonFamilyOverflow,
                        Panel = spec.Key,
                        El = rawKey,
                        Family = family,
                        FamilyMax = UiProbeCatalog.FamilyIndexMax(family, maxSlots, hostCount),
                    }));
                    return;
                }
                var element = FindElementSpec(panelKey, rawKey, family, indexed);
                if (element == null)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields
                    {
                        Reason = UiProbeRules.ReasonBadEl,
                        Panel = spec.Key,
                        El = rawKey,
                    }));
                    return;
                }
                // 波 2（§6.3）：缺失时由 EmitElement 按六成因口径补失败行（emitAbsentLine=true）。
                DdUiProbeEmitElement(t, spec, element, indexed ? index : -1, true);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_uiprobe el failed: " + e.Message);
            }
        }

        // path <fullPath>：兜底探针（GameObjectPath 口径，§2.2）。命中 0/≥2 用结构化失败行。
        // 批次边界：命中唯一时的成功行 schema 规格未给（§1.3 只有面板行/元素行/失败行三种；§2.2 要求的
        // cat=unknown 也不是 8 个类别 token 之一）⇒ 本批不自造格式（见 B2 报告 §6 歧义 4）。
        private static void DdUiProbePath(Terminal t, string[] argv, int count)
        {
            try
            {
                if (count < 3)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadSub }));
                    t.AddString(UiProbeRules.UsageText);
                    return;
                }
                if (count > 3)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadArgs }));
                    return;
                }
                string fullPath = argv[2] == null ? string.Empty : argv[2].Trim();
                if (fullPath.Length == 0)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadPath }));
                    return;
                }
                Transform firstHit;
                int hits = CountPathHits(fullPath, out firstHit);
                if (hits == 0)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonPathNotFound }));
                    return;
                }
                if (hits > 1)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields
                    {
                        Reason = UiProbeRules.ReasonPathAmbiguous,
                        Candidates = hits,
                    }));
                    return;
                }
                // 唯一命中：出 PathLine（§1.3 / R4-6，自有 schema，不走 ElementLine）。
                var pf = new UiProbeRules.UiProbePathFields();
                pf.Path = fullPath;
                if (firstHit == null || firstHit.gameObject == null)
                {
                    pf.Act = false;
                    pf.Screen = null;
                }
                else
                {
                    pf.Act = firstHit.gameObject.activeInHierarchy;
                    var rt = firstHit as RectTransform;
                    Vector3 world = rt != null ? rt.position : firstHit.position;
                    Vector2 sc = RectTransformUtility.WorldToScreenPoint(null, world);
                    pf.Screen = new List<float>(2) { sc.x, sc.y };
                }
                t.AddString(UiProbeRules.PathLine(pf));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_uiprobe path failed: " + e.Message);
            }
        }

        // layers：每个模态面板 1 行（sortRel 相对关系断言面，§1.2）。
        private static void DdUiProbeLayers(Terminal t, string[] argv, int count)
        {
            try
            {
                if (count > 2)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadArgs }));
                    return;
                }
                int? inv = SkillForgePanel.ResolveInvGuiSortingOrder();
                var panels = UiProbeCatalog.Panels;
                for (int i = 0; i < panels.Count; i++)
                {
                    var spec = panels[i];
                    if (spec.Kind != UiProbePanelKind.Modal) continue;
                    var facts = CollectPanelFacts(spec);
                    var fields = new UiProbeRules.UiProbeLayersFields();
                    fields.Key = spec.Key;
                    fields.Stacked = UiProbeStacked(spec);
                    if (facts.Canvas == null)
                    {
                        fields.Sort = ProbeFormatRules.NoneToken;
                        fields.SortRel = ProbeFormatRules.NoneToken;
                        fields.SortOk = UiProbeRules.VerdictNa;
                    }
                    else
                    {
                        int sort = facts.Canvas.sortingOrder;
                        fields.Sort = sort.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        fields.SortRel = UiProbeRules.SortRelText(sort, inv, false);
                        fields.SortOk = UiProbeSortOk(spec, sort, inv);
                    }
                    t.AddString(UiProbeRules.LayersLine(fields));
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_uiprobe layers failed: " + e.Message);
            }
        }

        // ---------- 以下为 17 键面板级取数与拼行的单一实现（禁第二份） ----------

        // 面板键归一 + 失败行（bad_panel）。返回 null 表示已输出失败行。
        // 注意：别名键（upgradealert）必须回**自己那条目录条目**（panel=upgradealert alias=alert，§1.3），
        // 所以用 FindPanel 取原键条目，NormalizePanelKey 只作「键是否合法 + 别名归一」的 Core 单源校验。
        private static UiProbePanelSpec ResolvePanelSpec(Terminal t, string rawKey)
        {
            string normalized = UiProbeCatalog.NormalizePanelKey(rawKey);
            UiProbePanelSpec spec = normalized == null ? null : UiProbeCatalog.FindPanel(rawKey);
            if (spec == null)
            {
                t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields
                {
                    Reason = UiProbeRules.ReasonBadPanel,
                    Panel = rawKey,
                }));
                return null;
            }
            return spec;
        }

        // 面板行（一次取数 + 一次拼行；字段序由 Core 固定）。
        private static string UiProbePanelLine(UiProbePanelSpec spec)
        {
            var facts = CollectPanelFacts(spec);
            string target = spec.AliasKey ?? spec.Key;
            int maxSlots = SkillSlotRules.MaxSlots;
            int? inv = SkillForgePanel.ResolveInvGuiSortingOrder();

            var fields = new UiProbeRules.UiProbePanelFields();
            fields.Key = spec.Key;
            fields.Kind = spec.Kind;
            fields.AliasKey = spec.AliasKey;
            fields.Present = facts.Root != null;
            fields.Built = facts.Built;
            fields.Shown = facts.Shown;
            fields.Stacked = UiProbeStacked(spec);
            fields.Cfg = UiProbePanelCfg(target);
            if (spec.SortMode == UiProbeSortMode.Inherited)
            {
                fields.Sort = "inherited";
                fields.SortRel = UiProbeRules.SortRelText(0, inv, true);
                fields.SortOk = UiProbeRules.VerdictNa;
            }
            else if (facts.Canvas == null)
            {
                fields.Sort = ProbeFormatRules.NoneToken;
                fields.SortRel = ProbeFormatRules.NoneToken;
                fields.SortOk = UiProbeRules.VerdictNa;
            }
            else
            {
                int sort = facts.Canvas.sortingOrder;
                fields.Sort = sort.ToString(System.Globalization.CultureInfo.InvariantCulture);
                fields.SortRel = UiProbeRules.SortRelText(sort, inv, false);
                fields.SortOk = UiProbeSortOk(spec, sort, inv);
            }
            fields.Root = facts.Root != null ? GameObjectPath(facts.Root) : null;
            fields.ScreenCorners = UiProbeCorners(facts.Root);
            fields.Width = facts.Width;
            fields.Text = facts.Text;
            fields.Els = UiProbeCatalog.ExpectedElementCount(target, maxSlots);
            int elsFound;
            int elsBad;
            ProbePanelElementCounts(spec, out elsFound, out elsBad);
            fields.ElsFound = elsFound;
            fields.ElsBad = elsBad;
            fields.Absent = UiProbeAbsent(spec, facts);
            return UiProbeRules.PanelLine(fields);
        }

        // absent 五成因（短路优先级在 Core；这里只按规格顺序采集宿主事实）。
        private static string UiProbeAbsent(UiProbePanelSpec spec, UiProbePanelFacts facts)
        {
            string target = spec.AliasKey ?? spec.Key;
            bool cfgOff = UiProbeCfgOff(target);
            bool sceneReady = InventoryGui.instance != null && Hud.instance != null;
            return UiProbeRules.ResolveAbsent(cfgOff, sceneReady, facts.Attempted, facts.Built, facts.Root != null, facts.StaleRef);
        }

        // cfg 字段（§1.3）：charsheet→CfgShowCharSheet、hud→CfgHud，其余 na。
        // 注意 CfgHideHudInInventory 属条件隐藏证据面，不进 cfg 字段（§1.3 MAJ-4）。
        private static int? UiProbePanelCfg(string target)
        {
            if (string.Equals(target, "charsheet", StringComparison.Ordinal))
            {
                return DouluoPlugin.CfgShowCharSheet != null ? (int?)(DouluoPlugin.CfgShowCharSheet.Value ? 1 : 0) : null;
            }
            if (string.Equals(target, "hud", StringComparison.Ordinal))
            {
                return DouluoPlugin.CfgHud != null ? (int?)(DouluoPlugin.CfgHud.Value ? 1 : 0) : null;
            }
            return null;
        }

        // absent_cfg_off 的唯一载体：charsheet 是唯一 cfg 可整块卸载的面板（§4.6）。
        private static bool UiProbeCfgOff(string target)
        {
            return string.Equals(target, "charsheet", StringComparison.Ordinal)
                && DouluoPlugin.CfgShowCharSheet != null
                && !DouluoPlugin.CfgShowCharSheet.Value;
        }

        // 层序判据（§4.5）：期望值经 Core 的 Raise 反算，禁裸 delta；不判的类别回 na。
        private static string UiProbeSortOk(UiProbePanelSpec spec, int sort, int? inv)
        {
            if (spec.SortMode == UiProbeSortMode.Raise || spec.SortMode == UiProbeSortMode.None)
            {
                int margin = spec.SortMargin;
                int fallback = spec.SortFallback;
                // skilllibadmin 与 AdminPanel 同栈时 margin/fallback 各 +ModalDelta（§2.4 行 13）。
                if (string.Equals(spec.AliasKey ?? spec.Key, "skilllibadmin", StringComparison.Ordinal)
                    && UiModalStack.IsOpen(UiModalIds.AdminPanel))
                {
                    margin += PhantomChoiceSorting.ModalDelta;
                    fallback += PhantomChoiceSorting.ModalDelta;
                }
                return UiProbeRules.ResolveSortRel(sort, inv, margin, fallback);
            }
            return UiProbeRules.VerdictNa;
        }

        // stacked 字段（§1.3）：只有实模态取栈；别名键与目标键同源，非模态/子画布恒 0。
        private static bool UiProbeStacked(UiProbePanelSpec spec)
        {
            if (spec.Kind == UiProbePanelKind.Alias) return UiModalStack.IsOpen(UiModalIds.AlertModal);
            if (spec.Kind != UiProbePanelKind.Modal) return false;
            return !string.IsNullOrEmpty(spec.ModalId) && UiModalStack.IsOpen(spec.ModalId);
        }

        // 四角屏幕坐标（GetWorldCorners + WorldToScreenPoint，与 dd_charsheet 同源写法）；无 RectTransform ⇒ null。
        private static IList<float> UiProbeCorners(GameObject root)
        {
            if (root == null) return null;
            var rt = root.transform as RectTransform;
            if (rt == null) return null;
            rt.GetWorldCorners(s_uiProbeCorners);
            var corners = new List<float>(8);
            for (int i = 0; i < 4; i++)
            {
                Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, s_uiProbeCorners[i]);
                corners.Add(screen.x);
                corners.Add(screen.y);
            }
            return corners;
        }

        // 单面板宿主级事实（17 键逐键分派；未建/未进世界时全部字段保持「不存在」语义）。
        private static UiProbePanelFacts CollectPanelFacts(UiProbePanelSpec spec)
        {
            var facts = new UiProbePanelFacts();
            string target = spec.AliasKey ?? spec.Key;
            switch (target)
            {
                case "awaken":
                {
                    var host = AwakenPanel.Instance;
                    if (host != null)
                    {
                        facts.Root = host.ProbeRoot;
                        facts.Canvas = host.ProbeCanvas;
                        facts.Built = host.ProbeBuilt;
                        facts.Shown = host.ProbeShown;
                    }
                    break;
                }
                case "alert":
                {
                    var host = AlertModal.Instance;
                    if (host != null)
                    {
                        facts.Root = host.ProbeRoot;
                        facts.Canvas = host.ProbeCanvas;
                        facts.Built = host.ProbeBuilt;
                        facts.Shown = host.ProbeShown;
                    }
                    break;
                }
                case "animbrowser":
                {
                    var host = AnimBrowser.Instance;
                    if (host != null)
                    {
                        facts.Root = host.ProbeRoot;
                        facts.Canvas = host.ProbeCanvas;
                        facts.Built = host.ProbeBuilt;
                        facts.Shown = host.ProbeShown;
                    }
                    break;
                }
                case "soundbrowser":
                {
                    var host = SoundBrowser.Instance;
                    if (host != null)
                    {
                        facts.Root = host.ProbeRoot;
                        facts.Canvas = host.ProbeCanvas;
                        facts.Built = host.ProbeBuilt;
                        facts.Shown = host.ProbeShown;
                    }
                    break;
                }
                case "phantomchoice":
                    facts.Root = PhantomChoicePanel.ProbeRoot;
                    facts.Canvas = PhantomChoicePanel.ProbeCanvas;
                    facts.Built = PhantomChoicePanel.ProbeBuilt;
                    facts.Shown = PhantomChoicePanel.ProbeShown;
                    break;
                case "prespicker":
                    facts.Root = PresentationResourcePicker.ProbeRoot;
                    facts.Canvas = PresentationResourcePicker.ProbeCanvas;
                    facts.Built = PresentationResourcePicker.ProbeBuilt;
                    facts.Shown = PresentationResourcePicker.ProbeShown;
                    break;
                case "prestuning":
                    facts.Root = PresentationTuningPanel.ProbeRoot;
                    facts.Canvas = PresentationTuningPanel.ProbeCanvas;
                    facts.Built = PresentationTuningPanel.ProbeBuilt;
                    facts.Shown = PresentationTuningPanel.ProbeShown;
                    break;
                case "presexport":
                    facts.Root = PresentationExportPanel.ProbeRoot;
                    facts.Canvas = PresentationExportPanel.ProbeCanvas;
                    facts.Built = PresentationExportPanel.ProbeBuilt;
                    facts.Shown = PresentationExportPanel.ProbeShown;
                    break;
                case "skilllibadmin":
                    facts.Root = SkillLibraryAdminPanel.ProbeRoot;
                    facts.Canvas = SkillLibraryAdminPanel.ProbeCanvas;
                    facts.Built = SkillLibraryAdminPanel.ProbeBuilt;
                    facts.Shown = SkillLibraryAdminPanel.ProbeShown;
                    break;
                case "admin":
                    facts.Root = AdminPanel.ProbeRoot;
                    facts.Canvas = AdminPanel.ProbeCanvas;
                    facts.Built = AdminPanel.ProbeBuilt;
                    facts.Shown = AdminPanel.ProbeShown;
                    break;
                case "skillforge":
                    facts.Root = SkillForgePanel.ProbeRoot;
                    facts.Canvas = SkillForgePanel.ProbeCanvas;
                    facts.Built = SkillForgePanel.ProbeBuilt;
                    facts.Shown = SkillForgePanel.ProbeShown;
                    break;
                case "skillforge.preview":
                    // 子画布独立成行：built 语义 = 画布已建（EnsurePreviewCanvas 建后先 SetActive(false)）。
                    facts.Root = SkillForgePanel.ProbePreviewRoot;
                    facts.Canvas = SkillForgePanel.ProbePreviewCanvas;
                    facts.Built = SkillForgePanel.ProbePreviewRoot != null;
                    facts.Shown = SkillForgePanel.ProbePreviewShown;
                    break;
                case "skillforge.dropdown":
                    facts.Root = SkillForgePanel.ProbeDropdownRoot;
                    facts.Canvas = SkillForgePanel.ProbeDropdownCanvas;
                    facts.Built = SkillForgePanel.ProbeDropdownRoot != null;
                    facts.Shown = SkillForgePanel.ProbeDropdownShown;
                    break;
                case "hud":
                {
                    var host = DouluoHud.Instance;
                    if (host != null)
                    {
                        facts.Root = host.ProbeRoot;
                        facts.Canvas = host.ProbeCanvas;
                        facts.Built = host.ProbeBuilt;
                        facts.Shown = host.IsVisible;   // 规格 §1.3：hud 取 IsVisible（built && visible）
                        facts.StaleRef = host.ProbeStaleRef;   // 波 2（H1）：面板级 stale 窄版（仅 present=1 生效）
                    }
                    break;
                }
                case "charsheet":
                    facts.Root = CraftingTabHost.ProbeRoot;
                    facts.Canvas = CraftingTabHost.ProbeCanvas;
                    facts.Built = CraftingTabHost.ProbeBuilt;
                    facts.Shown = CraftingTabHost.ProbeShown;
                    facts.Rebuild = CraftingTabHost.ProbeRebuildCount;
                    facts.StaleRef = CraftingTabHost.ProbeStaleRef;
                    break;
                case "shieldbar":
                    facts.Root = ShieldBarOverlay.ProbeRoot;
                    facts.Canvas = ShieldBarOverlay.ProbeCanvas;
                    facts.Built = ShieldBarOverlay.ProbeBuilt;
                    facts.Shown = ShieldBarOverlay.ProbeShown;
                    facts.Width = ShieldBarOverlay.ProbeWidth;
                    facts.Text = ShieldBarOverlay.ProbeText;
                    break;
                case "tune":
                {
                    // 单 C3：精调面板（新增支一律挂在 switch 尾部，不拆既有分支的 case 边界）
                    var host = TunePanel.Instance;
                    if (host != null)
                    {
                        facts.Root = host.ProbeRoot;
                        facts.Canvas = host.ProbeCanvas;
                        facts.Built = host.ProbeBuilt;
                        facts.Shown = host.ProbeShown;
                    }
                    break;
                }
                case "growth":
                {
                    // 成长路线 B4：主面板（ModalId=GrowthRoute）
                    var host = GrowthRoutePanel.Instance;
                    if (host != null)
                    {
                        facts.Root = host.ProbeRoot;
                        facts.Canvas = host.ProbeCanvas;
                        facts.Built = host.ProbeBuilt;
                        facts.Shown = host.ProbeShown;
                    }
                    break;
                }
                case "growth.picker":
                {
                    // 成长路线 B4：选技层子画布（built 语义 = 画布已建，同 skillforge.preview 先例）
                    facts.Root = GrowthRoutePanel.ProbePickerRoot;
                    facts.Canvas = GrowthRoutePanel.ProbePickerCanvas;
                    facts.Built = facts.Root != null;
                    facts.Shown = GrowthRoutePanel.ProbePickerShown;
                    break;
                }
                case "growth.warn":
                {
                    // 成长路线 B4：年份不匹配弹窗子画布
                    facts.Root = GrowthRoutePanel.ProbeWarnRoot;
                    facts.Canvas = GrowthRoutePanel.ProbeWarnCanvas;
                    facts.Built = facts.Root != null;
                    facts.Shown = GrowthRoutePanel.ProbeWarnShown;
                    break;
                }
                default:
                    break;
            }
            // attempted（构建尝试次数）：规格 §4.4 明确「本波新增的唯一产品侧字段」只有 charsheet 的
            // rebuildCount ⇒ 其余宿主不得新增计数器，只能由既有事实推断：
            //   · charsheet 用真实计数器（BuildUi 每执行一次 ++，提前 return 的失败尝试也计入）；
            //   · 其余宿主的画布 GO 只在 Build*/EnsureHost 路径里创建 ⇒ present 或 built 都证明尝试过至少一次。
            // 口径偏保守：绝不把「从未尝试」误报成 build_failed，只可能在「宿主连 GO 都没建起来」时报 not_built
            // （这正是 not_built 的正确语义）。
            // A6 追认条件（规格 §4.4 第 5 条）：本推断成立的唯一前提 = 画布 GO 创建只经 Build 路径——实读
            // PhantomChoicePanel.BuildPanel 首行调 EnsureHost，且该文件 EnsureHost 仅此一处调用（A6 已核实）；
            // 若将来任何宿主在 Build 路径外独立创建画布 GO，本推断失效，必须改真计数器。
            if (string.Equals(target, "charsheet", StringComparison.Ordinal)) facts.Attempted = facts.Rebuild;
            else facts.Attempted = (facts.Root != null || facts.Built) ? 1 : 0;
            return facts;
        }

        // 元素键（族条目 + 展开下标 → 目录全键形）。
        private static string UiProbeElementKey(UiProbeElementSpec element, int index)
        {
            return element.Prefix + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + element.Suffix;
        }

        // 族基数单一消费点（波 2 §2.2 定稿）：els(all) / els(cats) / census / 面板行 elsFound 全走此处
        // ⇒ 本文件对该 Core API 的直接调用恰 1 处（形状锁见 tests/UiProbeWiringLockTests）。alwaysOnly=true ⇒ 非 Always 条目直接 0
        // （§2.3 MAJ-6：found/elsFound 与 expect 同口径）；els 子命令走 false（唯一含 G 与运行族的输出面）。
        // 运行族基数 = 宿主 ProbeFamilyCount 现报（未建 0；禁回落目录 Count=0 的静默 0，§6.4 X-1）。
        private static int ResolveFamilyCount(UiProbeElementSpec element, int maxSlots, bool alwaysOnly)
        {
            if (element == null || !element.IsFamily) return 0;
            if (alwaysOnly && element.Presence != UiProbePresence.Always) return 0;
            return UiProbeCatalog.FamilyCount(element.Family, maxSlots, ProbeHostFamilyCount(element.Panel, element.Family));
        }

        // 宿主族基数报数分派（波 2 §2.2 / §6.4）：每面板一支，一律转调宿主 ProbeFamilyCount（禁在此推导基数）。
        // -1 = 「本面板无运行族 / 宿主未建」；Core 对运行族按 <0 ⇒ 0、对常量与 cfg 驱动族不看该值（§2.2 三分支）。
        private static int ProbeHostFamilyCount(string panelKey, string family)
        {
            switch (panelKey)
            {
                case "hud":
                {
                    var host = DouluoHud.Instance;
                    return host != null ? host.ProbeFamilyCount(family) : -1;
                }
                case "animbrowser":
                {
                    var host = AnimBrowser.Instance;
                    return host != null ? host.ProbeFamilyCount(family) : -1;
                }
                case "soundbrowser":
                {
                    var host = SoundBrowser.Instance;
                    return host != null ? host.ProbeFamilyCount(family) : -1;
                }
                case "skillforge": return SkillForgePanel.ProbeFamilyCount(family);
                case "admin": return AdminPanel.ProbeFamilyCount(family);
                case "prestuning": return PresentationTuningPanel.ProbeFamilyCount(family);
                case "phantomchoice": return PhantomChoicePanel.ProbeFamilyCount(family);
                case "prespicker": return PresentationResourcePicker.ProbeFamilyCount(family);
                case "skilllibadmin": return SkillLibraryAdminPanel.ProbeFamilyCount(family);
                case "growth":
                case "growth.picker":
                case "growth.warn": return GrowthRoutePanel.ProbeFamilyCount(family);
                default: return -1;
            }
        }

        // 目录里按全键形/族名查条目（el 子命令用）。
        private static UiProbeElementSpec FindElementSpec(string panelKey, string rawKey, string family, bool indexed)
        {
            var list = UiProbeCatalog.ElementsOf(panelKey);
            for (int i = 0; i < list.Count; i++)
            {
                if (indexed)
                {
                    if (list[i].IsFamily && string.Equals(list[i].Family, family, StringComparison.Ordinal)) return list[i];
                }
                else if (!list[i].IsFamily && string.Equals(list[i].Key, rawKey, StringComparison.Ordinal))
                {
                    return list[i];
                }
            }
            return null;
        }

        // 波 2（H1）：HUD 面板级 stale 由 DouluoHud.ProbeStaleRef 承担（case "hud" 装 facts.StaleRef）——
        // 只覆盖「canvas 存活、子树字段被销毁」；**整体销毁（canvasGo 也没了）结构性不可检**：那时 present=0，
        // absent 仍为 none，只能靠 present=0 + census found=0 间接判。
        // 元素级：5 守卫键（slot/badge/hint/channel/spirit）无 Button ⇒ 无 btn=stale 取证面，null 判定用 Unity == null
        // 语义（伪 null 计 null、计 missing），禁 ReferenceEquals 单独判 present。
        // 元素级访问器**单一分派点**（同下）；键解析一律走 UiProbeCatalog.TryParseElementKey。
        // 返回原始字段引用（伪 null 保留，stale 证据归接线侧分类）。
        // 波 2：本区无元素级 stale 新增面；面板级只看 ProbeStaleRef（仅 present=1 生效）。
        private static UiProbeElementAccess ResolveElementAccess(string panelKey, string elementKey)
        {
            var access = new UiProbeElementAccess();
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(elementKey, out family, out index, out indexed)) return access;
            if (!indexed) family = elementKey;

            switch (panelKey)
            {
                case "hud":
                {
                    var host = DouluoHud.Instance;
                    if (host != null) access.Rect = host.ProbeElementRect(elementKey);
                    break;
                }
                case "animbrowser":
                {
                    var host = AnimBrowser.Instance;
                    if (host != null) access.Rect = host.ProbeElementRect(elementKey);
                    break;
                }
                case "soundbrowser":
                {
                    var host = SoundBrowser.Instance;
                    if (host != null) access.Rect = host.ProbeElementRect(elementKey);
                    break;
                }
                case "charsheet":
                {
                    switch (family)
                    {
                        case "charsheet.panel":
                        case "charsheet.view.appearance":
                        case "charsheet.view.skills":
                        case "charsheet.view.attributes":
                            access.Rect = CraftingTabHost.ProbeElementRect(elementKey);
                            break;
                        case "charsheet.entry":
                        case "charsheet.mode.craft":
                        case "charsheet.mode.char":
                        case "charsheet.tab.appearance":
                        case "charsheet.tab.skills":
                        case "charsheet.tab.attributes":
                            access.Button = CraftingTabHost.ProbeElement(elementKey);
                            break;
                        case "charsheet.entry.forge":
                            access.Button = SkillForgePanel.ProbeElement(elementKey);
                            break;
                        case "charsheet.entry.tuning":
                            access.Button = PresentationTuningPanel.ProbeElement(elementKey);
                            break;
                        case "charsheet.entry.admin":
                            access.Button = AdminPanel.ProbeElement(elementKey);
                            break;
                        case "charsheet.entry.growth":
                            access.Button = GrowthRoutePanel.ProbeElement(elementKey);
                            break;
                        case "charsheet.gear":
                            access.Button = PhantomChoicePanel.ProbeElement(elementKey);
                            break;
                        case "appearance.summary":
                        case "appearance.fuseall":
                        case "appearance.ringslot":
                        case "appearance.bonecard.badge":
                        case "appearance.bonecard.strip":
                        case "appearance.bonecard.fuse":
                        {
                            var view = CraftingTabHost.ProbeAppearanceView;
                            if (view != null) access.Button = view.ProbeElement(elementKey);
                            break;
                        }
                        case "equip.slot":
                        {
                            var view = CraftingTabHost.ProbeAppearanceView;
                            var sub = view != null ? view.ProbeEquipmentView : null;
                            if (sub != null) access.Button = sub.ProbeElement(elementKey);
                            break;
                        }
                        case "food.slot":
                        {
                            var view = CraftingTabHost.ProbeAppearanceView;
                            var sub = view != null ? view.ProbeFoodQuickbarView : null;
                            if (sub != null) access.Button = sub.ProbeElement(elementKey);
                            break;
                        }
                        case "arrow.slot":
                        {
                            var view = CraftingTabHost.ProbeAppearanceView;
                            var sub = view != null ? view.ProbeArrowQuickbarView : null;
                            if (sub != null) access.Button = sub.ProbeElement(elementKey);
                            break;
                        }
                        case "skills.slot":
                            access.Button = CraftingTabBoneView.ProbeElement(elementKey);
                            break;
                        case "stats.detailtab":
                        {
                            var view = CraftingTabHost.ProbeStatsView;
                            if (view != null) access.Button = view.ProbeElement(elementKey);
                            break;
                        }
                        default:
                            break;
                    }
                    break;
                }
                // —— 波 2（W2-E，规格 §9）：9 个波 2 面板的单点分派 ——
                // 键解析一律走上方 UiProbeCatalog.TryParseElementKey 单一源（本处零解析、零自拼前缀、零手写 reason）；
                // 分派只决定「按键找哪个宿主」，键→字段的解析留在宿主 ProbeElement 内（同一 Core 解析源）。
                // 193 条波 2 元素全为 RealButton 186 / RealTab 7（零 BareKeyArea/ManualHit）⇒ 只需 ProbeElement，
                // 9 个宿主也都没有 ProbeElementRect（不为无元素类别新造宿主方法）。
                case "skillforge":
                    access.Button = SkillForgePanel.ProbeElement(elementKey);
                    break;
                case "admin":
                    access.Button = AdminPanel.ProbeElement(elementKey);
                    break;
                case "prestuning":
                    access.Button = PresentationTuningPanel.ProbeElement(elementKey);
                    break;
                case "phantomchoice":
                    access.Button = PhantomChoicePanel.ProbeElement(elementKey);
                    break;
                case "prespicker":
                    access.Button = PresentationResourcePicker.ProbeElement(elementKey);
                    break;
                case "skilllibadmin":
                    access.Button = SkillLibraryAdminPanel.ProbeElement(elementKey);
                    break;
                case "awaken":
                {
                    var host = AwakenPanel.Instance;
                    if (host != null) access.Button = host.ProbeElement(elementKey);
                    break;
                }
                case "presexport":
                    access.Button = PresentationExportPanel.ProbeElement(elementKey);
                    break;
                case "alert":
                {
                    var host = AlertModal.Instance;
                    if (host != null) access.Button = host.ProbeElement(elementKey);
                    break;
                }
                case "growth":
                case "growth.picker":
                case "growth.warn":
                    access.Button = GrowthRoutePanel.ProbeElement(elementKey);
                    access.Rect = GrowthRoutePanel.ProbeElementRect(elementKey);
                    break;
                default:
                    break;
            }
            return access;
        }

        // 元素级访问器接线点（规格 §10）：单一分派点（ResolveElementAccess）的布尔包装，供 census 用。
        // Present/null 判定用 Unity 重载 == null 语义（伪 null 计 null、计 missing，D-1 假绿边角）。
        private static bool DdUiProbeElementPresent(string panelKey, string elementKey)
        {
            UiProbeElementAccess access = ResolveElementAccess(panelKey, elementKey);
            return access.Button != null || access.Rect != null;
        }

        // 元素行输出：装填 UiProbeElementFields 全字段 + ResolveVerdict + ElementLine。
        // present=false（真 null / 伪 null）时不出行——absent 成因由面板行 absent= / census missing= 承载；
        // 例外：Button 键的伪 null（stale）照 §4.2 出 btn=stale 行（D-7 取证面）。
        private static UiProbeElementState DdUiProbeEmitElement(Terminal t, UiProbePanelSpec spec, UiProbeElementSpec element,
                                                                int index, bool emitAbsentLine)
        {
            if (element == null) return UiProbeElementState.Absent;
            string key = index >= 0 ? UiProbeElementKey(element, index) : element.Key;
            UiProbeRules.UiProbeElementFields fields;
            string panelAbsent;
            UiProbeElementState state = ProbeElement(spec, element, key, index, out fields, out panelAbsent);
            if (state == UiProbeElementState.Absent)
            {
                // 波 2（§6.3）：el 单点缺失 ⇒ 补一行失败行（六成因口径）：面板成因优先继承；区段确实未启用
                // ⇒ absent_feature_off（合法缺失）；否则 absent_not_built（真异常，有牙——不给 FeatureGated 开
                // 「一切缺失都合法」黑洞）。els 全量面保持波 1 口径（缺失不出行）⇒ emitAbsentLine=false。
                if (emitAbsentLine)
                {
                    t.AddString(UiProbeRules.FailLine(new UiProbeRules.UiProbeFailFields
                    {
                        Reason = UiProbeRules.ResolveElementAbsent(panelAbsent,
                                                                  element.Presence == UiProbePresence.FeatureGated,
                                                                  ComputeFeatureOff(element), false),
                        Panel = spec.Key,
                        El = key,
                    }));
                }
                return state;
            }
            t.AddString(UiProbeRules.ElementLine(fields));
            return state;
        }

        // 单元素探测（单一消费点 ResolveElementAccess 之上）：装填 UiProbeElementFields（含 verdict）。
        // 返回三态：Absent 不出行不计入；Stale 只出 btn=stale 行（Button 键伪 null）；Present 正常出全字段。
        private static UiProbeElementState ProbeElement(UiProbePanelSpec spec, UiProbeElementSpec element, string key, int index,
                                                        out UiProbeRules.UiProbeElementFields fields, out string panelAbsent)
        {
            fields = new UiProbeRules.UiProbeElementFields();
            fields.Key = key;
            fields.Category = element.Category;
            fields.Chains = element.Chains;
            fields.Expect = element.Expect;
            fields.Src = element.Src;

            string panelKey = spec.AliasKey ?? spec.Key;
            // 面板级事实在本函数内**只装配一次**（§3.2③ 单一装配点）：元素缺失时 el 的失败行要继承面板成因
            // （§6.3 ResolveElementAbsent 的面板优先口径）⇒ 经 out 参数回传，禁在调用侧再装第二份 facts。
            var facts = CollectPanelFacts(spec);
            panelAbsent = UiProbeAbsent(spec, facts);
            UiProbeElementAccess access = ResolveElementAccess(panelKey, key);
            bool buttonKey = IsButtonCategory(element.Category);

            // btn 状态与 present 判定（Unity == null 语义；Button 键保留 stale 取证面）
            if (buttonKey)
            {
                if (access.Button != null)
                {
                    fields.ButtonState = "present";
                }
                else if (!ReferenceEquals((object)access.Button, null))
                {
                    // 伪 null：已销毁（§4.2）。运行时字段读不了，只报目录静态面 + btn=stale。
                    fields.ButtonState = "stale";
                    fields.Verdict = UiProbeRules.VerdictNa;
                    return UiProbeElementState.Stale;
                }
                else
                {
                    return UiProbeElementState.Absent;   // 真 null：从未创建
                }
            }
            else
            {
                if (access.Rect == null) return UiProbeElementState.Absent;   // 真 null / 伪 null：不出行（Rect stale 取证面本波不存在）
                fields.ButtonState = "absent";   // 无 Button 元素 ⇒ btn=absent（§1.3 / E-4）
            }

            RectTransform rt = buttonKey ? (access.Button.transform as RectTransform) : access.Rect;
            if (rt == null) return UiProbeElementState.Absent;

            bool shown = facts.Shown;

            bool act = rt.gameObject.activeInHierarchy;
            fields.Act = act;
            fields.Interactable = buttonKey ? (bool?)access.Button.interactable : null;
            // gate 字段单一来源 = AdminPanel.ProbeGateAllows（禁重算 / 禁再包 GateAllows() / 禁自拼 gate= 值，§6.2 R5-2）。
            fields.Gate = string.Equals(key, "charsheet.entry.admin", StringComparison.Ordinal)
                ? (bool?)AdminPanel.ProbeGateAllows
                : null;

            Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, rt.position);
            fields.Screen = new List<float>(2) { screen.x, screen.y };
            fields.Rect = new List<float>(4) { rt.rect.width, rt.rect.height, rt.anchoredPosition.x, rt.anchoredPosition.y };
            fields.Label = buttonKey ? ReadButtonLabel(access.Button) : ProbeElementText(panelKey, key);

            // esHit/esHitTarget/esBlockedBy/panelHit：仅报不判；decorative/bare/manual 恒 na（§3.2）。
            if (element.Category == UiProbeCategory.DecorativeButton
                || element.Category == UiProbeCategory.BareKeyArea
                || element.Category == UiProbeCategory.ManualHit)
            {
                fields.EsHit = null;
                fields.EsHitTarget = null;
                fields.EsBlockedBy = null;
                fields.PanelHit = null;
            }
            else
            {
                ProbeElementScreenHit(rt, screen, out fields.EsHit, out fields.EsHitTarget, out fields.EsBlockedBy);
                fields.PanelHit = ProbeElementPanelHit(facts.Root, screen);
            }

            bool conditionalHidden;
            string cond;
            ComputeConditionalHidden(element, index, act, out conditionalHidden, out cond);
            fields.Cond = cond;

            bool selectedTab = ResolveSelectedTab(element, index);
            fields.Verdict = UiProbeRules.ResolveVerdict(element.Category, act, fields.Interactable, element.Chains,
                                                         shown, selectedTab, UiProbeRules.TabRuleFor(element.Expect),
                                                         fields.Gate == null || fields.Gate.Value, conditionalHidden,
                                                         // 波 2（§6.1）：enabled_conditional 白名单（17 条目 = 12 固定 + 5 族；展开 24 键 + 3 运行时族）必须显式传，
                                                         // 不传 ⇒ 永远回落 Enabled ⇒ 白名单失效（端内必假红）。
                                                         UiProbeRules.EnableRuleFor(element.Expect));
            return UiProbeElementState.Present;
        }

        // 类别是否有 Button（real_*/decorative/dead/pointer_click_slot 有；bare_key_area/manual_hit 无）。
        private static bool IsButtonCategory(UiProbeCategory category)
        {
            switch (category)
            {
                case UiProbeCategory.RealButton:
                case UiProbeCategory.RealTab:
                case UiProbeCategory.RealSlot:
                case UiProbeCategory.DecorativeButton:
                case UiProbeCategory.DeadSlot:
                case UiProbeCategory.PointerClickSlot:
                    return true;
                default:
                    return false;
            }
        }

        // Button 键的标签文本：读按钮子 TMP_Text / Text（报告面，非判据；单点读，非扫树认身份）。
        private static string ReadButtonLabel(UnityEngine.UI.Button btn)
        {
            if (btn == null) return null;
            var tmp = btn.GetComponentInChildren<TMPro.TMP_Text>();
            if (tmp != null && !string.IsNullOrEmpty(tmp.text)) return tmp.text;
            var txt = btn.GetComponentInChildren<UnityEngine.UI.Text>();
            if (txt != null && !string.IsNullOrEmpty(txt.text)) return txt.text;
            return null;
        }

        // 无 Button 元素的标签文本：走各宿主 ProbeElementText（hud/animbrowser/soundbrowser；其余 null）。
        private static string ProbeElementText(string panelKey, string key)
        {
            UnityEngine.UI.Text t = null;
            switch (panelKey)
            {
                case "hud":
                {
                    var host = DouluoHud.Instance;
                    if (host != null) t = host.ProbeElementText(key);
                    break;
                }
                case "animbrowser":
                {
                    var host = AnimBrowser.Instance;
                    if (host != null) t = host.ProbeElementText(key);
                    break;
                }
                case "soundbrowser":
                {
                    var host = SoundBrowser.Instance;
                    if (host != null) t = host.ProbeElementText(key);
                    break;
                }
            }
            return t != null ? t.text : null;
        }

        // 元素屏幕命中（esHit/esHitTarget/esBlockedBy）：EventSystem.RaycastAll 首命中是否该元素 / 其子节点 / 被谁挡。
        private static void ProbeElementScreenHit(RectTransform rt, Vector2 screen, out bool? esHit, out bool? esHitTarget, out string esBlockedBy)
        {
            esHit = null;
            esHitTarget = null;
            esBlockedBy = null;
            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null || rt == null) return;   // 无 EventSystem ⇒ 全 na
            var ped = new UnityEngine.EventSystems.PointerEventData(es);
            ped.position = screen;
            var results = new List<UnityEngine.EventSystems.RaycastResult>();
            es.RaycastAll(ped, results);
            if (results.Count == 0) { esHit = false; esHitTarget = false; esBlockedBy = null; return; }
            var top = results[0];
            bool onTarget = top.gameObject != null && (top.gameObject == rt.gameObject || top.gameObject.transform.IsChildOf(rt.transform));
            esHit = top.gameObject == rt.gameObject;
            esHitTarget = onTarget;
            esBlockedBy = onTarget ? null : GameObjectPath(top.gameObject);
        }

        // 面板级命中（Panel 矩形内含元素中心屏幕点）；面板根不可投影 ⇒ na。
        private static bool? ProbeElementPanelHit(GameObject root, Vector2 screen)
        {
            if (root == null) return null;
            var rt = root.transform as RectTransform;
            if (rt == null) return null;
            return RectTransformUtility.RectangleContainsScreenPoint(rt, screen, null);
        }

        // 条件隐藏伴随证据（§3.3-2 绑定表，宿主只读取值）：conditionalHidden = act=0 是否预期；cond = 证据 token。
        private static void ComputeConditionalHidden(UiProbeElementSpec element, int index, bool act, out bool conditionalHidden, out string cond)
        {
            conditionalHidden = false;
            cond = null;
            if (element == null) return;
            string familyKey = element.IsFamily ? element.Family : element.Key;
            if (!string.Equals(element.Panel, "hud", StringComparison.Ordinal))
            {
                // 波 2（W2-E，§3.2②）：门槛放开到 skillforge / admin / awaken / prespicker ⇒ 逐面板证据支后返回；
                // hud 支一律走下方既有 switch（一行未改）。
                ComputeConditionalHiddenPanel(element, familyKey, index, out conditionalHidden, out cond);
                return;
            }
            var host = DouluoHud.Instance;
            if (host == null) return;
            switch (familyKey)
            {
                case "hud.slot":
                case "hud.badge":
                case "hud.status":
                case "hud.xp":
                    // 技能栏子树：背包开 + CfgHideHudInInventory ⇒ 隐藏预期（ProbeInventoryMode 即 SetInventoryMode 当前值）。
                    conditionalHidden = host.ProbeInventoryMode;
                    cond = conditionalHidden ? "in_inventory" : null;
                    break;
                case "hud.hint":
                {
                    // 未觉醒/死亡 ⇒ 隐藏预期；背包隐藏亦预期（hud.hint 挂 skillBarRoot 下，随技能栏隐藏）。
                    var soul = SoulState.Local;
                    bool awakened = soul != null && soul.IsAwakened;
                    bool hintHidden = !host.ProbeUnawakenedHintVisible(awakened);
                    bool inv = host.ProbeInventoryMode;
                    conditionalHidden = hintHidden || inv;
                    cond = conditionalHidden ? (inv ? "in_inventory" : "awakened") : null;
                    break;
                }
                case "hud.channel":
                    conditionalHidden = !host.ProbeChannelActive;   // 未引导 ⇒ 隐藏预期
                    cond = conditionalHidden ? "channeling" : null;
                    break;
                case "hud.absorb":
                    conditionalHidden = !host.ProbeAbsorbActive;   // 未吸收 ⇒ 隐藏预期
                    cond = conditionalHidden ? "absorbing" : null;
                    break;
                case "hud.quick":
                    // 波 2（B3 真源，§3.3-2 取代条文）：六格快捷栏豁免背包隐藏 ⇒ act=0 唯一成因 = 空槽。
                    // ProbeCellOccupied 读 occupied[] 原始缓存，与 act 无派生关系 ⇒「占用却误隐藏」可检。
                    conditionalHidden = !host.ProbeCellOccupied(index);
                    cond = conditionalHidden ? "slot_empty" : null;
                    break;
                case "hud.spirit":
                {
                    // B7-D2（规格 §3.3-2 R7-1）：满值自隐藏是设计行为（与原版体力条同惯例），与
                    // RefreshSpirit 同源谓词；不读私有 s_spiritShowUntil —— 宽限期内条必显示
                    // （act=1），!act 门已覆盖。阈值只引用 Core 常量，禁魔法数（规格 §6.1 分层）。
                    var soul = SoulState.Local;
                    bool alwaysShow = DouluoPlugin.CfgSpiritBarAlwaysShow != null && DouluoPlugin.CfgSpiritBarAlwaysShow.Value;
                    bool awakened = soul != null && soul.IsAwakened;
                    float max = soul != null ? Mathf.Max(1f, soul.SpiritMax) : 1f;
                    bool full = soul != null && soul.Spirit >= max - HudViewModel.SpiritBarRefillThreshold;
                    conditionalHidden = !act && awakened && !alwaysShow && full;
                    cond = conditionalHidden ? "spirit_full" : null;
                    break;
                }
                default:
                    break;
            }
        }

        // 非 hud 面板的条件隐藏证据支（波 2 W2-E，规格 §3.2② / §6.2 / §6.3）：逐面板 + 逐键，未覆盖的键保持「无证据」。
        // 证据一律读宿主现有真源（禁第二份状态、禁派生自 act 的循环判据）；cond 值域波 2 +3 +清理批 3A 再 +3 +停手③再 +1 =
        // overlay_closed / trial_hidden / feature_off ／ tab_hidden / mode_craft（charsheet 隐含页，P-01a）／
        // no_rejections（forge.library.reject 空库，P-05）；P-06 选项族复用 overlay_closed（与 backdrop 同谓词，零新 token）／
        // card_remove_hidden（forge.card.remove 禁删规则 SetActive(false)，探针停手③：节点真的被条件隐藏，非业务置灰）／
        // preset_clear_hidden（growth.presetpick.clear{i} 空位/只读 SetActive(false)，B7 · T4/N11，真源 ProbePresetPickClearHidden）。
        // 分寸：只对目录登记的遮罩/浮层/隐藏槽/视图门控键给证据。
        // **边界已闭合（W2-F 微补丁）**：forge.trial（trial_hidden）与
        // forge.clearconfirm.yes/no + forge.share.{backdrop,close,write,copy,paste,importcode}（overlay_closed）
        // 转调 SkillForgePanel.ProbeTrialEntryVisible / ProbeClearConfirmOverlayActive / ProbeShareOverlayActive
        // （规格 §3.1b E1/E2/E3；宿主三个一行只读访问器均已落盘于类尾证据块）。
        // W2-E 时三访问器集成树零命中（C1a 报告 :31 自述「归 C1 余下批次」）⇒ 当时暂缺；W2-F 按派单授权补齐。
        private static void ComputeConditionalHiddenPanel(UiProbeElementSpec element, string familyKey, int index,
                                                          out bool conditionalHidden, out string cond)
        {
            conditionalHidden = false;
            cond = null;
            switch (element.Panel)
            {
                case "skillforge":
                    if (string.Equals(familyKey, "forge.dropdown.backdrop", StringComparison.Ordinal))
                    {
                        // 下拉浮层懒建、收起不清引用 ⇒ 只按 activeSelf 判（ProbeDropdownShown 单源 :686）。
                        conditionalHidden = !SkillForgePanel.ProbeDropdownShown;
                        cond = conditionalHidden ? "overlay_closed" : null;
                    }
                    if (string.Equals(familyKey, "forge.trial", StringComparison.Ordinal))
                    {
                        // F 补齐 E1（规格 §3.1b）：试播入口不可见时元素只 SetActive(false)（仍存在）⇒ act=0 是预期。
                        conditionalHidden = !SkillForgePanel.ProbeTrialEntryVisible;
                        cond = conditionalHidden ? "trial_hidden" : null;
                    }
                    if (string.Equals(familyKey, "forge.clearconfirm.yes", StringComparison.Ordinal)
                        || string.Equals(familyKey, "forge.clearconfirm.no", StringComparison.Ordinal))
                    {
                        // F 补齐 E2：清空确认遮罩平时关闭 ⇒ act=0 是预期（真源 s_confirmOverlay）。
                        conditionalHidden = !SkillForgePanel.ProbeClearConfirmOverlayActive;
                        cond = conditionalHidden ? "overlay_closed" : null;
                    }
                    if (string.Equals(familyKey, "forge.share.backdrop", StringComparison.Ordinal)
                        || string.Equals(familyKey, "forge.share.close", StringComparison.Ordinal)
                        || string.Equals(familyKey, "forge.share.write", StringComparison.Ordinal)
                        || string.Equals(familyKey, "forge.share.copy", StringComparison.Ordinal)
                        || string.Equals(familyKey, "forge.share.paste", StringComparison.Ordinal)
                        || string.Equals(familyKey, "forge.share.importcode", StringComparison.Ordinal))
                    {
                        // F 补齐 E3：分享码弹窗平时关闭 ⇒ act=0 是预期（真源 s_shareOverlay）。
                        conditionalHidden = !SkillForgePanel.ProbeShareOverlayActive;
                        cond = conditionalHidden ? "overlay_closed" : null;
                    }
                    if (string.Equals(familyKey, "forge.library.reject", StringComparison.Ordinal))
                    {
                        // 清理批 3A P-05：拒收门红字行无拒收时 SetActive(false)（节点仍在册）⇒ 空库 act=0 是预期。
                        // 真源 = ProbeFeatureOff("libraryreject")（与 FeatureGated 缺失分支同一谓词，禁第二份判定）。
                        conditionalHidden = SkillForgePanel.ProbeFeatureOff("libraryreject");
                        cond = conditionalHidden ? "no_rejections" : null;
                    }
                    if (string.Equals(familyKey, "forge.dropdown.option", StringComparison.Ordinal))
                    {
                        // 清理批 3A P-06：选项族收起后仍驻留但 inactive（OpenEnumDropdown 才复位容器、CloseDropdown 不清）
                        // ⇒ 与 backdrop 同谓词 ProbeDropdownShown 同 token overlay_closed（零新 token）。
                        conditionalHidden = !SkillForgePanel.ProbeDropdownShown;
                        cond = conditionalHidden ? "overlay_closed" : null;
                    }
                    if (string.Equals(familyKey, "forge.card.remove", StringComparison.Ordinal))
                    {
                        // 探针停手③：Trigger/Passive 固有层卡 + 只读特殊机制块（IsLockedPayloadBlock）的 × 按禁删规则
                        // SetActive(false)（SkillForgePanel.BuildFlowCard）⇒ 节点确实「被条件隐藏」，语义与 conditionalHidden 相符。
                        // 真源 = SkillForgePanel.ProbeCardRemoveHiddenByRule(index)（规则命中 + 节点确实未激活）；
                        // 禁只凭 activeSelf==false 无条件豁免（接线断了导致的消失仍须判 bad）。
                        // 与清理批 3A 停手①② 的区别：那 4 条目是「可见（act=1）但业务置灰」，走 enabled_conditional 白名单，
                        // 不借用本证据位（借用会短路吞掉 act 判据、污染语义）；本条是节点真被 SetActive(false) 隐藏，可用本证据位。
                        conditionalHidden = SkillForgePanel.ProbeCardRemoveHiddenByRule(index);
                        cond = conditionalHidden ? "card_remove_hidden" : null;
                    }
                    return;
                case "charsheet":
                {
                    // 清理批 3A P-01a：charsheet 三个子页签视图互斥显隐（CraftingTabHost.ShowCharViewFor 只激活当前页视图），
                    // 面板 shown 是面板级而元素 act 是节点级 ⇒ 隐含页键会被误判 bad。只对三视图子树里的隐含页键给证据。
                    // 真源一律读宿主现有状态：IsCharacterModeActive（模式门）+ ProbeActiveCharTab（0 外观 / 1 技能 / 2 属性）。
                    if (string.Equals(familyKey, "charsheet.entry", StringComparison.Ordinal))
                    {
                        // 附带闭合（监工裁决·证据 gated）：角色的入口钮挂在原版页签行（_tabParent = m_tabUpgrade 的父），
                        // 角色模式下 EnterCharacterMode/EnsureCraftingHidden 把原版 m_crafting 整块 SetActive(false)
                        // ⇒ 入口钮随之 activeInHierarchy=false（dump：act=0 interactable=1 btn=present）。
                        // 宿主自身在角色模式从未对入口钮 SetActive(false)（只在 DisableModTabs/OnInventoryReopened 动），
                        // 故隐藏系父容器 SetActive 链；仿 prespicker MAJ-3 隐藏槽范式用证据豁免（RealTab 已消费 cond）。
                        if (CraftingTabHost.Instance != null && CraftingTabHost.Instance.IsCharacterModeActive)
                        {
                            conditionalHidden = true;
                            cond = "mode_craft";
                        }
                        return;
                    }
                    int page = CharSheetPageOfKey(familyKey);
                    if (page < 0) return;
                    if (CraftingTabHost.Instance == null || !CraftingTabHost.Instance.IsCharacterModeActive)
                    {
                        conditionalHidden = true;   // 工艺合成模式：整块角色面板隐藏（三页键一并隐藏）
                        cond = "mode_craft";
                        return;
                    }
                    if (CraftingTabHost.ProbeActiveCharTab != page)
                    {
                        conditionalHidden = true;   // 角色模式：非当前子页的视图被 SetActive(false)
                        cond = "tab_hidden";
                    }
                    return;
                }
                case "admin":
                    if (string.Equals(familyKey, "admin.confirm.yes", StringComparison.Ordinal)
                        || string.Equals(familyKey, "admin.confirm.no", StringComparison.Ordinal))
                    {
                        // E4（AdminPanel.ProbeConfirmOverlayActive，:1348）：遮罩未开 ⇒ act=0 是预期。
                        conditionalHidden = !AdminPanel.ProbeConfirmOverlayActive;
                        cond = conditionalHidden ? "overlay_closed" : null;
                    }
                    return;
                case "awaken":
                {
                    if (string.Equals(familyKey, "awaken.confirm.yes", StringComparison.Ordinal)
                        || string.Equals(familyKey, "awaken.confirm.no", StringComparison.Ordinal))
                    {
                        var host = AwakenPanel.Instance;
                        conditionalHidden = !(host != null && host.ProbeConfirmOverlayActive);
                        cond = conditionalHidden ? "overlay_closed" : null;
                        return;
                    }
                    // 三视图门控（reroll=awakened / result=result / card{i}=not_awakened）：真源 = ProbeViewName :722。
                    conditionalHidden = ComputeFeatureOff(element);
                    cond = conditionalHidden ? "feature_off" : null;
                    return;
                }
                case "prespicker":
                    // 隐藏槽（MAJ-3）：槽数常量 16，超出当前类别数的槽 SetActive(false) 且 interactable 停旧值。
                    if (element.IsFamily && string.Equals(familyKey, "prespicker.cat", StringComparison.Ordinal)
                        && index >= PresentationResourcePicker.ProbeActiveCategoryCount)
                    {
                        conditionalHidden = true;
                        cond = "feature_off";
                    }
                    return;
                case "growth.picker":
                    // 成长路线 B4：选技层是层内浮层（未开 ⇒ 整画布失活，act=0 是预期）。
                    conditionalHidden = !GrowthRoutePanel.ProbePickerShown;
                    cond = conditionalHidden ? "overlay_closed" : null;
                    return;
                case "growth.warn":
                    // 成长路线 B4：年份不匹配弹窗（未开 ⇒ 整画布失活）。
                    conditionalHidden = !GrowthRoutePanel.ProbeWarnShown;
                    cond = conditionalHidden ? "overlay_closed" : null;
                    return;
                case "growth":
                {
                    // B7 · T4/N11（2026-12-23）：保存到预设浮层 growth.presetpick.* 13 件（挂 growth 面板的层内浮层）。
                    // ① 浮层未开（ProbePresetPickShown 与 presetPickOpen 同源）⇒ 整层失活 cond=overlay_closed；
                    // ② 浮层已开时「清除」钮只在「占用格 && 非只读」才 SetActive(true)（RefreshPresetPicker 的 show 谓词）
                    //    ⇒ 空位/只读被隐藏走宿主证据 ProbePresetPickClearHidden(i)（同谓词，禁只凭 activeSelf）cond=preset_clear_hidden。
                    if (familyKey == null || !familyKey.StartsWith("growth.presetpick.", StringComparison.Ordinal)) return;
                    if (!GrowthRoutePanel.ProbePresetPickShown)
                    {
                        conditionalHidden = true;
                        cond = "overlay_closed";
                        return;
                    }
                    const string clearPrefix = "growth.presetpick.clear";
                    if (familyKey.StartsWith(clearPrefix, StringComparison.Ordinal))
                    {
                        int clearIndex;
                        if (int.TryParse(familyKey.Substring(clearPrefix.Length), System.Globalization.NumberStyles.Integer,
                                System.Globalization.CultureInfo.InvariantCulture, out clearIndex)
                            && GrowthRoutePanel.ProbePresetPickClearHidden(clearIndex))
                        {
                            conditionalHidden = true;
                            cond = "preset_clear_hidden";
                        }
                    }
                    return;
                }
                default:
                    return;
            }
        }

        // P-01a 隐含页键 → 所属子页（与 CraftingTabHost CharTab 枚举一致：0 外观 / 1 技能 / 2 属性；非隐含页键 ⇒ -1）。
        // 归属按面板实际挂载容器（只列三视图子树的键；左区常驻键 appearance.summary / appearance.ringslot / equip.slot /
        // food.slot / arrow.slot / charsheet.gear（T2′ 齿轮改挂左区武魂行后常驻全页可见）、顶栏 mode/tab 键、香草页签行入口 charsheet.entry 均恒在，不在隐含页集合内）。
        // familyKey 对族取 element.Family（AddFamily 已去 {i}，如 appearance.bonecard.badge），对固定键取 key。
        private static int CharSheetPageOfKey(string familyKey)
        {
            switch (familyKey)
            {
                case "charsheet.view.appearance":
                case "appearance.fuseall":
                case "appearance.bonecard.badge":
                case "appearance.bonecard.strip":
                case "appearance.bonecard.fuse":
                    return 0;
                case "charsheet.view.skills":
                case "charsheet.entry.forge":
                case "charsheet.entry.tuning":
                case "charsheet.entry.admin":
                case "skills.slot":
                    return 1;
                case "charsheet.view.attributes":
                case "stats.detailtab":
                    return 2;
                default:
                    return -1;
            }
        }

        // 区段「确实未启用」判定（§6.3 feature_off 单源）：按面板分派到宿主 ProbeFeatureOff(section) 或公开视图真源；
        // 禁在本文件重算任何区段谓词（那会成为产品内第二份判定式）。FeatureSection=null（多数 Always 条目）⇒ false。
        // **边界已闭合（W2-F 微补丁）**：skillforge 支直接委托 SkillForgePanel.ProbeFeatureOff（规格 §6.3
        // 的 26 区段；宿主内逐区段一行谓词，真源全取现有状态）。Unregistered 区段宿主返 false
        // ⇒ 缺失仍落 absent_not_built「真异常」口径（不给 G 开「一切缺失都合法」黑洞）。
        private static bool ComputeFeatureOff(UiProbeElementSpec element)
        {
            if (element == null || string.IsNullOrEmpty(element.FeatureSection)) return false;
            string section = element.FeatureSection;
            switch (element.Panel)
            {
                case "skillforge":
                    // 26 区段真源全在宿主（SkillForgePanel.ProbeFeatureOff，规格 §6.3）；禁在本文件重算区段谓词。
                    return SkillForgePanel.ProbeFeatureOff(section);
                case "skilllibadmin":
                    // 唯一区段 entry（真源 = AdminPanel.ProbeBuilt，宿主内单源）。
                    return SkillLibraryAdminPanel.ProbeFeatureOff(section);
                case "growth.picker":
                    // 成长路线 B4：选技层（浮层未开 = 区段未启用）
                    return !GrowthRoutePanel.ProbePickerShown;
                case "growth.warn":
                    // 成长路线 B4：年份不匹配弹窗
                    return !GrowthRoutePanel.ProbeWarnShown;
                case "growth":
                    // 成长路线 B7 · T4/N11：保存到预设浮层区段（浮层未开 = 区段未启用；其余区段无）
                    if (string.Equals(section, "presetpick", StringComparison.Ordinal)) return !GrowthRoutePanel.ProbePresetPickShown;
                    return false;
                case "awaken":
                {
                    // 三区段不新增宿主方法（规格 §6.3 末条）：直接用公开 ProbeViewName 比对视图名。
                    var host = AwakenPanel.Instance;
                    if (host == null) return false;
                    string view = host.ProbeViewName;
                    if (string.Equals(section, "not_awakened", StringComparison.Ordinal))
                        return !string.Equals(view, "NotAwakened", StringComparison.Ordinal);
                    if (string.Equals(section, "awakened", StringComparison.Ordinal))
                        return !string.Equals(view, "Awakened", StringComparison.Ordinal);
                    if (string.Equals(section, "result", StringComparison.Ordinal))
                        return !string.Equals(view, "Result", StringComparison.Ordinal);
                    return false;
                }
                default:
                    return false;
            }
        }

        // real_tab 逐键选中态（§3.3-1；波 2 B1-B8 真源）：
        //   always_enabled → 忽略；mode.craft/char 不论 token → IsCharacterModeActive（公开真源，独立；先于 token 判定）；
        //   tab_selected（tab.appearance/skills/attributes + stats.detailtab + forge.cat/tier + prespicker.cat
        //   + phantomchoice.snd/pose）→ 宿主真源桥（B1/B2/B4-B8），选中/非选中双向都可检。
        // 未知键/族回落 false：目录锁保证 tab_selected 字面量集合 ⊆ 已登记 9 类选中态源。
        private static bool ResolveSelectedTab(UiProbeElementSpec element, int index)
        {
            string key = element.Key;
            string family = element.IsFamily ? element.Family : null;
            string expect = element.Expect;
            if (expect == UiProbeCatalog.ExpectAlwaysEnabled) return false;
            // 模式行两键与判据 token 无关：无论目录写 tab_selected 还是 legacy 的 tab_selected_inverse，
            // 选中态真源都只有 IsCharacterModeActive 一处（旧实现把它藏在 inverse 分支里，目录改成正常口径后
            // 这两键就再也解析不到 ⇒ 探针误报 bad）。
            bool craftModeKey = string.Equals(key, "charsheet.mode.craft", StringComparison.Ordinal);
            if (craftModeKey || string.Equals(key, "charsheet.mode.char", StringComparison.Ordinal))
            {
                bool charMode = CraftingTabHost.Instance != null && CraftingTabHost.Instance.IsCharacterModeActive;
                return craftModeKey ? !charMode : charMode;
            }
            if (expect == UiProbeCatalog.ExpectTabSelectedInverse) return false;
            if (key == "charsheet.tab.appearance") return CraftingTabHost.ProbeActiveCharTab == 0;
            if (key == "charsheet.tab.skills") return CraftingTabHost.ProbeActiveCharTab == 1;
            if (key == "charsheet.tab.attributes") return CraftingTabHost.ProbeActiveCharTab == 2;
            if (family == "stats.detailtab")
            {
                var v = CraftingTabHost.ProbeStatsView;
                return v != null && v.ProbeActiveDetailTab == index;
            }
            if (family == "forge.cat") return SkillForgePanel.ProbeCategorySelected(index);
            if (family == "prespicker.cat") return PresentationResourcePicker.ProbeActiveCategory == index;
            if (family == "phantomchoice.snd") return PhantomChoicePanel.ProbeActiveSound == index;
            if (family == "phantomchoice.pose") return PhantomChoicePanel.ProbeActivePose == index;
            return false;
        }

        // cats 分组计数：单元素探测后按 verdict 归入类别桶（Absent 不计；Stale 计 na）。
        private static void CountCatsElement(UiProbePanelSpec spec, UiProbeElementSpec element, string key, int index,
                                             int[] nCount, int[] okCount, int[] badCount, int[] naCount)
        {
            UiProbeRules.UiProbeElementFields fields;
            UiProbeElementState state = ProbeElement(spec, element, key, index, out fields, out _);
            if (state == UiProbeElementState.Absent) return;
            int c = (int)fields.Category;
            if (c < 0 || c >= 8) return;
            nCount[c]++;
            if (string.Equals(fields.Verdict, UiProbeRules.VerdictOk, StringComparison.Ordinal)) okCount[c]++;
            else if (string.Equals(fields.Verdict, UiProbeRules.VerdictBad, StringComparison.Ordinal)) badCount[c]++;
            else naCount[c]++;
        }

        // 面板行 elsFound/elsBad：由元素探测结果驱动（elsFound 与 census 的 found 同口径；elsBad = 判据不过数）。
        private static void ProbePanelElementCounts(UiProbePanelSpec spec, out int found, out int bad)
        {
            found = 0;
            bad = 0;
            string panelKey = spec.AliasKey ?? spec.Key;
            int maxSlots = SkillSlotRules.MaxSlots;
            var expected = UiProbeCatalog.ElementsOf(panelKey);
            for (int i = 0; i < expected.Count; i++)
            {
                var element = expected[i];
                // 波 2（§2.3 MAJ-6）：面板行 elsFound/elsBad 与 census found 同口径，只统计 Presence=Always 子集。
                if (element.Presence != UiProbePresence.Always) continue;
                if (element.IsFamily)
                {
                    int baseIndex = element.IndexBase;
                    int familyCount = ResolveFamilyCount(element, maxSlots, true);
                    for (int k = 0; k < familyCount; k++)
                    {
                        UiProbeRules.UiProbeElementFields fields;
                        UiProbeElementState state = ProbeElement(spec, element, UiProbeElementKey(element, baseIndex + k), baseIndex + k, out fields, out _);
                        if (state == UiProbeElementState.Present)
                        {
                            found++;
                            if (string.Equals(fields.Verdict, UiProbeRules.VerdictBad, StringComparison.Ordinal)) bad++;
                        }
                    }
                }
                else
                {
                    UiProbeRules.UiProbeElementFields fields;
                    UiProbeElementState state = ProbeElement(spec, element, element.Key, -1, out fields, out _);
                    if (state == UiProbeElementState.Present)
                    {
                        found++;
                        if (string.Equals(fields.Verdict, UiProbeRules.VerdictBad, StringComparison.Ordinal)) bad++;
                    }
                }
            }
        }

        // path 命中计数（全路径精确比较；同名同路径理论上不存在，大小写/重复父可能造成 ≥2，§1.2）。
        private static int CountPathHits(string fullPath, out Transform firstHit)
        {
            firstHit = null;
            var all = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsSortMode.None);
            int hits = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                if (string.Equals(GameObjectPath(all[i].gameObject), fullPath, StringComparison.Ordinal))
                {
                    hits++;
                    if (firstHit == null) firstHit = all[i];
                }
            }
            return hits;
        }
        // dd_panelclick <target>：开发命令（非只读，故走 RegisterAdminCheat 并在此明标“测试用”）。
        // 用 ExecuteEvents.Execute 向指定按钮合成一次 pointerClick，区分「输入链路断（鼠标点不到）」
        // 与「回调断（点到了但 onClick 没生效）」两种故障。输出：命中报告 + 执行前后面板状态快照。
        // [r38 临时调试钩子 — 验证后必删] 反射调用各独立面板的私有 Open()，仅为端内截图取证；不改任何 UI 代码。

        private static void DdPanelClick(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            try
            {
                var panel = AwakenPanel.Instance;
                if (panel == null) { t.AddString("dd: panelclick 面板未创建"); return; }
                string target = args.Length > 1 ? args.Args[1] : "";
                if (string.IsNullOrEmpty(target))
                {
                    t.AddString("dd: 用法 dd_panelclick <card0|card1|card2|reroll|confirm|cancel|result|close>");
                    return;
                }

                var btn = panel.ProbeButton(target);
                if (btn == null) { t.AddString("dd: panelclick 未知目标或按钮未创建：" + target); return; }

                string before = "shown=" + panel.ProbeShown + " view=" + panel.ProbeViewName
                    + " confirmPending=" + panel.ProbeConfirmPending + " confirmOverlay=" + panel.ProbeConfirmOverlayActive;
                t.AddString("dd: panelclick target=" + target + " before " + before
                    + " " + ProbeButtonReport(panel, panel.ProbeRaycaster, target));

                var ped = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current);
                ped.button = UnityEngine.EventSystems.PointerEventData.InputButton.Left;
                var rt = btn.transform as RectTransform;
                if (rt != null) ped.position = RectTransformUtility.WorldToScreenPoint(null, rt.position);
                UnityEngine.EventSystems.ExecuteEvents.Execute(btn.gameObject, ped,
                    UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);

                string after = "shown=" + panel.ProbeShown + " view=" + panel.ProbeViewName
                    + " confirmPending=" + panel.ProbeConfirmPending + " confirmOverlay=" + panel.ProbeConfirmOverlayActive;
                t.AddString("dd: panelclick target=" + target + " executed=1 after " + after);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_panelclick failed: " + e.Message);
                t.AddString("dd: panelclick 失败 " + e.Message);
            }
        }

        // dd_awakenpanel：开发命令（会改面板状态，故走 RegisterAdminCheat 并明标“测试用”）。
        // 不需要祭坛：以玩家当前位置为锚点并禁用离坛自动关闭，供尘在任意地点测面板（阵亡/Esc/【关闭】仍生效）。
        // 输出：打开前的面板快照 + 打开后的 view/选中卡/确认用途/自动关闭豁免，便于端内回归断言。
        private static void DdAwakenPanel(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            try
            {
                var p = Player.m_localPlayer;
                if (p == null) { t.AddString("dd: 不在世界中"); return; }
                var panel = AwakenPanel.Instance;
                if (panel == null) { t.AddString("dd: awakenpanel 面板未创建"); return; }

                panel.ShowForDebug(p.transform.position);
                t.AddString("dd: awakenpanel opened view=" + panel.ProbeViewName
                    + " shown=" + panel.ProbeShown
                    + " selectedCard=" + panel.ProbeSelectedCardIndex
                    + " confirmPending=" + panel.ProbeConfirmPending
                    + " confirmPurpose=" + panel.ProbeConfirmPurposeName
                    + " autoCloseDisabled=" + panel.ProbeAutoCloseDisabled);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_awakenpanel failed: " + e.Message);
                t.AddString("dd: awakenpanel 失败 " + e.Message);
            }
        }

        private static void DdSkillCalc(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            if (args.Length < 2)
            {
                t.AddString("dd: 用法 dd_skillcalc <dmg_scale> [year=1000] [coeff=1]");
                return;
            }
            var soul = SoulState.Ensure(p);
            float dmgScale = args.TryParameterFloat(1, 1f);
            int year = args.Length >= 3 ? args.TryParameterInt(2, 1000) : 1000;
            float coeff = args.Length >= 4 ? args.TryParameterFloat(3, 1f) : 1f;

            float skillPower = SkillDamageCalculator.SkillPower(soul.Level, soul.RingsAbsorbed);
            float step = DouluoPlugin.CfgSkillYearStepPct != null ? DouluoPlugin.CfgSkillYearStepPct.Value : ArchetypeRules.DefaultYearStepPct;
            float cap = DouluoPlugin.CfgSkillYearMaxPct != null ? DouluoPlugin.CfgSkillYearMaxPct.Value : ArchetypeRules.DefaultYearMaxPct;
            float yearMul = year > 0
                ? SkillSystem.SkillYearMultiplier(soul, new LearnedSkill { RingYear = year })
                : ArchetypeRules.RingYearMultiplier(year, step, cap);
            float archMul = ArchetypeRules.SkillDamageMultiplier(soul.SoulId, soul.SoulCategory);
            float elemBonusPct = DouluoPlugin.CfgElementBonusPct != null ? Mathf.Max(0f, DouluoPlugin.CfgElementBonusPct.Value) : 20f;

            var input = new SkillDamageInput
            {
                PlayerLevel = soul.Level,
                RingsAbsorbed = soul.RingsAbsorbed,
                DmgScale = dmgScale,
                YearMultiplier = yearMul,
                MasteryPct = soul.MasteryPct,
                ArchetypeMultiplier = archMul,
                WuhunDmgMultiplier = 1f,
                SkillCoeff = coeff,
                PrimaryDamageType = "damage",
                Element = "",
                ElementBonusPct = elemBonusPct
            };
            var res = SkillDamageCalculator.Calculate(input);
            // 数值配置批 a2（spec §20 E4/E13）：诊断与实机同源——算伤器吃全局主倍率，本诊断必须同喂，
            // 否则服主按 dd_skillcalc 调平衡会得到「算出来比打出来低/高」的假数字（漏口登记里诊断也算一处）。
            float globalSkillMul = SkillGovernanceRuntimeClamp.MainSkillDamageMultiplier(SkillGovernanceRules.RuntimeLimits);
            float totalDamage = res.TotalDamage * globalSkillMul;
            t.AddString(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "dd: skillcalc soul={0}({1}) lv={2} rings={3} mastery={4:0.##}% dmgScale={5:0.###} year={6} coeff={7:0.###} SkillPower={8:0.###} yearMul={9:0.####} archMul={10:0.###} globalSkillMul={12:0.###} totalDamage={11:0.###}",
                string.IsNullOrEmpty(soul.SoulId) ? "none" : soul.SoulId,
                string.IsNullOrEmpty(soul.SoulCategory) ? "none" : soul.SoulCategory,
                soul.Level,
                soul.RingsAbsorbed,
                soul.Mastery,
                dmgScale,
                year,
                coeff,
                skillPower,
                yearMul,
                archMul,
                totalDamage,
                globalSkillMul));
        }

        private static void DdEquip(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            if (args.Length < 2) { t.AddString("dd: 用法 dd_equip <prefab|soulbound>"); return; }
            string target = (args.Args[1] ?? "").Trim();
            var inv = p.GetInventory();
            if (inv == null) { t.AddString("dd: 背包不可用"); return; }
            var items = inv.GetAllItems();
            ItemDrop.ItemData found = null;
            bool wantSoulbound = string.Equals(target, "soulbound", StringComparison.OrdinalIgnoreCase)
                || string.Equals(target, "dd_soulbound", StringComparison.OrdinalIgnoreCase);
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (it == null || it.m_shared == null) continue;
                if (wantSoulbound)
                {
                    if (it.m_customData != null && it.m_customData.ContainsKey("dd_soulbound"))
                    {
                        found = it;
                        break;
                    }
                    continue;
                }
                string prefab = it.m_dropPrefab != null ? it.m_dropPrefab.name : "";
                string shared = it.m_shared.m_name ?? "";
                if (string.Equals(prefab, target, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(shared, target, StringComparison.OrdinalIgnoreCase))
                {
                    found = it;
                    break;
                }
            }
            if (found == null)
            {
                t.AddString("dd: equip target=" + target + " not_found");
                return;
            }
            bool ok = p.EquipItem(found, false);
            var s = SoulState.Ensure(p);
            string foundPrefab = found.m_dropPrefab != null ? found.m_dropPrefab.name : "?";
            string foundShared = found.m_shared != null ? (found.m_shared.m_name ?? "?") : "?";
            string gateLine = "";
            if (!ok)
            {
                // N1 修单：失败时逐条打印六门禁状态（含全绿提示），辅助定位真凶（复用 SkillSystem.ReadGates 单一门禁读取）。
                var gates = SkillSystem.ReadGates(p, found);
                gateLine = " gates=[" + SoulWeaponEquipRules.BuildEquipFailureMessage(gates) + "]";
            }
            t.AddString("dd: equip target=" + target + " prefab=" + foundPrefab + " name=" + foundShared
                + " ok=" + ok + " equipped=" + found.m_equipped + " active=" + SkillSystem.IsSoulActive(s, p) + gateLine);
        }

        private static void DdUnequip(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            string target = args.Length > 1 ? (args.Args[1] ?? "all").Trim() : "all";
            var inv = p.GetInventory();
            if (inv == null) { t.AddString("dd: 背包不可用"); return; }
            var items = new List<ItemDrop.ItemData>(inv.GetAllItems());
            bool all = string.Equals(target, "all", StringComparison.OrdinalIgnoreCase);
            bool wantSoulbound = string.Equals(target, "soulbound", StringComparison.OrdinalIgnoreCase)
                || string.Equals(target, "dd_soulbound", StringComparison.OrdinalIgnoreCase);
            int count = 0;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (it == null || !it.m_equipped) continue;
                bool match = all;
                if (!match && wantSoulbound)
                {
                    match = it.m_customData != null && it.m_customData.ContainsKey("dd_soulbound");
                }
                else if (!match)
                {
                    string prefab = it.m_dropPrefab != null ? it.m_dropPrefab.name : "";
                    string shared = it.m_shared != null ? (it.m_shared.m_name ?? "") : "";
                    match = string.Equals(prefab, target, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(shared, target, StringComparison.OrdinalIgnoreCase);
                }
                if (!match) continue;
                p.UnequipItem(it, true);
                count++;
            }
            var s = SoulState.Ensure(p);
            t.AddString("dd: unequip target=" + target + " count=" + count + " active=" + SkillSystem.IsSoulActive(s, p));
        }

        // 端内验证「省材扣除 == ZDO 记账 == 拆毁掉落返还」，结束后清理测试物与临时建筑（不留垃圾）
        private static void DdW16Test(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }

            int woodReq = args.Length >= 2 ? args.TryParameterInt(1, 10) : 10;
            int stoneReq = args.Length >= 3 ? args.TryParameterInt(2, 4) : 4;
            int ironReq = args.Length >= 4 ? args.TryParameterInt(3, 2) : 2;

            GameObject testPieceGo = null;
            var spawnedDrops = new List<GameObject>();
            // 2026-12-08：测试切走的武魂必须还原（同 dd_w16ally 写法）——原先直改 SoulId+Save 后不还原，
            // 等于“换武魂不清技能”的绕过口：探针跑一次就把角色永久变成 W16（技能/环还是原武魂的）。
            string origSoulId = null;
            string origCategory = null;
            try
            {
                var inv = p.GetInventory();
                if (inv == null) { t.AddString("dd: 背包不可用"); return; }

                // 切到 W16 并开启天工造物省材状态（否则折扣不生效）
                var soul = SoulState.Ensure(p);
                origSoulId = soul.SoulId;
                origCategory = soul.SoulCategory;
                if (soul.SoulId != "W16")
                {
                    soul.SoulId = "W16";
                    soul.SoulCategory = "weapon";
                    soul.Save();
                }
                soul.Ledger.RemoveBySource(W16BuildRuntime.BuildBuffSourceKey);
                soul.Ledger.Apply(new StatusRequest
                {
                    SourceKey = W16BuildRuntime.BuildBuffSourceKey,
                    DisplayName = L.T("w16_build_buff"),
                    Stat = StatusStat.BuildCostScalePct,
                    Value = W16BuildRuntime.WoodStoneScale * 100f,
                    Duration = W16BuildRuntime.BuffSeconds
                }, Time.time);

                var reqs = BuildTestRequirements(woodReq, stoneReq, ironReq);
                if (reqs == null) { t.AddString("dd: 无法获取 Wood/Stone/Iron prefab"); return; }

                EnsureMaterials(inv, "Wood", woodReq + 20);
                EnsureMaterials(inv, "Stone", stoneReq + 20);
                EnsureMaterials(inv, "Iron", ironReq + 20);
                int woodBefore = SoulState.CountPrefab(inv, "Wood");
                int stoneBefore = SoulState.CountPrefab(inv, "Stone");
                int ironBefore = SoulState.CountPrefab(inv, "Iron");

                var prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab("wood_wall") : null;
                if (prefab == null && ZNetScene.instance != null) prefab = ZNetScene.instance.GetPrefab("wood_floor");
                if (prefab == null) { t.AddString("dd: 找不到 wood_wall/wood_floor prefab"); return; }
                Vector3 pos = p.transform.position + p.transform.forward * 2f;
                if (ZoneSystem.instance != null) pos.y = ZoneSystem.instance.GetGroundHeight(pos) + 0.2f;
                testPieceGo = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity);
                testPieceGo.name = "dd_w16_test_piece";
                var testPiece = testPieceGo.GetComponent<Piece>();
                if (testPiece == null) { t.AddString("dd: prefab 缺少 Piece 组件"); return; }

                // ---- 工作台门槛双检（片 2：W16 省材折扣绝不绕过原版工作台门槛）----
                // wood_wall 依赖 piece_workbench：
                //  阶段 A：确保 NoWorkbench 全局钥匙未开启、且玩家范围内无对应工作台 →
                //          HaveRequirements 必须被真实拦截（证明折扣没有绕台）；
                //  阶段 B：提供工作台条件（NoWorkbench 全局钥匙 = 原版「无工作台需求」开关）→
                //          同一 Piece 必须放行，随后走真实扣料/拆毁返还流程。
                bool noWorkbenchKeyBefore = ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoWorkbench);
                bool keyTouched = false;
                bool stationNear = testPiece.m_craftingStation != null
                    && CraftingStation.HaveBuildStationInRange(testPiece.m_craftingStation.m_name, p.transform.position) != null;
                bool gateBlocked = false;
                bool hadReq = false;
                try
                {
                    if (ZoneSystem.instance != null && noWorkbenchKeyBefore)
                    {
                        ZoneSystem.instance.RemoveGlobalKey(GlobalKeys.NoWorkbench);
                        keyTouched = true;
                    }
                    W16BuildRuntime.RememberPlacedPiece(testPiece);
                    hadReq = p.HaveRequirements(testPiece, Player.RequirementMode.CanBuild);
                    // 无工作台且钥匙未开时，折扣必须被工作台门槛真实拦截
                    gateBlocked = !stationNear && !hadReq;

                    if (ZoneSystem.instance != null && gateBlocked)
                    {
                        // 提供工作台条件后必须放行（NoWorkbench 钥匙 = 原版工作台门槛开关）
                        ZoneSystem.instance.SetGlobalKey(GlobalKeys.NoWorkbench);
                        keyTouched = true;
                        W16BuildRuntime.RememberPlacedPiece(testPiece);
                        hadReq = p.HaveRequirements(testPiece, Player.RequirementMode.CanBuild);
                    }
                }
                finally
                {
                    // 无论成败立即还原全局钥匙原状，绝不给世界留下测试残留
                    if (ZoneSystem.instance != null && keyTouched)
                    {
                        if (noWorkbenchKeyBefore) ZoneSystem.instance.SetGlobalKey(GlobalKeys.NoWorkbench);
                        else ZoneSystem.instance.RemoveGlobalKey(GlobalKeys.NoWorkbench);
                    }
                }

                // 模拟落地：让 W16 记账钩子拿到「刚建成的实例」，再走真实扣料入口
                W16BuildRuntime.RememberPlacedPiece(testPiece);
                p.ConsumeResources(reqs, 0, -1, 1);

                int woodSpent = woodBefore - SoulState.CountPrefab(inv, "Wood");
                int stoneSpent = stoneBefore - SoulState.CountPrefab(inv, "Stone");
                int ironSpent = ironBefore - SoulState.CountPrefab(inv, "Iron");
                t.AddString("dd: w16test hadReq=" + hadReq + " stationNear=" + stationNear + " gateBlocked=" + gateBlocked
                    + " scale=" + W16BuildRuntime.WoodStoneScale
                    + " printed=" + woodReq + "/" + stoneReq + "/" + ironReq
                    + " spent=" + woodSpent + "/" + stoneSpent + "/" + ironSpent);
                t.AddString("dd: w16test " + W16BuildRuntime.DescribeSpent(testPiece));

                // 记录拆毁前地上已有的掉落物，避免把周边本来就躺着的木石误算作本次返还
                var preExisting = SnapshotDropIds(pos, 6f);

                // 拆毁：走真实 Piece.DropResources → W16 Prefix 严格按 dd_spent_res 返还
                testPiece.DropResources(default(HitData));
                var refunded = CollectNearbyItemStacks(pos, 6f, spawnedDrops, preExisting);
                int woodDrop = RefundOf(refunded, "Wood");
                int stoneDrop = RefundOf(refunded, "Stone");
                int ironDrop = RefundOf(refunded, "Iron");
                t.AddString("dd: w16test refund=" + woodDrop + "/" + stoneDrop + "/" + ironDrop);

                bool exact = woodDrop == woodSpent && stoneDrop == stoneSpent && ironDrop == ironSpent;
                bool noGain = woodDrop <= woodReq && stoneDrop <= stoneReq && ironDrop <= ironReq;
                bool discounted = woodSpent < woodReq && stoneSpent < stoneReq && woodSpent >= 1 && stoneSpent >= 1;
                bool metalKept = ironSpent == ironReq;
                // ok 要求：无工作台时被真实拦截（gateBlocked）且提供工作台条件后放行（hadReq），折扣与拆毁返还全部成立
                bool ok = gateBlocked && hadReq && exact && noGain && discounted && metalKept;
                t.AddString("dd: w16test exact=" + exact + " noGain=" + noGain + " discounted=" + discounted
                    + " metalKept=" + metalKept + " ok=" + ok);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[W16] w16test failed: " + e.Message);
                t.AddString("dd: w16test 失败 " + e.Message);
            }
            finally
            {
                // 不留垃圾：经 ZNetScene.Destroy 同步清 ZDO（避免留下 FindInstance==null 的僵尸 ZDO 卡死 IsAreaReady/复活）
                for (int i = 0; i < spawnedDrops.Count; i++)
                {
                    DestroyZNetObject(spawnedDrops[i]);
                }
                DestroyZNetObject(testPieceGo);
                W16BuildRuntime.ClearPendingPiece();
                if (Player.m_localPlayer != null)
                {
                    var soulNow = SoulState.Ensure(Player.m_localPlayer);
                    if (soulNow != null)
                    {
                        soulNow.Ledger.RemoveBySource(W16BuildRuntime.BuildBuffSourceKey);
                        // 还原被测试切走的武魂（含落盘）——测试不得给角色留下永久副作用
                        if (origSoulId != null && soulNow.SoulId != origSoulId)
                        {
                            soulNow.SoulId = origSoulId;
                            soulNow.SoulCategory = origCategory;
                            soulNow.Save();
                        }
                    }
                }
                t.AddString("dd: w16test cleaned");
            }
        }

        // 离线断链探针：模拟「队友」= 非 W16 玩家拿到光环省材 buff 后建造真实减料。
        // 真双人（两个客户端）交终验批；这里单机唯一客户端注入 buff 断链验证判据已不再硬绑 W16 本人。
        private static void DdW16AllyTest(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }

            int woodReq = args.Length >= 2 ? args.TryParameterInt(1, 10) : 10;
            int stoneReq = args.Length >= 3 ? args.TryParameterInt(2, 4) : 4;
            int ironReq = args.Length >= 4 ? args.TryParameterInt(3, 2) : 2;

            const string allySourceKey = "skill:W16_A09:build_cost_scale_pct";
            GameObject testPieceGo = null;
            string origSoulId = null;
            string origCategory = null;
            try
            {
                var inv = p.GetInventory();
                if (inv == null) { t.AddString("dd: 背包不可用"); return; }

                var soul = SoulState.Ensure(p);
                origSoulId = soul.SoulId;
                origCategory = soul.SoulCategory;
                // 切到非 W16 武魂（模拟队友），再注入光环 buff
                if (soul.SoulId == "W16")
                {
                    soul.SoulId = "W15";
                    soul.SoulCategory = "weapon";
                    soul.Save();
                }

                soul.Ledger.RemoveBySource(allySourceKey);
                soul.Ledger.Apply(new StatusRequest
                {
                    SourceKey = allySourceKey,
                    DisplayName = L.T("w16_build_buff"),
                    SourceLabel = "W16_A09",
                    Stat = StatusStat.BuildCostScalePct,
                    Value = 50f,
                    Duration = 20f
                }, Time.time);

                bool discountActive = W16BuildRuntime.IsDiscountActive(p, soul);
                float scale = W16BuildRuntime.WoodStoneScale;

                var reqs = BuildTestRequirements(woodReq, stoneReq, ironReq);
                if (reqs == null) { t.AddString("dd: 无法获取 Wood/Stone/Iron prefab"); return; }
                EnsureMaterials(inv, "Wood", woodReq + 20);
                EnsureMaterials(inv, "Stone", stoneReq + 20);
                EnsureMaterials(inv, "Iron", ironReq + 20);
                int woodBefore = SoulState.CountPrefab(inv, "Wood");
                int stoneBefore = SoulState.CountPrefab(inv, "Stone");
                int ironBefore = SoulState.CountPrefab(inv, "Iron");

                var prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab("wood_wall") : null;
                if (prefab == null && ZNetScene.instance != null) prefab = ZNetScene.instance.GetPrefab("wood_floor");
                if (prefab == null) { t.AddString("dd: 找不到 wood_wall/wood_floor prefab"); return; }
                Vector3 pos = p.transform.position + p.transform.forward * 2f;
                if (ZoneSystem.instance != null) pos.y = ZoneSystem.instance.GetGroundHeight(pos) + 0.2f;
                testPieceGo = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity);
                testPieceGo.name = "dd_w16_ally_test_piece";
                var testPiece = testPieceGo.GetComponent<Piece>();
                if (testPiece == null) { t.AddString("dd: prefab 缺少 Piece 组件"); return; }

                W16BuildRuntime.RememberPlacedPiece(testPiece);
                p.ConsumeResources(reqs, 0, -1, 1);

                int woodSpent = woodBefore - SoulState.CountPrefab(inv, "Wood");
                int stoneSpent = stoneBefore - SoulState.CountPrefab(inv, "Stone");
                int ironSpent = ironBefore - SoulState.CountPrefab(inv, "Iron");

                bool discounted = woodSpent < woodReq && stoneSpent < stoneReq && woodSpent >= 1 && stoneSpent >= 1;
                bool metalKept = ironSpent == ironReq;
                bool ok = discountActive && discounted && metalKept;
                t.AddString("dd: w16ally soul=" + soul.SoulId + " discountActive=" + discountActive
                    + " scale=" + scale + " printed=" + woodReq + "/" + stoneReq + "/" + ironReq
                    + " spent=" + woodSpent + "/" + stoneSpent + "/" + ironSpent
                    + " discounted=" + discounted + " metalKept=" + metalKept + " ok=" + ok);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[W16] w16ally failed: " + e.Message);
                t.AddString("dd: w16ally 失败 " + e.Message);
            }
            finally
            {
                DestroyZNetObject(testPieceGo);
                W16BuildRuntime.ClearPendingPiece();
                if (Player.m_localPlayer != null)
                {
                    var soulNow = SoulState.Ensure(Player.m_localPlayer);
                    if (soulNow != null)
                    {
                        soulNow.Ledger.RemoveBySource(allySourceKey);
                        // 还原被测试切走的武魂
                        if (origSoulId != null && soulNow.SoulId != origSoulId)
                        {
                            soulNow.SoulId = origSoulId;
                            soulNow.SoulCategory = origCategory;
                            soulNow.Save();
                        }
                    }
                }
                t.AddString("dd: w16ally cleaned");
            }
        }

        private static void DestroyZNetObject(GameObject go)
        {
            if (go == null) return;
            var nv = go.GetComponent<ZNetView>();
            if (nv != null && ZNetScene.instance != null)
            {
                if (nv.IsValid() && !nv.IsOwner()) nv.ClaimOwnership();
                ZNetScene.instance.Destroy(go);
                return;
            }
            UnityEngine.Object.Destroy(go);
        }

        private static Piece.Requirement[] BuildTestRequirements(int wood, int stone, int iron)
        {
            if (ObjectDB.instance == null) return null;
            var woodPrefab = ObjectDB.instance.GetItemPrefab("Wood");
            var stonePrefab = ObjectDB.instance.GetItemPrefab("Stone");
            var ironPrefab = ObjectDB.instance.GetItemPrefab("Iron");
            if (woodPrefab == null || stonePrefab == null || ironPrefab == null)
            {
                DouluoPlugin.Log.LogWarning("[W16] test prefab missing wood=" + (woodPrefab != null) + " stone=" + (stonePrefab != null) + " iron=" + (ironPrefab != null));
                return null;
            }
            var list = new List<Piece.Requirement>();
            list.Add(new Piece.Requirement { m_resItem = woodPrefab.GetComponent<ItemDrop>(), m_amount = wood, m_recover = true });
            list.Add(new Piece.Requirement { m_resItem = stonePrefab.GetComponent<ItemDrop>(), m_amount = stone, m_recover = true });
            list.Add(new Piece.Requirement { m_resItem = ironPrefab.GetComponent<ItemDrop>(), m_amount = iron, m_recover = true });
            return list.ToArray();
        }

        private static void EnsureMaterials(Inventory inv, string prefab, int wanted)
        {
            try
            {
                int have = SoulState.CountPrefab(inv, prefab);
                if (have >= wanted) return;
                inv.AddItem(prefab, wanted - have, 1, 0, 0L, "dd", true, true);
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[W16] ensure materials failed: " + e.Message); }
        }

        private static HashSet<int> SnapshotDropIds(Vector3 pos, float radius)
        {
            var ids = new HashSet<int>();
            try
            {
                var drops = UnityEngine.Object.FindObjectsByType<ItemDrop>(FindObjectsSortMode.None);
                for (int i = 0; i < drops.Length; i++)
                {
                    var d = drops[i];
                    if (d != null && Vector3.Distance(d.transform.position, pos) <= radius)
                        ids.Add(d.gameObject.GetInstanceID());
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[W16] snapshot drops failed: " + e.Message); }
            return ids;
        }

        private static Dictionary<string, int> CollectNearbyItemStacks(Vector3 pos, float radius, List<GameObject> collect, HashSet<int> excludeIds)
        {
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var drops = UnityEngine.Object.FindObjectsByType<ItemDrop>(FindObjectsSortMode.None);
                for (int i = 0; i < drops.Length; i++)
                {
                    var d = drops[i];
                    if (d == null) continue;
                    if (excludeIds != null && excludeIds.Contains(d.gameObject.GetInstanceID())) continue;
                    if (Vector3.Distance(d.transform.position, pos) > radius) continue;
                    string prefabName = d.m_itemData != null && d.m_itemData.m_dropPrefab != null
                        ? d.m_itemData.m_dropPrefab.name
                        : d.gameObject.name.Replace("(Clone)", "");
                    int stack = d.m_itemData != null ? d.m_itemData.m_stack : 1;
                    int existing;
                    if (result.TryGetValue(prefabName, out existing)) result[prefabName] = existing + stack;
                    else result[prefabName] = stack;
                    collect.Add(d.gameObject);
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[W16] collect drops failed: " + e.Message); }
            return result;
        }

        private static int RefundOf(Dictionary<string, int> refunded, string prefab)
        {
            int value;
            return refunded.TryGetValue(prefab, out value) ? value : 0;
        }

        // dd_primitive <targeting> <target_params|-> <delivery> <delivery_params|-> <payloads> [handler]
        private static void DdPrimitive(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            if (args.Length < 6)
            {
                t.AddString("dd: usage dd_primitive <targeting> <target_params|-> <delivery> <delivery_params|-> <payloads> [handler]");
                return;
            }

            string targetingRaw = args.Args[1];
            string targetParamsRaw = args.Args[2] == "-" ? "" : args.Args[2];
            string deliveryRaw = args.Args[3];
            string deliveryParamsRaw = args.Args[4] == "-" ? "" : args.Args[4];
            string payloadsRaw = args.Args[5];
            string handlerRaw = args.Length >= 7 && args.Args[6] != "-" ? args.Args[6] : "";

            string csv = SkillCsvV2Parser.ActiveColumns != null
                ? string.Join("|", SkillCsvV2Parser.ActiveColumns) + "\n"
                  + string.Join("|", new[]
                  {
                      "CMD_TEST", "W01", "1", "强攻", "原语调试技", "控制台试跑", "tpl_cmd",
                      "8", "10", deliveryRaw == "channel_hold" ? "8" : "0", "1.5",
                      targetingRaw, targetParamsRaw, deliveryRaw, deliveryParamsRaw, payloadsRaw, handlerRaw
                  }) + "\n"
                : "";

            var errors = new List<string>();
            var warnings = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(csv, "console_cmd.csv", errors, warnings);
            if (errors.Count > 0 || rows.Count == 0)
            {
                t.AddString("dd: primitive parse fail -> " + (errors.Count > 0 ? errors[0] : "empty"));
                return;
            }
            // 模块组装化批 B5b：墓碑警告（战斗退役 handler 认 none）——回显一句，不阻断试跑。
            if (warnings.Count > 0)
            {
                t.AddString("dd: primitive 提示 -> " + warnings[0]);
            }

            SkillPrimitivePlan plan;
            string compileErr;
            if (!SkillPrimitivePlan.TryCompile(rows[0], out plan, out compileErr))
            {
                t.AddString("dd: primitive compile fail -> " + compileErr);
                return;
            }

            var soul = SoulState.Ensure(p);
            SkillExecutionContext execCtx;
            bool ok = SkillPrimitiveRunner.Execute(p, soul, plan, null, out execCtx);
            int targetCount = execCtx != null && execCtx.Selection != null ? execCtx.Selection.Characters.Count : 0;
            t.AddString("dd: primitive ok=" + ok + " targeting=" + targetingRaw + " delivery=" + deliveryRaw
                + " targets=" + targetCount
                + (execCtx != null ? (" radiusMul=" + execCtx.RadiusMultiplier.ToString("0.00") + " ctrlMul=" + execCtx.ControlDurationMultiplier.ToString("0.00")) : ""));
        }

        // ---------------- 工单 13：M2 端内闭环回归专用探针/命令（零空/静默 catch，全部有日志或回显） ----------------

        // dd_testyear <biome> [count] [prefab]：分离采样普通/精英年份最小最大值（验证极北终局区间）
        // 第三参 prefab（怪种内部名，如 Boar/Eikthyr）：非空时走带锚点的 RollYear 重载采样；缺省仍是生态级（旧语义零变化）
        private static void DdTestYear(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            string name = args.Length > 1 ? args.Args[1] : "DeepNorth";
            int n = args.Length > 2 ? args.TryParameterInt(2, 500) : 500;
            string prefabName = args.Length > 3 ? args.Args[3] : null;
            if (n <= 0) n = 500;
            if (n > 20000) n = 20000;
            Heightmap.Biome biome;
            if (!Enum.TryParse<Heightmap.Biome>(name, true, out biome)) { t.AddString("dd: 未知地区 " + name); return; }
            try
            {
                int emin, emax;
                int[] range = MonsterYear.Range(biome, out emin, out emax);
                int normMin = int.MaxValue, normMax = int.MinValue, eliteMin = int.MaxValue, eliteMax = int.MinValue;
                int normCount = 0, eliteCount = 0;
                for (int i = 0; i < n; i++)
                {
                    bool elite;
                    int y = MonsterYear.RollYear(biome, prefabName, out elite);
                    if (elite)
                    {
                        eliteCount++;
                        if (y < eliteMin) eliteMin = y;
                        if (y > eliteMax) eliteMax = y;
                    }
                    else
                    {
                        normCount++;
                        if (y < normMin) normMin = y;
                        if (y > normMax) normMax = y;
                    }
                }
                t.AddString("dd: testyear " + name + " n=" + n + " range=" + range[0] + "-" + range[1] + " elite=" + emin + "-" + emax);
                t.AddString("dd: testyear normal=" + (normCount > 0 ? normMin + "-" + normMax : "none")
                    + " count=" + normCount
                    + " eliteSample=" + (eliteCount > 0 ? eliteMin + "-" + eliteMax : "none")
                    + " count=" + eliteCount);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Year] dd_testyear failed: " + e.Message);
                t.AddString("dd: testyear failed " + e.Message);
            }
        }

        // dd_bonewallprobe：只读射线探针（真实 Physics.Raycast 验证骨墙碰撞阻挡与 layer）
        private static void DdBoneWallProbe(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            try
            {
                var walls = UnityEngine.Object.FindObjectsByType<DdBoneWallBehaviour>(FindObjectsSortMode.None);
                DdBoneWallBehaviour best = null;
                float bestD = float.MaxValue;
                float bestHp = 0f;
                int gone = 0;
                Vector3 pPos = p.transform.position;
                for (int i = 0; i < walls.Length; i++)
                {
                    var w = walls[i];
                    if (w == null || w.gameObject == null || !w.gameObject.activeInHierarchy) continue;
                    // 候选筛选走 Core 单源判据：ZDO 失效＝墙已销毁/待销毁（ResetZDO），不是存活目标；
                    // hp 真源＝ZDO health（旧代码用 m_health 过滤永不触发、回显也恒为陈旧初始值）。
                    var nvW = w.GetComponent<ZNetView>();
                    var dest = w.GetComponent<Destructible>();
                    bool zdoValid = nvW != null && nvW.IsValid() && nvW.GetZDO() != null;
                    float zdoHp = zdoValid ? nvW.GetZDO().GetFloat("health", dest != null ? dest.m_health : 0f) : 0f;
                    BoneWallPresence presence = BoneWallProbeRules.ResolveWallPresence(zdoValid, zdoHp);
                    if (!presence.Alive) { if (presence.Gone) gone++; continue; }
                    float d = Vector3.Distance(w.transform.position, pPos);
                    if (d < bestD) { bestD = d; best = w; bestHp = presence.Hp; }
                }
                if (best == null) { t.AddString("dd: bonewallprobe count=0 gone=" + gone); return; }
                var box = best.GetComponent<BoxCollider>();
                string layerName = LayerMask.LayerToName(best.gameObject.layer);
                float hp = bestHp;
                float ttlRemain = -1f;
                var nv = best.GetComponent<ZNetView>();
                if (nv != null && nv.IsValid())
                {
                    var zdo = nv.GetZDO();
                    if (zdo != null)
                    {
                        float expire = zdo.GetFloat(BoneWallRuntime.ZdoExpireNetKey, 0f);
                        if (expire > 0f) ttlRemain = expire - SoulRing.NetNow();
                    }
                }
                Vector3 eye = p.transform.position + Vector3.up * 1.5f;
                Vector3 target = best.transform.position + Vector3.up * 1.3f;
                Vector3 dir = target - eye;
                float rayDist = dir.magnitude;
                string rayHit = "none";
                float hitDist = -1f;
                bool rayBlocked = false;
                bool rayHitWall = false;
                if (rayDist > 0.01f)
                {
                    dir /= rayDist;
                    int mask = LayerMask.GetMask("terrain", "static_solid", "piece", "Default");
                    RaycastHit hit;
                    if (Physics.Raycast(eye, dir, out hit, rayDist + 2f, mask, QueryTriggerInteraction.Ignore))
                    {
                        rayBlocked = true;
                        rayHit = hit.collider != null ? hit.collider.name : "?";
                        hitDist = hit.distance;
                        if (hit.collider != null)
                        {
                            rayHitWall = hit.collider.transform == best.transform
                                || hit.collider.transform.IsChildOf(best.transform);
                        }
                    }
                    // 若从玩家眼位到骨墙途中被无关前景石碑/地形拦截，补充贴近骨墙正面 2.0m 处的直射探针，
                    // 直接验证骨墙自身的 BoxCollider 实心射线拦截。
                    if (!rayHitWall && rayDist > 2.5f)
                    {
                        Vector3 nearOrigin = target - dir * 2.0f;
                        RaycastHit nearHit;
                        if (Physics.Raycast(nearOrigin, dir, out nearHit, 3.5f, mask, QueryTriggerInteraction.Ignore))
                        {
                            bool nearIsWall = nearHit.collider != null
                                && (nearHit.collider.transform == best.transform || nearHit.collider.transform.IsChildOf(best.transform));
                            if (nearIsWall)
                            {
                                rayBlocked = true;
                                rayHit = nearHit.collider.name;
                                hitDist = nearHit.distance;
                                rayHitWall = true;
                            }
                        }
                    }
                }
                t.AddString(string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "dd: bonewallprobe count=1 layer={0} collider={1}({2:0.0},{3:0.0},{4:0.0}) trigger={5} hp={6:0} ttlRemain={7:0.0} rayBlocked={8} rayHit={9} rayHitWall={10} hitDist={11:0.0} gone={12}",
                    layerName,
                    box != null ? "Box" : "None",
                    box != null ? box.size.x : 0f, box != null ? box.size.y : 0f, box != null ? box.size.z : 0f,
                    box != null && box.isTrigger,
                    hp, ttlRemain, rayBlocked, rayHit, rayHitWall, hitDist, gone));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[BoneWall] dd_bonewallprobe failed: " + e.Message);
                t.AddString("dd: bonewallprobe failed " + e.Message);
            }
        }

        /// <summary>骨墙血量读数单源：ZDO 的 <c>health</c> 键（伤害结算唯一落点），取不到才用传入兜底。</summary>
        private static float BoneWallZdoHealth(DdBoneWallBehaviour wall, float fallback)
        {
            if (wall == null) return fallback;
            var nv = wall.GetComponent<ZNetView>();
            if (nv == null || !nv.IsValid()) return fallback;
            var zdo = nv.GetZDO();
            return zdo != null ? zdo.GetFloat("health", fallback) : fallback;
        }

        // dd_bonewallhit <dmg>：构造真实 HitData 走 Destructible.Damage（与玩家平砍/飞剑同一条伤害管道）
        // [377] 击破后判定单源在 Core `BoneWallProbeRules.ResolveHitProbe`：致死一击走同步 RPC（单机 owner==本机）
        // ⇒ ZNetScene.Destroy 当场 ResetZDO（ZDO 置空；GameObject 销毁延迟到帧尾）⇒ 击后读 ZDO 会 IsValid()=false
        // 而回退到陈旧初始 m_health，误报 destroyed=False。探针必须区分「击前有目标+击后消失/失效」与「击前就没找到」
        // 两种情形（后者不得报 destroyed=True），详见 src/Core/BoneWallProbeRules.cs 类头。
        private static void DdBoneWallHit(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            float dmg = args.Length > 1 ? args.TryParameterFloat(1, 200f) : 200f;
            try
            {
                var walls = UnityEngine.Object.FindObjectsByType<DdBoneWallBehaviour>(FindObjectsSortMode.None);
                DdBoneWallBehaviour best = null;
                float bestD = float.MaxValue;
                Vector3 pPos = p.transform.position;
                for (int i = 0; i < walls.Length; i++)
                {
                    var w = walls[i];
                    if (w == null || w.gameObject == null || !w.gameObject.activeInHierarchy) continue;
                    var dest = w.GetComponent<Destructible>();
                    if (dest != null && dest.m_health <= 0f) continue;
                    float d = Vector3.Distance(w.transform.position, pPos);
                    if (d < bestD) { bestD = d; best = w; }
                }
                if (best == null)
                {
                    // 击前就没找到墙：明确回显 found=False、destroyed=False（绝不把「没生成」报成「击破」）
                    var noneProbe = BoneWallProbeRules.ResolveHitProbe(false, false, false, false, false, 0f);
                    t.AddString(string.Format(
                        System.Globalization.CultureInfo.InvariantCulture,
                        "dd: bonewallhit dmg={0:0} found={1} hpBefore=0 hpAfter={2:0} destroyed={3}",
                        dmg, noneProbe.Found, noneProbe.HpAfter, noneProbe.Destroyed));
                    return;
                }
                var dest2 = best.GetComponent<Destructible>();
                var nv2 = best.GetComponent<ZNetView>();
                bool zdoValidBefore = nv2 != null && nv2.IsValid() && nv2.GetZDO() != null;
                // 读数口径同 dd_bonewalls：ZDO health 才是真源（m_health 不参与伤害结算）
                float hpBefore = BoneWallZdoHealth(best, dest2 != null ? dest2.m_health : 0f);
                if (dest2 != null)
                {
                    var hit = new HitData();
                    hit.m_damage.m_blunt = dmg;
                    hit.m_point = best.transform.position + Vector3.up * 1.3f;
                    hit.m_dir = p.transform.forward;
                    hit.m_hitType = HitData.HitType.PlayerHit;
                    hit.SetAttacker(p);
                    dest2.Damage(hit);
                }
                // 击后事实：GameObject 是否已销毁 / ZDO 是否仍有效 / 现读血量（已销毁则不再触碰对象）
                bool gone = best == null;
                bool zdoValidAfter = nv2 != null && nv2.IsValid() && nv2.GetZDO() != null;
                float liveHpAfter = gone ? 0f : BoneWallZdoHealth(best, dest2 != null ? dest2.m_health : 0f);
                var hitProbe = BoneWallProbeRules.ResolveHitProbe(true, dest2 != null, zdoValidBefore, zdoValidAfter, gone, liveHpAfter);
                t.AddString(string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "dd: bonewallhit dmg={0:0} found={1} hpBefore={2:0} hpAfter={3:0} destroyed={4}",
                    dmg, hitProbe.Found, hpBefore, hitProbe.HpAfter, hitProbe.Destroyed));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[BoneWall] dd_bonewallhit failed: " + e.Message);
                t.AddString("dd: bonewallhit failed " + e.Message);
            }
        }

        // dd_w22probe：只读探测 W22 灵肴鼎「持杯/格挡门禁」当前状态
        private static void DdW22Probe(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            try
            {
                var s = SoulState.Ensure(p);
                bool inBag = SkillSystem.HasSoulbound(p);
                bool active = SkillSystem.IsSoulActive(s, p);
                bool holding = PatchSoulAttackGate.IsHoldingW22Soulbound(p);
                bool blocker = PatchSoulAttackGate.IsW22SoulboundBlocker(p);
                bool isBlocking = p.IsBlocking();
                t.AddString("dd: w22probe soulId=" + (s.SoulId ?? "")
                    + " inBag=" + inBag + " active=" + active
                    + " holding=" + holding + " blocker=" + blocker
                    + " isBlocking=" + isBlocking);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Cmd] dd_w22probe failed: " + e.Message);
                t.AddString("dd: w22probe failed " + e.Message);
            }
        }

        // dd_attack：真实调用 Humanoid.StartAttack（吃 PatchSoulAttackGate 门禁）
        private static void DdAttack(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            try
            {
                bool start = p.StartAttack(null, false);
                t.AddString("dd: attack start=" + start);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Cmd] dd_attack failed: " + e.Message);
                t.AddString("dd: attack failed " + e.Message);
            }
        }

        // dd_quickbar：只读探针 — 食物/箭矢快捷栏 6 槽现状 + 选中箭槽 + 容器持久化串（放入/吃/切箭/数量/持久化回归断言用）
        private static void DdQuickbar(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: quickbar no player"); return; }
            FoodQuickbarRuntime.EnsureLoaded(p);
            for (int i = 0; i < FoodQuickbarRules.TotalSlotCount; i++)
            {
                var item = FoodQuickbarRuntime.SlotItem(i);
                if (item == null || item.m_stack <= 0)
                {
                    t.AddString("dd: quickbar slot" + (i + 1) + " empty");
                    continue;
                }
                string prefab = item.m_dropPrefab != null ? item.m_dropPrefab.name : "?";
                t.AddString("dd: quickbar slot" + (i + 1) + " prefab=" + prefab
                    + " stack=" + item.m_stack + " q=" + item.m_quality + " wl=" + item.m_worldLevel);
            }
            t.AddString("dd: quickbar selectedArrow=" + FoodQuickbarRuntime.SelectedArrowSlot);
            string raw = "";
            if (p.m_customData != null && p.m_customData.TryGetValue(FoodQuickbarCodec.KeyFoodQuickbar, out raw))
                t.AddString("dd: quickbar customData=" + raw);
            else
                t.AddString("dd: quickbar customData=(none)");
        }

        // dd_foodinfo [recipeId]：只读汇总魂肴配方/持有实例/食物栏（不修改任何状态）
        private static void DdFoodInfo(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            string filter = args.Length > 1 ? args.Args[1] : "";
            try
            {
                float now = SoulFoodRuntime.WorldNowSeconds();
                var recipes = SoulFoodRules.Recipes;
                for (int i = 0; i < recipes.Count; i++)
                {
                    var r = recipes[i];
                    if (r == null) continue;
                    if (!string.IsNullOrEmpty(filter) && r.Id != filter && r.DisplayName != filter) continue;
                    t.AddString("dd: food recipe=" + r.Id
                        + " track=" + (r.Track == SoulFoodTrack.Meal ? "Meal" : "Elixir")
                        + " slot=" + (r.Track == SoulFoodTrack.Meal ? "occupies" : "free")
                        + " stack=" + SoulFoodRules.MaxStackSize.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " value=" + SoulFoodRules.SellValue.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " shelf=" + r.ShelfLifeSeconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture));
                }
                int heldCount = 0;
                var inv = p.GetInventory();
                if (inv != null)
                {
                    foreach (var it in inv.GetAllItems())
                    {
                        if (it == null) continue;
                        SoulFoodRecipe recipe;
                        if (!SoulFoodRuntime.TryGetSoulFoodRecipe(it, out recipe)) continue;
                        if (!string.IsNullOrEmpty(filter) && recipe.Id != filter && recipe.DisplayName != filter) continue;
                        string prefabName = it.m_dropPrefab != null ? it.m_dropPrefab.name : "";
                        SoulFoodItemSnapshot snap;
                        if (!SoulFoodCodec.TryReadItemMetadata(it.m_customData, prefabName, out snap)) continue;
                        bool expired; float remain;
                        SoulFoodCodec.EvaluateExpiry(snap, now, out expired, out remain);
                        float elapsed = snap.HasBornKey ? Mathf.Max(0f, now - snap.CreatedAtSeconds) : 0f;
                        float elixirCd = recipe.Track == SoulFoodTrack.Elixir
                            ? Mathf.Max(0f, SoulFoodRuntime.GetElixirReadyAt(p, recipe.Id, it, now) - now)
                            : 0f;
                        float meadWin = Mathf.Max(0f, SoulFoodRuntime.GetMeadWindowEndsAt(p, it, now) - now);
                        int sellValue = it.GetValue();
                        t.AddString("dd: food held recipe=" + recipe.Id
                            + " born=" + snap.CreatedAtSeconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                            + " expire=" + snap.ExpiresAtSeconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                            + " shelf=" + snap.ShelfLifeSeconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                            + " remain=" + remain.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                            + " elapsed=" + elapsed.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                            + " expired=" + expired
                            + " elixirCd=" + elixirCd.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                            + " meadWin=" + meadWin.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                            + " getValue=" + sellValue.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        heldCount++;
                    }
                }
                var foods = p.GetFoods();
                int used = 0;
                string names = "";
                if (foods != null)
                {
                    for (int i = 0; i < foods.Count; i++)
                    {
                        var f = foods[i];
                        if (f != null && f.m_item != null && f.m_item.m_shared != null)
                        {
                            used++;
                            if (names.Length > 0) names += ",";
                            names += "[" + f.m_item.m_shared.m_name + "]";
                        }
                    }
                }
                float burstCd = Mathf.Max(0f, SoulFoodRuntime.GetElixirReadyAt(p, "burst_elixir", null, now) - now);
                float furyCd = Mathf.Max(0f, SoulFoodRuntime.GetElixirReadyAt(p, "fury_drink", null, now) - now);
                float shownElixirCd = string.Equals(filter, "burst_elixir", StringComparison.OrdinalIgnoreCase) ? burstCd
                    : (string.Equals(filter, "fury_drink", StringComparison.OrdinalIgnoreCase) ? furyCd : Mathf.Max(burstCd, furyCd));
                float playerMeadWin = Mathf.Max(0f, SoulFoodRuntime.GetMeadWindowEndsAt(p, null, now) - now);
                t.AddString("dd: food foods slots=" + used + "/3 " + names + " held=" + heldCount
                    + " elixirCd=" + shownElixirCd.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                    + " burstCd=" + burstCd.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                    + " furyCd=" + furyCd.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                    + " meadWin=" + playerMeadWin.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Food] dd_foodinfo failed: " + e.Message);
                t.AddString("dd: foodinfo failed " + e.Message);
            }
        }

        // dd_fooduse <recipeId>：走真实 Player.ConsumeItem 管道（门禁/SE/占栏全部生效），失败必须写明原因
        private static void DdFoodUse(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            if (args.Length < 2) { t.AddString("dd: usage dd_fooduse <recipeId>"); return; }
            string target = args.Args[1];
            var inv = p.GetInventory();
            if (inv == null) { t.AddString("dd: no inventory"); return; }
            try
            {
                ItemDrop.ItemData found = null;
                foreach (var it in inv.GetAllItems())
                {
                    if (it == null) continue;
                    SoulFoodRecipe recipe;
                    if (SoulFoodRuntime.TryGetSoulFoodRecipe(it, out recipe) && recipe.Id == target) { found = it; break; }
                }
                if (found == null) { t.AddString("dd: fooduse recipe=" + target + " ok=False reason=not_in_inventory"); return; }
                // 与真实右键食用路径（CanConsumeItem 补丁）完全一致：绝不补写缺失时间戳续命，缺失时间戳一律保守判过期
                SoulFoodRuntime.PrepareSoulFoodInstance(found, stampMissingTimestamp: false);
                SoulFoodRecipe r;
                SoulFoodRuntime.TryGetSoulFoodRecipe(found, out r);
                bool ok = p.ConsumeItem(inv, found, true);
                if (ok) { t.AddString("dd: fooduse recipe=" + target + " ok=True"); return; }
                string reason = "unknown";
                string prefabName = found.m_dropPrefab != null ? found.m_dropPrefab.name : "";
                SoulFoodItemSnapshot snap;
                float now = SoulFoodRuntime.WorldNowSeconds();
                if (SoulFoodCodec.TryReadItemMetadata(found.m_customData, prefabName, out snap))
                {
                    bool expired; float unusedRemain;
                    SoulFoodCodec.EvaluateExpiry(snap, now, out expired, out unusedRemain);
                    if (expired) reason = "expired";
                    else if (r != null && r.Track == SoulFoodTrack.Elixir)
                    {
                        float readyAt = SoulFoodRuntime.GetElixirReadyAt(p, r.Id, found, now);
                        float meadUntil = SoulFoodRuntime.GetMeadWindowEndsAt(p, found, now);
                        SoulFoodDrinkVerdict verdict = SoulFoodRules.EvalElixirDrink(now, readyAt, meadUntil);
                        if (!verdict.Allowed)
                        {
                            reason = verdict.ReasonKey == SoulFoodRules.ReasonElixirCooldown ? "elixir_cd" : "mead_window";
                        }
                    }
                    else if (r != null && r.Track == SoulFoodTrack.Meal)
                    {
                        int used = 0;
                        var foods = p.GetFoods();
                        if (foods != null)
                        {
                            for (int i = 0; i < foods.Count; i++)
                            {
                                if (foods[i] != null && foods[i].m_item != null) used++;
                            }
                        }
                        if (used >= SoulFoodRules.MealFoodSlotCount) reason = "food_slots_full";
                    }
                }
                t.AddString("dd: fooduse recipe=" + target + " ok=False reason=" + reason);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Food] dd_fooduse failed: " + e.Message);
                t.AddString("dd: fooduse failed " + e.Message);
            }
        }

        // dd_fooddrop <recipeId> [n]：走真实 Humanoid.DropItem（丢地分享同款路径）
        private static void DdFoodDrop(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            if (args.Length < 2) { t.AddString("dd: usage dd_fooddrop <recipeId> [n]"); return; }
            string target = args.Args[1];
            int n = args.Length > 2 ? args.TryParameterInt(2, 1) : 1;
            if (n < 1) n = 1;
            var inv = p.GetInventory();
            if (inv == null) { t.AddString("dd: no inventory"); return; }
            try
            {
                ItemDrop.ItemData found = null;
                foreach (var it in inv.GetAllItems())
                {
                    if (it == null) continue;
                    SoulFoodRecipe recipe;
                    if (SoulFoodRuntime.TryGetSoulFoodRecipe(it, out recipe) && recipe.Id == target) { found = it; break; }
                }
                if (found == null) { t.AddString("dd: fooddrop recipe=" + target + " ok=False reason=not_in_inventory"); return; }
                if (found.m_stack < n) n = found.m_stack;
                bool ok = p.DropItem(inv, found, n);
                t.AddString("dd: fooddrop recipe=" + target + " n=" + n + " ok=" + ok);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Food] dd_fooddrop failed: " + e.Message);
                t.AddString("dd: fooddrop failed " + e.Message);
            }
        }

        // dd_foodpickup <recipeId>：拾取最近地面魂肴（验证丢地共享后仍可被拾取）
        private static void DdFoodPickup(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            if (args.Length < 2) { t.AddString("dd: usage dd_foodpickup <recipeId>"); return; }
            string target = args.Args[1];
            try
            {
                var drops = UnityEngine.Object.FindObjectsByType<ItemDrop>(FindObjectsSortMode.None);
                ItemDrop best = null;
                float bestD = 15f;
                for (int i = 0; i < drops.Length; i++)
                {
                    var d = drops[i];
                    if (d == null || d.m_itemData == null) continue;
                    SoulFoodRecipe recipe;
                    if (!SoulFoodRuntime.TryGetSoulFoodRecipe(d.m_itemData, out recipe) || recipe.Id != target) continue;
                    float dist = Vector3.Distance(d.transform.position, p.transform.position);
                    if (dist <= bestD) { bestD = dist; best = d; }
                }
                if (best == null) { t.AddString("dd: foodpickup recipe=" + target + " ok=False reason=not_on_ground"); return; }
                bool ok = best.Interact(p, false, true);
                t.AddString("dd: foodpickup recipe=" + target + " ok=" + ok
                    + " dist=" + bestD.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Food] dd_foodpickup failed: " + e.Message);
                t.AddString("dd: foodpickup failed " + e.Message);
            }
        }

        // dd_foodage <recipeId> <seconds>：回拨物品出生时刻（只动测试物品元数据，免等 30 分钟验过期拦截）
        private static void DdFoodAge(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            if (args.Length < 3) { t.AddString("dd: usage dd_foodage <recipeId> <seconds|strip>"); return; }
            string target = args.Args[1];
            bool stripMode = string.Equals(args.Args[2], "strip", StringComparison.OrdinalIgnoreCase);
            float sec = stripMode ? 0f : args.TryParameterFloat(2, 0f);
            if (!stripMode && sec <= 0f) { t.AddString("dd: usage dd_foodage <recipeId> <seconds|strip>"); return; }
            var inv = p.GetInventory();
            if (inv == null) { t.AddString("dd: no inventory"); return; }
            try
            {
                foreach (var it in inv.GetAllItems())
                {
                    if (it == null) continue;
                    SoulFoodRecipe recipe;
                    if (!SoulFoodRuntime.TryGetSoulFoodRecipe(it, out recipe) || recipe.Id != target) continue;
                    string prefabName = it.m_dropPrefab != null ? it.m_dropPrefab.name : "";
                    SoulFoodItemSnapshot snap;
                    if (!SoulFoodCodec.TryReadItemMetadata(it.m_customData, prefabName, out snap)) continue;
                    if (it.m_customData == null) it.m_customData = new Dictionary<string, string>();
                    if (stripMode)
                    {
                        // 剥离全部时间戳元数据：模拟「来历不明 / 被篡改」的魂肴，必须保守判过期
                        it.m_customData.Remove(SoulFoodRules.KeyCreatedAt);
                        it.m_customData.Remove(SoulFoodRules.KeyShelfLife);
                        it.m_customData.Remove(SoulFoodRules.KeyExpiresAt);
                        SoulFoodItemSnapshot snap2;
                        bool expired = false;
                        if (SoulFoodCodec.TryReadItemMetadata(it.m_customData, prefabName, out snap2))
                        {
                            float remain;
                            SoulFoodCodec.EvaluateExpiry(snap2, SoulFoodRuntime.WorldNowSeconds(), out expired, out remain);
                        }
                        t.AddString("dd: foodage recipe=" + target
                            + " strip=True missingTs=" + (!snap2.HasTimestampMetadata)
                            + " expiredNow=" + expired);
                        return;
                    }
                    float oldBorn = snap.CreatedAtSeconds;
                    float newBorn = oldBorn - sec;
                    float shelf = snap.HasShelfKey ? snap.ShelfLifeSeconds : recipe.ShelfLifeSeconds;
                    it.m_customData[SoulFoodRules.KeyCreatedAt] = newBorn.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                    it.m_customData[SoulFoodRules.KeyExpiresAt] = (newBorn + shelf).ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                    bool expiredNow = false;
                    SoulFoodItemSnapshot snap3;
                    if (SoulFoodCodec.TryReadItemMetadata(it.m_customData, prefabName, out snap3))
                    {
                        float remain;
                        SoulFoodCodec.EvaluateExpiry(snap3, SoulFoodRuntime.WorldNowSeconds(), out expiredNow, out remain);
                    }
                    t.AddString("dd: foodage recipe=" + target
                        + " born=" + oldBorn.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                        + " -> " + newBorn.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                        + " expiredNow=" + expiredNow);
                    return;
                }
                t.AddString("dd: foodage recipe=" + target + " ok=False reason=not_in_inventory");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Food] dd_foodage failed: " + e.Message);
                t.AddString("dd: foodage failed " + e.Message);
            }
        }

        // dd_foodmead [prefab]：饮用一瓶原版蜜酒（复用背包里已有的优先），验证与特饮双向互斥
        private static void DdFoodMead(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            string prefab = args.Length > 1 ? args.Args[1] : "MeadHealthMinor";
            var inv = p.GetInventory();
            if (inv == null) { t.AddString("dd: no inventory"); return; }
            try
            {
                ItemDrop.ItemData item = null;
                foreach (var it in inv.GetAllItems())
                {
                    if (it == null || it.m_shared == null) continue;
                    if (SoulFoodRuntime.IsVanillaMeadItem(it)) { item = it; break; }
                }
                if (item == null)
                {
                    item = inv.AddItem(prefab, 1, 1, 0, 0L, "dd", new Vector2i(-1, -1), true, true, false);
                }
                if (item == null)
                {
                    t.AddString("dd: foodmead prefab=" + prefab + " ok=False reason=no_prefab_or_space");
                    return;
                }
                bool ok = p.ConsumeItem(inv, item, true);
                float now = SoulFoodRuntime.WorldNowSeconds();
                float meadUntil = SoulFoodRuntime.GetMeadWindowEndsAt(p, null, now);
                float remain;
                bool canDrink = SoulFoodCodec.CanDrinkVanillaMead(now, meadUntil, out remain);
                t.AddString("dd: foodmead prefab=" + prefab + " ok=" + ok
                    + (ok ? "" : (" reason=" + (canDrink ? "other" : "elixir_window")))
                    + " meadWin=" + Mathf.Max(0f, meadUntil - now).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Food] dd_foodmead failed: " + e.Message);
                t.AddString("dd: foodmead failed " + e.Message);
            }
        }

        // dd_clearfood：清空玩家食物栏 + 魂肴 active-meals + 炖菜魂力/抗性账本（测试隔离）
        // 复用原版 Player.ClearFood（public void，仅 m_foods.Clear()）清空食物栏，同时触发
        // PatchSoulFoodClearFood 补丁 → SoulFoodRuntime.ClearActiveMealBuffs（移除 active-meals
        // customData + 炖菜魂力/抗性两条 Ledger），执行后 dd_foodinfo 显示 foods slots=0/3。
        private static void DdClearFood(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            try
            {
                p.ClearFood();
                t.AddString("dd: clearfood ok");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Food] dd_clearfood failed: " + e.Message);
                t.AddString("dd: clearfood failed " + e.Message);
            }
        }

        // dd_shockstatus：只读查看灵魂震荡会话与玩家生死状态
        private static void DdShockStatus(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null)
            {
                var g = Game.instance;
                var pp = g != null ? g.GetPlayerProfile() : null;
                bool custom = pp != null && pp.HaveCustomSpawnPoint();
                Vector3 sp = Vector3.zero;
                bool hasStart = g != null && ZoneSystem.instance != null && ZoneSystem.instance.GetLocationIcon(g.m_StartLocation, out sp);
                Vector3 checkPos = custom ? pp.GetCustomSpawnPoint() : (sp + Vector3.up * 2f);
                bool ready = ZNetScene.instance != null && (custom || hasStart) && ZNetScene.instance.IsAreaReady(checkPos);
                t.AddString("dd: no player paused=" + Game.IsPaused()
                    + " custom=" + custom
                    + " hasStart=" + hasStart
                    + " areaReady=" + ready);
                // 工单 13 [AreaProbe]：areaReady=false 时只读枚举出生点周边 3×3 sector，
                // 列出"有效预制体 ZDO 但 FindInstance==null"的僵尸/未建引用，一次日志即可精准定位阻塞源
                if (!ready && (custom || hasStart) && ZNetScene.instance != null && ZDOMan.instance != null)
                {
                    Vector2s zone = ZoneSystem.GetZone(checkPos);
                    var probe = new List<ZDO>();
                    ZDOMan.instance.FindSectorObjects(zone, new SimulationDistance(1, 0, false), probe, null);
                    int stale = 0;
                    for (int i = 0; i < probe.Count; i++)
                    {
                        var zdo = probe[i];
                        if (zdo == null || !zdo.IsValid() || zdo.GetPrefab() == 0) continue;
                        var probePrefab = ZNetScene.instance.GetPrefab(zdo.GetPrefab());
                        if (probePrefab == null || probePrefab.GetComponent<ZNetView>() == null) continue;
                        var nv = ZNetScene.instance.FindInstance(zdo);
                        if (ReferenceEquals(nv, null) || nv == null)
                        {
                            stale++;
                            t.AddString("[AreaProbe] STALE/NO-ENTRY uid=" + zdo.m_uid
                                + " prefabHash=" + zdo.GetPrefab()
                                + " persistent=" + zdo.Persistent
                                + " pos=" + zdo.GetPosition().ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
                        }
                    }
                    t.AddString("[AreaProbe] zone=" + zone + " scanned=" + probe.Count + " stale=" + stale);
                }
                return;
            }
            t.AddString("dd: shock " + SoulRing.ShockStatusLine()
                + " dead=" + p.IsDead()
                + " hp=" + p.GetHealth().ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
        }

        // dd_respawn：死亡后干净复活（走原版 Game.RequestRespawn 管道，供极端震死用例收尾清理）
        private static void DdRespawn(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            bool dead = p.IsDead();
            if (!dead)
            {
                try
                {
                    p.SetHealth(p.GetMaxHealth());
                    t.AddString("dd: respawn dead=False healed=True");
                }
                catch (Exception e)
                {
                    DouluoPlugin.Log.LogWarning("[Cmd] dd_respawn heal failed: " + e.Message);
                    t.AddString("dd: respawn failed " + e.Message);
                }
                return;
            }
            try
            {
                Game.instance.RequestRespawn(0f, true);
                t.AddString("dd: respawn requested=True");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Cmd] dd_respawn failed: " + e.Message);
                t.AddString("dd: respawn failed " + e.Message);
            }
        }

        // dd_trimrings <n>：裁剪魂环至最多 n 枚并同步等级上限与被动缓存（仅测试回归收尾用，避免重复回归把环位占满）
        private static void DdTrimRings(Terminal.ConsoleEventArgs args)
        {
            if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: no player"); return; }
            int keep = args.Length > 1 ? Mathf.Clamp(args.TryParameterInt(1, 6), 0, SkillSlotRules.MaxSlots) : 6;
            var s = SoulState.Ensure(p);
            if (s.Rings == null) s.Rings = new List<AbsorbedRingRecord>();
            if (s.Rings.Count > keep)
            {
                s.Rings.RemoveRange(keep, s.Rings.Count - keep);
            }
            if (s.Level > s.LevelCap)
            {
                s.Level = s.LevelCap;
                s.Exp = 0f;
            }
            s.RefreshAffixBonus();
            s.RefreshPassiveBonus();
            s.Save();
            t.AddString("dd: trimrings rings=" + s.RingsAbsorbed + "/" + SkillSlotRules.MaxSlots + " lv=" + s.Level + "/" + s.LevelCap);
        }

        // ---------------- 工单 09：M3 端内回归黑盒探针处理器（零空/静默 catch，全部有日志或回显） ----------------

        // dd_shieldbar：只读查看原版血条金黄 ShieldHP 覆盖层显隐/宽度/文本（先强制刷新一次与主循环同路径）
        private static void DdShieldBar(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var soul = SoulState.Ensure(p);
            ShieldBarOverlay.Tick(p, soul);
            t.AddString("dd: shieldbar " + ShieldBarOverlay.DebugInfo());
        }

        // dd_hover：real = 最近地面魂环/魂骨真实 GetHoverText（含 Harmony 三态替换）；
        // otherOwner / otherOccupy = 纯核心合成三态输出（只读、不碰世界）
        private static void DdHover(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            string mode = args.Length > 1 ? args.Args[1] : "real";
            if (mode == "otherOwner" || mode == "otherOccupy")
            {
                var soul = SoulState.Ensure(p);
                long localPeer = CoopSyncManager.PeerIdOf(p);
                long otherPeer = localPeer + 1;
                float now = SoulRing.NetNow();
                var sm = new CoopLootStateMachine(otherPeer, "队友A", now, 30f, 120f);
                var input = new GroundLootHoverInput
                {
                    State = sm,
                    LocalPeerId = localPeer,
                    Now = now,
                    Year = 30000,
                    RingAffixCsv = "",
                    NextRingCap = soul.AbsorbCapWithBonus,
                    RingsAbsorbed = soul.RingsAbsorbed,
                    // P2-27：探针也走真实等级/上限，dd_hover 才能复现玩家看到的等级要求尾注
                    Level = soul.Level,
                    MaxLevel = SoulState.ConfiguredMaxLevel,
                    AbsorbKeyLabel = ShortcutInput.Label(DouluoPlugin.CfgAbsorbKey),
                    InteractKeyLabel = "E",
                    AbandonKeyLabel = ShortcutInput.Label(DouluoPlugin.CfgAbandonLootKey),
                };
                if (mode == "otherOccupy")
                {
                    string reason;
                    sm.TryBeginOccupy(otherPeer, "队友A", now, out reason);
                }
                string text = GroundLootHoverFormatter.FormatHover(input);
                t.AddString("dd: hover state=" + GroundLootHoverFormatter.DecideState(input)
                    + " text=" + text.Replace("\n", " || "));
                return;
            }

            var ring = SoulRing.FindNearestGroundRing(p.transform.position, 6f);
            ItemDrop target = ring;
            bool isBone = false;
            if (ring == null)
            {
                target = FindNearestBoneDrop(p, 6f);
                isBone = target != null;
            }
            if (target == null) { t.AddString("dd: hover none"); return; }
            int year = isBone ? SoulBone.ItemYear(target.m_itemData) : SoulRing.RingYear(target.m_itemData);
            string hover;
            try
            {
                hover = target.GetHoverText() ?? "";
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_hover GetHoverText failed: " + e.Message);
                t.AddString("dd: hover failed " + e.Message);
                return;
            }
            var lines = hover.Split('\n');
            t.AddString("dd: hover type=" + (isBone ? "Bone" : "Ring") + " year=" + year + " lines=" + lines.Length);
            for (int i = 0; i < lines.Length && i < 6; i++)
            {
                t.AddString("dd: hover line" + i + "=" + lines[i].Trim());
            }
        }

        private static ItemDrop FindNearestBoneDrop(Player p, float maxDist)
        {
            try
            {
                var items = UnityEngine.Object.FindObjectsByType<ItemDrop>(FindObjectsSortMode.None);
                ItemDrop best = null;
                float bestD = float.MaxValue;
                for (int i = 0; i < items.Length; i++)
                {
                    var it = items[i];
                    if (it == null || it.m_itemData == null || !SoulBone.IsBoneItem(it.m_itemData)) continue;
                    float d = Vector3.Distance(it.transform.position, p.transform.position);
                    if (d <= maxDist && d < bestD) { bestD = d; best = it; }
                }
                return best;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] FindNearestBoneDrop failed: " + e.Message);
                return null;
            }
        }

        // dd_absorbstate：只读回显两段式吸收状态机（阶段/占用锁/目标年份/槽位上限/震荡轮次/血量）
        private static void DdAbsorbState(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            t.AddString("dd: absorbstate " + DouluoPlugin.ProbeAbsorbStateText(p, SoulState.Ensure(p)) + " " + GroundOccText(p));
        }

        // dd_absorbpress：走真实 HandleAbsorbKeyPress 模拟一次吸收键按下（目标解析/距离/两段式越级全部真实）
        private static void DdAbsorbPress(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            t.AddString("dd: absorbpress " + DouluoPlugin.ProbeAbsorbPressText(p, SoulState.Ensure(p)) + " " + GroundOccText(p));
        }

        // dd_absorbcancel：走真实 TickAbsorbMachine 强制中断（等价超距/翻滚/取消路径），瞬间释放占用锁
        private static void DdAbsorbCancel(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            t.AddString("dd: absorbcancel " + DouluoPlugin.ProbeAbsorbCancelText(p, SoulState.Ensure(p)) + " " + GroundOccText(p));
        }

        private static string GroundOccText(Player p)
        {
            try
            {
                var g = SoulRing.FindNearestGroundRing(p.transform.position, 15f);
                if (g == null) return "groundOcc=-1";
                var sm = SoulRing.ReadLootState(g);
                return "groundOcc=" + (sm.OccupiedByPeerId != 0L ? "1" : "0");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] ground occ read failed: " + e.Message);
                return "groundOcc=-1";
            }
        }

        // dd_modaltest open/esc/status/clean：打开警示弹窗、模拟 Esc 触发 Menu.Show() 阻断校验、只读查询或清理
        private static void DdModalTest(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            string mode = args.Length > 1 ? args.Args[1] : "open";
            bool menuShowTested = false;
            if (mode == "open")
            {
                AlertModal.ShowAlert(SoulSaveCodec.CurrentSchemaVersion, SoulSaveCodec.CurrentSchemaVersion,
                    "端内回归弹窗测试", "回归测试警示框", false);
            }
            else if (mode == "esc")
            {
                if (UiModalStack.IsAnyOpen && Menu.instance != null)
                {
                    menuShowTested = true;
                    // 真实走 Menu.Show() 验证双层 Esc 仲裁：① 栈非空时由 MenuInputPatches Prefix 关闭栈顶并阻断原版菜单；
                    // ② 同帧二次调用 Menu.Show() 验证 EscConsumedThisFrame 防同帧透传保护。
                    Menu.instance.Show();
                    Menu.instance.Show();
                }
                else if (UiModalStack.IsAnyOpen)
                {
                    UiModalStack.TryCloseTopOnEscape();
                }
            }
            else if (mode == "clean")
            {
                while (UiModalStack.CloseTop()) { }
                try
                {
                    if (Menu.IsActive() && Menu.instance != null)
                    {
                        Menu.instance.Hide();
                    }
                }
                catch (Exception e)
                {
                    DouluoPlugin.Log.LogWarning("[Console] dd_modaltest clean Menu.Hide failed: " + e.Message);
                }
            }
            bool menuActive = false;
            try
            {
                menuActive = Menu.IsActive();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Console] dd_modaltest Menu.IsActive failed: " + e.Message);
            }
            t.AddString("dd: modaltest count=" + UiModalStack.Count + " top=" + (UiModalStack.TopModalId ?? "none")
                + " inputBlocked=" + CursorFreedom.IsInputBlocked + " menuActive=" + menuActive
                + " menuShowTested=" + menuShowTested
                + " alertShown=" + (AlertModal.Instance != null && AlertModal.Instance.IsShown));
        }

        // dd_orbit：只读查看身周魂环三段式演出（elapsed/父缩放/每环世界高度/半径/点亮/偏航）
        private static void DdOrbit(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var soul = SoulState.Ensure(p);
            CoopSyncManager.ForceVisualSync(p, soul);
            float elapsed = CoopSyncManager.OrbitElapsedSecondsFor(p);
            var rings = CoopSyncManager.OrbitRingObjectsFor(p);
            Vector3 scale = p.transform.lossyScale;
            // 双态探针：collapse=收拢权重、groundMode=当前是否已切地面窄槽花纹（取环 0 控制器快照；所有环同帧同步故一致）
            float collapse = 0f;
            bool groundMode = false;
            if (rings.Count > 0)
            {
                var c0 = rings[0] != null ? rings[0].GetComponent<DdSoulRingOrbitController>() : null;
                if (c0 != null) { collapse = c0.CollapseWeight; groundMode = c0.GroundMode; }
            }
            t.AddString(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "dd: orbit elapsed={0:0.00} count={1} parentScale=({2:0.00},{3:0.00},{4:0.00}) collapse={5:0.00} groundMode={6}",
                elapsed, rings.Count, scale.x, scale.y, scale.z, collapse, groundMode));
            // i < 9 是探针打印上限（视觉环最多 9 个，同 RingCount 域），不是槽位域——不要改成 MaxSlots
            for (int i = 0; i < rings.Count && i < 9; i++)
            {
                var go = rings[i];
                var ctl = go != null ? go.GetComponent<DdSoulRingOrbitController>() : null;
                if (ctl == null)
                {
                    t.AddString("dd: orbit ring" + i + " noController");
                    continue;
                }
                t.AddString(string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "dd: orbit ring{0} worldHeight={1:0.000} worldRadius={2:0.000} lit={3} yaw={4:0.0}",
                    i, ctl.WorldHeight, ctl.WorldRadius, ctl.Lit, ctl.YawDegrees));
            }
        }
        // ============================================================================================
        // 探针波 A（高 ROI 子集）：dd_skilldef / dd_togglestate / dd_castqueue / dd_caststate / dd_affixstat
        //
        // 共同红线：全部 RegisterReadOnly、只读运行时真实状态（禁从定义重算）、空态显式标记、
        // 字段名按简报钉死（runbook v2.1 将逐字引用）、零新 cfg/schema/ZDO/RPC/CSV 键。
        // ============================================================================================

        // 最近的活着的非玩家生物（dd_affix 写/读两模式共用；判据与原内联循环逐字一致：
        // 跳过玩家与尸体、不设距离上限、取欧氏距离最小）。
        private static Character FindNearestNonPlayer(Player p)
        {
            Character best = null;
            float bestDist = float.MaxValue;
            var chars = Character.GetAllCharacters();
            for (int i = 0; i < chars.Count; i++)
            {
                var c = chars[i];
                if (c == null || c is Player || c.IsDead()) continue;
                float d = Vector3.Distance(c.transform.position, p.transform.position);
                if (d < bestDist) { bestDist = d; best = c; }
            }
            return best;
        }

        // dd_skilldef [id]：运行时定义库单源（用户库 + 内置基库 经 `SkillDefinitionLookup` 统一定义回查：
        // 加载期已把 com.douluodalu.skillforge.json 与随包内置 V3 库读进内存，探针只读这两份内存态，不重读文件、不重算定义）
        // → 单条定义的 JSON 全文 + 关键子键展平。
        // S4：无参列表逐行标 `src=user|builtin`（规格 §4.3：GM 探针要标注来源）；单条同理。
        // 文本向后兼容：`dd: skilldef id=<id>` / `dd: skilldef id=<id> found=1 bytes=<n>` 均原样保留为行首，
        // 只在行尾追加 ` src=`（W4 runbook 的面判据按前缀/包含匹配，不会因追加而假红）。
        // 覆盖 G45-E2/E3、G27-E2、G26-E4（编辑器「值保留 / 关闭回 {} / 自动补 0.5s」的值判据）。
        private static void DdSkillDef(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (args.Length < 2)
            {
                // 无参 = 列出全部 id（禁静默空输出）。S4：清单 = 入池顺序（内置在前、用户同名原位替换）
                // + 逐行来源标注；若在这里自己读两库再拼优先级，就是第二份回查判据（锁 G7 禁止）。
                var all = SkillDefinitionLookup.ListWithSource();
                t.AddString("dd: skilldef count=" + all.Count);
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i] == null || all[i].Def == null) continue;
                    t.AddString("dd: skilldef id=" + (all[i].Def.SkillId ?? "")
                        + " src=" + (all[i].FromBuiltin ? "builtin" : "user"));
                }
                return;
            }
            string id = args.Args[1];
            bool fromBuiltin;
            SkillDefV3 def = SkillDefinitionLookup.FindWithSource(id, out fromBuiltin);
            if (def == null) { t.AddString("dd: skilldef: id=" + id + " not found"); return; }
            string json = SkillDefV3Json.Serialize(def);
            t.AddString("dd: skilldef id=" + id + " found=1 bytes=" + json.Length
                + " src=" + (fromBuiltin ? "builtin" : "user"));
            // JSON 全文逐行打印（前缀固定 dd: json| ——「关闭后定义回 {}」这类判据就断在 「toggle」: {} 这行上）
            string text = json.Replace("\r\n", "\n");
            int start = 0;
            while (start <= text.Length)
            {
                int nl = text.IndexOf('\n', start);
                string line = nl < 0 ? text.Substring(start) : text.Substring(start, nl - start);
                t.AddString("dd: json| " + line);
                if (nl < 0) break;
                start = nl + 1;
            }
            // 关键子键展平（口径单源在 Core：tests/SkillDefProbeFormatTests 逐键值锁）
            var flat = SkillDefProbeFormat.Flatten(def);
            for (int i = 0; i < flat.Count; i++) t.AddString("dd: skilldef " + flat[i]);
        }


        // 探针复用缓冲（主线程单发；每次调用先被 SnapshotActive/CopyLastExits 清空）。
        private static readonly List<SkillToggleSnapshot> s_toggleProbeScratch =
            new List<SkillToggleSnapshot>(SkillToggleRuntime.MaxStatesPerOwner);
        private static readonly List<SkillToggleExitRecord> s_toggleExitProbeScratch =
            new List<SkillToggleExitRecord>(SkillToggleRuntime.MaxStatesPerOwner);

        // dd_togglestate：开关技在册状态 + 最近退出记录（states=0 时仍能读到 lastExit）。
        // 覆盖 G45 #2（<0.4s 整发忽略 ⇒ states 不增）、#6（drain 打空自动关 ⇒ states=0 + reason=Exhausted）、
        // #7（死亡/换魂/退世界/定义删除四种自动关 ⇒ reason 逐字可断），另加 #5「卡帧不补扣」半项
        // （drainChargedSeconds < onSeconds 即证明没有批量补扣）。
        private static void DdToggleState(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            int ownerId = p.GetInstanceID();
            float now = Time.time;
            var soul = SoulState.Ensure(p);
            int n = SkillToggleRuntime.SnapshotActive(ownerId, s_toggleProbeScratch, now);
            t.AddString("dd: togglestate states=" + n);
            for (int i = 0; i < n; i++)
            {
                var snap = s_toggleProbeScratch[i];
                t.AddString("dd: togglestate state skillId=" + snap.SkillId
                    + " order=" + snap.Order
                    + " onSeconds=" + ProbeFormatRules.TwoDecimals(now - snap.ActivatedAt)
                    + " activatedAt=" + ProbeFormatRules.TwoDecimals(snap.ActivatedAt)
                    + " cdRemaining=" + ProbeFormatRules.TwoDecimals(soul != null ? soul.GetCooldown(snap.Order) : 0f)
                    + " drainChargedSeconds=" + ProbeFormatRules.TwoDecimals(snap.DrainChargedSeconds)
                    + " drainTicks=" + snap.DrainTicks);
            }
            int exits = SkillToggleRuntime.CopyLastExits(ownerId, s_toggleExitProbeScratch);
            if (exits == 0) { t.AddString("dd: togglestate lastExit=none"); return; }
            for (int i = 0; i < exits; i++)
            {
                var rec = s_toggleExitProbeScratch[i];
                t.AddString("dd: togglestate lastExit=" + rec.SkillId
                    + " reason=" + rec.Reason
                    + " at=" + ProbeFormatRules.TwoDecimals(rec.At)
                    + " age=" + ProbeFormatRules.TwoDecimals(now - rec.At));
            }
        }


        // 探针波 B（W2b#2）：控制递减账本的复用缓冲（每次 Collect 先清空）。
        private static readonly List<SkillControlDrRuntime.Entry> s_controlDrProbeScratch =
            new List<SkillControlDrRuntime.Entry>(16);

        // dd_controldr：控制递减（control_dr）账本直读 —— 覆盖 DR 阶梯「前几次全额 / 免疫前一次半额 / 第 N 次起完全免疫」。
        // 值全部来自运行时段（SkillControlDrRuntime.Collect）；「下一次施加会乘多少」只调 Core 单源
        // SkillControlDrRules.Apply（本层零递减数学，禁 Pow/ratio^ 字样）。
        private static void DdControlDr(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            int n = SkillControlDrRuntime.Collect(s_controlDrProbeScratch);
            t.AddString("dd: controldr targets=" + n);
            float now = Time.time;
            for (int i = 0; i < n; i++)
            {
                var entry = s_controlDrProbeScratch[i];
                string skillId = entry.Key.Skill;
                // 配置侧（ratio/window/immune_at）只在运行时定义库里查得到；查不到 ⇒ 显式 none（禁静默默认值）。
                // 微补 B-1：账本键是**归一小写**（Key.NormalizeSkill），库内 id 保留原大小写（多为全大写）
                // ⇒ 必须走归一化查找（Core 单源 ProbeFormatRules.IndexOfSkillIdNormalized），
                // 否则 Ordinal 比较整库 miss、配置侧对全部生产技能恒空。
                SkillDefV3 def = string.IsNullOrEmpty(skillId) ? null : SkillDefinitionLookup.FindByNormalizedSkillId(skillId);
                SkillControlDrConfig? cfg = def != null ? SkillControlDrRules.ConfigOf(def.ControlDr) : null;
                string ratioText = ProbeFormatRules.NoneToken;
                string windowText = ProbeFormatRules.NoneToken;
                int immuneAt = 0;
                float nextFactor = 1f;
                bool nextImmune = false;
                if (cfg.HasValue)
                {
                    SkillControlDrConfig c = cfg.Value;
                    ratioText = ProbeFormatRules.TwoDecimals(c.Ratio);
                    windowText = ProbeFormatRules.TwoDecimals(c.Window);
                    immuneAt = c.ImmuneAt;
                    // 下一次施加的裁决**单源** = SkillControlDrRules.Apply：previousCount = 账本记下的 n，
                    // secondsSinceLast = now − LastAt（与生产 SkillPayloadExecutor 同一口径，微补 M-1）——
                    // 窗口已过期时规则层把 n 重置为 1 ⇒ nextFactor=1.00、不免疫；传 0f 会谎报「衰减后的下一次」。
                    SkillControlDrDecision next = SkillControlDrRules.Apply(1f, cfg, entry.Count, now - entry.LastAt);
                    nextFactor = next.Factor;
                    nextImmune = next.Immune;
                }
                t.AddString("dd: controldr target kind=" + (SkillDebuffKind)entry.Key.Kind
                    + " skill=" + (string.IsNullOrEmpty(skillId) ? ProbeFormatRules.NoneToken : skillId)
                    + " zdo=" + entry.Key.ZdoUser + ":" + entry.Key.ZdoId
                    + " inst=" + entry.Key.InstanceId
                    + " count=" + entry.Count
                    + " ratio=" + ratioText
                    + " window=" + windowText
                    + " nextFactor=" + ProbeFormatRules.TwoDecimals(nextFactor)
                    + " immuneAt=" + immuneAt
                    + " nextImmune=" + (nextImmune ? "1" : "0")
                    + " age=" + ProbeFormatRules.TwoDecimals(now - entry.LastAt));
            }
        }


        // 探针波 B（B6）：dd_box [dist] —— 最近容器逐格只读（容器里魂骨的名字/customData/图标恢复半边）。
        // 距离范式照 dd_items（默认 8m，超距跳过）；只读：不打开、不改、不取出任何格子。
        // 图标口径与 dd_inv 完全一致（实例级 m_shared.m_icons → texture.name，空 none，多图标逗号分隔）。
        private static readonly List<KeyValuePair<float, Container>> s_boxProbeScratch =
            new List<KeyValuePair<float, Container>>(8);

        private static void DdBox(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            float dist = 8f;
            if (args.Length >= 2)
            {
                float parsed = args.TryParameterFloat(1, 8f);
                if (parsed > 0f) dist = parsed;
            }
            var containers = UnityEngine.Object.FindObjectsByType<Container>(FindObjectsSortMode.None);
            s_boxProbeScratch.Clear();
            Vector3 pPos = p.transform.position;
            for (int i = 0; i < containers.Length; i++)
            {
                var c = containers[i];
                if (c == null || c.gameObject == null) continue;
                float d = Vector3.Distance(c.transform.position, pPos);
                if (d > dist) continue;
                s_boxProbeScratch.Add(new KeyValuePair<float, Container>(d, c));
            }
            if (s_boxProbeScratch.Count == 0)
            {
                t.AddString("dd: box: none within " + ProbeFormatRules.TwoDecimals(dist) + "m");
                return;
            }
            s_boxProbeScratch.Sort((a, b) => a.Key.CompareTo(b.Key));   // 近→远，顺序确定
            int boxes = Mathf.Min(3, s_boxProbeScratch.Count);
            for (int i = 0; i < boxes; i++)
            {
                var c = s_boxProbeScratch[i].Value;
                string boxName = !string.IsNullOrEmpty(c.m_name) ? c.m_name : c.gameObject.name;
                t.AddString("dd: box=" + boxName + " dist=" + ProbeFormatRules.TwoDecimals(s_boxProbeScratch[i].Key));
                var inv = c.GetInventory();
                if (inv == null) { t.AddString("dd: box slot=none"); continue; }
                var items = inv.GetAllItems();
                int shown = 0;
                for (int k = 0; k < items.Count; k++)
                {
                    var it = items[k];
                    if (it == null || it.m_shared == null) continue;
                    var iconNames = new List<string>();
                    var icons = it.m_shared.m_icons;
                    if (icons != null)
                    {
                        for (int n = 0; n < icons.Length; n++)
                        {
                            var icon = icons[n];
                            iconNames.Add(icon == null ? null : (icon.texture != null ? icon.texture.name : icon.name));
                        }
                    }
                    string cd = ProbeFormatRules.CustomDataText(it.m_customData);
                    t.AddString("dd: box slot=" + k + " name=" + it.m_shared.m_name + " x" + it.m_stack
                        + (cd.Length > 0 ? (" {" + cd + "}") : "")
                        + " icon=" + ProbeFormatRules.IconCsv(iconNames));
                    shown++;
                }
                if (shown == 0) t.AddString("dd: box slot=none");
            }
        }


        // 探针波 B（W2b#7）：dd_fields —— 活跃域/投射物直读，覆盖「引导结束/打断 ⇒ whileChanneling 实体立即消失」。
        // 只读：不销毁、不改状态；到期剩余换算单源 Core ProbeFormatRules.ExpireIn（有值锁）。
        // 输出顺序确定：逐条文本按序数序排序（场景枚举顺序不确定，, 判据要能逐字比对）。
        private static readonly List<string> s_fieldsProbeLines = new List<string>(16);

        private static void DdFields(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            float now = Time.time;
            var zones = UnityEngine.Object.FindObjectsByType<DdPersistentZone>(FindObjectsSortMode.None);
            var projectiles = UnityEngine.Object.FindObjectsByType<DdPrimitiveProjectile>(FindObjectsSortMode.None);
            t.AddString("dd: fields fields=" + (zones.Length + projectiles.Length)
                + " zones=" + zones.Length + " projectiles=" + projectiles.Length);
            s_fieldsProbeLines.Clear();
            for (int i = 0; i < zones.Length; i++)
            {
                var z = zones[i];
                if (z == null) continue;
                s_fieldsProbeLines.Add("dd: fields entry kind=" + (z.ProbeIsTrap ? "trap" : "zone")
                    + " skill=" + ProbeFormatRules.NoneIfEmpty(z.ProbeSkillId)
                    + " owner=" + ProbeFormatRules.OwnerToken(z.ProbeOwnedByLocalPlayer)
                    + " lifetime=" + ProbeFormatRules.ZoneLifetimeToken(z.ProbeChannelBound)
                    + " whileChanneling=" + ProbeFormatRules.BoolToken(z.ProbeChannelBound)
                    + " expireIn=" + ProbeFormatRules.ExpireIn(z.ProbeExpireAt, now)
                    + " radius=" + ProbeFormatRules.TwoDecimals(z.ProbeRadius)
                    + " follow=" + ProbeFormatRules.BoolToken(z.ProbeFollowCaster));
            }
            for (int i = 0; i < projectiles.Length; i++)
            {
                var pr = projectiles[i];
                if (pr == null) continue;
                s_fieldsProbeLines.Add("dd: fields entry kind=projectile"
                    + " skill=" + ProbeFormatRules.NoneIfEmpty(pr.ProbeSkillId)
                    + " owner=" + ProbeFormatRules.OwnerToken(pr.ProbeOwnedByLocalPlayer)
                    + " lifetime=" + pr.ProbeLifetimeMode
                    + " whileChanneling=" + ProbeFormatRules.BoolToken(pr.ProbeChannelBound)
                    + " expireIn=" + ProbeFormatRules.ExpireIn(pr.ProbeExpireAt, now));
            }
            s_fieldsProbeLines.Sort(StringComparer.Ordinal);
            for (int i = 0; i < s_fieldsProbeLines.Count; i++) t.AddString(s_fieldsProbeLines[i]);
        }




        // dd_caststate：最近一次施放结果（SkillCastFailureFeedback 的 HUD 出口的机器替身）。
        // 覆盖 G26 #4（cap 截断拒绝 ⇒ lastCastOk=false + lastFailure）、G27 #7（CD 中按 ⇒
        // reportSerial+1 + lastFailure=OnCooldown）、W2b #4（多段 ⇒ segment + planDigest 逐段可区分）。
        private static void DdCastState(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            var p = Player.m_localPlayer;
            if (p == null) { t.AddString("dd: 不在世界中"); return; }
            var soul = SoulState.Ensure(p);
            string lastFailure = SkillCastFailureFeedback.HasLastReport
                ? SkillCastFailureFeedback.LastReportedReason.ToString() : ProbeFormatRules.NoneToken;
            string lastFailureRaw = SkillCastFailureFeedback.HasLastReportRaw
                ? SkillCastFailureFeedback.LastReportRawReason.ToString() : ProbeFormatRules.NoneToken;
            string lastCastOk = !SkillCastProbeRuntime.HasCast
                ? ProbeFormatRules.NoneToken
                : (SkillCastProbeRuntime.LastCastOk ? "true" : "false");
            // legacy 退役批·R2：G42 segments 机制删除 ⇒ segment 面固定单段 1（与删除前单段技行为一致）。
            int segment = 1;

            SkillPrimitivePlan plan = SkillCastProbeRuntime.LastPlan;
            string planDigest = ProbeFormatRules.NoneToken;
            if (plan != null)
            {
                // 摘要基准 = 主定义计划（运行时段旁表的键是主 skillId；本发可能是某个段 plan）
                SkillPrimitivePlan basePlan;
                if (!SkillPrimitiveRunner.TryGetPlan(plan.SkillId, out basePlan) || basePlan == null) basePlan = plan;
                planDigest = ProbeFormatRules.PlanDigest(basePlan, 1, null);
            }

            t.AddString("dd: caststate reportSerial=" + SkillCastFailureFeedback.ReportSerial
                + " lastFailure=" + lastFailure
                + " lastCastOk=" + lastCastOk
                + " segment=" + segment
                + " planDigest=" + planDigest
                + " castSerial=" + SkillCastProbeRuntime.CastSerial
                + " lastFailureRaw=" + lastFailureRaw
                + " planSkill=" + (plan != null ? plan.SkillId : ProbeFormatRules.NoneToken));
        }


        // dd_affixstat <year> <n> [elite]：采样 n 只给定年份生物的词缀条数区间。
        // 采样源 = 生物生成期**同一份**运行时掷点函数 Affix.Roll(year, elite)（宿主重载，已绑 cfg 四键），
        // 不构造/不残留任何实体——与 dd_testyear（:4084）/dd_yearstat（:449）同范式（纯采样、零世界改动）。
        private static void DdAffixStat(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            int year = args.TryParameterInt(1, 0);
            if (year <= 0) { t.AddString("dd: 用法 dd_affixstat <year> <n> [elite]"); return; }
            int n = args.TryParameterInt(2, 50);
            if (n <= 0) n = 50;
            if (n > 500) n = 500;
            bool elite = args.Length > 3 && string.Equals(args.Args[3], "elite", StringComparison.OrdinalIgnoreCase);
            var counts = new List<int>(n);
            for (int i = 0; i < n; i++) counts.Add(Affix.Roll(year, elite).Count);
            ProbeFormatRules.AffixStat stat = ProbeFormatRules.AffixStatSummary(counts);
            t.AddString("dd: affixstat year=" + year + " elite=" + (elite ? "1" : "0") + " n=" + n + " " + stat.Text);
            t.AddString("dd: affixstat samples=" + ProbeFormatRules.AffixStatSamples(counts));
        }

        // ======================================================================================
        // B8（2026-12-18，spec §3.5 / §8-B8 / D26）：3 条新管理命令 —— 房主查看·解绑·清档（P4-b）
        //   注册行落在本文件 Gate b 12 锚（首锚 :498 ~ 末锚现在 :4429）**之后**，不把锚再往前推。
        //   命令数 155 → 158（+3 管理：66 只读 + 92 管理）；2026-12-21 端内测试入口批 +1 管理 dd_worldrebind ⇒ 159（66 只读 + 93 管理）；只在服务器进程有效（RegisterAdminCheat 既有门）。
        //   2026-12-23 成长路线 B8：+1 管理 dd_growthroute（端内验证驱动口，GrowthRouteConsoleRules 分派）⇒ 160（66 只读 + 94 管理）。
        //   dd_worldprofiles（只读）/ dd_worldunbind <playerID> / dd_worldpurge <playerID>|token:<token> confirm
        //   **合并不做**（P4-b）；批量清除不开新命令（同一条 dd_worldpurge 的 token: 形态）。
        // ======================================================================================

        public static void RegisterWorldAdminCommands()
        {
            RegisterAdminCheat("dd_worldprofiles", "DouluoDalu：只读列出本世界全部档案（key/token 掩码后4位/trusted/等级/环数/最近上线/冲突记录，退化档标注无归属证明）", DdWorldProfiles);
            RegisterAdminCheat("dd_worldunbind", "DouluoDalu：dd_worldunbind <playerID> 解除该角色绑定（写 unbound[] 留痕 + 审计），档案保留", DdWorldUnbind);
            RegisterAdminCheat("dd_worldpurge", "DouluoDalu：dd_worldpurge <playerID> confirm 删单档 ｜ dd_worldpurge token:<token> confirm 按 token 批量删档（不可逆，须二次确认）", DdWorldPurge);
            RegisterAdminCheat("dd_worldrebind", "DouluoDalu：dd_worldrebind <fromPlayerID> <toPlayerID> confirm 改绑/继承——旧档成长数据搬给目标空档（旧档删、旧绑定留痕、不可逆，须二次确认）", DdWorldRebind);
            // 2026-12-23 成长路线 B8：端内验证驱动口（无参只读 / open / set / clear / preset save|apply|clear）。
            // 写落盘只走 GrowthRouteRuntime 正式写口；分派与回显文案单源 Core GrowthRouteConsoleRules。
            RegisterAdminCheat("dd_growthroute", "DouluoDalu：成长路线驱动口 dd_growthroute [open | set <槽> <skillId|clear> | clear | preset save|apply|clear <1-6>]（无参 = 只读状态）", DdGrowthRoute);
            // 2026-12-28 forge-audit 端内验证驱动口：dd_auditlist / dd_auditdetail（只读）+ dd_auditapprove / dd_auditreject（管理，服主审核）。
            // 全部走 SkillAuditQueueRuntime 本地直调（host/单人 = admin），不碰 RPC；审核动作落盘走既有治理闸写口。
            RegisterReadOnly("dd_auditlist", "DouluoDalu：列出审核队列待审/已审条目（技能名/提交者/时间/状态/拒绝原因）", DdAuditList);
            RegisterReadOnly("dd_auditdetail", "DouluoDalu：dd_auditdetail <skillId> 查看审核队列单条详情（状态/元数据/定义关键字段）", DdAuditDetail);
            RegisterAdminCheat("dd_auditapprove", "DouluoDalu：dd_auditapprove <skillId> <true|false|1|0> 审核通过（true=全服共享，owner 置空）", DdAuditApprove);
            RegisterAdminCheat("dd_auditreject", "DouluoDalu：dd_auditreject <skillId> <reason> 审核拒绝并记录原因", DdAuditReject);
        }

        private static void DdWorldProfiles(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (args.Length > 1)
            {
                t.AddString(WorldAdminManageRules.UsageProfilesZh);
                return;
            }
            var lines = WorldAdminCommandHost.BuildProfilesLines();
            for (int i = 0; i < lines.Count; i++) t.AddString(lines[i]);
            // B5 · n7（2026-12-23）：附带本机玩家成长路线只读摘要（路线串 + 6 预设占用），端内验路线落盘/同步不用手翻 JSON。
            // 纯读（GrowthRouteRuntime 只读口）、零写、不增命令（不动命令计数）；编辑点在 Gate b 12 锚之后 ⇒ 行号锚零平移。
            string growthWire = GrowthRouteRuntime.CurrentRouteWire();
            var growthPresets = new List<string>();
            for (int i = 1; i <= GrowthRouteRules.MaxPresets; i++)
            {
                GrowthRoutePreset preset = GrowthRouteRuntime.PresetAt(null, i);
                if (!GrowthRouteRules.IsEmptyPreset(preset))
                    growthPresets.Add(i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + (preset.WuhunId ?? ""));
            }
            t.AddString("dd: growth route=" + (string.IsNullOrEmpty(growthWire) ? "(空)" : growthWire)
                + " presets=" + (growthPresets.Count == 0 ? "(无)" : string.Join(",", growthPresets.ToArray()))
                + " clientSnap=" + (GrowthRouteRuntime.HasClientSnapshot ? "1" : "0"));
        }

        private static void DdWorldUnbind(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (args.Length < 2)
            {
                t.AddString(WorldAdminManageRules.UsageUnbindZh);
                return;
            }
            t.AddString(WorldAdminCommandHost.Unbind(args.Args[1]));
        }

        private static void DdWorldPurge(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (args.Length < 3)
            {
                t.AddString(WorldAdminManageRules.UsagePurgeZh);
                return;
            }
            // 不可逆二次确认口径（对齐 AdminRemoteOps.IsIrreversible / AdminRemoteRules.CheckIncomingOnTarget
            // 的 ConfirmationMissing 语义）：命令末尾必须显式 confirm，缺 confirm 不落任何改动。
            if (!WorldAdminManageRules.IsConfirmToken(args.Args[args.Length - 1]))
            {
                t.AddString(WorldAdminManageRules.ConfirmRequiredZh);
                return;
            }
            string raw = args.Args[1] ?? "";
            bool byToken;
            string value;
            if (!WorldAdminManageRules.TryParsePurgeTarget(raw, out byToken, out value))
            {
                t.AddString(byToken ? WorldAdminManageRules.BatchTokenUsageZh : WorldAdminManageRules.UsagePurgeZh);
                return;
            }
            t.AddString(WorldAdminCommandHost.Purge(byToken, value));
        }

        // 2026-12-21（端内测试入口批）：dd_worldrebind <fromPlayerID> <toPlayerID> confirm —— 改绑/继承控制台入口。
        // 不可逆（旧档成长数据搬给目标空档，旧档删、旧绑定留痕、审计 world_rebind）；确认口径同 DdWorldPurge：
        // 命令末尾必须显式 confirm，缺 confirm 不落任何改动。回显直接透传 WorldProfileAdminHost.Rebind（不另造文案）。
        private static void DdWorldRebind(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (args.Length < 4)
            {
                t.AddString(WorldAdminManageRules.UsageRebindZh);
                return;
            }
            if (!WorldAdminManageRules.IsConfirmToken(args.Args[args.Length - 1]))
            {
                t.AddString(WorldAdminManageRules.ConfirmRebindRequiredZh);
                return;
            }
            t.AddString(WorldProfileAdminHost.Rebind(args.Args[1], args.Args[2], WorldAdminManageRules.ActorConsole));
        }

        // F-25（2026-12-20 小修批）：弓/弩「每发魂耗」回显与实际扣费同源——
        // W08 弩读「弩每次射击魂耗」，其它（弓）读「每次射击魂耗」；cfg 为空时回退 Core 默认值
        // （与 src/SkillSystem.cs 的 PatchBowSpirit 扣费口径逐字一致，禁再分叉）。
        private static float PerShotSpiritCost(SoulState soul)
        {
            if (soul != null && soul.SoulId == "W08")
            {
                return DouluoPlugin.CfgCrossbowSpiritCost != null
                    ? DouluoPlugin.CfgCrossbowSpiritCost.Value
                    : WeaponSpiritCostRules.DefaultCrossbowCost;
            }
            return DouluoPlugin.CfgBowSpiritCost != null
                ? DouluoPlugin.CfgBowSpiritCost.Value
                : WeaponSpiritCostRules.DefaultBowCost;
        }

        // ======================================================================================
        // 成长路线 B8（2026-12-23）：dd_growthroute —— 端内验证驱动口（注册行在 RegisterWorldAdminCommands 末行）
        //   · 分派/回显文案单源 Core GrowthRouteConsoleRules（离线 xUnit 直测）；本方法只做「读本地玩家 → 调
        //     GrowthRouteRuntime 正式写口 → 拼行」，不自己算路线规则、不直接摸世界档案 / 客机快照；
        //   · set 走「改草稿 → 保存」的 UI 同一写口：以当前路线为草稿改该槽 → TrySaveRoute（保存按钮同源）；
        //   · clear 逐槽 TryClearRouteSlot（跳过第 7 槽）；preset save|apply|clear 走运行时三写口；
        //   · 零新增 catch（Gate b 棘轮）；不在世界 / 未觉醒时给友好回显，绝不空引用；
        //   · 实现追加在本文件最尾（Gate b 12 锚之后）⇒ 既有行号锚零平移。
        // ======================================================================================

        private static void DdGrowthRoute(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            GrowthRouteConsoleCommand cmd = GrowthRouteConsoleRules.Parse(args.Args);
            if (cmd.Action == GrowthRouteConsoleAction.Invalid)
            {
                t.AddString(string.IsNullOrEmpty(cmd.ErrorZh) ? GrowthRouteConsoleRules.UsageZh : cmd.ErrorZh);
                return;
            }
            if (cmd.Action == GrowthRouteConsoleAction.Status)
            {
                DdGrowthRouteStatus(t);
                return;
            }
            if (cmd.Action == GrowthRouteConsoleAction.Open)
            {
                GrowthRoutePanel.OpenForConsole();
                t.AddString(GrowthRouteConsoleRules.FormatOpenResult(
                    GrowthRoutePanel.Instance != null,
                    GrowthRoutePanel.Instance != null && GrowthRoutePanel.Instance.ProbeShown));
                return;
            }

            var p = Player.m_localPlayer;
            if (p == null)
            {
                t.AddString(GrowthRouteConsoleRules.NotInWorldZh);
                return;
            }
            SoulState soul = SoulState.Ensure(p);

            if (cmd.Action == GrowthRouteConsoleAction.SetSlot)
            {
                // UI「改草稿 → 保存」同一路径：读当前路线当草稿 → 改该槽 → TrySaveRoute（「保存」按钮同源写口）。
                // 第 7 槽故意也写进草稿（槽数组有 7 号位）⇒ 交给 TrySaveRoute 自己回「不可排入路线」那句人话。
                GrowthRouteState cur = GrowthRouteRuntime.CurrentRoute(soul);
                string[] draft = GrowthRouteRules.CreateEmptySlotArray();
                for (int i = 1; i <= GrowthRouteRules.SlotCount; i++)
                    GrowthRouteRules.SetSlot(draft, i, GrowthRouteRules.GetSlot(cur.Slots, i));
                draft[cmd.Slot] = cmd.SkillId ?? "";
                string message;
                bool ok = GrowthRouteRuntime.TrySaveRoute(soul, draft, out message);
                GrowthRouteState after = GrowthRouteRuntime.CurrentRoute(soul);
                t.AddString(GrowthRouteConsoleRules.DescribeSetResult(
                    cmd.Slot, cmd.SkillId ?? "", GrowthRouteRules.GetSlot(after.Slots, cmd.Slot), ok, message));
                t.AddString(GrowthRouteConsoleRules.FormatRouteWire(GrowthRouteRuntime.CurrentRouteWire()));
                return;
            }
            if (cmd.Action == GrowthRouteConsoleAction.ClearRoute)
            {
                int okCount = 0;
                int failCount = 0;
                string firstFailure = "";
                for (int slot = 1; slot <= GrowthRouteRules.SlotCount; slot++)
                {
                    if (slot == GrowthRouteRules.TrueBodySlot) continue;
                    string message;
                    if (GrowthRouteRuntime.TryClearRouteSlot(soul, slot, out message)) okCount++;
                    else { failCount++; if (firstFailure.Length == 0) firstFailure = message ?? ""; }
                }
                t.AddString(GrowthRouteConsoleRules.FormatClearResult(okCount, failCount, firstFailure));
                t.AddString(GrowthRouteConsoleRules.FormatRouteWire(GrowthRouteRuntime.CurrentRouteWire()));
                return;
            }
            if (cmd.Action == GrowthRouteConsoleAction.PresetSave)
            {
                string message;
                bool ok = GrowthRouteRuntime.TrySaveCurrentRouteAsPreset(soul, cmd.PresetIndex, out message);
                t.AddString(GrowthRouteConsoleRules.FormatPresetResult("preset save", cmd.PresetIndex, ok, message));
                return;
            }
            if (cmd.Action == GrowthRouteConsoleAction.PresetApply)
            {
                string message;
                bool ok = GrowthRouteRuntime.TryApplyPreset(soul, cmd.PresetIndex, out message);
                t.AddString(GrowthRouteConsoleRules.FormatPresetResult("preset apply", cmd.PresetIndex, ok, message));
                t.AddString(GrowthRouteConsoleRules.FormatRouteWire(GrowthRouteRuntime.CurrentRouteWire()));
                return;
            }
            if (cmd.Action == GrowthRouteConsoleAction.PresetClear)
            {
                string message;
                bool ok = GrowthRouteRuntime.TryClearPreset(soul, cmd.PresetIndex, out message);
                t.AddString(GrowthRouteConsoleRules.FormatPresetResult("preset clear", cmd.PresetIndex, ok, message));
                return;
            }
            t.AddString(GrowthRouteConsoleRules.UsageZh);
        }

        // dd_growthroute 无参：只读状态（不写任何东西）。不在世界/未觉醒也能打（wuhun=(无)、预设照列）。
        private static void DdGrowthRouteStatus(Terminal t)
        {
            var p = Player.m_localPlayer;
            var st = new GrowthRouteConsoleStatus();
            st.HasPlayer = p != null;
            SoulState soul = p != null ? SoulState.Ensure(p) : null;
            st.Awakened = soul != null && soul.IsAwakened;
            st.WuhunId = st.Awakened ? (soul.SoulId ?? "") : "";
            if (st.Awakened)
            {
                GrowthRouteState route = GrowthRouteRuntime.CurrentRoute(soul);
                for (int i = 1; i <= GrowthRouteRules.SlotCount; i++)
                    GrowthRouteRules.SetSlot(st.Slots, i, GrowthRouteRules.GetSlot(route.Slots, i));
                st.CurrentPresetIndex = GrowthRouteRuntime.CurrentPresetIndex(soul);
            }
            for (int i = 1; i <= GrowthRouteRules.MaxPresets; i++)
                st.Presets[i] = GrowthRouteRuntime.PresetAt(soul, i);
            st.HasClientSnapshot = GrowthRouteRuntime.HasClientSnapshot;
            List<string> lines = GrowthRouteConsoleRules.FormatStatus(st, GrowthRouteConsoleSkillName);
            for (int i = 0; i < lines.Count; i++) t.AddString(lines[i]);
        }

        // 只读名字回查（与 SkillForgePanel.ResolveGrowthRouteSkillName 的轻量路径同源：定义快照零 IO；未命中回空）。
        private static string GrowthRouteConsoleSkillName(string skillId)
        {
            SkillDefV3 def;
            if (SkillSystem.TryGetDefSnapshot(skillId, out def) && def != null) return def.Name ?? "";
            return "";
        }

        // ============================================================================================
        // forge-audit 端内验证驱动口（2026-12-28）：dd_auditlist / dd_auditdetail（只读）+
        //   dd_auditapprove / dd_auditreject（管理，服主审核）。
        //   · 全部走 SkillAuditQueueRuntime 本地直调（host/单人 = admin），不碰 RPC（审核动作走既有治理闸写口）；
        //   · 回显「拒绝」状态用 ×（U+00D7），禁 ✗（U+2717 被 D20 字形锁禁）；
        //   · 零新增 catch（Gate b 棘轮）；实现追加在本文件最尾（Gate b 12 锚之后）⇒ 既有行号锚零平移。
        // ============================================================================================

        private static void DdAuditList(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            List<AuditListItem> items = SkillAuditQueueRuntime.ListVisibleLocal();
            if (items == null || items.Count == 0)
            {
                t.AddString("dd: 审核队列为空（或队列未就绪）");
                return;
            }
            int pending = 0;
            int approved = 0;
            int rejected = 0;
            for (int i = 0; i < items.Count; i++)
            {
                AuditListItem it = items[i];
                if (it == null) continue;
                string status = AuditStatusZh(it);
                if (!it.IsReviewed) pending++;
                else if (string.Equals(it.Result, SkillAuditQueueRules.ResultApproved, StringComparison.Ordinal)) approved++;
                else rejected++;
                string time = SkillAuditQueueRules.FormatUnixTime(it.IsReviewed ? it.ReviewUnix : it.SubmitUnix);
                string reason = (it.IsReviewed && string.Equals(it.Result, SkillAuditQueueRules.ResultRejected, StringComparison.Ordinal) && !string.IsNullOrEmpty(it.Reason))
                    ? " 原因=" + it.Reason : "";
                t.AddString("dd: [" + status + "] " + it.Name + " (" + it.SkillId + ") 提交者=" + it.SubmitterName + " 时间=" + time + reason);
            }
            t.AddString("dd: 共 " + items.Count + " 条（待审 " + pending + " / 通过 " + approved + " / 拒绝 " + rejected + "）");
        }

        private static void DdAuditDetail(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (args.Length < 2)
            {
                t.AddString("dd: 用法 dd_auditdetail <skillId>");
                return;
            }
            string skillId = (args.Args[1] ?? "").Trim();
            AuditListItem item;
            SkillDefV3 def;
            string status;
            if (!SkillAuditQueueRuntime.TryGetDetailLocal(skillId, out item, out def, out status))
            {
                t.AddString("dd: 队列中没有技能 " + skillId);
                return;
            }
            t.AddString("dd: 状态=" + AuditStatusZh(item));
            if (item != null)
            {
                t.AddString("dd: 技能=" + item.Name + " (" + item.SkillId + ")");
                t.AddString("dd: 提交者=" + item.SubmitterName + " 提交时间=" + SkillAuditQueueRules.FormatUnixTime(item.SubmitUnix));
                if (item.IsReviewed)
                {
                    t.AddString("dd: 审核人=" + item.ReviewerName + " 审核时间=" + SkillAuditQueueRules.FormatUnixTime(item.ReviewUnix));
                    t.AddString("dd: 全服共享=" + (item.Shared ? "是" : "否"));
                    if (string.Equals(item.Result, SkillAuditQueueRules.ResultRejected, StringComparison.Ordinal))
                        t.AddString("dd: 拒绝原因=" + (string.IsNullOrEmpty(item.Reason) ? "(无)" : item.Reason));
                }
            }
            if (def != null)
            {
                t.AddString("dd: [定义] 名称=" + def.Name + " 类型=" + def.Kind + " 武魂=" + def.WuhunId + " 流派=" + def.School);
                t.AddString("dd: [定义] 目标=" + def.Targeting + " 投送=" + def.Delivery + " CD=" + def.Cd.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "s 充能=" + def.Charges);
                t.AddString("dd: [定义] 魂力=" + def.CostSpirit.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " 体力=" + def.CostStamina.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " 生命=" + def.CostHp.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
                t.AddString("dd: [定义] 启用=" + (def.Enabled ? "是" : "否") + " 归属=" + (string.IsNullOrEmpty(def.OwnerId) ? "(全服共享)" : def.OwnerId) + " 作者=" + def.Author);
            }
            else
            {
                t.AddString("dd: 已审条目不含定义体（定义已移出待审队列）");
            }
        }

        private static void DdAuditApprove(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (args.Length < 3)
            {
                t.AddString("dd: 用法 dd_auditapprove <skillId> <true|false|1|0>");
                return;
            }
            string skillId = (args.Args[1] ?? "").Trim();
            bool shared;
            if (!TryParseSharedFlag(args.Args[2], out shared))
            {
                t.AddString("dd: shared 必须是 true/false/1/0");
                return;
            }
            string reasonZh;
            bool ok = SkillAuditQueueRuntime.TryApproveLocal(skillId, shared, out reasonZh);
            t.AddString(ok
                ? "dd: 审核通过 ✓ " + skillId + "（全服共享=" + (shared ? "是" : "否") + "）"
                : "dd: 审核通过失败 × " + (string.IsNullOrEmpty(reasonZh) ? "(未知原因)" : reasonZh));
        }

        private static void DdAuditReject(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            if (args.Length < 3)
            {
                t.AddString("dd: 用法 dd_auditreject <skillId> <reason>");
                return;
            }
            string skillId = (args.Args[1] ?? "").Trim();
            string reason;
            if (args.Length <= 3)
            {
                reason = (args.Args[2] ?? "").Trim();
            }
            else
            {
                var sb = new StringBuilder();
                for (int i = 2; i < args.Length; i++)
                {
                    if (i > 2) sb.Append(' ');
                    sb.Append(args.Args[i] ?? "");
                }
                reason = sb.ToString().Trim();
            }
            string reasonZh;
            bool ok = SkillAuditQueueRuntime.TryRejectLocal(skillId, reason, out reasonZh);
            t.AddString(ok
                ? "dd: 审核拒绝 ✓ " + skillId
                : "dd: 审核拒绝失败 × " + (string.IsNullOrEmpty(reasonZh) ? "(未知原因)" : reasonZh));
        }

        // 状态文案单源：待审 / ✓通过 / ×拒绝（× 为 U+00D7；✗ U+2717 被字形锁禁）。
        private static string AuditStatusZh(AuditListItem item)
        {
            if (item == null) return "缺失";
            if (!item.IsReviewed) return "待审";
            if (string.Equals(item.Result, SkillAuditQueueRules.ResultApproved, StringComparison.Ordinal)) return "✓通过";
            if (string.Equals(item.Result, SkillAuditQueueRules.ResultRejected, StringComparison.Ordinal)) return "×拒绝";
            return "未知";
        }

        // 解析审核「全服共享」旗：true/1 真，false/0 假，其余非法。
        private static bool TryParseSharedFlag(string text, out bool shared)
        {
            shared = false;
            if (string.IsNullOrEmpty(text)) return false;
            string s = text.Trim();
            if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase) || s == "1") { shared = true; return true; }
            if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase) || s == "0") { shared = false; return true; }
            return false;
        }

    }
}
