#nullable enable
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Validators;
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.Semantics;

[TestFixture]
public class FunctionPathCheckerTests : BifyTestBase
{
    private static void ParseAndCheck(string code, CodeGenContext ctx)
    {
        var module = Bify.Parse(code, ctx.Diagnostics);
        foreach (var child in module.ChildNodes)
        {
            if (child is AstFunctionDecl fn)
            {
                _ = new FunctionPathChecker(fn, ctx);
            }
            else if (child is AstClass cls && cls.BodyNode is AstBlock block)
            {
                foreach (var member in block.ChildNodes)
                {
                    if (member is AstFunctionDecl method)
                        _ = new FunctionPathChecker(method, ctx);
                }
            }
        }
    }

    private static void AssertSuccess(string code)
    {
        using var ctx = new CodeGenContext();
        ParseAndCheck(code, ctx);
        Assert.That(ctx.Diagnostics.HasErrors, Is.False,
            $"Expected no error, but got: [{string.Join("; ", ctx.Diagnostics.Diagnostics.Select(d => $"{d.Kind}: {d.Message}"))}]");
    }

    private static void AssertTypeError(string code, string? expectedSubstring = null)
    {
        using var ctx = new CodeGenContext();
        BifyAssert.ActionThrows(DiagnosticKind.TYPE, () => ParseAndCheck(code, ctx), expectedSubstring, ctx.Diagnostics);
    }

    [Test]
    public void PathCheck_SimpleReturn()
    {
        AssertSuccess("func getVal() -> i32 { return 42; }");
    }

    [Test]
    public void PathCheck_IfElseBothReturn()
    {
        AssertSuccess("func max(a: i32, b: i32) -> i32 { if (a > b) { return a; } else { return b; } }");
    }

    [Test]
    public void PathCheck_IfElseIfElseAllReturn()
    {
        AssertSuccess("func sign(x: i32) -> i32 { if (x > 0) { return 1; } else if (x < 0) { return -1; } else { return 0; } }");
    }

    [Test]
    public void PathCheck_VoidNoReturn()
    {
        AssertSuccess("func doWork() { val a: i32 = 1; val b: i32 = 2; }");
    }

    [Test]
    public void PathCheck_VoidEmptyReturn()
    {
        AssertSuccess("func doWork(a: i32) { if (a > 0) { return; } val b: i32 = 2; }");
    }

    [Test]
    public void PathCheck_EarlyReturnDeadCodePruned()
    {
        AssertSuccess("func compute() -> i32 { return 100; val dead: i32 = 50; }");
    }

    [Test]
    public void PathCheck_InfiniteWhileReturns()
    {
        AssertSuccess("func loopForever() -> i32 { while (true) { return 1; } }");
    }

    [Test]
    public void PathCheck_InfiniteForIfElseReturns()
    {
        AssertSuccess("func loopForever() -> i32 { for (mut i: i32 = 0; true; i = i + 1) { if (i > 5) { return 1; } else { return 2; } } }");
    }

    [Test]
    public void PathCheck_InfiniteForTrueConditionReturns()
    {
        AssertSuccess("func loopForever() -> i32 { for (mut i: i32 = 0; true; i = i + 1) { return 1; } }");
    }

    [Test]
    public void PathCheck_ConstructorVoidAllowed()
    {
        AssertSuccess("class TestClass { mut x: i32; constructor(v: i32) { this.x = v; return; } }");
    }

    [Test]
    public void PathCheck_SwitchAllReturn()
    {
        AssertSuccess("func getVal(x: i32) -> i32 { switch (x) { case 1 { return 10; } case 2 { return 20; } default { return 0; } } }");
    }

    [Test]
    public void PathCheck_SwitchAllReturnWithDeadBreakAfterReturn()
    {
        AssertSuccess("func getVal(x: i32) -> i32 { switch (x) { case 1 { return 10; break; } default { return 0; break; } } }");
    }

    [Test]
    public void PathCheck_InfiniteWhileReturns_CompilesToValidLlvmIr()
    {
        AssertValidFunction("func loopForever() -> i32 { while (true) { return 1; } }", "loopForever");
    }

    [Test]
    public void PathCheck_InfiniteForReturns_CompilesToValidLlvmIr()
    {
        AssertValidFunction("func loopForever() -> i32 { for (mut i: i32 = 0; true; i++) { return 1; } }", "loopForever");
    }

    [Test]
    public void PathCheck_ClassMethodMissingReturn_ReportsDiagnosticAndRecovers()
    {
        BifyAssert.CompileError("""
        class Calc {
            public func bad() -> i32 {
                val x: i32 = 1;
            }
            public func good() -> i32 {
                return 2;
            }
        }
        func main() -> i32 { return 0; }
        """, DiagnosticKind.TYPE, "missing return value of type 'i32'");
    }

    [TestCase("func missing() -> i32 { val a: i32 = 5; }", "missing return value of type 'i32'", TestName = "PathCheck_MissingReturnNonVoid")]
    [TestCase("func check(a: i32) -> i32 { if (a > 0) { return a; } }", "missing return value of type 'i32'", TestName = "PathCheck_IfWithoutElseFails")]
    [TestCase("func check(a: i32) -> i32 { if (a > 0) { val x: i32 = 1; } else { return 2; } }", "missing return value of type 'i32'", TestName = "PathCheck_IfElseBranchMissingReturn")]
    [TestCase("func getValue() -> i32 { return; }", "expected type 'i32', found 'void'", TestName = "PathCheck_EmptyReturnInNonVoid")]
    [TestCase("func doWork() { return 42; }", "cannot return value from 'void' function", TestName = "PathCheck_ValueReturnInVoidFails")]
    [TestCase("func compute() -> i32 { return 10; return; }", "expected type 'i32', found 'void'", TestName = "PathCheck_InvalidDeadReturnAfterValidReturnFails")]
    [TestCase("class BadCtor { constructor() { return 1; } }", "cannot return value from 'void' function", TestName = "PathCheck_ValueReturnInConstructorFails")]
    [TestCase("func loop() -> i32 { while (true) { break; } }", "missing return value of type 'i32'", TestName = "PathCheck_WhileTrueWithBreakDoesNotGuaranteeReturn")]
    [TestCase("func loop() -> i32 { for (mut i: i32 = 0; true; i = i + 1) { break; } }", "missing return value of type 'i32'", TestName = "PathCheck_ForInfiniteWithBreakDoesNotGuaranteeReturn")]
    [TestCase("func loop() -> i32 { for (mut i: i32 = 0; i < 10; i = i + 1) { return 1; } }", "missing return value of type 'i32'", TestName = "PathCheck_FiniteForDoesNotGuaranteeReturn")]
    [TestCase("func getVal(x: i32) -> i32 { switch (x) { case 1 { return 10; } } }", "missing return value of type 'i32'", TestName = "PathCheck_SwitchMissingDefaultFails")]
    [TestCase("func getVal(x: i32, y: i32) -> i32 { switch (x) { case 1 { if (y > 0) { break; } return 10; } default { return 0; } } }", "missing return value of type 'i32'", TestName = "PathCheck_SwitchConditionalBreakBeforeReturnFails")]
    public void PathCheck_FailureCases(string code, string expectedSubstring)
    {
        AssertTypeError(code, expectedSubstring);
    }
}
