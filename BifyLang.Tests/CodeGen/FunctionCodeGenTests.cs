#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class FunctionCodeGenTests : BifyTestBase
{
    [Test]
    public void CodeGen_DuplicateParameterNameThrows()
    {
        AssertCompileError("func badFunc(x: i32, x: float) {}", DiagnosticKind.NAME);
    }

    [Test]
    public void CodeGen_NonVoidWithoutReturnThrows()
    {
        AssertCompileError("func badFunc() -> i32 {}", DiagnosticKind.TYPE);
    }
}
