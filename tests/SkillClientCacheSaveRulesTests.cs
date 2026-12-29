using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // B7（mp-world-store spec §7.3 / P7 后半 / D10）：客机「保存到本地」纯判据与人话单源直测。
    // 语义：权限=未撞本地库同 id；人话=撞 id 必须说清「拒绝覆盖 + 请改名」（禁覆盖，防静默毁玩家作品）。
    public sealed class SkillClientCacheSaveRulesTests
    {
        [Fact]
        public void CanSaveToLocal_NoCollision_Allows()
        {
            string reject;
            Assert.True(SkillClientCacheSaveRules.CanSaveToLocal("dd_custom_flame_slash_aaaaaaaa", false, out reject));
            Assert.Equal("", reject);
        }

        [Fact]
        public void CanSaveToLocal_Collision_RejectsWithRenamePrompt()
        {
            string reject;
            Assert.False(SkillClientCacheSaveRules.CanSaveToLocal("dd_custom_wanjiangui", true, out reject));
            Assert.Contains("dd_custom_wanjiangui", reject);
            Assert.Contains("改名", reject);          // P7 核心要求：提示改名
            Assert.Contains("拒绝", reject);          // 明确拒绝（不是静默跳过）
            Assert.Contains("覆盖", reject);          // 明确禁覆盖
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void CanSaveToLocal_EmptyId_Rejects(string skillId)
        {
            string reject;
            Assert.False(SkillClientCacheSaveRules.CanSaveToLocal(skillId, false, out reject));
            Assert.Equal(SkillClientCacheSaveRules.EmptyIdRejectZh, reject);
            Assert.Contains("skill_id", reject);
        }

        [Fact]
        public void CollisionDecision_DiscriminatingPair_SameIdDifferentLocalState()
        {
            // 判别对：同一条 id，本地库没有 ⇒ 放行；本地库已有 ⇒ 拒绝。两者不得同时放行（禁覆盖）。
            const string id = "dd_custom_oldstyle_id";
            string reject;
            bool allowedWhenAbsent = SkillClientCacheSaveRules.CanSaveToLocal(id, false, out reject);
            bool allowedWhenPresent = SkillClientCacheSaveRules.CanSaveToLocal(id, true, out reject);
            Assert.True(allowedWhenAbsent);
            Assert.False(allowedWhenPresent);
            Assert.NotEqual("", reject);
        }

        [Fact]
        public void HumanTexts_Locked_KeyBeats()
        {
            Assert.Equal("保存到本地", SkillClientCacheSaveRules.ActionZh);
            Assert.Contains("{0}", SkillClientCacheSaveRules.CollisionRejectZhFormat);
            Assert.Contains("改名", SkillClientCacheSaveRules.CollisionRejectZhFormat);
            Assert.Contains("拒绝", SkillClientCacheSaveRules.CollisionRejectZhFormat);
            Assert.Contains("{0}", SkillClientCacheSaveRules.SavedZhFormat);
            Assert.Contains("单机", SkillClientCacheSaveRules.SavedZhFormat);
            Assert.Contains("缓存", SkillClientCacheSaveRules.NotInCacheRejectZh);
            Assert.Contains("失败", SkillClientCacheSaveRules.SaveFailedZh);
        }

        [Fact]
        public void SavedZh_ContainsSkillId()
        {
            string msg = SkillClientCacheSaveRules.SavedZh("dd_custom_demo_k3f9x2ab");
            Assert.Contains("dd_custom_demo_k3f9x2ab", msg);
            Assert.Contains("已保存到本地定义库", msg);
        }

        [Fact]
        public void OriginRules_SaveToLocalButton_Matrix()
        {
            Assert.True(SkillTemplateOriginRules.ShowsSaveToLocalButton(SkillTemplateOrigin.Server, true));
            Assert.False(SkillTemplateOriginRules.ShowsSaveToLocalButton(SkillTemplateOrigin.Server, false));
            Assert.False(SkillTemplateOriginRules.ShowsSaveToLocalButton(SkillTemplateOrigin.Local, true));
            Assert.False(SkillTemplateOriginRules.ShowsSaveToLocalButton(SkillTemplateOrigin.Builtin, true));
            Assert.Equal("下载到本地", SkillTemplateOriginRules.SaveToLocalButtonLabel);
        }

        [Fact]
        public void ClientCacheDefinitions_CopiesList_WithoutTouchingSource()
        {
            var d1 = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "dd_custom_a" };
            var d2 = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "dd_custom_b" };
            var source = new List<SkillDefV3> { d1, d2 };
            List<SkillDefV3> copy = SkillRegistryPlayRules.ClientCacheDefinitions(source);
            Assert.Equal(2, copy.Count);
            Assert.Same(d1, copy[0]);
            Assert.Same(d2, copy[1]);
            copy.Clear();
            Assert.Equal(2, source.Count);            // 改返回列表不动缓存源
        }

        [Fact]
        public void ClientCacheDefinitions_Null_ReturnsEmpty()
        {
            Assert.Empty(SkillRegistryPlayRules.ClientCacheDefinitions(null));
        }
    }
}
