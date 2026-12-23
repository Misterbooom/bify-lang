#nullable enable
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.Execution;

[TestFixture]
[Category("E2E")]
public class PanicTests : BifyTestBase
{
    private static void AssertPanic(string code, string expectedMessage, int expectedLine)
    {
        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(1), $"Expected exit code 1. Stdout: {result.Stdout}\nStderr: {result.Stderr}");
        Assert.That(result.Stderr, Does.Contain($"Panic at line {expectedLine}: {expectedMessage}"));
    }

    [Test]
    public void E2E_IntDivisionByZero_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        func main() -> i32 {
            val a: i32 = 10;
            val b: i32 = 0;
            val c: i32 = a / b;
            return c;
        }
        """, "division by zero", 4);
    }

    [Test]
    public void E2E_IntModuloByZero_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        func main() -> i32 {
            val a: i32 = 10;
            val b: i32 = 0;
            val c: i32 = a % b;
            return c;
        }
        """, "division by zero", 4);
    }

    [Test]
    public void E2E_CompoundDivisionAssignmentByZero_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        func main() -> i32 {
            mut a: i32 = 10;
            val b: i32 = 0;
            a /= b;
            return a;
        }
        """, "division by zero", 4);
    }

    [Test]
    public void E2E_FloatDivisionByZero_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        func main() -> i32 {
            val a: float = 10.0;
            val b: float = 0.0;
            val c: float = a / b;
            return 0;
        }
        """, "division by zero", 4);
    }

    [Test]
    public void E2E_DoubleDivisionByZero_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        func main() -> i32 {
            val a: double = 10.0;
            val b: double = 0.0;
            val c: double = a / b;
            return 0;
        }
        """, "division by zero", 4);
    }

    [Test]
    public void E2E_NonZeroDivisionAndModulo_Succeeds()
    {
        AssertExecution("""
        func main() -> i32 {
            val a: i32 = 21;
            val b: i32 = 4;
            println(a / b, " ", a % b);
            return 0;
        }
        """, "5 1");
    }

    [Test]
    public void E2E_NullFieldRead_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        class Box {
            public mut x: i32;
            public constructor(x: i32) { this.x = x; }
        }

        func main() -> i32 {
            val b: Box = null;
            val v: i32 = b.x;
            return v;
        }
        """, "null pointer dereference", 8);
    }

    [Test]
    public void E2E_NullFieldWrite_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        class Box {
            public mut x: i32;
            public constructor(x: i32) { this.x = x; }
        }

        func main() -> i32 {
            val b: Box = null;
            b.x = 42;
            return 0;
        }
        """, "null pointer dereference", 8);
    }

    [Test]
    public void E2E_NullRValueFieldRead_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        class Box {
            public mut x: i32;
            public constructor(x: i32) { this.x = x; }
        }

        func getNull() -> Box {
            return null;
        }

        func main() -> i32 {
            val v: i32 = getNull().x;
            return v;
        }
        """, "null pointer dereference", 11);
    }

    [Test]
    public void E2E_NullChainedFieldRead_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        class Inner {
            public mut value: i32;
            public constructor(v: i32) { this.value = v; }
        }

        class Outer {
            public mut inner: Inner;
            public constructor() { this.inner = null; }
        }

        func main() -> i32 {
            val root: Outer = new Outer();
            val v: i32 = root.inner.value;
            return v;
        }
        """, "null pointer dereference", 13);
    }

    [Test]
    public void E2E_ExpiredWeakFieldRead_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        class Box {
            public mut x: i32;
            public constructor(x: i32) { this.x = x; }
        }

        func main() -> i32 {
            weak mut w: Box = null;
            if (true) {
                val b: Box = new Box(99);
                w = b;
            }
            val v: i32 = w.x;
            return v;
        }
        """, "null pointer dereference", 12);
    }

    [Test]
    public void E2E_NullNonVirtualMethodCall_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        class Greeter {
            public func greet() -> i32 {
                return 1;
            }
        }

        func main() -> i32 {
            val g: Greeter = null;
            return g.greet();
        }
        """, "null pointer dereference", 9);
    }

    [Test]
    public void E2E_NullVirtualMethodCall_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        class Base {
            public virtual func calc() -> i32 {
                return 1;
            }
        }

        func main() -> i32 {
            val b: Base = null;
            return b.calc();
        }
        """, "null pointer dereference", 9);
    }

    [Test]
    public void E2E_ExpiredWeakMethodCall_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        class Greeter {
            public func greet() -> i32 {
                return 1;
            }
        }

        func main() -> i32 {
            weak mut w: Greeter = null;
            if (true) {
                val g: Greeter = new Greeter();
                w = g;
            }
            return w.greet();
        }
        """, "null pointer dereference", 13);
    }

    [Test]
    public void E2E_StaticAndStructAccess_DoNotPanic()
    {
        AssertExecution("""
        class Counter {
            public static mut count: i32 = 10;
            public static func inc() -> i32 {
                Counter.count = Counter.count + 1;
                return Counter.count;
            }
        }

        struct Point {
            mut x: i32;
            mut y: i32;
            public func sum() -> i32 {
                return this.x + this.y;
            }
        }

        func main() -> i32 {
            val p: Point = new Point(x: 3, y: 4);
            println(Counter.inc(), " ", p.sum());
            return 0;
        }
        """, "11 7");
    }

    [Test]
    public void IR_EmitsPanicDeclarationAndCheckBlocks()
    {
        using var m = Bify.Compile("""
        class Box {
            public mut x: i32;
            public constructor(x: i32) { this.x = x; }
            public func getX() -> i32 { return this.x; }
        }

        func test(a: i32, b: i32, box: Box) -> i32 {
            val q: i32 = a / b;
            return q + box.x + box.getX();
        }
        """);
        m.AssertValid();
        string ir = m.IR;
        Assert.That(ir, Does.Contain("declare void @__bify_panic(ptr, i32)"));
        Assert.That(ir, Does.Contain("panic.div_zero"));
        Assert.That(ir, Does.Contain("panic.null_ref"));
        Assert.That(ir, Does.Contain("unreachable"));
    }

    [Test]
    public void E2E_RuntimePanic_ReportsBifySourceLineInsteadOfRuntimeCLine()
    {
        AssertPanic("""
        private extern func __bify_raw_alloc(size: i64) -> i8*;

        func main() -> i32 {
            val x: i32 = 1;
            unsafe {
                val p = __bify_raw_alloc(-1);
            }
            return x;
        }
        """, "Out of memory during __bify_raw_alloc", 6);
    }
}
