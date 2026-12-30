#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class AssignmentCodeGenTests : BifyTestBase
{
    [Test]
    public void Assign_AssignToConstThrows()
    {
        AssertCompileError("func test() { val c: i32 = 42; c = 100; }", DiagnosticKind.TYPE);
    }

    [Test]
    public void Assign_AssignToValParameterThrows()
    {
        AssertCompileError("func test(a: i32) { a = 10; }", DiagnosticKind.TYPE);
        AssertCompileError("func test(val a: i32) { a = 10; }", DiagnosticKind.TYPE);
    }

    [Test]
    public void Assign_AssignToUndefinedThrows()
    {
        AssertCompileError("func test() { missingVariable = 10; }", DiagnosticKind.NAME);
    }

    [Test]
    public void Assign_IncompatibleTypeThrows()
    {
        AssertCompileError("func test() { mut x: i32 = 10; x = \"cannot assign string to int\"; }", DiagnosticKind.TYPE);
    }
}
