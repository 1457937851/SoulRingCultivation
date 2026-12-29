using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    [Collection("ModalStack")]
    public sealed class UiModalStackTests : IDisposable
    {
        public UiModalStackTests()
        {
            UiModalStack.Clear();
        }

        public void Dispose()
        {
            UiModalStack.Clear();
        }

        [Fact]
        public void MultipleModals_DoNotClobberEachOther_WhenClosingOne()
        {
            Assert.False(UiModalStack.IsAnyOpen);
            Assert.Equal(0, UiModalStack.Count);

            UiModalStack.Open("AwakenPanel");
            UiModalStack.Open("BoneModal");
            UiModalStack.Open("UpgradeAlertModal");

            Assert.True(UiModalStack.IsAnyOpen);
            Assert.Equal(3, UiModalStack.Count);
            Assert.True(UiModalStack.IsOpen("UpgradeAlertModal"));

            UiModalStack.Close("AwakenPanel");
            Assert.True(UiModalStack.IsAnyOpen);
            Assert.Equal(2, UiModalStack.Count);

            UiModalStack.Close("BoneModal");
            Assert.True(UiModalStack.IsAnyOpen);
            Assert.Equal(1, UiModalStack.Count);

            UiModalStack.Close("UpgradeAlertModal");
            Assert.False(UiModalStack.IsAnyOpen);
            Assert.Equal(0, UiModalStack.Count);
        }

        [Fact]
        public void OpenAndClose_AreIdempotent_AndClearRemovesAll()
        {
            UiModalStack.Open("AlertModal");
            UiModalStack.Open("AlertModal");
            Assert.Equal(1, UiModalStack.Count);

            UiModalStack.Close("NonExistent");
            Assert.Equal(1, UiModalStack.Count);

            UiModalStack.Open("BoneModal");
            UiModalStack.Clear();
            Assert.False(UiModalStack.IsAnyOpen);
            Assert.Equal(0, UiModalStack.Count);
        }

        // ---------- 有序栈（工单 01 切片 A） ----------

        [Fact]
        public void OpenOrder_IsPushOrderSnapshot_AndTopIsLastOpened()
        {
            UiModalStack.Open("AwakenPanel");
            UiModalStack.Open("BoneModal");
            UiModalStack.Open("UpgradeAlertModal");

            Assert.Equal(new[] { "AwakenPanel", "BoneModal", "UpgradeAlertModal" }, UiModalStack.OpenOrder);
            Assert.Equal("UpgradeAlertModal", UiModalStack.TopModalId);
        }

        [Fact]
        public void TopModalId_IsNull_WhenStackEmpty()
        {
            Assert.Null(UiModalStack.TopModalId);
            Assert.Empty(UiModalStack.OpenOrder);
        }

        [Fact]
        public void ReopenExistingModal_MovesItToTop_WithoutDuplicates()
        {
            UiModalStack.Open("AwakenPanel");
            UiModalStack.Open("BoneModal");
            UiModalStack.Open("UpgradeAlertModal");
            UiModalStack.Open("AwakenPanel");

            Assert.Equal(3, UiModalStack.Count);
            Assert.Equal(new[] { "BoneModal", "UpgradeAlertModal", "AwakenPanel" }, UiModalStack.OpenOrder);
            Assert.Equal("AwakenPanel", UiModalStack.TopModalId);
        }

        [Fact]
        public void CloseTop_RemovesOnlyTop_InLifoOrder()
        {
            UiModalStack.Open("AwakenPanel");
            UiModalStack.Open("BoneModal");
            UiModalStack.Open("UpgradeAlertModal");

            Assert.True(UiModalStack.CloseTop());
            Assert.Equal(new[] { "AwakenPanel", "BoneModal" }, UiModalStack.OpenOrder);
            Assert.Equal("BoneModal", UiModalStack.TopModalId);

            Assert.True(UiModalStack.CloseTop());
            Assert.Equal(1, UiModalStack.Count);
            Assert.Equal("AwakenPanel", UiModalStack.TopModalId);

            Assert.True(UiModalStack.CloseTop());
            Assert.False(UiModalStack.IsAnyOpen);

            // 栈空时无操作、返回 false
            Assert.False(UiModalStack.CloseTop());
        }

        [Fact]
        public void TryCloseTopOnEscape_ReturnsFalseOnEmpty_TrueAfterClosingTopOnly()
        {
            // 栈空：不拦截
            Assert.False(UiModalStack.TryCloseTopOnEscape());

            UiModalStack.Open("AwakenPanel");
            UiModalStack.Open("BoneModal");

            // 非空：只关栈顶并返回 true
            Assert.True(UiModalStack.TryCloseTopOnEscape());
            Assert.True(UiModalStack.IsOpen("AwakenPanel"));
            Assert.False(UiModalStack.IsOpen("BoneModal"));

            Assert.True(UiModalStack.TryCloseTopOnEscape());
            Assert.False(UiModalStack.TryCloseTopOnEscape());
        }

        // ---------- 关闭回调（工单 01 切片 A） ----------

        [Fact]
        public void CloseAction_RunsExactlyOnce_WhenTopClosedViaCloseTop()
        {
            int fired = 0;
            UiModalStack.Open("AlertModal", () => fired++);

            Assert.True(UiModalStack.CloseTop());
            Assert.Equal(1, fired);

            Assert.False(UiModalStack.CloseTop());
            Assert.Equal(1, fired);
        }

        [Fact]
        public void CloseAction_FiresOnClose_AndNotAgainOnRepeatedClose()
        {
            int fired = 0;
            UiModalStack.Open("AlertModal", () => fired++);

            UiModalStack.Close("AlertModal");
            Assert.Equal(1, fired);

            UiModalStack.Close("AlertModal");
            Assert.Equal(1, fired);
        }

        [Fact]
        public void ClosingLowerModal_FiresItsAction_AndPreservesRemainingOrder()
        {
            int fired = 0;
            UiModalStack.Open("AwakenPanel", () => fired++);
            UiModalStack.Open("BoneModal");

            UiModalStack.Close("AwakenPanel");
            Assert.Equal(1, fired);
            Assert.Equal(new[] { "BoneModal" }, UiModalStack.OpenOrder);
            Assert.Equal("BoneModal", UiModalStack.TopModalId);
        }

        [Fact]
        public void ReopenWithAction_ReplacesPreviousAction()
        {
            int first = 0;
            int second = 0;
            UiModalStack.Open("AlertModal", () => first++);
            UiModalStack.Open("AlertModal", () => second++);

            UiModalStack.CloseTop();

            Assert.Equal(0, first);
            Assert.Equal(1, second);
        }

        [Fact]
        public void OpenWithoutAction_KeepsPreviouslyRegisteredAction()
        {
            int fired = 0;
            UiModalStack.RegisterCloseAction("AlertModal", () => fired++);
            UiModalStack.Open("AlertModal");

            UiModalStack.CloseTop();
            Assert.Equal(1, fired);
        }

        [Fact]
        public void RegisterCloseAction_WithNull_UnregistersWithoutThrowing()
        {
            int fired = 0;
            UiModalStack.RegisterCloseAction("AlertModal", () => fired++);
            UiModalStack.RegisterCloseAction("AlertModal", null);
            UiModalStack.Open("AlertModal");

            UiModalStack.CloseTop();
            Assert.Equal(0, fired);
        }

        [Fact]
        public void Clear_DoesNotInvokeCloseActions()
        {
            int firedA = 0;
            int firedB = 0;
            UiModalStack.Open("AwakenPanel", () => firedA++);
            UiModalStack.Open("BoneModal", () => firedB++);

            UiModalStack.Clear();

            Assert.Equal(0, firedA);
            Assert.Equal(0, firedB);
            Assert.False(UiModalStack.IsAnyOpen);
        }

        [Fact]
        public void CloseUnknownId_DoesNotFireAnyAction()
        {
            int fired = 0;
            UiModalStack.Open("AlertModal", () => fired++);

            UiModalStack.Close("NoSuchModal");

            Assert.Equal(0, fired);
            Assert.Equal(1, UiModalStack.Count);
        }

        // ---------- 齿轮r4：面板隐藏走 Close 出栈（防背包隐藏后栈泄漏） ----------

        [Fact]
        public void PhantomChoice_HideViaClose_ClearsStackEntry_AndIsIdempotent()
        {
            // HideIfOpen 语义 = Close（隐藏 + 出栈）：背包隐藏/断线两路共用；
            // 面板未打开时（栈无 PhantomChoice）重复调用幂等、不泄漏、不重复触发回调。
            int fired = 0;
            UiModalStack.Open("PhantomChoice", () => fired++);
            Assert.True(UiModalStack.IsOpen("PhantomChoice"));

            UiModalStack.Close("PhantomChoice");   // 背包隐藏 → HideIfOpen → Close
            Assert.False(UiModalStack.IsOpen("PhantomChoice"));
            Assert.Equal(1, fired);

            UiModalStack.Close("PhantomChoice");   // 面板未打开时重复隐藏：幂等
            Assert.Equal(1, fired);
            Assert.False(UiModalStack.IsAnyOpen);
        }
    }
}
