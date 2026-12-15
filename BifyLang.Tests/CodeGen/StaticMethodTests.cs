#nullable enable
using BifyLang.CodeGen;
using BifyLang.CodeGen.Core;
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class StaticMethodTests : BifyTestBase
{
    [Test]
    public void StaticMethod_ParameterlessVoid_ExecutesCorrectly()
    {
        string code = """
        class Logger {
            public static func ping() {
                print("pong");
            }
        }
        func main() -> i32 {
            Logger.ping();
            return 0;
        }
        """;

        AssertExecution(code, "pong", 0);
    }

    [Test]
    public void StaticMethod_WithParametersAndReturn_ExecutesCorrectly()
    {
        string code = """
        class MathOps {
            public static func add(a: i32, b: i32) -> i32 {
                return a + b;
            }
        }
        func main() -> i32 {
            return MathOps.add(10, 32);
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(42));
    }

    [Test]
    public void StaticMethod_WithClassParameter_PreservesArcLifetime()
    {
        string code = """
        class Box {
            public mut value: i32;
            public constructor(v: i32) {
                this.value = v;
            }
            public destructor() {
                print("dtor:", value, ";");
            }
            public static func read(b: Box) -> i32 {
                return b.value;
            }
        }
        func run() -> i32 {
            val b = new Box(19);
            return Box.read(b);
        }
        func main() -> i32 {
            val res = run();
            print("res:", res, ";");
            return 0;
        }
        """;

        AssertExecution(code, "dtor:19;res:19;", 0);
    }

    [Test]
    public void StaticMethod_FactoryReturningClass_ExecutesAndReleasesOnce()
    {
        string code = """
        class Item {
            public mut id: i32;
            public constructor(id: i32) {
                this.id = id;
            }
            public destructor() {
                print("dtor:", id, ";");
            }
            public static func create(id: i32) -> Item {
                return new Item(id);
            }
        }
        func useFactory() -> i32 {
            val item = Item.create(7);
            return item.id;
        }
        func main() -> i32 {
            val id = useFactory();
            print("id:", id, ";");
            return 0;
        }
        """;

        AssertExecution(code, "dtor:7;id:7;", 0);
    }

    [Test]
    public void StaticMethod_CallingAnotherStaticMethod_ExecutesCorrectly()
    {
        string code = """
        class Calc {
            public static func square(x: i32) -> i32 {
                return x * x;
            }
            public static func sumOfSquares(a: i32, b: i32) -> i32 {
                return Calc.square(a) + Calc.square(b);
            }
        }
        func main() -> i32 {
            return Calc.sumOfSquares(3, 4);
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(25));
    }

    [Test]
    public void StaticMethod_NamedAndDefaultArguments_ExecutesCorrectly()
    {
        string code = """
        class Config {
            public static func combine(a: i32, b: i32 = 5) -> i32 {
                return a * 10 + b;
            }
        }
        func main() -> i32 {
            val first = Config.combine(2);
            val second = Config.combine(b: 3, a: 1);
            return first + second;
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(38));
    }

    [Test]
    public void StaticMethod_InAbstractClass_CalledWithoutInstantiation()
    {
        string code = """
        abstract class Base {
            public abstract func instanceOp() -> i32;
            public static func helper(x: i32) -> i32 {
                return x + 15;
            }
        }
        func main() -> i32 {
            return Base.helper(27);
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(42));
    }

    [Test]
    public void StaticClass_WithStaticMethod_ExecutesCorrectly()
    {
        string code = """
        static class Utils {
            public static func triple(x: i32) -> i32 {
                return x * 3;
            }
        }
        func main() -> i32 {
            return Utils.triple(14);
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(42));
    }

    [Test]
    public void StaticMethod_LlvmIr_HasNoThisParameterAndNotInVTable()
    {
        string code = """
        class Widget {
            public virtual func instanceMethod(x: i32) -> i32 {
                return x;
            }
            public static func staticMethod(a: i32, b: i32) -> i32 {
                return a + b;
            }
        }
        func main() -> i32 {
            return Widget.staticMethod(1, 2);
        }
        """;

        using var compiled = Bify.Compile(code);
        compiled.AssertValid();

        var ir = compiled.Module.PrintToString();
        Assert.That(ir, Does.Contain("Widget_staticMethod(i32"));
        var staticFn = compiled.Module.GetNamedFunction(NameMangler.GenerateMethodName("main", "Widget", "staticMethod"));
        Assert.That(staticFn.Handle, Is.Not.EqualTo(IntPtr.Zero));
        Assert.That(staticFn.ParamsCount, Is.EqualTo(2));
    }

    [Test]
    public void PrivateStaticMethod_SameClassAllowed_ExternalRejected()
    {
        string validCode = """
        class Secret {
            private static func hidden() -> i32 {
                return 33;
            }
            public static func reveal() -> i32 {
                return Secret.hidden();
            }
        }
        func main() -> i32 {
            return Secret.reveal();
        }
        """;

        var result = NativeRunner.Run(validCode);
        Assert.That(result.ExitCode, Is.EqualTo(33));

        string invalidCode = """
        class Secret {
            private static func hidden() -> i32 {
                return 33;
            }
        }
        func main() -> i32 {
            return Secret.hidden();
        }
        """;

        AssertCompileError(invalidCode, DiagnosticKind.ATTRIBUTE);
    }

    [Test]
    public void ProtectedStaticMethod_SubclassAllowed_ExternalRejected()
    {
        string validCode = """
        class Base {
            protected static func code() -> i32 {
                return 21;
            }
        }
        class Derived : Base {
            public static func doubled() -> i32 {
                return Base.code() * 2;
            }
        }
        func main() -> i32 {
            return Derived.doubled();
        }
        """;

        var result = NativeRunner.Run(validCode);
        Assert.That(result.ExitCode, Is.EqualTo(42));

        string invalidCode = """
        class Base {
            protected static func code() -> i32 {
                return 21;
            }
        }
        func main() -> i32 {
            return Base.code();
        }
        """;

        AssertCompileError(invalidCode, DiagnosticKind.ATTRIBUTE);
    }

    [Test]
    public void PublicStaticMethod_CrossModule_ExecutesCorrectly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            string moduleFile = Path.Combine(tempDir, "mathmod.bify");
            File.WriteAllText(moduleFile, """
            public class MathUtils {
                public static func square(x: i32) -> i32 {
                    return x * x;
                }
            }
            """);

            string mainFile = Path.Combine(tempDir, "main.bify");
            File.WriteAllText(mainFile, """
            import "./mathmod.bify";
            func main() -> i32 {
                return mathmod.MathUtils.square(6);
            }
            """);

            string outFile = Path.Combine(tempDir, "main.out");
            CompilationHelper.CompileFile(mainFile, outFile, CompilerFlags.NONE);
            Assert.That(File.Exists(outFile), Is.True);

            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = outFile,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            Assert.That(process, Is.Not.Null);
            process!.WaitForExit(5000);
            Assert.That(process.ExitCode, Is.EqualTo(36));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Test]
    public void StaticMethod_CalledOnInstance_Rejected()
    {
        string code = """
        class Foo {
            public static func bar() -> i32 {
                return 1;
            }
        }
        func main() -> i32 {
            val f = new Foo();
            return f.bar();
        }
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void InstanceMethod_CalledOnClassName_Rejected()
    {
        string code = """
        class Foo {
            public func bar() -> i32 {
                return 1;
            }
        }
        func main() -> i32 {
            return Foo.bar();
        }
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void StaticMethod_ReferencingThis_Rejected()
    {
        string code = """
        class Foo {
            public mut x: i32 = 5;
            public static func bar() -> i32 {
                return this.x;
            }
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.NAME);
    }

    [Test]
    public void StaticMethod_ReferencingInstanceField_Rejected()
    {
        string code = """
        class Foo {
            public mut x: i32 = 5;
            public static func bar() -> i32 {
                return x;
            }
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.NAME);
    }

    [Test]
    public void StaticClass_WithNonStaticMethod_Rejected()
    {
        string code = """
        static class BadStatic {
            public func instanceMethod() -> i32 {
                return 1;
            }
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.NAME);
    }

    [Test]
    public void StaticClass_DirectInstantiation_Rejected()
    {
        string code = """
        static class Utils {
            public static func ping() {}
        }
        func main() {
            val u = new Utils();
        }
        """;

        AssertCompileError(code, DiagnosticKind.CANNOT_INSTANTIATE_STATIC_CLASS);
    }

    [Test]
    public void StaticClass_Inheritance_Rejected()
    {
        string code = """
        static class Utils {
            public static func ping() {}
        }
        class Sub : Utils {
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void StaticConstructor_Rejected()
    {
        string code = """
        class Foo {
            public static constructor() {}
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void StaticDestructor_Rejected()
    {
        string code = """
        class Foo {
            public static destructor() {}
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }
}
