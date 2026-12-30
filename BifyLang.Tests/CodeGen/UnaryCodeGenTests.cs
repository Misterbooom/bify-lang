#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class UnaryCodeGenTests : BifyTestBase
{
    [Test]
    public void Unary_MutateConstThrows()
    {
        AssertCompileError("func test() { val c: i32 = 5; c++; }", DiagnosticKind.TYPE);
    }

    [Test]
    public void Unary_MutateUndefinedThrows()
    {
        AssertCompileError("func test() { missingVar++; }", DiagnosticKind.NAME);
    }

    [Test]
    public void Unary_InvalidStatementThrows()
    {
        AssertCompileError("func test() { -5; }", DiagnosticKind.SYNTAX);
    }
}
