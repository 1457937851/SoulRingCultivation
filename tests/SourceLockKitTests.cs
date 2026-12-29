using System;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// <see cref="SourceLockKit"/> 自身的单元测试：硬化提取器的每一条「必须跳过」分支各一例，
    /// 外加「未配平必须判红（不得返回截断结果）」的尾部校验例。
    ///
    /// **区分度纪律（本轮新增，Standards M1）**：本批的目的就是消灭「裸花括号配平」的旧提取器，
    /// 因此每个正向用例除了断言 kit 的结果，还必须断言**旧裸配平实现（<see cref="NaiveExtractMethodBody"/>）
    /// 得到不同结果或直接抛错**（<see cref="AssertNaiveDiverges"/>）。
    /// 否则「用例在助手退化时仍然绿」= 对本次硬化零区分度（第一批 4 例正是这个缺陷）。
    /// 因此下面的构造一律用**花括号不配平**的形态（只留 `@"}"`、只留 `'}'`、`$"{F("}")}"` 等），
    /// 让裸配平必然错位。新增用例时请照此办理。
    /// </summary>
    public sealed class SourceLockKitTests
    {
        // ---------- 1. ExtractMethodBody：字面量/注释里的花括号不得参与配对 ----------

        [Fact]
        public void Extract_StringWithClosingBrace_DoesNotTruncateBody()
        {
            // 旧拷贝在 "\"}\"" 处就会 depth 归零提前收尾 → 丢掉 x = 1 与后面的语句（假绿源头）。
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        string s = \"}\";",
                "        int x = 1;",
                "    }",
                "    void N() { }",
                "}");

            string body = SourceLockKit.ExtractMethodBody(src, "void M()");

            Assert.EndsWith("}", body);
            Assert.StartsWith("{\n", body);
            Assert.Contains("string s = \"}\";", body);
            Assert.Contains("int x = 1;", body);
            Assert.DoesNotContain("void N()", body);      // 位置相关：N 在 M 之后，出现即过扩
            AssertNaiveDiverges(src, "void M()");
        }

        [Fact]
        public void Extract_StringsWithOpeningBraceAndEscapedQuote_StayBalanced()
        {
            // 普通字符串：只留 "{"（无对应 }）+ 转义引号 —— 裸配平会多算一层花括号，过扩到后面的方法/类尾。
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        string a = \"{\";",
                "        string b = \"\\\"{\\\"\";",
                "        int y = 2;",
                "    }",
                "    void N() { }",
                "}");

            string body = SourceLockKit.ExtractMethodBody(src, "void M()");

            Assert.StartsWith("{\n", body);
            Assert.Contains("int y = 2;", body);
            Assert.DoesNotContain("void N()", body);
            AssertNaiveDiverges(src, "void M()");
        }

        [Fact]
        public void Extract_LineAndBlockCommentBraces_AreIgnored()
        {
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        // } 这一行注释里的花括号不得参与配对",
                "        /* { 块注释 { 也不得参与配对 } */",
                "        int z = 3;",
                "    }",
                "    void N() { }",
                "}");

            string body = SourceLockKit.ExtractMethodBody(src, "void M()");

            Assert.Contains("int z = 3;", body);
            Assert.DoesNotContain("void N()", body);
            AssertNaiveDiverges(src, "void M()");
        }

        [Fact]
        public void Extract_VerbatimStringWithUnbalancedBrace_IsSkipped()
        {
            // verbatim @"}" 里只有一个 '}'（无补 '{'）：裸配平会在此提前收尾。
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        string q = @\"}\";",
                "        int w = 4;",
                "    }",
                "    void N() { }",
                "}");

            string body = SourceLockKit.ExtractMethodBody(src, "void M()");

            Assert.Contains("int w = 4;", body);
            Assert.DoesNotContain("void N()", body);
            AssertNaiveDiverges(src, "void M()");
        }

        [Fact]
        public void Extract_VerbatimDoubledQuotes_KeepLiteralBalanced()
        {
            // verbatim 的 "" 是转义引号；只留 "{"（无对应 }）⇒ 不认 verbatim 的实现在此处错位。
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        string p = @\"a\"\"{\"\"b\";",
                "        int w2 = 5;",
                "    }",
                "    void N() { }",
                "}");

            string body = SourceLockKit.ExtractMethodBody(src, "void M()");

            Assert.Contains("int w2 = 5;", body);
            Assert.DoesNotContain("void N()", body);
            AssertNaiveDiverges(src, "void M()");
        }

        [Fact]
        public void Extract_InterpolationHoleWithNestedStringBrace_IsSkipped()
        {
            // 洞内是代码、里面还有字符串 "}"：不认插值洞的实现会在洞内的 '}' 处提前收尾。
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        string s = $\"x={F(\"}\")} y\";",
                "        int v = 6;",
                "    }",
                "    void N() { }",
                "}");

            string body = SourceLockKit.ExtractMethodBody(src, "void M()");

            Assert.Contains("int v = 6;", body);
            Assert.DoesNotContain("void N()", body);
            AssertNaiveDiverges(src, "void M()");
        }

        [Fact]
        public void Extract_CharLiterals_UnbalancedCloseAndEscapedQuote_AreSkipped()
        {
            // 只留 '}'（无补 '{'）+ 转义引号字面量 '\''：裸配平在此提前收尾。
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        char close = '}';",
                "        char esc = '\\'';",
                "        int u = 7;",
                "    }",
                "    void N() { }",
                "}");

            string body = SourceLockKit.ExtractMethodBody(src, "void M()");

            Assert.Contains("int u = 7;", body);
            Assert.DoesNotContain("void N()", body);
            AssertNaiveDiverges(src, "void M()");
        }

        [Fact]
        public void Extract_NestedBlocksWithLiteralBrace_ReturnWholeOuterBody()
        {
            // 嵌套 + 嵌套体内一个 "{" 字面量（无补 }）：裸配平会越过方法尾过扩到 N。
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        if (a)",
                "        {",
                "            try",
                "            {",
                "                while (b) { c(); }",
                "                string s = \"{\";",
                "            }",
                "            catch (Exception e) { Log(e); }",
                "        }",
                "        else { d(); }",
                "    }",
                "    void N() { }",
                "}");

            string body = SourceLockKit.ExtractMethodBody(src, "void M()");

            Assert.StartsWith("{\n", body);
            Assert.Contains("else { d(); }", body);
            Assert.DoesNotContain("void N()", body);
            AssertNaiveDiverges(src, "void M()");
        }

        [Fact]
        public void Extract_BraceInsideDefaultParameterString_StartsAtRealMethodBody()
        {
            // 签名里默认参数带 "{" 时，旧拷贝会把字符串里的 '{' 当成方法体起点（提取结果整段错位）。
            string src = Lines(
                "class A",
                "{",
                "    void M(string sep = \"{\")",
                "    {",
                "        int k = 8;",
                "    }",
                "}");

            string body = SourceLockKit.ExtractMethodBody(src, "void M(string sep = \"{\")");

            Assert.Contains("int k = 8;", body);
            Assert.DoesNotContain("sep =", body);
            AssertNaiveDiverges(src, "void M(string sep = \"{\")");
        }

        // ---------- 2. 尾部校验 / 参数边界（判红而非静默返回）----------

        [Fact]
        public void Extract_UnbalancedBody_FailsInsteadOfReturningTruncatedText()
        {
            // 尾部校验：方法体没有闭合 ⇒ 必须判红（静默返回半截正文＝假绿的最大风险）。
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        if (a) {",
                "        int tail = 9;",
                "}");

            Exception ex = Assert.ThrowsAny<Exception>(() => SourceLockKit.ExtractMethodBody(src, "void M()"));

            Assert.Contains("不闭合", ex.Message);
        }

        [Fact]
        public void Extract_MissingSignature_FailsWithDiagnostic()
        {
            string src = Lines("class A", "{", "}", "");

            Exception ex = Assert.ThrowsAny<Exception>(() => SourceLockKit.ExtractMethodBody(src, "void Missing()"));

            Assert.Contains("未找到方法签名", ex.Message);
        }

        [Fact]
        public void Extract_SignatureWithoutBody_FailsWithDiagnostic()
        {
            // 接口/抽象声明：签名后没有方法体，锁本身写错时必须显式红而不是取到别的方法。
            string src = Lines("class A", "{", "    void M();", "}", "");

            Exception ex = Assert.ThrowsAny<Exception>(() => SourceLockKit.ExtractMethodBody(src, "void M()"));

            Assert.Contains("缺少方法体", ex.Message);
        }

        [Fact]
        public void Extract_StartIndexOverload_SkipsFirstOccurrence()
        {
            // 同名重载/同文两份时，startIndex 重载必须从指定位置开始找（EquipDisciplineRulesTests 原有能力）。
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        int first = 1;",
                "    }",
                "    void M()",
                "    {",
                "        int second = 2;",
                "    }",
                "}");

            string first = SourceLockKit.ExtractMethodBody(src, "void M()");
            int firstEnd = src.IndexOf("int first", StringComparison.Ordinal);
            string second = SourceLockKit.ExtractMethodBody(src, "void M()", firstEnd);

            Assert.Contains("int first = 1;", first);
            Assert.DoesNotContain("int second", first);
            Assert.Contains("int second = 2;", second);
        }

        [Fact]
        public void IndexOfCodeBrace_SkipsLiteralsAndComments()
        {
            string src = "void M() // {\n{ /* { */ int x = 0; }";

            int at = SourceLockKit.IndexOfCodeBrace(src, 0);

            Assert.Equal('{', src[at]);
            Assert.Equal(src.IndexOf("\n{", StringComparison.Ordinal) + 1, at);
        }

        // ---------- 2b. EnclosingBlockOpeners（祖先代码块，供「不可达包裹」类锁用）直接单测 ----------

        [Fact]
        public void EnclosingBlockOpeners_ReturnsAncestorsInnerToOuter()
        {
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        if (x)",
                "        {",
                "            while (y)",
                "            {",
                "                Call();",
                "            }",
                "        }",
                "    }",
                "}");
            int call = src.IndexOf("Call();", StringComparison.Ordinal);

            int[] openers = SourceLockKit.EnclosingBlockOpeners(src, call);

            // 四层：while 体 → if 体 → 方法体 → class 体（本助手不区分块类型，全部返回；实读断言如下）
            Assert.Equal(4, openers.Length);
            for (int k = 0; k < openers.Length; k++) Assert.Equal('{', src[openers[k]]);
            for (int k = 1; k < openers.Length; k++) Assert.True(openers[k] < openers[k - 1], "必须由内向外排列");
            // 最内层就是 while 体的开括号：位置 = while 头之后换行 + 缩进 12 个空格
            Assert.Equal(src.IndexOf("while (y)", StringComparison.Ordinal) + "while (y)\n            ".Length, openers[0]);
            // 第二层是 if 体；第三层是方法体；第四层是 class 体
            Assert.Equal(src.IndexOf("if (x)", StringComparison.Ordinal) + "if (x)\n        ".Length, openers[1]);
            Assert.Equal(src.IndexOf("void M()", StringComparison.Ordinal) + "void M()\n    ".Length, openers[2]);
        }

        [Fact]
        public void EnclosingBlockOpeners_IgnoresBracesInsideLiteralsAndComments()
        {
            // 反例对照：裸配平计数器会把 "{" 当成开括号、把 // 里的 } 当成闭括号，于是错判出多余的祖先。
            // 本助手必须只返回真实的两层（方法体 + class 体）。
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        string s = \"{\";",
                "        // }",
                "        Call();",
                "    }",
                "}");
            int call = src.IndexOf("Call();", StringComparison.Ordinal);

            int[] openers = SourceLockKit.EnclosingBlockOpeners(src, call);

            Assert.Equal(2, openers.Length); // 方法体 + class 体（字面量/注释里的花括号不得参与配对）
            Assert.Equal(src.IndexOf("void M()", StringComparison.Ordinal) + "void M()\n    ".Length, openers[0]);
            Assert.Equal('{', src[openers[1]]);
            Assert.True(openers[1] < openers[0]);
        }

        [Fact]
        public void EnclosingBlockOpeners_IndexInsideLiteral_FailsWithDiagnostic()
        {
            // index 落在字面量里 ⇒ 报错而不是静默返回（防「锁在字符串/注释上」的假绿）
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        string s = \"Call();\";",
                "    }",
                "}");
            int inside = src.IndexOf("Call();", StringComparison.Ordinal);

            Exception ex = Assert.ThrowsAny<Exception>(() => SourceLockKit.EnclosingBlockOpeners(src, inside));

            Assert.Contains("字面量", ex.Message);
        }

        [Fact]
        public void EnclosingBlockOpeners_IndexOutOfRange_Fails()
        {
            string src = Lines("class A", "{", "}");

            // 两侧各自要有区分度：只删上界检查时，src.Length 会被尾部 Assert.Fail（扫描到末尾仍未到达）兜住，
            // 只断言「抛异常」对上下界都无区分度（合入前闸门 N4）。因此两侧都断言「越界」诊断文本：
            // 删上界 ⇒ 错误话变成「扫描到文本末尾仍未到达 index」；删下界 ⇒ -1 不再抛（静默返回空数组）。
            Exception upper = Assert.ThrowsAny<Exception>(() => SourceLockKit.EnclosingBlockOpeners(src, src.Length));
            Assert.Contains("越界", upper.Message);
            Exception lower = Assert.ThrowsAny<Exception>(() => SourceLockKit.EnclosingBlockOpeners(src, -1));
            Assert.Contains("越界", lower.Message);
        }

        // ---------- 2c. BlockHeaderBefore（块头提取：供「条件/不可达包裹」锁判定）直接单测 ----------
        // 首版「向回扫到最近 ; { }」在 lambda 体的 '}' 处截断 ⇒ `if (new Func<bool>(() => { return false; })()) { }`
        // 漏判（合入前闸门 N2）。现实现为正向扫 + 跟踪圆/方括号深度 + 跳过字面量/注释，下面五例各守一个边界。

        [Fact]
        public void BlockHeaderBefore_LambdaBodyBracesStayInHeader()
        {
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        if (x && new Func<bool>(() => { return false; })())",
                "        {",
                "            Call();",
                "        }",
                "    }",
                "}");
            int call = src.IndexOf("Call();", StringComparison.Ordinal);
            int ifBody = SourceLockKit.EnclosingBlockOpeners(src, call)[0];

            string header = SourceLockKit.BlockHeaderBefore(src, ifBody);

            // 旧实现会在 lambda 体的 '}' 处停下，只剩 "))"；此处必须整段条件句（含 lambda 体）
            Assert.Equal("if (x && new Func<bool>(() => { return false; })())", header);
        }

        [Fact]
        public void BlockHeaderBefore_NestedLambdaBodiesStayInHeader()
        {
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        if (y && new Func<int>(() => { return new Func<int>(() => { return 2; })(); })())",
                "        {",
                "            Call();",
                "        }",
                "    }",
                "}");
            int call = src.IndexOf("Call();", StringComparison.Ordinal);
            int ifBody = SourceLockKit.EnclosingBlockOpeners(src, call)[0];

            string header = SourceLockKit.BlockHeaderBefore(src, ifBody);

            Assert.Equal("if (y && new Func<int>(() => { return new Func<int>(() => { return 2; })(); })())", header);
        }

        [Fact]
        public void BlockHeaderBefore_PlainBlockBeforeStillBounds()
        {
            // 括号深度为 0 的花括号仍必须当边界：否则会把上一普通块的内容吞进块头
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        { int a = 1; }",
                "        if (z)",
                "        {",
                "            Call();",
                "        }",
                "    }",
                "}");
            int call = src.IndexOf("Call();", StringComparison.Ordinal);
            int ifBody = SourceLockKit.EnclosingBlockOpeners(src, call)[0];

            string header = SourceLockKit.BlockHeaderBefore(src, ifBody);

            Assert.Equal("if (z)", header);
        }

        [Fact]
        public void BlockHeaderBefore_MultiLineHeaderIsNotCut()
        {
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        if (x",
                "            && y)",
                "        {",
                "            Call();",
                "        }",
                "    }",
                "}");
            int call = src.IndexOf("Call();", StringComparison.Ordinal);
            int ifBody = SourceLockKit.EnclosingBlockOpeners(src, call)[0];

            string header = SourceLockKit.BlockHeaderBefore(src, ifBody);

            Assert.StartsWith("if (x", header);
            Assert.Contains("&& y)", header);
            Assert.DoesNotContain("void M", header);
        }

        [Fact]
        public void BlockHeaderBefore_LiteralParensAndBracesDoNotShiftDepth()
        {
            // 字面量里的 ')' / '}' 不得参与深度或边界计算（否则块头会被提前截断或多吞）
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        if (s == \"}\" && IsOk(\")\"))",
                "        {",
                "            Call();",
                "        }",
                "    }",
                "}");
            int call = src.IndexOf("Call();", StringComparison.Ordinal);
            int ifBody = SourceLockKit.EnclosingBlockOpeners(src, call)[0];

            string header = SourceLockKit.BlockHeaderBefore(src, ifBody);

            Assert.Equal("if (s == \"}\" && IsOk(\")\"))", header);
        }

        // ---------- 3. ExtractMethodBodyCode（剥字面量契约）直接单测 ----------

        [Fact]
        public void ExtractCode_StripsStringCharAndCommentContent_KeepsCodeAndBraces()
        {
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        string s = \"{\";   // \"}\" 注释里的",
                "        char c = '}';",
                "        int keep = 10;",
                "    }",
                "    void N() { }",
                "}");

            string code = SourceLockKit.ExtractMethodBodyCode(src, "void M()");

            // 字面量内容与注释被整体剔除，只留可执行代码（与旧 SkillNameAuditTests 契约一致）
            Assert.Contains("int keep = 10;", code);
            Assert.DoesNotContain("\"{\"", code);
            Assert.DoesNotContain("'}'", code);
            Assert.DoesNotContain("注释里的", code);
            Assert.DoesNotContain("void N()", code);
            // 剥字面量契约的区分度：旧实现（认普通字符串/注释，不认 verbatim/插值/char）在此必错
            AssertNaiveCodeDiverges(src, "void M()");
        }

        [Fact]
        public void ExtractCode_VerbatimAndInterpolationLiterals_DoNotBreakPairing()
        {
            // verbatim 只留 "}"、插值洞内只留 "}"：旧实现（不认这两类）会提前收尾。
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        string v = @\"}\";",
                "        string i = $\"y={F(\"}\")} z\";",
                "        int keep2 = 11;",
                "    }",
                "    void N() { }",
                "}");

            string code = SourceLockKit.ExtractMethodBodyCode(src, "void M()");

            Assert.Contains("int keep2 = 11;", code);
            Assert.DoesNotContain("void N()", code);
            AssertNaiveCodeDiverges(src, "void M()");
        }

        [Fact]
        public void ExtractCode_UnbalancedBody_Fails()
        {
            string src = Lines("class A", "{", "    void M()", "    {", "        if (a) {", "}");

            Exception ex = Assert.ThrowsAny<Exception>(() => SourceLockKit.ExtractMethodBodyCode(src, "void M()"));

            Assert.Contains("不闭合", ex.Message);
        }

        // ---------- 4. StripComments（单源版：字符串/char 原文保留） ----------

        [Fact]
        public void StripComments_DropsCommentsButKeepsStringAndCharLiteralsIntact()
        {
            string src = Lines(
                "int a = 1; // 行注释 {\"x\"}",
                "string u = \"http://example.com/*not-a-comment*/\";",
                "char q = '/';",
                "/* 块注释 */ int b = 2;");

            string stripped = SourceLockKit.StripComments(src);

            Assert.Contains("int a = 1; ", stripped);
            Assert.DoesNotContain("行注释", stripped);
            Assert.DoesNotContain("块注释", stripped);
            // 字符串/char 里的注释符与花括号必须原样保留（这正是旧 StripCommentsSimple 的失真点）
            Assert.Contains("\"http://example.com/*not-a-comment*/\"", stripped);
            Assert.Contains("char q = '/';", stripped);
            Assert.Contains("int b = 2;", stripped);
            // 行注释后的换行保留（不把两行粘成一行）
            Assert.Contains("int a = 1; \nstring u", stripped.Replace("  \n", " \n"));
        }

        [Fact]
        public void StripComments_VerbatimAndInterpolationLiterals_SurviveVerbatim()
        {
            string src = "string v = @\"a\"\"//b\"; // 真注释\nstring i = $\"{x}//\";\n";

            string stripped = SourceLockKit.StripComments(src);

            Assert.Contains("@\"a\"\"//b\"", stripped);
            Assert.Contains("$\"{x}//\"", stripped);
            Assert.DoesNotContain("真注释", stripped);
        }

        // ---------- 5. 通用切块基元（锚点切块 / 含签名整块 / 裸起点切块 / 块内归属） ----------

        [Fact]
        public void SliceBracedBlock_LiteralAndCommentBraces_DoNotTruncate()
        {
            string src = Lines(
                "class A",
                "{",
                "    void M()",
                "    {",
                "        string s = \"}\";",
                "        char c = '}';" ,
                "        // } 行注释花括号",
                "        /* } 块注释花括号 */",
                "        Tail();",
                "    }",
                "}");
            int open = src.IndexOf('{', src.IndexOf("void M()", StringComparison.Ordinal));

            string block = SourceLockKit.SliceBracedBlock(src, open);

            Assert.StartsWith("{", block);
            Assert.Contains("string s = \"}\";", block);
            Assert.Contains("char c = '}';", block);
            Assert.Contains("Tail();", block);
            Assert.EndsWith("}", block);
            AssertNaiveSliceDiffers(src, open);
        }

        [Fact]
        public void SliceBracedBlock_NestedBlocks_ReturnWholeOuterBlock()
        {
            string src = Lines(
                "{",
                "    if (a)",
                "    {",
                "        for (int i = 0; i < 3; i++)",
                "        {",
                "            Body(i);",
                "        }",
                "    }",
                "    Tail();",
                "}");

            string block = SourceLockKit.SliceBracedBlock(src, 0);

            Assert.Contains("for (int i = 0; i < 3; i++)", block);
            Assert.Contains("Tail();", block);
            Assert.Equal(src.TrimEnd('\n'), block);
        }

        [Fact]
        public void SliceBracedBlock_InvalidIndexOrUnbalanced_ReturnsEmpty()
        {
            Assert.Equal("", SourceLockKit.SliceBracedBlock("{ a; ", 0));
            Assert.Equal("", SourceLockKit.SliceBracedBlock("abc", 0));
            Assert.Equal("", SourceLockKit.SliceBracedBlock("{}", -1));
            Assert.Equal("", SourceLockKit.SliceBracedBlock("{}", 9));
            Assert.Equal("", SourceLockKit.SliceBracedBlock(null, 0));
        }

        [Fact]
        public void IsInsideBracedBlock_LiteralBraceInsideBlock_DoesNotEndBlockEarly()
        {
            string src = Lines(
                "void M()",
                "{",
                "    if (Suppress())",
                "    {",
                "        string s = \"}\";",
                "        Dust();",
                "    }",
                "    Boom();",
                "}");
            int gate = src.IndexOf("if (Suppress())", StringComparison.Ordinal);
            int dust = src.IndexOf("Dust();", StringComparison.Ordinal);
            int boom = src.IndexOf("Boom();", StringComparison.Ordinal);

            Assert.True(SourceLockKit.IsInsideBracedBlock(src, gate, dust), "块内语句必须判在块内");
            Assert.False(SourceLockKit.IsInsideBracedBlock(src, gate, boom), "块外语句必须判在块外");
            Assert.False(SourceLockKit.IsInsideBracedBlock(src, -1, dust), "锚点非法 ⇒ false");
            Assert.False(SourceLockKit.IsInsideBracedBlock(src, gate, -1), "针非法 ⇒ false");

            // 本用例只覆盖块内字面量；锚点行内字面量形态见 XML 注释的失配说明。

            // 区分度锁：旧裸计数实现被字符串里的 '}' 提前收块，会把 Dust() 判到块外
            Assert.NotEqual(NaiveIsInsideBracedBlock(src, gate, dust), SourceLockKit.IsInsideBracedBlock(src, gate, dust));
        }

        [Fact]
        public void ExtractBracedBlockAfter_AnchorWithLiteralBraces_ReturnsWholeBlock()
        {
            string src = Lines(
                "void M()",
                "{",
                "    if (BeastScaleRules.IsVesselArchetype(soul.SoulId, soul.SoulCategory))",
                "    {",
                "        string tag = \"}\";",
                "        Glow();",
                "    }",
                "    Tail();",
                "}");
            string anchor = "if (BeastScaleRules.IsVesselArchetype(soul.SoulId, soul.SoulCategory))";

            string block = SourceLockKit.ExtractBracedBlockAfter(src, anchor, "守卫签名");

            Assert.StartsWith("{", block);
            Assert.Contains("Glow();", block);
            Assert.DoesNotContain("Tail();", block);
            Assert.EndsWith("}", block);
        }

        [Fact]
        public void ExtractBracedBlockAfter_MissingAnchorOrUnbalanced_Fails()
        {
            Assert.ThrowsAny<Exception>(() => SourceLockKit.ExtractBracedBlockAfter("void M() { }", "if (Nope())", "守卫签名"));
            Assert.ThrowsAny<Exception>(() => SourceLockKit.ExtractBracedBlockAfter("if (a) { b;", "if (a)", "守卫签名"));
        }

        [Fact]
        public void ExtractMethodBlockIncludingSignature_KeepsSignaturePrefix()
        {
            string src = Lines(
                "class A",
                "{",
                "    private void M()",
                "    {",
                "        string s = \"}\";",
                "        Tail();",
                "    }",
                "}");

            string block = SourceLockKit.ExtractMethodBlockIncludingSignature(src, "private void M()");

            Assert.StartsWith("private void M()", block);
            Assert.Contains("Tail();", block);
            Assert.EndsWith("}", block);
            Assert.ThrowsAny<Exception>(() => SourceLockKit.ExtractMethodBlockIncludingSignature(src, "private void Nope()"));
        }

        // ---------- helpers ----------

        /// <summary>
        /// 旧「裸花括号配平」提取器的影子实现（与 base 各文件被删掉的实现逐行同构）：
        /// 只认签名后的第一个 '{' 与裸 '{'/'}' 计数，不识别任何字面量/注释。
        /// 用途：证明每个正向用例**对旧实现也有区分度**（否则助手退化时该用例不会红）。
        /// </summary>
        private static string NaiveExtractMethodBody(string text, string signature)
        {
            int sig = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(sig >= 0, "未找到方法签名：" + signature);
            int open = text.IndexOf('{', sig);
            Assert.True(open > sig, "方法签名后缺少方法体：" + signature);
            int depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}')
                {
                    depth--;
                    if (depth == 0) return text.Substring(open, i - open + 1);
                }
            }
            throw new InvalidOperationException("方法体花括号不闭合：" + signature);
        }

        /// <summary>
        /// 旧 `ExtractMethodBodyCode` 的影子实现（与 base `SkillNameAuditTests` 逐行同构）：
        /// 剥普通字符串（含 \ 转义）与注释、保留 char 原文 —— 不认 verbatim / 插值 / char 内花括号。
        /// </summary>
        private static string NaiveExtractMethodBodyCode(string text, string signature)
        {
            int sig = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(sig >= 0, "未找到方法签名：" + signature);
            int open = text.IndexOf('{', sig);
            Assert.True(open > sig, "方法签名后缺少方法体：" + signature);
            var sb = new System.Text.StringBuilder();
            int depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"')
                {
                    int q = i + 1;
                    while (q < text.Length)
                    {
                        if (text[q] == '\\') { q += 2; continue; }
                        if (text[q] == '"') break;
                        q++;
                    }
                    i = q;
                    continue;
                }
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    int nl = text.IndexOf('\n', i);
                    i = nl < 0 ? text.Length - 1 : nl;
                    continue;
                }
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = close < 0 ? text.Length - 1 : close + 1;
                    continue;
                }
                if (c == '{') depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) return sb.ToString();
                }
                sb.Append(c);
            }
            throw new InvalidOperationException("方法体花括号不闭合：" + signature);
        }

        /// <summary>正向用例的硬判据：kit 出结果，旧裸配平必须「抛错」或「给出不同结果」。</summary>
        private static void AssertNaiveDiverges(string src, string signature)
        {
            string kit = SourceLockKit.ExtractMethodBody(src, signature);

            string naive = null;
            Exception naiveError = null;
            try
            {
                naive = NaiveExtractMethodBody(src, signature);
            }
            catch (Exception e)
            {
                naiveError = e;
            }

            Assert.True(
                naiveError != null || naive != kit,
                "该用例对裸配平提取器无区分度（旧实现同样通过 ⇒ 助手退化时本用例不会红）：" + signature);
        }

        private static void AssertNaiveCodeDiverges(string src, string signature)
        {
            string kit = SourceLockKit.ExtractMethodBodyCode(src, signature);

            string naive = null;
            Exception naiveError = null;
            try
            {
                naive = NaiveExtractMethodBodyCode(src, signature);
            }
            catch (Exception e)
            {
                naiveError = e;
            }

            Assert.True(
                naiveError != null || naive != kit,
                "该用例对旧剥字面量实现无区分度（旧实现同样通过）：" + signature);
        }

        private static string Lines(params string[] lines)
        {
            return string.Join("\n", lines) + "\n";
        }

        /// <summary>
        /// 旧「裸花括号计数」切片（与 base 各文件被替换的 SliceBracedBlock 逐行同构）：
        /// 不跳过字面量/注释，靶面里出现带花括号的字面量就提前截断。
        /// </summary>
        private static string NaiveSliceBracedBlock(string text, int openBraceIdx)
        {
            int depth = 0;
            for (int i = openBraceIdx; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}')
                {
                    depth--;
                    if (depth == 0) return text.Substring(openBraceIdx, i - openBraceIdx + 1);
                }
            }
            return string.Empty;
        }

        /// <summary>区分度硬判据：字面量含花括号的靶面上，kit 切片必须与旧裸切片不同（否则用例不会在退化时红）。</summary>
        private static void AssertNaiveSliceDiffers(string src, int openBraceIdx)
        {
            string kit = SourceLockKit.SliceBracedBlock(src, openBraceIdx);
            string naive = NaiveSliceBracedBlock(src, openBraceIdx);
            Assert.NotEqual(naive, kit);
        }

        /// <summary>旧「裸计数」块内归属（与 base SkillDisplacementFamily/SkillEntityParams 的 IsInsideGateBlock 逐行同构）。</summary>
        private static bool NaiveIsInsideBracedBlock(string body, int gateIndex, int needleIndex)
        {
            int open = body.IndexOf('{', gateIndex);
            if (open < 0 || needleIndex < open) return false;
            int depth = 0;
            for (int i = open; i < body.Length; i++)
            {
                if (body[i] == '{') depth++;
                else if (body[i] == '}')
                {
                    depth--;
                    if (depth == 0) return needleIndex < i;
                }
            }
            return false;
        }
    }
}
