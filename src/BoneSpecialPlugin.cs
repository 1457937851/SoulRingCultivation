namespace DouluoDalu
{
    public static partial class BoneSpecial
    {
        public static string Roll(string monsterName, int year)
        {
            return Roll(monsterName, year, count => UnityEngine.Random.Range(0, count));
        }
    }
}
