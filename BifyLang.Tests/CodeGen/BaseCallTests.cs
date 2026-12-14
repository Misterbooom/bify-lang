#nullable enable
using System.IO;
using System.Text.RegularExpressions;
using BifyLang.CodeGen;
using BifyLang.CodeGen.Core;
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class BaseCallTests : BifyTestBase
{
    private static string ExtractFunctionIr(string fullIr, string funcName)
    {
        var pattern = $@"(?m)^define\s+[^{{\n]*@{Regex.Escape(funcName)}\([^{{\n]*\{{(?:[^{{}}]*|\{{[^{{}}]*\}})*\}}";
        var match = Regex.Match(fullIr, pattern);
        if (!match.Success)
            Assert.Fail($"Function '@{funcName}' not found in IR:\n{fullIr}");
        return match.Value;
    }

    [Test]
    public void BaseMethodCall_VirtualOverride_UsesParentVTableSkippingVptr()
    {
        string code = """
        class Base {
            public virtual func getX() -> i32 {
                return 10;
            }
        }
        class Derived : Base {
            public override func getX() -> i32 {
                return base.getX() + 5;
            }
        }
        func main() {}
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();

        var fn = ExtractFunctionIr(m.IR, "main.Derived_getX");
        Assert.That(fn, Does.Not.Contain("%vptr_slot"));
        Assert.That(fn, Does.Contain("@main.Base.vtable, i32 2"));
        Assert.That(fn, Does.Contain("call i32 %getX_fn(ptr %this_ptr)"));
    }

    [Test]
    public void BaseMethodCall_NonVirtual_EmitsDirectCall()
    {
        string code = """
        class Base {
            public func compute(x: i32) -> i32 {
                return x * 2;
            }
        }
        class Derived : Base {
            public func run(x: i32) -> i32 {
                return base.compute(x) + 1;
            }
        }
        func main() {}
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();

        var fn = ExtractFunctionIr(m.IR, "main.Derived_run");
        Assert.That(fn, Does.Not.Contain("%vptr_slot"));
        Assert.That(fn, Does.Not.Contain("@main.Base.vtable"));
        Assert.That(fn, Does.Contain("call i32 @main.Base_compute(ptr %this_ptr"));
    }

    [Test]
    public void BaseConstructorCall_SkipsDuplicateInheritedFieldInit()
    {
        string code = """
        class Node {
            public constructor() {}
        }
        class Base {
            public mut n: Node = new Node();
            public constructor() {}
        }
        class Derived : Base {
            public mut y: i32 = 7;
            public constructor() {
                base();
            }
        }
        func main() {}
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();

        var derivedCtor = ExtractFunctionIr(m.IR, "main.Derived_constructor");
        Assert.That(derivedCtor, Does.Not.Contain("@__bify_gc_alloc"));
        Assert.That(derivedCtor, Does.Contain("call void @main.Base_constructor(ptr %this_ptr)"));
    }

    [Test]
    public void BaseConstructorCall_WithArgumentsAndProtectedCtor_ExecutesCorrectly()
    {
        string code = """
        class Base {
            public mut a: i32;
            public mut b: i32 = 100;
            protected constructor(a: i32, b: i32) {
                this.a = a;
                this.b = b;
            }
        }
        class Derived : Base {
            public mut c: i32 = 5;
            public constructor(a: i32, b: i32, c: i32) {
                base(a, b: b);
                this.c = c;
            }
            public func sum() -> i32 {
                return a + b + c;
            }
        }
        func main() -> i32 {
            val d = new Derived(10, 20, 12);
            return d.sum();
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(42));
    }

    [Test]
    public void BaseConstructorCall_DefaultSynthesizedParentCtor_ExecutesCorrectly()
    {
        string code = """
        class Base {
            public val seed: i32 = 30;
        }
        class Derived : Base {
            public mut extra: i32;
            public constructor(e: i32) {
                base();
                this.extra = e;
            }
        }
        func main() -> i32 {
            val d = new Derived(12);
            return d.seed + d.extra;
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(42));
    }

    [Test]
    public void BaseConstructorCall_WithArcFieldsAndParameters_NoMemoryLeak()
    {
        string code = """
        class Payload {
            public mut v: i32;
            public constructor(v: i32) {
                this.v = v;
            }
            public destructor() {
                print("p:", v, ";");
            }
        }
        class Base {
            public mut owned: Payload = new Payload(1);
            public mut injected: Payload;
            public constructor(p: Payload) {
                this.injected = p;
            }
        }
        class Mid : Base {
            public mut midOwned: Payload = new Payload(2);
            public constructor(p: Payload) {
                base(p);
            }
        }
        class Leaf : Mid {
            public mut leafOwned: Payload = new Payload(3);
            public constructor(p: Payload) {
                base(p);
            }
            public func total() -> i32 {
                return owned.v + injected.v + midOwned.v + leafOwned.v;
            }
        }
        func run() -> i32 {
            val arg = new Payload(10);
            val leaf = new Leaf(arg);
            return leaf.total();
        }
        func main() -> i32 {
            val t = run();
            print("total:", t);
            return 0;
        }
        """;

        AssertExecution(code, "p:3;p:2;p:1;p:10;total:16", 0);
    }

    [Test]
    public void BaseMethodCall_MultiLevelVirtualNonVirtualAndArcReturn_ExecutesCorrectly()
    {
        string code = """
        class Tag {
            public mut code: i32;
            public constructor(c: i32) {
                this.code = c;
            }
        }
        abstract class Root {
            public virtual func score() -> i32 {
                return 10;
            }
            public virtual func makeTag() -> Tag {
                return new Tag(7);
            }
            protected func bonus() -> i32 {
                return 3;
            }
        }
        class Mid : Root {
            public override func score() -> i32 {
                return base.score() * 2;
            }
        }
        class Leaf : Mid {
            public override func score() -> i32 {
                return base.score() + base.bonus() + base.makeTag().code;
            }
        }
        func main() -> i32 {
            val r: Root = new Leaf();
            return r.score();
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(30));
    }

    [Test]
    public void BaseCall_CrossModuleParentClass_ExecutesCorrectly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            string baseFile = Path.Combine(tempDir, "basemod.bify");
            File.WriteAllText(baseFile, """
            public class Animal {
                public mut energy: i32;
                public constructor(e: i32) {
                    this.energy = e;
                }
                public virtual func speak() -> i32 {
                    return energy;
                }
            }
            """);

            string mainFile = Path.Combine(tempDir, "main.bify");
            File.WriteAllText(mainFile, """
            import "./basemod.bify";
            class Dog : basemod.Animal {
                public mut mult: i32;
                public constructor(e: i32, m: i32) {
                    base(e);
                    this.mult = m;
                }
                public override func speak() -> i32 {
                    return base.speak() * mult;
                }
            }
            func main() -> i32 {
                val a: basemod.Animal = new Dog(6, 7);
                println(a.speak());
                return 0;
            }
            """);

            string outFile = Path.Combine(tempDir, "main.out");
            CompilationHelper.CompileFile(mainFile, outFile, CompilerFlags.NONE);
            Assert.That(File.Exists(outFile), Is.True);

            var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(outFile)
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                Environment = { ["BIFY_LEAK_CHECK"] = "1" }
            })!;
            string stdout = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();
            Assert.That(proc.ExitCode, Is.EqualTo(0));
            Assert.That(stdout.Trim(), Is.EqualTo("42"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public void BaseCall_OutsideClass_Rejected()
    {
        AssertCompileError("func main() { base(); }", DiagnosticKind.TYPE);
        AssertCompileError("func main() { base.foo(); }", DiagnosticKind.TYPE);
    }

    [Test]
    public void BaseCall_InStruct_Rejected()
    {
        AssertCompileError("""
        struct Point {
            mut x: i32;
            public func run() {
                base.run();
            }
        }
        func main() {}
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void BaseCall_InClassWithoutParent_Rejected()
    {
        AssertCompileError("""
        class Standalone {
            public constructor() {
                base();
            }
        }
        func main() {}
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        class Standalone {
            public func foo() {
                base.foo();
            }
        }
        func main() {}
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void BaseCall_InStaticMethod_Rejected()
    {
        AssertCompileError("""
        class Base {
            public func foo() {}
        }
        class Derived : Base {
            public static func run() {
                base.foo();
            }
        }
        func main() {}
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void BaseConstructorCall_OutsideConstructor_Rejected()
    {
        AssertCompileError("""
        class Base {
            public constructor() {}
        }
        class Derived : Base {
            public func foo() {
                base();
            }
        }
        func main() {}
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void BaseConstructorCall_NotFirstStatementOrDuplicate_Rejected()
    {
        AssertCompileError("""
        class Base {
            public constructor() {}
        }
        class Derived : Base {
            public mut x: i32;
            public constructor() {
                this.x = 1;
                base();
            }
        }
        func main() {}
        """, DiagnosticKind.SYNTAX);

        AssertCompileError("""
        class Base {
            public constructor() {}
        }
        class Derived : Base {
            public constructor() {
                base();
                base();
            }
        }
        func main() {}
        """, DiagnosticKind.SYNTAX);

        AssertCompileError("""
        class Base {
            public constructor() {}
        }
        class Derived : Base {
            public constructor(c: bool) {
                if (c) {
                    base();
                }
            }
        }
        func main() {}
        """, DiagnosticKind.SYNTAX);
    }

    [Test]
    public void BaseMethodCall_AbstractOrStaticOrMissingOrPrivate_Rejected()
    {
        AssertCompileError("""
        abstract class Base {
            public abstract func compute() -> i32;
        }
        class Derived : Base {
            public override func compute() -> i32 {
                return base.compute();
            }
        }
        func main() {}
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        class Base {
            public static func util() -> i32 { return 1; }
        }
        class Derived : Base {
            public func run() -> i32 {
                return base.util();
            }
        }
        func main() {}
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        class Base {
            private constructor() {}
        }
        class Derived : Base {
            public constructor() {
                base();
            }
        }
        func main() {}
        """, DiagnosticKind.ATTRIBUTE);

        AssertCompileError("""
        class Base {
            private func secret() -> i32 { return 1; }
        }
        class Derived : Base {
            public func run() -> i32 {
                return base.secret();
            }
        }
        func main() {}
        """, DiagnosticKind.ATTRIBUTE);

        AssertCompileError("""
        class Base {}
        class Derived : Base {
            public func run() {
                base.nonExistent();
            }
        }
        func main() {}
        """, DiagnosticKind.ATTRIBUTE);
    }

    [Test]
    public void BaseCall_ArgumentMismatchAndUnsafeCheck_Rejected()
    {
        AssertCompileError("""
        class Base {
            public constructor(a: i32, b: i32) {}
        }
        class Derived : Base {
            public constructor() {
                base(1);
            }
        }
        func main() {}
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        class Base {
            public unsafe func rawOp() {}
        }
        class Derived : Base {
            public func safeOp() {
                base.rawOp();
            }
        }
        func main() {}
        """, DiagnosticKind.TYPE);
    }
}
