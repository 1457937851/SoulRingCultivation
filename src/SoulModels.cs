namespace DouluoDalu
{
    public static partial class SoulModels
    {
        // 随机基础模型：所有模型等概率
        public static int RollModelTier(string soulId)
        {
            return RollModelTier(soulId, count => UnityEngine.Random.Range(0, count));
        }

        // 当前档位 = 觉醒时确定的基础模型（不随等级变化）
        public static int EffectiveTier(SoulState soul)
        {
            if (soul == null) return 0;
            return EffectiveTier(soul.SoulId, soul.ModelTier);
        }

        public static string CurrentName(SoulState soul)
        {
            if (soul == null) return "";
            return ResolveSoulName(soul.SoulId, soul.SoulCategory, soul.ModelTier, "未觉醒");
        }
    }
}
