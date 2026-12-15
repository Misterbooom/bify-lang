#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class PointerCodeGenTests : BifyTestBase
{
    private static void AssertPanic(string code, string expectedMessage, int expectedLine)
    {
        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(1), $"Expected exit code 1. Stdout: {result.Stdout}\nStderr: {result.Stderr}");
        Assert.That(result.Stderr, Does.Contain($"Panic at line {expectedLine}: {expectedMessage}"));
    }

    [Test]
    public void PointerOffsets_LValue_EmitsGepAndComparesCorrectly()
    {
        using var m = Bify.Compile("""
        func test() -> bool {
            val arr: i32[] = [10, 20, 30];
            val p: i32* = arr.raw;
            mut res: bool = false;
            unsafe {
                val p1: i32* = p + 1;
                val p0: i32* = p1 - 1;
                res = p0 == p;
            }
            return res;
        }
        """);
        m.AssertValid();
        Assert.That(m.IR, Does.Contain("getelementptr"));

        AssertExecution("""
        func main() -> i32 {
            val arr: i32[] = [10, 20, 30];
            val p: i32* = arr.raw;
            unsafe {
                val p2: i32* = p + 2;
                val p0: i32* = p2 - 2;
                val pZero: i32* = p + 0;
                println(p0 == p, " ", p2 != p, " ", pZero == p);
            }
            return 0;
        }
        """, "true true true");
    }

    [Test]
    public void PointerOffsets_RValue_CallAndMemberAccess_Work()
    {
        using var m = Bify.Compile("""
        func getRaw(arr: i32[]) -> i32* {
            return arr.raw;
        }

        func test() -> bool {
            val arr: i32[] = [10, 20, 30];
            mut res: bool = false;
            unsafe {
                val p1: i32* = getRaw(arr) + 1;
                val p2: i32* = arr.raw + 2;
                val p0: i32* = (getRaw(arr) + 2) - 2;
                res = (p1 != p2) && (p0 == arr.raw);
            }
            return res;
        }
        """);
        m.AssertValid();
        Assert.That(m.IR, Does.Contain("getelementptr"));

        AssertExecution("""
        func getRaw(arr: i32[]) -> i32* {
            return arr.raw;
        }

        func main() -> i32 {
            val arr: i32[] = [10, 20, 30];
            unsafe {
                val p1: i32* = getRaw(arr) + 1;
                val p2: i32* = arr.raw + 1;
                val p0: i32* = (getRaw(arr) + 2) - 2;
                println(p1 == p2, " ", p0 == arr.raw);
            }
            return 0;
        }
        """, "true true");
    }

    [Test]
    public void PointerUnsupportedBinaryOps_FailCompilation()
    {
        AssertCompileError("""
        func test() {
            val arr: i32[] = [1, 2];
            val p: i32* = arr.raw;
            unsafe {
                val q: i32* = p * 2;
            }
        }
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        func test() {
            val arr: i32[] = [1, 2];
            val p: i32* = arr.raw;
            unsafe {
                val q: i32* = p / 2;
            }
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void PointerComparisons_InSafeContext_Work()
    {
        AssertExecution("""
        func main() -> i32 {
            val arr: i32[] = [1, 2];
            val p: i32* = arr.raw;
            val n: i32* = null;
            println(p != null, " ", n == null, " ", p == p, " ", p != n);
            return 0;
        }
        """, "true true true true");
    }

    [Test]
    public void PointerIndexRead_LValue_ReturnsElementValue()
    {
        AssertExecution("""
        func main() -> i32 {
            val arr: i32[] = [10, 20, 30];
            val p: i32* = arr.raw;
            unsafe {
                val x: i32 = p[1];
                println(x);
            }
            return 0;
        }
        """, "20");
    }

    [Test]
    public void PointerIndexWrite_LValue_UpdatesArrayElement()
    {
        AssertExecution("""
        func main() -> i32 {
            val arr: i32[] = [10, 20, 30];
            mut p: i32* = arr.raw;
            unsafe {
                p[1] = 99;
            }
            println(arr[1]);
            return 0;
        }
        """, "99");
    }

    [Test]
    public void PointerIndexRead_RValue_Call_ReturnsElementValue()
    {
        AssertExecution("""
        func getRaw(arr: i32[]) -> i32* {
            return arr.raw;
        }

        func main() -> i32 {
            val arr: i32[] = [10, 20, 30];
            unsafe {
                val x: i32 = getRaw(arr)[1];
                println(x);
            }
            return 0;
        }
        """, "20");
    }

    [Test]
    public void PointerIndexRead_RValue_MemberAccess_ReturnsElementValue()
    {
        AssertExecution("""
        func main() -> i32 {
            val arr: i32[] = [10, 20, 30];
            unsafe {
                val x: i32 = arr.raw[1];
                println(x);
            }
            return 0;
        }
        """, "20");
    }

    [Test]
    public void PointerIndexRead_RValue_OffsetExpression_ReturnsElementValue()
    {
        AssertExecution("""
        func getRaw(arr: i32[]) -> i32* {
            return arr.raw;
        }

        func main() -> i32 {
            val arr: i32[] = [10, 20, 30];
            val p: i32* = arr.raw;
            unsafe {
                val a: i32 = (p + 1)[0];
                val b: i32 = (getRaw(arr) + 2)[0];
                println(a, " ", b);
            }
            return 0;
        }
        """, "20 30");
    }

    [Test]
    public void PointerDereference_LValueAndRValue_ReturnElementValue()
    {
        AssertExecution("""
        func getRaw(arr: i32[]) -> i32* {
            return arr.raw;
        }

        func main() -> i32 {
            val arr: i32[] = [42, 77];
            val p: i32* = arr.raw;
            unsafe {
                val a: i32 = *p;
                val b: i32 = *(p + 1);
                val c: i32 = *(getRaw(arr));
                println(a, " ", b, " ", c);
            }
            return 0;
        }
        """, "42 77 42");
    }

    [Test]
    public void Dereference_NonPointer_FailsCompilation()
    {
        AssertCompileError("""
        func test() {
            val x: i32 = 10;
            unsafe {
                val y: i32 = *x;
            }
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void NullCheck_PointerOffset_LValue_EmitsCheckAndPanics()
    {
        using var m = Bify.Compile("""
        func test() {
            val p: i32* = null;
            unsafe {
                val q: i32* = p + 1;
            }
        }
        """);
        m.AssertValid();
        Assert.That(m.IR, Does.Contain("panic.null_ref"));

        AssertPanic("""
        func main() -> i32 {
            val p: i32* = null;
            unsafe {
                val q: i32* = p + 1;
            }
            return 0;
        }
        """, "null pointer dereference", 4);
    }

    [Test]
    public void NullCheck_PointerOffset_RValue_Panics()
    {
        AssertPanic("""
        func getNull() -> i32* {
            return null;
        }

        func main() -> i32 {
            unsafe {
                val q: i32* = getNull() + 1;
            }
            return 0;
        }
        """, "null pointer dereference", 7);
    }

    [Test]
    public void NullCheck_PointerIndexRead_LValue_EmitsCheckAndPanics()
    {
        using var m = Bify.Compile("""
        func test() -> i32 {
            val p: i32* = null;
            unsafe {
                return p[0];
            }
        }
        """);
        m.AssertValid();
        Assert.That(m.IR, Does.Contain("panic.null_ref"));

        AssertPanic("""
        func main() -> i32 {
            val p: i32* = null;
            unsafe {
                val x: i32 = p[2];
                return x;
            }
        }
        """, "null pointer dereference", 4);
    }

    [Test]
    public void NullCheck_PointerIndexRead_RValue_Panics()
    {
        AssertPanic("""
        func getNull() -> i32* {
            return null;
        }

        func main() -> i32 {
            unsafe {
                val x: i32 = getNull()[1];
                return x;
            }
        }
        """, "null pointer dereference", 7);
    }

    [Test]
    public void NullCheck_PointerIndexWrite_ZeroIndex_Panics()
    {
        AssertPanic("""
        func main() -> i32 {
            val p: i32* = null;
            unsafe {
                p[0] = 5;
            }
            return 0;
        }
        """, "null pointer dereference", 4);
    }

    [Test]
    public void NullCheck_PointerIndexWrite_NonZeroIndex_Panics()
    {
        AssertPanic("""
        func main() -> i32 {
            val p: i32* = null;
            unsafe {
                p[1] = 5;
            }
            return 0;
        }
        """, "null pointer dereference", 4);
    }

    [Test]
    public void NullCheck_PointerDereference_LValueAndRValue_Panic()
    {
        AssertPanic("""
        func main() -> i32 {
            val p: i32* = null;
            unsafe {
                val x: i32 = *p;
                return x;
            }
        }
        """, "null pointer dereference", 4);

        AssertPanic("""
        func getNull() -> i32* {
            return null;
        }

        func main() -> i32 {
            unsafe {
                val x: i32 = *(getNull());
                return x;
            }
        }
        """, "null pointer dereference", 7);
    }

    [Test]
    public void RawPointer_Arithmetic_FailsCompilation()
    {
        AssertCompileError("""
        func test(p: ptr) {
            unsafe {
                val q: ptr = p + 1;
            }
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void RawPointer_DereferenceAndIndexing_FailCompilation()
    {
        AssertCompileError("""
        func test(p: ptr) {
            unsafe {
                val x = *p;
            }
        }
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        func test(p: ptr) {
            unsafe {
                val x = p[0];
            }
        }
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        func test(p: ptr) {
            unsafe {
                p[0] = 1;
            }
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void PointerVariable_Reassignment_UpdatesPointerValue()
    {
        AssertExecution("""
        func main() -> i32 {
            val arr: i32[] = [10, 20, 30];
            mut p: i32* = arr.raw;
            unsafe {
                p = p + 1;
                println(p == (arr.raw + 1));
            }
            return 0;
        }
        """, "true");
    }

    [Test]
    public void UnrelatedCompositePointers_ImplicitCast_FailsCompilation()
    {
        AssertCompileError("""
        class Foo { public mut a: i32; }
        class Bar { public mut b: i32; }

        func test(f: Foo*) {
            val b: Bar* = f;
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void UnrelatedPrimitivePointers_ImplicitCast_FailsCompilation()
    {
        AssertCompileError("""
        func test(p: i32*) {
            val q: i64* = p;
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void PointerAndArrayIndexWrite_SignedAndUnsignedIntegers_ExecutesCorrectly()
    {
        AssertExecution("""
        func main() -> i32 {
            val arr: i32[] = [0, 0, 0];
            val p: i32* = arr.raw;
            val idx32: i32 = 0;
            val idx64: i64 = 1;
            val idxU64: u64 = 2;
            unsafe {
                p[idx32] = 10;
                p[idx64] = 20;
                p[idxU64] = 30;
            }
            arr[idx64] = arr[idx64] + 5;
            println(arr[0], " ", arr[1], " ", arr[2]);
            return 0;
        }
        """, "10 25 30");
    }

    [Test]
    public void PointerIndexWrite_NonIntegerIndex_FailsCompilation()
    {
        AssertCompileError("""
        func test(p: i32*) {
            val idx: float = 1.5;
            unsafe {
                p[idx] = 10;
            }
        }
        """, DiagnosticKind.TYPE);
    }
}
