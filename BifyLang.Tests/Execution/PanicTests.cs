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
        func main() -> int {
            val a: int = 10;
            val b: int = 0;
            val c: int = a / b;
            return c;
        }
        """, "division by zero", 4);
    }

    [Test]
    public void E2E_IntModuloByZero_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        func main() -> int {
            val a: int = 10;
            val b: int = 0;
            val c: int = a % b;
            return c;
        }
        """, "division by zero", 4);
    }

    [Test]
    public void E2E_CompoundDivisionAssignmentByZero_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        func main() -> int {
            mut a: int = 10;
            val b: int = 0;
            a /= b;
            return a;
        }
        """, "division by zero", 4);
    }

    [Test]
    public void E2E_FloatDivisionByZero_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        func main() -> int {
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
        func main() -> int {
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
        func main() -> int {
            val a: int = 21;
            val b: int = 4;
            printf("%d %d\n", a / b, a % b);
            return 0;
        }
        """, "5 1");
    }

    [Test]
    public void E2E_NullFieldRead_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        class Box {
            public mut x: int;
            public constructor(x: int) { this.x = x; }
        }

        func main() -> int {
            val b: Box = null;
            val v: int = b.x;
            return v;
        }
        """, "null pointer dereference", 8);
    }

    [Test]
    public void E2E_NullFieldWrite_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        class Box {
            public mut x: int;
            public constructor(x: int) { this.x = x; }
        }

        func main() -> int {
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
            public mut x: int;
            public constructor(x: int) { this.x = x; }
        }

        func getNull() -> Box {
            return null;
        }

        func main() -> int {
            val v: int = getNull().x;
            return v;
        }
        """, "null pointer dereference", 11);
    }

    [Test]
    public void E2E_NullChainedFieldRead_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        class Inner {
            public mut value: int;
            public constructor(v: int) { this.value = v; }
        }

        class Outer {
            public mut inner: Inner;
            public constructor() { this.inner = null; }
        }

        func main() -> int {
            val root: Outer = new Outer();
            val v: int = root.inner.value;
            return v;
        }
        """, "null pointer dereference", 13);
    }

    [Test]
    public void E2E_ExpiredWeakFieldRead_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        class Box {
            public mut x: int;
            public constructor(x: int) { this.x = x; }
        }

        func main() -> int {
            weak mut w: Box = null;
            if (true) {
                val b: Box = new Box(99);
                w = b;
            }
            val v: int = w.x;
            return v;
        }
        """, "null pointer dereference", 12);
    }

    [Test]
    public void E2E_NullNonVirtualMethodCall_PanicsWithLineAndMessage()
    {
        AssertPanic("""
        class Greeter {
            public func greet() -> int {
                return 1;
            }
        }

        func main() -> int {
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
            public virtual func calc() -> int {
                return 1;
            }
        }

        func main() -> int {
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
            public func greet() -> int {
                return 1;
            }
        }

        func main() -> int {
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
            public static mut count: int = 10;
            public static func inc() -> int {
                Counter.count = Counter.count + 1;
                return Counter.count;
            }
        }

        struct Point {
            mut x: int;
            mut y: int;
            public func sum() -> int {
                return this.x + this.y;
            }
        }

        func main() -> int {
            val p: Point = new Point(x: 3, y: 4);
            printf("%d %d\n", Counter.inc(), p.sum());
            return 0;
        }
        """, "11 7");
    }

    [Test]
    public void IR_EmitsPanicDeclarationAndCheckBlocks()
    {
        using var m = Bify.Compile("""
        class Box {
            public mut x: int;
            public constructor(x: int) { this.x = x; }
            public func getX() -> int { return this.x; }
        }

        func test(a: int, b: int, box: Box) -> int {
            val q: int = a / b;
            return q + box.x + box.getX();
        }
        """);
        m.AssertValid();
        string ir = m.IR;
        Assert.That(ir, Does.Contain("declare void @panic(ptr, i32)"));
        Assert.That(ir, Does.Contain("panic.div_zero"));
        Assert.That(ir, Does.Contain("panic.null_ref"));
        Assert.That(ir, Does.Contain("unreachable"));
    }
}
