using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 觉醒面板输入链路修复（D-1/D-2/D-3/D-5）：
    // ① 键位路由真值表下沉 Core（AwakenPanelKeyRules.Map），确认期不再屏蔽键盘 →
    //    【确认洗练】/【取消】/【确认收起】三条只有鼠标通道的回调补上键盘通道；
    // ② 源码锁（tests 工程不引用宿主 DLL，只能读源码）：Update 真的消费 Map、确认期无条件 return 已消失、
    //    Show 调 EnsureEventSystem、层序走 PhantomChoiceSorting.Raise + 回退 501、探测命令注册口径。
    //
    // 期望值一律用显式真值表写死在测试里（不复算实现公式），避免「测试照抄实现」的假绿。
    [Collection("StaticRuntimeState")]
    public sealed class AwakenPanelKeyRulesTests
    {
        // ---------- 1. 真值表：view × confirmPending × key 全组合 ----------

        // 只列「有动作」的单元；其余全部必须 None（含确认期屏蔽 1/2/3/4）。
        // 共 3 view × 2 pending × 11 key = 66 格，其中 22 格有动作：
        //   未挂起 NotAwakened 1/2/3 → 选中该卡并弹二次确认（3）· Awakened 4 → 洗练（1）
        //   · Result 回车/小键盘回车/5 → 收起（3）
        //   确认挂起（任何视图，共 3 view）：5/回车/小键盘回车 → 确认（9）· 6/退格 → 取消（6）
        // 注（2026-12-08 奖池卡可点化）：列 1/2/3 的语义由「直接觉醒」改为「选中该卡 + 弹确认」，
        // 因此动作名定为 SelectCard0/1/2（名字即行为）；真值表形状（66 格 / 22 非 None）不变。
        private static readonly TableRow[] NonNoneRows = new TableRow[]
        {
            new TableRow(AwakenPanelKeyRules.View.NotAwakened, false, AwakenPanelKeyRules.Key.Alpha1, AwakenPanelKeyRules.Action.SelectCard0),
            new TableRow(AwakenPanelKeyRules.View.NotAwakened, false, AwakenPanelKeyRules.Key.Alpha2, AwakenPanelKeyRules.Action.SelectCard1),
            new TableRow(AwakenPanelKeyRules.View.NotAwakened, false, AwakenPanelKeyRules.Key.Alpha3, AwakenPanelKeyRules.Action.SelectCard2),

            new TableRow(AwakenPanelKeyRules.View.Awakened, false, AwakenPanelKeyRules.Key.Alpha4, AwakenPanelKeyRules.Action.Reroll),

            new TableRow(AwakenPanelKeyRules.View.Result, false, AwakenPanelKeyRules.Key.Return, AwakenPanelKeyRules.Action.ResultOk),
            new TableRow(AwakenPanelKeyRules.View.Result, false, AwakenPanelKeyRules.Key.KeypadEnter, AwakenPanelKeyRules.Action.ResultOk),
            new TableRow(AwakenPanelKeyRules.View.Result, false, AwakenPanelKeyRules.Key.Alpha5, AwakenPanelKeyRules.Action.ResultOk),

            new TableRow(AwakenPanelKeyRules.View.NotAwakened, true, AwakenPanelKeyRules.Key.Alpha5, AwakenPanelKeyRules.Action.ConfirmYes),
            new TableRow(AwakenPanelKeyRules.View.NotAwakened, true, AwakenPanelKeyRules.Key.Return, AwakenPanelKeyRules.Action.ConfirmYes),
            new TableRow(AwakenPanelKeyRules.View.NotAwakened, true, AwakenPanelKeyRules.Key.KeypadEnter, AwakenPanelKeyRules.Action.ConfirmYes),
            new TableRow(AwakenPanelKeyRules.View.NotAwakened, true, AwakenPanelKeyRules.Key.Alpha6, AwakenPanelKeyRules.Action.ConfirmNo),
            new TableRow(AwakenPanelKeyRules.View.NotAwakened, true, AwakenPanelKeyRules.Key.Backspace, AwakenPanelKeyRules.Action.ConfirmNo),

            new TableRow(AwakenPanelKeyRules.View.Awakened, true, AwakenPanelKeyRules.Key.Alpha5, AwakenPanelKeyRules.Action.ConfirmYes),
            new TableRow(AwakenPanelKeyRules.View.Awakened, true, AwakenPanelKeyRules.Key.Return, AwakenPanelKeyRules.Action.ConfirmYes),
            new TableRow(AwakenPanelKeyRules.View.Awakened, true, AwakenPanelKeyRules.Key.KeypadEnter, AwakenPanelKeyRules.Action.ConfirmYes),
            new TableRow(AwakenPanelKeyRules.View.Awakened, true, AwakenPanelKeyRules.Key.Alpha6, AwakenPanelKeyRules.Action.ConfirmNo),
            new TableRow(AwakenPanelKeyRules.View.Awakened, true, AwakenPanelKeyRules.Key.Backspace, AwakenPanelKeyRules.Action.ConfirmNo),

            new TableRow(AwakenPanelKeyRules.View.Result, true, AwakenPanelKeyRules.Key.Alpha5, AwakenPanelKeyRules.Action.ConfirmYes),
            new TableRow(AwakenPanelKeyRules.View.Result, true, AwakenPanelKeyRules.Key.Return, AwakenPanelKeyRules.Action.ConfirmYes),
            new TableRow(AwakenPanelKeyRules.View.Result, true, AwakenPanelKeyRules.Key.KeypadEnter, AwakenPanelKeyRules.Action.ConfirmYes),
            new TableRow(AwakenPanelKeyRules.View.Result, true, AwakenPanelKeyRules.Key.Alpha6, AwakenPanelKeyRules.Action.ConfirmNo),
            new TableRow(AwakenPanelKeyRules.View.Result, true, AwakenPanelKeyRules.Key.Backspace, AwakenPanelKeyRules.Action.ConfirmNo),
        };

        private struct TableRow
        {
            public TableRow(AwakenPanelKeyRules.View view, bool pending, AwakenPanelKeyRules.Key key, AwakenPanelKeyRules.Action action)
            {
                View = view; Pending = pending; Key = key; Action = action;
            }
            public readonly AwakenPanelKeyRules.View View;
            public readonly bool Pending;
            public readonly AwakenPanelKeyRules.Key Key;
            public readonly AwakenPanelKeyRules.Action Action;
        }

        [Fact]
        public void Map_ExhaustiveTruthTable_MatchesDeclaredTable()
        {
            int checkedCells = 0;
            int nonNone = 0;
            for (int v = 0; v <= (int)AwakenPanelKeyRules.View.Result; v++)
            {
                for (int pend = 0; pend <= 1; pend++)
                {
                    bool pending = pend == 1;
                    for (int k = 0; k <= (int)AwakenPanelKeyRules.Key.Other; k++)
                    {
                        var view = (AwakenPanelKeyRules.View)v;
                        var key = (AwakenPanelKeyRules.Key)k;
                        AwakenPanelKeyRules.Action expected = Expected(view, pending, key);
                        AwakenPanelKeyRules.Action actual = AwakenPanelKeyRules.Map(view, pending, key);
                        Assert.True(expected == actual,
                            "真值表不符：view=" + view + " pending=" + pending + " key=" + key
                            + " 期望=" + expected + " 实际=" + actual);
                        checkedCells++;
                        if (expected != AwakenPanelKeyRules.Action.None) nonNone++;
                    }
                }
            }
            Assert.Equal(66, checkedCells);   // 3 view × 2 pending × 11 key
            Assert.Equal(22, nonNone);        // 非 None 单元数（= NonNoneRows 条数）
            Assert.Equal(NonNoneRows.Length, nonNone);
        }

        private static AwakenPanelKeyRules.Action Expected(AwakenPanelKeyRules.View view, bool pending, AwakenPanelKeyRules.Key key)
        {
            for (int i = 0; i < NonNoneRows.Length; i++)
            {
                if (NonNoneRows[i].View == view && NonNoneRows[i].Pending == pending && NonNoneRows[i].Key == key)
                    return NonNoneRows[i].Action;
            }
            return AwakenPanelKeyRules.Action.None;
        }

        [Fact]
        public void Map_ConfirmPending_BlocksAllViewKeys()
        {
            // 确认挂起时 1/2/3/4 一律 None：确认期误触会连开奖池卡/重复洗练（原缺陷的镜像面）
            var views = new[]
            {
                AwakenPanelKeyRules.View.NotAwakened,
                AwakenPanelKeyRules.View.Awakened,
                AwakenPanelKeyRules.View.Result,
            };
            var blocked = new[]
            {
                AwakenPanelKeyRules.Key.Alpha1,
                AwakenPanelKeyRules.Key.Alpha2,
                AwakenPanelKeyRules.Key.Alpha3,
                AwakenPanelKeyRules.Key.Alpha4,
                AwakenPanelKeyRules.Key.None,
                AwakenPanelKeyRules.Key.Other,
            };
            foreach (var view in views)
            {
                foreach (var key in blocked)
                {
                    Assert.Equal(AwakenPanelKeyRules.Action.None, AwakenPanelKeyRules.Map(view, true, key));
                }
            }
        }

        [Fact]
        public void Map_ConfirmPending_TakesPriorityOverEveryView()
        {
            // 同一按键在挂起/未挂起两态的语义不同：5 = 确认（挂起时）vs 收起结果卡（Result 态）
            Assert.Equal(AwakenPanelKeyRules.Action.ConfirmYes,
                AwakenPanelKeyRules.Map(AwakenPanelKeyRules.View.Awakened, true, AwakenPanelKeyRules.Key.Alpha5));
            Assert.Equal(AwakenPanelKeyRules.Action.None,
                AwakenPanelKeyRules.Map(AwakenPanelKeyRules.View.Awakened, false, AwakenPanelKeyRules.Key.Alpha5));
            Assert.Equal(AwakenPanelKeyRules.Action.ResultOk,
                AwakenPanelKeyRules.Map(AwakenPanelKeyRules.View.Result, false, AwakenPanelKeyRules.Key.Alpha5));
        }

        [Fact]
        public void Map_UnknownEnumValues_FallBackToNone()
        {
            // 越界枚举值（宿主未来加视图/键）不得抛异常，一律 None
            Assert.Equal(AwakenPanelKeyRules.Action.None,
                AwakenPanelKeyRules.Map((AwakenPanelKeyRules.View)99, false, AwakenPanelKeyRules.Key.Alpha1));
            Assert.Equal(AwakenPanelKeyRules.Action.None,
                AwakenPanelKeyRules.Map(AwakenPanelKeyRules.View.Awakened, false, (AwakenPanelKeyRules.Key)99));
        }

        // ---------- 2. 源码锁：宿主真的接了这些口 ----------

        [Fact]
        public void SourceLock_UpdateConsumesMap_AndConfirmPendingNoLongerReturnsEarly()
        {
            string source = ReadSource("src", "AwakenPanel.cs");
            string body = ExtractMethodBody(source, "void Update()");

            Assert.False(string.IsNullOrEmpty(body), "Update 方法体提取为空");
            Assert.EndsWith("}", body);
            // 尾部锚点：配平若被字符串/注释内的花括号提前截断，最后一句消费点就会缺失 → 显式红
            Assert.Contains("RunKeyAction(action);", body);

            Assert.Contains("AwakenPanelKeyRules.Map(", body);
            Assert.Contains("confirmFlow.IsPending", body); // pending 作为入参喂给 Map（而不是本地 return）
            // 原缺陷行：确认期无条件 return 必须彻底消失
            Assert.DoesNotContain("if (confirmFlow.IsPending) return;", body);
            // 旧 if 链（数字键直调回调）也须从 Update 里消失——否则两套路由并存会双触发
            Assert.DoesNotContain("Input.GetKeyDown(KeyCode.Alpha1)", body);
            Assert.DoesNotContain("Input.GetKeyDown(KeyCode.Alpha4)", body);

            // shown/IsTyping/自动关闭三道门保留在外层（先于路由）
            int idxShown = body.IndexOf("if (!shown) return;", StringComparison.Ordinal);
            int idxTyping = body.IndexOf("DouluoPlugin.IsTyping()", StringComparison.Ordinal);
            int idxMap = body.IndexOf("AwakenPanelKeyRules.Map(", StringComparison.Ordinal);
            Assert.True(idxShown >= 0, "shown 门丢失");
            Assert.True(idxTyping >= 0, "IsTyping 门丢失（打字会把数字键穿透到面板）");
            Assert.True(idxMap >= 0, "Map 消费点丢失");
            Assert.True(idxShown < idxMap && idxTyping < idxMap, "shown / IsTyping 门必须在路由之前");
            // Esc 不自建轮询：Update 里不得出现 Escape 判定（整窗关闭由 UiModalStack 中央仲裁）
            Assert.DoesNotContain("KeyCode.Escape", body);
        }

        [Fact]
        public void SourceLock_ShowRebuildsEventSystemAndRaisesSorting()
        {
            string source = ReadSource("src", "AwakenPanel.cs");
            string body = ExtractMethodBody(source, "public void Show()");

            Assert.Contains("EnsureEventSystem();", body);
            Assert.Contains("RaiseSortingAboveInventory();", body);
            Assert.Contains("UiModalStack.Open(", body); // 尾部锚点（Show 末尾注册关闭回调）

            int idxActive = body.IndexOf("canvasGo.SetActive(true)", StringComparison.Ordinal);
            int idxEs = body.IndexOf("EnsureEventSystem();", StringComparison.Ordinal);
            int idxSorting = body.IndexOf("RaiseSortingAboveInventory();", StringComparison.Ordinal);
            int idxModal = body.IndexOf("UiModalStack.Open(", StringComparison.Ordinal);
            Assert.True(idxActive >= 0 && idxEs >= 0 && idxSorting >= 0, "Show 关键三步缺失");
            Assert.True(idxActive < idxEs, "EnsureEventSystem 必须在 canvas 激活之后（激活前 isActiveAndEnabled 恒 false）");
            Assert.True(idxEs < idxModal && idxSorting < idxModal, "EventSystem/层序必须在入栈之前完成");
        }

        [Fact]
        public void SourceLock_EnsureEventSystemChecksThreeConditions()
        {
            string source = ReadSource("src", "AwakenPanel.cs");
            string body = ExtractMethodBody(source, "private void EnsureEventSystem()");

            // 三条件：current==null / 无 BaseInputModule / !isActiveAndEnabled
            Assert.Contains("EventSystem.current", body);
            Assert.Contains("BaseInputModule", body);
            Assert.Contains("isActiveAndEnabled", body);
            Assert.Contains("StandaloneInputModule", body);
            // 失败只 LogWarning，不许抛
            Assert.Contains("LogWarning(", body);
            Assert.DoesNotContain("throw ", body);
        }

        [Fact]
        public void SourceLock_EnsureEventSystemDoesNotAddDuplicateInputModule()
        {
            // G3：补模块前必须查重。已有输入模块但均不可用（宿主 GameObject 失活/暂时 disabled）时
            // 不能补第二个 StandaloneInputModule——镜像恢复后两份同时生效 = 双派发。
            string source = ReadSource("src", "AwakenPanel.cs");
            string body = ExtractMethodBody(source, "private void EnsureEventSystem()");

            int idxGuard = body.IndexOf("modules.Length == 0", StringComparison.Ordinal);
            int idxAdd = body.IndexOf("AddComponent<UnityEngine.EventSystems.StandaloneInputModule>()", StringComparison.Ordinal);
            Assert.True(idxGuard >= 0, "EnsureEventSystem 补模块前缺查重守卫（modules.Length == 0）");
            Assert.True(idxAdd >= 0, "EnsureEventSystem 不再补 StandaloneInputModule，源码锁失效，需同步更新本测试");
            Assert.True(idxGuard < idxAdd, "查重守卫必须在 AddComponent 之前，否则会补出第二个模块");
            // 同类型模块不得在其它分支被无条件补上（全方法只允许一处 AddComponent<StandaloneInputModule>）
            Assert.Equal(1, CountOf(body, "AddComponent<UnityEngine.EventSystems.StandaloneInputModule>()"));
            // G3 硬化：守卫串全方法恰 1 次——注释里再提一句“modules.Length == 0”也算第二处，
            // 防「代码里删了守卫、注释里的老句子把锁骗绿」（文本存在性锁≠行为锁的典型坑）。
            Assert.Equal(1, CountOf(body, "modules.Length == 0"));
        }

        [Fact]
        public void SourceLock_EnsureEventSystemUnavailableModulesWarnsAndNeverAdds()
        {
            // G3 第二半：已查重但模块全不可用 ⇒ 走告警通道（不补建），绝不落到 AddComponent。
            string source = ReadSource("src", "AwakenPanel.cs");
            string body = ExtractMethodBody(source, "private void EnsureEventSystem()");

            int idxGuard = body.IndexOf("modules.Length == 0", StringComparison.Ordinal);
            int idxAdd = body.IndexOf("AddComponent<UnityEngine.EventSystems.StandaloneInputModule>()", StringComparison.Ordinal);
            Assert.True(idxGuard >= 0 && idxAdd > idxGuard, "G3 守卫/补建锚点缺失或顺序异常");

            int idxElse = body.IndexOf("else", idxGuard, StringComparison.Ordinal);
            Assert.True(idxElse > idxGuard, "G3：查重后必须有 else 分支（否则「已有但不可用」无处置）");
            Assert.True(idxAdd < idxElse, "AddComponent 必须落在 if 分支内（else 分支只告警，不得补建）");

            // 必须把「告警必须在这个 else 分支内」锁成**区间断言**：全局 IndexOf(LogWarning) 会被本方法
            // 后面另一条无关告警（“现有 EventSystem 仍不可用”）满足——变异实测：把告警挪进 if 分支仍能绿。
            int openElse = body.IndexOf('{', idxElse);
            Assert.True(openElse > idxElse, "G3：else 分支缺少方法体");
            int endElse = SourceLockKit.FindMatchingBrace(body, openElse);
            Assert.True(endElse > openElse, "G3：else 分支花括号不配平");
            string elseBlock = body.Substring(openElse, endElse - openElse + 1);

            Assert.Contains("LogWarning(", elseBlock);
            Assert.DoesNotContain("AddComponent", elseBlock);
            // 告警措辞锁：说明「已有但均不可用 + 不补建」这两层语义都在，防后人把告警改成“已补建”
            Assert.Contains("已有输入模块但均不可用", elseBlock);
            Assert.Contains("不补建以防双派发", elseBlock);
        }

        // ---------- 2b. 奖池卡可点化（2026-12-08）：整卡即按钮 + 未觉醒态 1/2/3 = 选中并弹确认 ----------

        [Fact]
        public void TruthTable_NotAwakenedDigitKeys_SelectCardRatherThanAwaken()
        {
            // 需求 9：未觉醒态 1/2/3 由「直接觉醒」改为「选中该卡 + 弹二次确认」。
            // 确认挂起期仍一律 None：不许绕过确认直接换卡/重复觉醒。
            Assert.Equal(AwakenPanelKeyRules.Action.SelectCard0,
                AwakenPanelKeyRules.Map(AwakenPanelKeyRules.View.NotAwakened, false, AwakenPanelKeyRules.Key.Alpha1));
            Assert.Equal(AwakenPanelKeyRules.Action.SelectCard1,
                AwakenPanelKeyRules.Map(AwakenPanelKeyRules.View.NotAwakened, false, AwakenPanelKeyRules.Key.Alpha2));
            Assert.Equal(AwakenPanelKeyRules.Action.SelectCard2,
                AwakenPanelKeyRules.Map(AwakenPanelKeyRules.View.NotAwakened, false, AwakenPanelKeyRules.Key.Alpha3));

            Assert.Equal(AwakenPanelKeyRules.Action.None,
                AwakenPanelKeyRules.Map(AwakenPanelKeyRules.View.NotAwakened, true, AwakenPanelKeyRules.Key.Alpha1));
            // 确认键位与洗练确认逐字一致（5/回车/小键盘回车 = 确认，6/退格 = 取消）
            Assert.Equal(AwakenPanelKeyRules.Action.ConfirmYes,
                AwakenPanelKeyRules.Map(AwakenPanelKeyRules.View.NotAwakened, true, AwakenPanelKeyRules.Key.Alpha5));
            Assert.Equal(AwakenPanelKeyRules.Action.ConfirmYes,
                AwakenPanelKeyRules.Map(AwakenPanelKeyRules.View.NotAwakened, true, AwakenPanelKeyRules.Key.Return));
            Assert.Equal(AwakenPanelKeyRules.Action.ConfirmYes,
                AwakenPanelKeyRules.Map(AwakenPanelKeyRules.View.NotAwakened, true, AwakenPanelKeyRules.Key.KeypadEnter));
            Assert.Equal(AwakenPanelKeyRules.Action.ConfirmNo,
                AwakenPanelKeyRules.Map(AwakenPanelKeyRules.View.NotAwakened, true, AwakenPanelKeyRules.Key.Alpha6));
            Assert.Equal(AwakenPanelKeyRules.Action.ConfirmNo,
                AwakenPanelKeyRules.Map(AwakenPanelKeyRules.View.NotAwakened, true, AwakenPanelKeyRules.Key.Backspace));
        }

        [Fact]
        public void SourceLock_PoolCardIsWholeCardButton_AndSmallAwakenButtonIsGone()
        {
            string source = ReadSource("src", "AwakenPanel.cs");
            string body = ExtractMethodBody(source, "private void BuildStateNotAwakened(Transform parent)");

            // 需求 1：整卡可点——Button 挂在卡片自带的 Bg 底图上（点卡面任意位置都命中这里）
            Assert.Contains("cardBg.gameObject.AddComponent<Button>()", body);
            Assert.Contains("cardBtn.targetGraphic = cardBg", body);
            Assert.Contains("cardBtn.onClick.AddListener(() => OnPoolCardClick(idx))", body);
            // 需求 6：旧卡内右下角 150×30【觉醒】小按钮必须彻底消失
            Assert.DoesNotContain("DdUiKit.NewButton(card", body);
            Assert.DoesNotContain("\"CardBtn\"", body);
            // 需求 6 后半：卡内保留「觉醒」纯文字标签作视觉提示（且 NewText 末位 false = 不吃射线）
            Assert.Contains("CardAwakenLabel", body);
            Assert.Contains("L.T(\"awaken_btn\")", body);
            // 需求 2：选中特效存在，且三卡按索引统一上色
            Assert.Contains("ApplyCardSelection()", body);
        }

        [Fact]
        public void SourceLock_CardClickOnlyRequestsConfirm_NeverAwakensDirectly()
        {
            // 需求 3/4/8：点击/数字键路径只「选中 + 请求确认」，真实觉醒只在确认回调里发生；
            // 且确认瞬间必须重读「仍处未觉醒态」。
            string source = ReadSource("src", "AwakenPanel.cs");
            string click = ExtractMethodBody(source, "private void OnPoolCardClick(int index)");
            string confirm = ExtractMethodBody(source, "private void ConfirmPoolCardAwaken()");

            Assert.Contains("SelectCard(index)", click);
            Assert.Contains("confirmFlow.RequestConfirm()", click);
            Assert.Contains("ShowConfirmOverlay(", click);
            Assert.DoesNotContain("s.Awaken(", click);            // 点击不许直接觉醒
            Assert.DoesNotContain("ShowResultCard(", click);    // 点击不许直接出结果卡

            // 后端逐字沿用：PickCategoryForPool + SoulState.Awaken + ShowResultCard
            Assert.Contains("AwakenRerollRules.AwakenPoolSpecs.PickCategoryForPool(", confirm);
            Assert.Contains("s.Awaken(category)", confirm);
            Assert.Contains("ShowResultCard(s)", confirm);
            Assert.Contains("s.IsAwakened", confirm);
            Assert.Contains("RefreshNow()", confirm);
        }

        [Fact]
        public void SourceLock_CancelKeepsCardSelection_AndRerollCancelStillRefreshes()
        {
            // 需求 4：【取消】保留该卡选中态（不刷新视图 → 再点同一张可重弹）；洗练取消照旧回态 2
            string source = ReadSource("src", "AwakenPanel.cs");
            string no = ExtractMethodBody(source, "private void OnConfirmNo()");

            Assert.Contains("confirmPurpose == ConfirmPurpose.PoolCard", no);
            Assert.Contains("confirmFlow.Cancel()", no);
            int idxGuard = no.IndexOf("if (wasPoolCard) return;", StringComparison.Ordinal);
            int idxRefresh = no.IndexOf("RefreshNow();", StringComparison.Ordinal);
            Assert.True(idxGuard >= 0, "取消分支缺少「奖池卡取消不刷新视图」守卫");
            Assert.True(idxRefresh > idxGuard, "取消后只剩洗练一路 RefreshNow（奖池卡一路必须提前 return）");
        }

        [Fact]
        public void SourceLock_UpdateAutoCloseHonorsDebugSwitch()
        {
            // 需求 10：未觉醒面板的调试打开要禁用离坛自动关闭；阵亡门不受开关影响
            string source = ReadSource("src", "AwakenPanel.cs");
            string update = ExtractMethodBody(source, "void Update()");
            Assert.Contains("AwakenRerollRules.ShouldAutoClose(true, DistanceToAltar(p), false, autoCloseDisabled)", update);
            Assert.Contains("bool distanceClose = hasAltarPos", update);
            Assert.Contains("if (isDead || distanceClose)", update);

            string debug = ExtractMethodBody(source, "public void ShowForDebug(Vector3 position)");
            Assert.Contains("ShowForAltar(position, true)", debug);
        }

        [Fact]
        public void SourceLock_DdAwakenPanelIsAdminCheatAndUsesDebugOpen()
        {
            string source = ReadSource("src", "ConsoleCommands.cs");
            Assert.Contains("RegisterAdminCheat(\"dd_awakenpanel\"", source);
            Assert.DoesNotContain("RegisterReadOnly(\"dd_awakenpanel\"", source);
            Assert.Contains("禁用离坛自动关闭", source);

            string body = ExtractMethodBody(source, "private static void DdAwakenPanel(Terminal.ConsoleEventArgs args)");
            Assert.Contains("ShowForDebug(", body);
            Assert.Contains("ProbeAutoCloseDisabled", body);
            // 调试打开命令不得自带合成点击/回调派发（与 dd_panelclick 职责分离）
            Assert.DoesNotContain("onClick", body);
            Assert.DoesNotContain(".Invoke(", body);
            Assert.DoesNotContain("ExecuteEvents", body);
        }

        // ---------- 3. G1：宿主 View 枚举前提（名字序 = 数值序） ----------

        [Fact]
        public void SourceLock_ViewEnumKeepsImplicitOrderMatchingCoreRoutingEnum()
        {
            // G1：AwakenPanel 的 private enum View 通过 ToRuleView 用 `(AwakenPanelKeyRules.View)(int)v`
            // 无分支硬强转到 Core 路由枚举（AwakenPanel.cs:542-545）——一旦给成员显式赋值或换顺，
            // 整套键位路由错位（不崩，但静默接错口，比崩更难查）。
            string source = ReadSource("src", "AwakenPanel.cs");
            string hostCode = StripCommentsSimple(ExtractEnumBlock(source, "private enum View"));

            // 禁显式赋值：宿主枚举必须完全吃默认值 0/1/2
            Assert.DoesNotContain("=", hostCode);

            System.Collections.Generic.List<string> hostMembers = EnumMemberNames(hostCode);
            Assert.Equal(3, hostMembers.Count);
            Assert.Equal(new[] { "NotAwakened", "Awakened", "Result" }, hostMembers);

            // 与 Core 路由枚举逐位同名同序（Core 侧显式 0/1/2，这里只比名字序）
            string coreCode = StripCommentsSimple(ExtractEnumBlock(
                ReadSource("src", "Core", "AwakenPanelKeyRules.cs"), "public enum View"));
            Assert.Equal(EnumMemberNames(coreCode), hostMembers);
        }

        [Fact]
        public void SourceLock_SortingOrderGoesThroughRaiseWithFallback501()
        {
            string source = ReadSource("src", "AwakenPanel.cs");
            string body = ExtractMethodBody(source, "private void RaiseSortingAboveInventory()");

            Assert.Contains("PhantomChoiceSorting.Raise(", body);
            Assert.Contains("InventoryGui.instance", body);   // 读真实层序，禁猜值
            Assert.Contains("501", body);                     // 回退本面板原有硬编码层序
            Assert.Contains("guiCanvas.sortingOrder", body);
        }

        [Fact]
        public void SourceLock_KeyHintsExistInBothOverlays()
        {
            string source = ReadSource("src", "AwakenPanel.cs");
            string confirm = ExtractMethodBody(source, "private void BuildConfirmOverlay()");
            string result = ExtractMethodBody(source, "private void BuildStateResult(Transform parent)");

            // 确认框与结果卡的键盘提示行（鼠标不可靠时玩家靠这两行知道怎么走键盘）
            // G2：raycastTarget=false 必须绑定到「KeyHint 那次 NewText 调用」本身，
            // 不能只在方法体里找 "Overflow, false)"——每个 NewText 都带该串，键错位也能假绿。
            AssertKeyHintCall(confirm, "reroll_confirm_hint");
            AssertKeyHintCall(result, "awaken_result_hint");
        }

        // 把「KeyHint 提示行」这次 NewText 调用的实参尾段单独切出来断言（从 "KeyHint" 到该行 .text = L.T(键)）：
        // ① 同为 NewText 调用；② 实参尾必须是 VerticalWrapMode.Overflow, false)（吃射线=false）；
        // ③ 切片内不得出现任何 ", true)"。三条件一起才能锁住「这次提示行不吃射线」。
        private static void AssertKeyHintCall(string body, string hintKey)
        {
            int idxHint = body.IndexOf("KeyHint", StringComparison.Ordinal);
            Assert.True(idxHint >= 0, "方法体里找不到 KeyHint 提示行，源码锁失效：" + hintKey);

            int idxTail = body.IndexOf("L.T(\"" + hintKey + "\")", idxHint, StringComparison.Ordinal);
            Assert.True(idxTail > idxHint, "KeyHint 提示行未绑定本地化键：" + hintKey);

            string call = body.Substring(idxHint, idxTail - idxHint);
            // 往回看 40 字符：该提示行确实是 DdUiKit.NewText 调用（防被改写成别的控件）
            int lookBack = Math.Min(40, idxHint);
            Assert.Contains("DdUiKit.NewText(", body.Substring(idxHint - lookBack, lookBack));
            Assert.Contains("VerticalWrapMode.Overflow, false)", call);
            Assert.DoesNotContain(", true)", call);
            Assert.Contains("L.T(\"" + hintKey + "\")", body.Substring(idxTail, hintKey.Length + 8));
        }

        [Fact]
        public void SourceLock_PanelFocusProbeIsReadOnly_PanelClickIsSeparateCheat()
        {
            string source = ReadSource("src", "ConsoleCommands.cs");

            // dd_panelfocus：只读注册（RegisterReadOnly）——探针绝不能改世界状态
            Assert.Contains("RegisterReadOnly(\"dd_panelfocus\"", source);
            Assert.DoesNotContain("RegisterAdminCheat(\"dd_panelfocus\"", source);
            // dd_panelclick：合成点击会改面板状态 → 单独注册为开发命令，明确标注「非只读」
            Assert.Contains("RegisterAdminCheat(\"dd_panelclick\"", source);
            Assert.DoesNotContain("RegisterReadOnly(\"dd_panelclick\"", source);
            Assert.Contains("测试用（非只读）", source);

            string focus = ExtractMethodBody(source, "private static void DdPanelFocus(Terminal.ConsoleEventArgs args)");
            // 只读自证：探针体内不得出现任何回调派发/状态变更调用
            Assert.Contains("ProbeRaycaster", focus);
            Assert.Contains("ProbeButtonReport(", focus);
            Assert.DoesNotContain("ExecuteEvents.Execute", focus);
            Assert.DoesNotContain("onClick", focus);
            Assert.DoesNotContain(".Invoke(", focus);
            Assert.DoesNotContain("SetActive(", focus);
            Assert.DoesNotContain("Hide(", focus);
            Assert.DoesNotContain("Show(", focus);

            // 命中测试辅助方法：只做几何射线（raycaster.Raycast），依旧不得派发事件
            string report = ExtractMethodBody(source, "private static string ProbeButtonReport(AwakenPanel panel, UnityEngine.UI.GraphicRaycaster raycaster, string name)");
            Assert.Contains("raycaster.Raycast(ped, results)", report);
            Assert.Contains("RaycastAll(ped, global)", report);
            Assert.DoesNotContain("ExecuteEvents", report);
            Assert.DoesNotContain("onClick", report);

            string top = ExtractMethodBody(source, "private static string DescribeTopHit(");
            Assert.DoesNotContain("ExecuteEvents", top);
            Assert.DoesNotContain("onClick", top);

            string click = ExtractMethodBody(source, "private static void DdPanelClick(Terminal.ConsoleEventArgs args)");
            Assert.Contains("ExecuteEvents.Execute(", click);
            Assert.Contains("pointerClickHandler", click);
        }

        [Fact]
        public void SourceLock_HostViewEnumOrderMatchesCoreRouterEnum()
        {
            // Update 用 (AwakenPanelKeyRules.View)(int)v 直接强转（零分支）；两边枚举顺序一旦错位，
            // 路由会把「未觉醒」当「结果卡」——这条锁把静默错位变成显式红。
            string source = ReadSource("src", "AwakenPanel.cs");
            string hostEnum = ExtractMethodBody(source, "private enum View");

            // G1：不能靠 IndexOf("Awakened,") 比位置——该串是 "NotAwakened," 的子串（iNot+3），
            // 顺序断言会恒成立。必须把枚举体切成成员名序列逐项比对。
            string[] members = ParseEnumMembers(hostEnum);
            Assert.Equal(new[] { "NotAwakened", "Awakened", "Result" }, members);

            Assert.Equal(0, (int)AwakenPanelKeyRules.View.NotAwakened);
            Assert.Equal(1, (int)AwakenPanelKeyRules.View.Awakened);
            Assert.Equal(2, (int)AwakenPanelKeyRules.View.Result);
        }

        // 枚举体 → 成员名序列：去花括号、去行注释、按逗号切、丢弃显式赋值（"A = 0" → "A"）、去空白项。
        private static string[] ParseEnumMembers(string enumBody)
        {
            string inner = enumBody.Trim();
            if (inner.StartsWith("{", StringComparison.Ordinal)) inner = inner.Substring(1);
            if (inner.EndsWith("}", StringComparison.Ordinal)) inner = inner.Substring(0, inner.Length - 1);

            var members = new List<string>();
            string[] pieces = inner.Split(',');
            for (int i = 0; i < pieces.Length; i++)
            {
                string piece = pieces[i];
                int comment = piece.IndexOf("//", StringComparison.Ordinal);
                if (comment >= 0) piece = piece.Substring(0, comment);
                int assign = piece.IndexOf('=');
                if (assign >= 0) piece = piece.Substring(0, assign);
                piece = piece.Trim();
                if (piece.Length == 0) continue;
                members.Add(piece);
            }
            return members.ToArray();
        }

        // ---------- 4. 新本地化键：zh/EN 双语均非空 ----------

        [Fact]
        public void NewHintKeys_ResolveInBothLanguages()
        {
            bool orig = L.UseEnglish;
            try
            {
                L.UseEnglish = false;
                Assert.Equal("按 5 确认 · 按 6 取消 · Esc 关闭", L.T("reroll_confirm_hint"));
                Assert.Equal("按 Enter 收起", L.T("awaken_result_hint"));

                L.UseEnglish = true;
                Assert.Equal("Press 5 to confirm · 6 to cancel · Esc to close", L.T("reroll_confirm_hint"));
                Assert.Equal("Press Enter to close", L.T("awaken_result_hint"));
            }
            finally
            {
                L.UseEnglish = orig;
            }
        }

        [Fact]
        public void AwakenConfirmKeys_ResolveInBothLanguages()
        {
            // 奖池卡二次确认浮层的新键：zh/en 双语均非空，且正文含类别名插值
            bool orig = L.UseEnglish;
            try
            {
                L.UseEnglish = false;
                Assert.Equal("确认觉醒", L.T("awaken_confirm_title"));
                Assert.Equal("确认觉醒", L.T("awaken_confirm_yes"));
                Assert.Equal("以【定向兽武魂（22 种）】觉醒本命武魂？\n觉醒后立即随机落定，不可撤销、不可重选。",
                    L.F("awaken_confirm_body", "定向兽武魂（22 种）"));

                L.UseEnglish = true;
                Assert.Equal("Confirm Awakening", L.T("awaken_confirm_title"));
                Assert.Equal("Awaken", L.T("awaken_confirm_yes"));
                Assert.Equal("Awaken your martial soul via [Beast souls (22)]?\nThe soul is rolled at once and cannot be undone or re-picked.",
                    L.F("awaken_confirm_body", "Beast souls (22)"));
            }
            finally
            {
                L.UseEnglish = orig;
            }
        }

        [Fact]
        public void AwakenConfirmBody_InterpolatesEveryCardCategoryName()
        {
            // 需求：新键文案含类别名插值——三张卡的类别名（= 各自标题文案）逐个必须能填进去
            bool orig = L.UseEnglish;
            try
            {
                foreach (bool english in new[] { false, true })
                {
                    L.UseEnglish = english;
                    foreach (var spec in AwakenRerollRules.AwakenPoolSpecs.Cards)
                    {
                        string category = L.F(spec.TitleKey, spec.Total);
                        Assert.False(string.IsNullOrEmpty(category));
                        Assert.Contains(category, L.F("awaken_confirm_body", category));
                    }
                }
            }
            finally
            {
                L.UseEnglish = orig;
            }
        }

        [Fact]
        public void NewHintKeys_AreDeclaredInLocalizationTable()
        {
            string loc = ReadSource("src", "Core", "Localization.cs");
            Assert.Contains("{ \"reroll_confirm_hint\", new[] { \"按 5 确认 · 按 6 取消 · Esc 关闭\", \"Press 5 to confirm · 6 to cancel · Esc to close\" } }", loc);
            Assert.Contains("{ \"awaken_result_hint\", new[] { \"按 Enter 收起\", \"Press Enter to close\" } }", loc);
        }

        // ---------- helpers ----------

        private static string ExtractMethodBody(string source, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(source, signature);
        }

        /// <summary>切出 <paramref name="anchor"/> 后第一个 '{' 到配对 '}' 的整块（枚举/嵌套块均适用）。</summary>
        private static string ExtractEnumBlock(string source, string anchor)
        {
            int at = source.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(at >= 0, "源码里找不到锚点：" + anchor);
            int open = SourceLockKit.IndexOfCodeBrace(source, at);
            Assert.True(open > at, "锚点后缺少 '{'：" + anchor);
            int end = SourceLockKit.FindMatchingBrace(source, open);
            Assert.True(end > open, "花括号不配平：" + anchor);
            return source.Substring(open, end - open + 1);
        }

        /// <summary>剔注释单源在 tests/SourceLockKit.cs（字符串/char 原文保留，注释符不进靶面）。</summary>
        private static string StripCommentsSimple(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        /// <summary>枚举块里的成员名依次表（去掉任何 <c>= 数值</c> 部分）。</summary>
        private static System.Collections.Generic.List<string> EnumMemberNames(string blockCode)
        {
            int open = blockCode.IndexOf('{');
            int close = blockCode.LastIndexOf('}');
            string inner = open >= 0 && close > open ? blockCode.Substring(open + 1, close - open - 1) : blockCode;
            var names = new System.Collections.Generic.List<string>();
            foreach (string raw in inner.Split(','))
            {
                string item = raw.Trim();
                if (item.Length == 0) continue;
                int eq = item.IndexOf('=');
                if (eq >= 0) item = item.Substring(0, eq).Trim();
                item = item.Split(' ', '\t', '\r', '\n')[0];
                if (item.Length > 0) names.Add(item);
            }
            return names;
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int idx = 0;
            while (true)
            {
                idx = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (idx < 0) return count;
                count++;
                idx += needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
