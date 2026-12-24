#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class SwitchCodeGenTests : BifyTestBase
{
    [Test]
    public void Switch_Basic()
    {
        AssertValidFunction("func test(x: i32) { mut y: i32 = 0; switch (x) { case 1 { y = 10; } default { y = 20; } } }");
    }

    [Test]
    public void Switch_MultipleCases()
    {
        AssertValidFunction("func test(x: i32) { mut y: i32 = 0; switch (x) { case 1 { y = 10; } case 2 { y = 20; } case 3 { y = 30; } default { y = 40; } } }");
    }

    [Test]
    public void Switch_DefaultCase()
    {
        AssertValidFunction("func test(x: i32) { mut y: i32 = 0; switch (x) { case 5 { y = 50; } default { y = -1; } } }");
    }

    [Test]
    public void Switch_WithoutDefault()
    {
        AssertValidFunction("func test(x: i32) { mut y: i32 = 0; switch (x) { case 1 { y = 10; } case 2 { y = 20; } } }");
    }

    [Test]
    public void Switch_WithBreak()
    {
        AssertValidFunction("func test(x: i32) { mut y: i32 = 0; switch (x) { case 1 { y = 10; break; } default { y = 20; break; } } }");
    }

    [Test]
    public void Switch_AllBranchesReturn()
    {
        AssertValidFunction("func test(x: i32) -> i32 { switch (x) { case 1 { return 10; } case 2 { return 20; } default { return 30; } } }");
    }

    [Test]
    public void Switch_InsideWhileLoop()
    {
        AssertValidFunction("func test() { mut i: i32 = 0; while (i < 10) { switch (i) { case 5 { break; } } i++; } }");
    }

    [TestCase("c: i8", "case 65 { res = 1; }", TestName = "Switch_CharExpression")]
    [TestCase("x: float", "case 1.5 { res = 1; } case 2.5 { res = 2; }", TestName = "Switch_FloatExpression")]
    [TestCase("d: double", "case 3.14 { res = 314; }", TestName = "Switch_DoubleExpression")]
    public void Switch_TypeExpressions(string param, string cases)
    {
        AssertValidFunction($"func test({param}) {{ mut res: i32 = 0; switch ({param.Split(':')[0]}) {{ {cases} default {{ res = 0; }} }} }}");
    }

    [Test]
    public void Switch_FloatWithBreak()
    {
        AssertValidFunction("func test(x: float) { mut y: i32 = 0; switch (x) { case 1.0 { y = 1; break; } default { y = 2; break; } } }");
    }

    [Test]
    public void Switch_FloatAllBranchesReturn()
    {
        AssertValidFunction("func test(x: float) -> i32 { switch (x) { case 1.0 { return 1; } case 2.0 { return 2; } default { return 3; } } }");
    }

    [Test]
    public void Switch_OnInt_EmitsLlvmSwitchInstruction()
    {
        using var m = Bify.Compile("func test(x: i32) -> i32 { switch (x) { case 1 { return 10; } default { return 0; } } }");
        m.AssertValid();
        Assert.That(m.IR, Does.Contain("switch i32"));
    }

    [Test]
    public void Switch_OnFloat_LowersToCompareChain()
    {
        using var m = Bify.Compile("func test(x: float) -> i32 { switch (x) { case 1.0 { return 10; } default { return 0; } } }");
        m.AssertValid();
        Assert.That(m.IR, Does.Not.Contain("switch float"));
    }

    [Test]
    public void Switch_Fallback_EvaluatesSubjectOnce()
    {
        const string code = """
            func getNum() -> float { return 1.0; }
            func test() -> i32 {
                switch (getNum()) {
                    case 1.0 { return 1; }
                    case 2.0 { return 2; }
                    case 3.0 { return 3; }
                    default { return 0; }
                }
            }
            """;
        using var m = Bify.Compile(code);
        m.AssertValid();

        int callCount = (m.IR.Split("call float @main.getNum(").Length - 1);
        Assert.That(callCount, Is.EqualTo(1));
    }

    [Test]
    public void Switch_OnInt_WithRuntimeCase_LowersToCompareChain()
    {
        const string code = """
            func getCase() -> i32 { return 2; }
            func test(x: i32, a: i32) -> i32 {
                switch (x) {
                    case a { return 10; }
                    case getCase() { return 20; }
                    case 3 { return 30; }
                    default { return 0; }
                }
            }
            """;
        using var m = Bify.Compile(code);
        m.AssertValid();
        Assert.That(m.IR, Does.Not.Contain("switch i32"));
    }

    [Test]
    public void Switch_OnInt_WithRuntimeCase_ExecutesCorrectBranch()
    {
        const string code = """
            func getCase() -> i32 { return 7; }
            func pick(x: i32, a: i32) -> i32 {
                switch (x) {
                    case a { return 10; }
                    case getCase() { return 20; }
                    case 1 + 2 { return 30; }
                    default { return 40; }
                }
            }
            func main() -> i32 {
                val r1: i32 = pick(5, 5);
                val r2: i32 = pick(7, 5);
                val r3: i32 = pick(3, 5);
                val r4: i32 = pick(99, 5);
                return r1 + r2 + r3 + r4;
            }
            """;
        AssertExecution(code, "", expectedExitCode: 100);
    }

    [Test]
    public void Switch_OnInt_WithNegativeConstantCase_EmitsLlvmSwitchInstruction()
    {
        const string code = """
            func test(x: i32) -> i32 {
                switch (x) {
                    case -1 { return 10; }
                    case 1 { return 20; }
                    default { return 0; }
                }
            }
            """;
        using var m = Bify.Compile(code);
        m.AssertValid();
        Assert.That(m.IR, Does.Contain("switch i32"));
    }

    [Test]
    public void Switch_OnUnion_PatternMatch_ExecutesAndReleasesArcCleanly()
    {
        const string code = """
            class Box {
                public mut v: i32;
                public constructor(v: i32) {
                    this.v = v;
                }
            }
            func main() -> i32 {
                mut u: Box | i32 = new Box(15);
                mut sum: i32 = 0;

                switch (u) {
                    case Box as b {
                        u = 7;
                        sum += b.v;
                    }
                    case i32 as n {
                        sum += n;
                    }
                }

                switch (u) {
                    case Box as b {
                        sum += b.v;
                    }
                    case i32 as n {
                        sum += n;
                    }
                }

                u = new Box(20);
                switch (u) {
                    case i32 as n {
                        sum += n;
                    }
                    default {
                        sum += 3;
                    }
                }

                return sum;
            }
            """;
        AssertExecution(code, "", expectedExitCode: 25);
    }

    [Test]
    public void Switch_OnUnion_NonCastCase_FailsWithTypeError()
    {
        const string code = """
            func test() {
                mut u: i32 | float = 1;
                switch (u) {
                    case 1 { }
                }
            }
            """;
        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void Switch_OnUnion_UnknownVariant_FailsWithTypeError()
    {
        const string code = """
            func test() {
                mut u: i32 | float = 1;
                switch (u) {
                    case bool as b { }
                }
            }
            """;
        AssertCompileError(code, DiagnosticKind.TYPE);
    }


}
