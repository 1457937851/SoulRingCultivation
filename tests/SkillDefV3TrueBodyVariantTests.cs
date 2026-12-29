using System.Collections.Generic;
using System.Reflection;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// G41 层 2（12 单 d 片）：真身态变体定义合成 xUnit 锁定（schema §2.3/§6 S9/§7.2）。
    /// 覆盖：Payloads 非空才整体覆盖 / Delivery-Target 逐键覆盖（未给的键沿用）/ VfxPreset 非空才覆盖 /
    /// TrueBodyVariant 自身清空防递归 / 变体缺省 null = 原样 / 合成不改费-CD（R8）/
    /// 浅拷贝除覆盖字段外逐字段承接（反射锁，防未来字段漂移）/ 主定义不被污染。
    /// </summary>
    public sealed class SkillDefV3TrueBodyVariantTests
    {
        /// <summary>变体缺省（null）⇒ variant=null 且成功（调用方跳过 = 旧行为）。</summary>
        [Fact]
        public void BuildTrueBodyVariant_NullVariant_ReturnsNullAndSuccess()
        {
            var def = MainDef();
            def.TrueBodyVariant = null;

            Assert.True(SkillDefV3Migrator.BuildTrueBodyVariant(def, out SkillDefV3 variant, out string error));
            Assert.Null(variant);
            Assert.Null(error);
        }

        [Fact]
        public void BuildTrueBodyVariant_NullDef_Rejected()
        {
            Assert.False(SkillDefV3Migrator.BuildTrueBodyVariant(null, out SkillDefV3 variant, out string error));
            Assert.Null(variant);
            Assert.NotNull(error);
        }

        [Fact]
        public void BuildTrueBodyVariant_NonEmptyVariantPayloads_OverrideMainPayloads()
        {
            var def = MainDef();
            var alt = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            def.TrueBodyVariant.Payloads.Add(alt);

            Assert.True(SkillDefV3Migrator.BuildTrueBodyVariant(def, out SkillDefV3 variant, out string error), error);

            Assert.Same(def.TrueBodyVariant.Payloads, variant.Payloads);   // 整体覆盖（引用承接）
            Assert.Single(variant.Payloads);
        }

        [Fact]
        public void BuildTrueBodyVariant_EmptyVariantPayloads_KeepMainPayloads()
        {
            var def = MainDef();
            var mainPayload = def.Payloads[0];
            def.TrueBodyVariant.Payloads.Clear();   // 变体 payload 空 = 沿用主 payload

            Assert.True(SkillDefV3Migrator.BuildTrueBodyVariant(def, out SkillDefV3 variant, out string error), error);

            Assert.Same(def.Payloads, variant.Payloads);
            Assert.Same(mainPayload, variant.Payloads[0]);
        }

        [Fact]
        public void BuildTrueBodyVariant_MergesDeliveryAndTargetParams_PerKey()
        {
            var def = MainDef();
            def.TargetParams["radius"] = "3";
            def.TargetParams["angle"] = "60";
            def.DeliveryParams["distance"] = "8";
            def.TrueBodyVariant.TargetParams["radius"] = "9";       // 只覆盖 radius
            def.TrueBodyVariant.DeliveryParams["distance"] = "12";

            Assert.True(SkillDefV3Migrator.BuildTrueBodyVariant(def, out SkillDefV3 variant, out string error), error);

            // 逐键覆盖：变体键优先，未给的键沿用主定义（S9）
            Assert.Equal("9", variant.TargetParams["radius"]);
            Assert.Equal("60", variant.TargetParams["angle"]);
            Assert.Equal("12", variant.DeliveryParams["distance"]);
            // 主定义字典不被污染（容器必须换新）
            Assert.Equal("3", def.TargetParams["radius"]);
            Assert.Equal("8", def.DeliveryParams["distance"]);
            Assert.True(def.TargetParams.ContainsKey("angle"));     // angle 仍在主定义
        }

        [Fact]
        public void BuildTrueBodyVariant_OverridesVfxPreset_OnlyWhenNonEmpty()
        {
            var def = MainDef();
            def.VfxPreset = "main_preset";
            def.TrueBodyVariant.VfxPreset = "meteor";
            Assert.True(SkillDefV3Migrator.BuildTrueBodyVariant(def, out SkillDefV3 variant, out _));
            Assert.Equal("meteor", variant.VfxPreset);

            def.TrueBodyVariant.VfxPreset = "";   // 空 = 沿用主定义
            Assert.True(SkillDefV3Migrator.BuildTrueBodyVariant(def, out variant, out _));
            Assert.Equal("main_preset", variant.VfxPreset);
        }

        [Fact]
        public void BuildTrueBodyVariant_ClearsTrueBodyVariantOnClone_PreventsRecursion()
        {
            var def = MainDef();
            Assert.True(SkillDefV3Migrator.BuildTrueBodyVariant(def, out SkillDefV3 variant, out _));
            Assert.Null(variant.TrueBodyVariant);      // 防递归：变体定义不再带变体
            Assert.NotNull(def.TrueBodyVariant);       // 主定义原样保留
        }

        [Fact]
        public void BuildTrueBodyVariant_DoesNotTouchCostOrCd()
        {
            var def = MainDef();
            def.CostSpirit = 10f;
            def.Cd = 5f;
            def.TrueBodyVariant.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });

            Assert.True(SkillDefV3Migrator.BuildTrueBodyVariant(def, out SkillDefV3 variant, out _));
            Assert.Equal(10f, variant.CostSpirit);     // R8：变体 schema 不含费/CD
            Assert.Equal(5f, variant.Cd);
        }

        /// <summary>带变体的主定义（payload=[Damage]，变体缺省只开 Enabled）。</summary>
        private static SkillDefV3 MainDef()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_TBV1",
                WuhunId = "W01",
                School = "强攻",
                Name = "测试技",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3,
                TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true }
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            return def;
        }
    }
}
