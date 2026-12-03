#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class CallCodeGenTests : BifyTestBase
{
    [Test]
    public void Call_VoidNoArgs()
    {
        AssertValidFunction("func foo() {} func test() { foo(); }");
    }

    [Test]
    public void Call_WithArgs()
    {
        AssertValidFunction("func add(a: i32, b: i32) -> i32 { return a + b; } func test() { val res: i32 = add(10, 20); }");
    }

    [Test]
    public void Call_ImplicitArgCast()
    {
        AssertValidFunction("func scale(x: float) -> float { return x; } func test() { val res: float = scale(42); }");
    }

    [Test]
    public void Call_MultipleParametersOrder()
    {
        AssertValidFunction("func sub(a: i32, b: i32) -> i32 { return a - b; } func test() { val res: i32 = sub(10, 3); }");
    }

    [Test]
    public void Call_NestedCalls()
    {
        AssertValidFunction("func inc(x: i32) -> i32 { return x + 1; } func test() { val res: i32 = inc(inc(5)); }");
    }

    [Test]
    public void Call_AsStatement()
    {
        AssertValidFunction("func log(v: i32) {} func test() { log(42); }");
    }

    [Test]
    public void Call_ArgCountMismatchThrows()
    {
        AssertCompileError("func foo(a: i32, b: i32) {} func test() { foo(1); }", DiagnosticKind.TYPE);
    }

    [Test]
    public void Call_UndefinedFunctionThrows()
    {
        AssertCompileError("func test() { undefinedFunc(); }", DiagnosticKind.NAME);
    }
}
