using System;

namespace DouluoDalu
{
    // 延迟怪物年份初始化（DdMonsterInit）的纯判定规则
    // 纯 netstandard2.1：不引用 UnityEngine / BepInEx / Harmony / Jotunn，供离线 xUnit 锁定行为。
    //
    // 背景：联机客机（非 ZDO owner）在 Character.Awake 时常常还读不到 dd_year，
    // MonsterYear.EnsureInfo 返回 null。旧版直接把这次失败当成「这只怪没有年份」，
    // 于是客机端怪物永远没有年份、血上限也不放大（Bug #13）。
    // 现在改为：Awake 失败且身上有 ZNetView 的怪物挂一个一次性 DdMonsterInit 重试组件。
    public static class MonsterInitRules
    {
        // 重试窗口：按 Time.deltaTime 累计的真实秒数（旧版注释里的「10 秒」必须真的是 10 秒，不是 10 帧）
        public const float RetryWindowSeconds = 10f;

        // 还需要继续重试吗？已初始化成功、或重试窗口用尽 => 不再重试（组件自我销毁）
        public static bool ShouldKeepRetrying(float elapsedSeconds, bool infoReady)
        {
            if (infoReady) return false;
            return elapsedSeconds < RetryWindowSeconds;
        }

        // Awake 时是否需要挂延迟初始化组件：
        // 只有「EnsureInfo 返回 null（年份没就绪）」且「身上有 ZNetView（真实联网实体）」才值得挂
        public static bool ShouldAttachDelayedInit(bool infoMissing, bool hasNetView, bool alreadyAttached)
        {
            if (alreadyAttached) return false;
            if (!hasNetView) return false;
            return infoMissing;
        }

        // 延迟赋年成功后必须把当前血量同步到新的上限：
        // Awake 路径（PatchCharacterAwake）成功后就是 SetHealth(GetMaxHealth())，
        // 延迟路径若不补这一步，怪物会出现「血上限涨了、当前血还是旧值」的 Bug。
        public static bool ShouldSyncHealthOnInit(int year)
        {
            return year > 0;
        }
    }
}
