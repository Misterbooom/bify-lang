#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class CallCodeGenTests : BifyTestBase
{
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
