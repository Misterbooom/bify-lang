#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class ExternCodeGenTests : BifyTestBase
{
    [Test]
    public void ExternCall_OutsideUnsafeContext_FailsWithTypeError()
    {
        string code = """
        extern func ext_add(a: i32, b: i32) -> i32;

        func test() -> i32 {
            return ext_add(1, 2);
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void ExternCall_InsideUnsafeFuncAndUnsafeBlock_CompilesToValidIr()
    {
        string code = """
        extern func ext_add(a: i32, b: i32) -> i32;

        unsafe func helper() -> i32 {
            return ext_add(10, 20);
        }

        func test() -> i32 {
            unsafe {
                return helper() + ext_add(5, 7);
            }
        }
        func main() {}
        """;

        AssertValidFunction(code);
    }

    [Test]
    public void ExternDecl_WithBody_FailsWithSyntaxError()
    {
        string code = """
        extern func ext_bad(a: i32) -> i32 {
            return a;
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.SYNTAX);
    }

    [Test]
    public void ExternFlag_OnClassMethod_FailsWithAttributeError()
    {
        string code = """
        class Foo {
            public extern func bar();
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.ATTRIBUTE);
    }

    [Test]
    public void ExternFlag_OnStructMethod_FailsWithAttributeError()
    {
        string code = """
        struct Foo {
            val x: i32;
            public extern func bar();
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.ATTRIBUTE);
    }

    [Test]
    public void ExternDecl_PrivateCrossModuleCall_FailsWithAttributeError()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "secret.bify"), """
            extern func hidden_ext(x: i32) -> i32;
            """);

            string mainFile = Path.Combine(tempDir, "main.bify");
            File.WriteAllText(mainFile, """
            import "./secret.bify";

            func main() -> i32 {
                unsafe {
                    return secret.hidden_ext(1);
                }
            }
            """);

            var diagnostics = new DiagnosticBag();
            try
            {
                using var compiled = Bify.Compile(File.ReadAllText(mainFile), diagnostics, mainFile);
            }
            catch (BifyCompilationException)
            {
            }

            Assert.That(
                diagnostics.Diagnostics.Any(d => d.Kind == DiagnosticKind.ATTRIBUTE),
                Is.True,
                $"Expected ATTRIBUTE diagnostic, got: [{string.Join("; ", diagnostics.Diagnostics.Select(d => $"{d.Kind}: {d.Message}"))}]");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Test]
    public void PublicExternDecl_LeakingPrivateStruct_FailsWithAttributeError()
    {
        string code = """
        struct SecretPoint {
            val x: i32;
            val y: i32;
        }

        public extern func bad_extern(p: SecretPoint) -> i32;
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.ATTRIBUTE);
    }

    [Test]
    public void ExternCall_WrongArgCountOnStructReturn_ReportsUserParamCountNotHiddenOutParam()
    {
        string code = """
        struct Point {
            val x: i32;
            val y: i32;
        }

        extern func make_point(x: i32, y: i32) -> Point;

        func test() {
            unsafe {
                val p = make_point(1);
            }
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE, "expected 2 argument(s)");
    }

    [Test]
    public void ExternDecl_ReturningClassWithStructParam_FailsWithTypeError()
    {
        string code = """
        struct Point {
            val x: i32;
            val y: i32;
        }

        class Box {
            public val id: i32 = 1;
        }

        extern func bad_ext(p: Point) -> Box;
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void ExternDecl_ReturningClassWithoutStructParam_FailsWithTypeError()
    {
        string code = """
        class Box {
            public val id: i32 = 1;
        }

        extern func bad_ext() -> Box;
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }
}
