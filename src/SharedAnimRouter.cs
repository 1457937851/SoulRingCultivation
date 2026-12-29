using System;

namespace DouluoDalu
{
    // ================================================================================================
    // M8-22 试播/试放动画路由单源：预览克隆存活则打克隆体 Animator（真玩家零接触），否则回落
    // AnimBrowser.PlayOnPlayer 打真玩家。改接点：PresentationResourcePicker.OnRowClicked（试播）、
    // PresentationTuningPanel.OnPreviewAnim（演出编排试播）、SkillForgePanel.OnTrial（试放 cast 动作）。
    // 路由判定契约在 ForgePreviewRules.RouteAnim（纯核心，xUnit 锁定）。
    // ================================================================================================
    public static class SharedAnimRouter
    {
        /// <summary>当前活跃预览装配（SkillForgePanel 打开时挂、关闭时置空）。</summary>
        public static PreviewCloneRig ActiveRig;

        /// <summary>
        /// 播放动作参数名（trigger/bool 自判，禁猜名）：预览克隆存活且能播 → 打克隆；否则回落真玩家。
        /// </summary>
        public static void Play(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            var rig = ActiveRig;
            ForgeAnimRoute route = ForgePreviewRules.RouteAnim(rig != null && rig.IsRoutableAnim);
            if (route == ForgeAnimRoute.Clone && rig.PlayOnClone(name))
            {
                DouluoPlugin.Log.LogInfo("[SkillForge] preview anim -> clone: " + name);
                return;
            }
            // 27b A3（根因②③）：试放抑制态禁止回落真玩家——克隆缺失/无 controller/参数不存在时也不打本体；
            // 试播（非抑制态）仍保留回落真玩家的退化演示。回落判定纯逻辑在 ForgePreviewRules.ShouldFallbackToPlayer。
            if (ForgePreviewRules.ShouldFallbackToPlayer(SkillChoreography.SuppressCasterAnim))
            {
                AnimBrowser.PlayOnPlayer(name, out string _);
            }
        }
    }
}
