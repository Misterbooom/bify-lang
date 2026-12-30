#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class ClassCodeGenTests : BifyTestBase
{
    [Test]
    public void Class_AssignToValAttributeThrows()
    {
        string code = """
        class Box {
            public val value: i32 = 10;
        }
        func test() {
            val b: Box = new Box();
            b.value = 42;
        }
        """;
        BifyAssert.CompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void Class_PrivateAttributeThrowsOutside()
    {
        string code = """
        class Secret {
            private val value: i32 = 100;
        }
        func test() {
            val s: Secret = new Secret();
            val x: i32 = s.value;
        }
        """;
        BifyAssert.CompileError(code, DiagnosticKind.ATTRIBUTE);
    }

    [Test]
    public void Class_PrivateMethodThrowsOutside()
    {
        string code = """
        class Secret {
            private func get() -> i32 {
                return 100;
            }
        }
        func test() {
            val s: Secret = new Secret();
            val x: i32 = s.get();
        }
        """;
        BifyAssert.CompileError(code, DiagnosticKind.ATTRIBUTE);
    }

    [Test]
    public void Class_Inheritance_ProtectedInaccessibleFromOutside()
    {
        string code = """
        class Parent {
            protected val secret: i32 = 42;
        }
        class Child : Parent {
        }
        func test() {
            val c: Child = new Child();
            val x: i32 = c.secret;
        }
        """;
        BifyAssert.CompileError(code, DiagnosticKind.ATTRIBUTE);
    }

    [Test]
    public void Class_Inheritance_InvalidBaseThrows()
    {
        string code = """
        class Child : NonExistent {
        }
        func test() {
        }
        """;
        BifyAssert.CompileError(code, DiagnosticKind.TYPE);
    }
}
