#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class UnsafeContextTests : BifyTestBase
{
    [Test]
    public void PointerAdd_OutsideUnsafe_FailsCompilation()
    {
        AssertCompileError("""
        func test() {
            val arr: i32[] = [1, 2, 3];
            val p: i32* = arr.raw;
            val q: i32* = p + 1;
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void PointerSub_OutsideUnsafe_FailsCompilation()
    {
        AssertCompileError("""
        func test() {
            val arr: i32[] = [1, 2, 3];
            val p: i32* = arr.raw;
            val q: i32* = p - 1;
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void PointerDereference_OutsideUnsafe_FailsCompilation()
    {
        AssertCompileError("""
        func test() {
            val arr: i32[] = [10, 20];
            val p: i32* = arr.raw;
            val x: i32 = *p;
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void PointerIndexRead_OutsideUnsafe_FailsCompilation()
    {
        AssertCompileError("""
        func test() {
            val arr: i32[] = [10, 20];
            val p: i32* = arr.raw;
            val x: i32 = p[0];
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void PointerIndexWrite_OutsideUnsafe_FailsCompilation()
    {
        AssertCompileError("""
        func test() {
            val arr: i32[] = [10, 20];
            val p: i32* = arr.raw;
            p[0] = 42;
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void PointerArithmetic_InsideUnsafeBlock_Compiles()
    {
        AssertValidFunction("""
        func test() {
            val arr: i32[] = [1, 2, 3];
            val p: i32* = arr.raw;
            unsafe {
                val q: i32* = p + 1;
                val r: i32* = q - 1;
            }
        }
        """);
    }

    [Test]
    public void PointerArithmetic_InsideUnsafeFunction_Compiles()
    {
        AssertValidFunction("""
        unsafe func test() {
            val arr: i32[] = [1, 2, 3];
            val p: i32* = arr.raw;
            val q: i32* = p + 1;
            val r: i32* = q - 1;
        }
        """);
    }

    [Test]
    public void PointerArithmetic_InsideUnsafeMethod_Compiles()
    {
        using var m = Bify.Compile("""
        class Helper {
            public unsafe func offset(p: i32*) -> i32* {
                return p + 1;
            }
        }

        func main() {
            val arr: i32[] = [1, 2, 3];
            val h: Helper = new Helper();
            unsafe {
                val q: i32* = h.offset(arr.raw);
            }
        }
        """);
        m.AssertValid();
    }

    [Test]
    public void PointerArithmetic_AfterUnsafeBlockCloses_FailsCompilation()
    {
        AssertCompileError("""
        func test() {
            val arr: i32[] = [1, 2, 3];
            val p: i32* = arr.raw;
            unsafe {
                val ok: i32* = p + 1;
            }
            val bad: i32* = p + 1;
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void PointerDereference_AfterUnsafeBlockCloses_FailsCompilation()
    {
        AssertCompileError("""
        func test() {
            val arr: i32[] = [1, 2, 3];
            val p: i32* = arr.raw;
            unsafe {
                val ok: i32* = p + 1;
            }
            val bad: i32 = *p;
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void NestedBlockInsideUnsafe_InheritsUnsafeContext()
    {
        AssertValidFunction("""
        func test() {
            val arr: i32[] = [1, 2, 3];
            val p: i32* = arr.raw;
            unsafe {
                if (true) {
                    val q: i32* = p + 1;
                }
            }
        }
        """);
    }

    [Test]
    public void SiblingBlockAfterUnsafe_DoesNotInheritUnsafeContext()
    {
        AssertCompileError("""
        func test() {
            val arr: i32[] = [1, 2, 3];
            val p: i32* = arr.raw;
            unsafe {
                val ok: i32* = p + 1;
            }
            if (true) {
                val bad: i32* = p + 1;
            }
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void CallUnsafeFunction_OutsideUnsafe_FailsCompilation()
    {
        AssertCompileError("""
        unsafe func danger(p: i32*) -> i32* {
            return p + 1;
        }

        func test() {
            val arr: i32[] = [1, 2, 3];
            val q: i32* = danger(arr.raw);
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void CallUnsafeMethod_OutsideUnsafe_FailsCompilation()
    {
        AssertCompileError("""
        class Worker {
            public unsafe func danger(p: i32*) -> i32* {
                return p + 1;
            }
        }

        func test() {
            val arr: i32[] = [1, 2, 3];
            val w: Worker = new Worker();
            val q: i32* = w.danger(arr.raw);
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void CallUnsafeFunction_InsideUnsafeBlock_Executes()
    {
        AssertExecution("""
        unsafe func advance(p: i32*) -> i32* {
            return p + 1;
        }

        func main() -> i32 {
            val arr: i32[] = [10, 20, 30];
            unsafe {
                val q: i32* = advance(arr.raw);
                printf("ok\n");
            }
            return 0;
        }
        """, "ok");
    }

    [Test]
    public void StructRefToPointer_InsideUnsafeBlock_Compiles()
    {
        AssertValidFunction("""
        struct Point {
            mut x: i32;
            mut y: i32;
        }

        func test() {
            val p: Point = new Point(x: 1, y: 2);
            unsafe {
                val ptrP: Point* = ref p;
            }
        }
        """);
    }

    [Test]
    public void StructRefToPointer_OutsideUnsafe_FailsCompilation()
    {
        AssertCompileError("""
        struct Point {
            mut x: i32;
            mut y: i32;
        }

        func test() {
            val p: Point = new Point(x: 1, y: 2);
            val ptrP: Point* = ref p;
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void NonStructRefToPointer_InsideUnsafe_FailsCompilation()
    {
        AssertCompileError("""
        func test() {
            val x: i32 = 10;
            unsafe {
                val ptrX: i32* = ref x;
            }
        }
        """, DiagnosticKind.TYPE);
    }
}
