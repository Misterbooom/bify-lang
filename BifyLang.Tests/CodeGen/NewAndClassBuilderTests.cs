#nullable enable
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class NewAndClassBuilderTests : BifyTestBase
{
    [Test]
    public void New_InstantiatesEmptyClass()
    {
        string code = """
        class Dummy {}
        func test() {
            val d: Dummy = new Dummy();
        }
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();

        var dummyType = (ClassType)m.Context.TypeRegistry.GetBifyType("main.Dummy");
        Assert.That(dummyType.VTableGlobal.Handle, Is.Not.EqualTo(System.IntPtr.Zero));
    }

    [Test]
    public void New_NonClassType_Throws() =>
        AssertCompileError("func test() { val x: i32 = new i32(); }", DiagnosticKind.TYPE);

    [Test]
    public void New_ConstructorArgumentMismatch_Throws() =>
        AssertCompileError("""
        class Point {
            public constructor(a: i32, b: i32) {}
        }
        func test() {
            val p: Point = new Point(10);
        }
        """, DiagnosticKind.TYPE);

    [Test]
    public void New_ArgumentsPassedToClassWithoutConstructor_Throws() =>
        AssertCompileError("""
        class Empty {}
        func test() {
            val e: Empty = new Empty(1, 2);
        }
        """, DiagnosticKind.TYPE);
}
