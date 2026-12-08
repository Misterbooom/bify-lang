#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class RefTests : BifyTestBase
{
    [Test]
    public void PassValVariable_ToRefMut_FailsCompilation()
    {
        AssertCompileError("""
        func mutate(ref mut x: i32) {
            x = 42;
        }

        func test() {
            val a: i32 = 10;
            mutate(ref a);
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void PassRefValParam_ToRefMut_FailsCompilation()
    {
        AssertCompileError("""
        func mutate(ref mut x: i32) {
            x = 42;
        }

        func forward(ref val y: i32) {
            mutate(ref y);
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void PassDefaultRefParam_ToRefMut_FailsCompilation()
    {
        AssertCompileError("""
        func mutate(ref mut x: i32) {
            x = 42;
        }

        func forward(ref y: i32) {
            mutate(ref y);
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void MutateRefValParam_FailsCompilation()
    {
        AssertCompileError("""
        func badAssign(ref val x: i32) {
            x = 10;
        }
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        func badCompound(ref val x: i32) {
            x += 1;
        }
        """, DiagnosticKind.TYPE);

        AssertCompileError("""
        func badInc(ref val x: i32) {
            x++;
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void MutateDefaultRefParam_FailsCompilation()
    {
        AssertCompileError("""
        func badDefaultRef(ref x: i32) {
            x = 10;
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void PassMutOrValOrRefMut_ToRefVal_Compiles()
    {
        AssertValidFunction("""
        func readRef(ref val x: i32) {
        }

        func forwardMut(ref mut y: i32) {
            readRef(ref y);
        }

        func test() {
            val v: i32 = 1;
            mut m: i32 = 2;
            readRef(ref v);
            readRef(ref m);
            forwardMut(ref m);
        }
        """);
    }

    [Test]
    public void PassRefMut_ToRefMut_Compiles()
    {
        AssertValidFunction("""
        func inner(ref mut x: i32) {
            x = 99;
        }

        func outer(ref mut y: i32) {
            inner(ref y);
        }

        func test() {
            mut a: i32 = 1;
            outer(ref a);
        }
        """);
    }

    [Test]
    public void PassMismatchedRefType_FailsCompilation()
    {
        AssertCompileError("""
        func takeI64(ref mut x: i64) {
            x = 1;
        }

        func test() {
            mut a: i32 = 10;
            takeI64(ref a);
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void RefOfRValue_FailsCompilation()
    {
        AssertCompileError("""
        func take(ref val x: i32) {
        }

        func test() {
            take(ref 42);
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void PassByValue_ToRefParam_FailsCompilation()
    {
        AssertCompileError("""
        func take(ref mut x: i32) {
            x = 5;
        }

        func test() {
            mut a: i32 = 1;
            take(a);
        }
        """, DiagnosticKind.TYPE);
    }

    [Test]
    public void E2E_RefMut_AssignAndCompoundAndInc_MutatesCaller()
    {
        AssertExecution("""
        func setVal(ref mut x: i32) {
            x = 42;
        }

        func addFive(ref mut x: i32) {
            x += 5;
        }

        func incOne(ref mut x: i32) {
            x++;
        }

        func main() -> i32 {
            mut a: i32 = 0;
            setVal(ref a);
            addFive(ref a);
            incOne(ref a);
            printf("%d\n", a);
            return 0;
        }
        """, "48");
    }

    [Test]
    public void E2E_RefVal_AndRefMut_ReadInExpression_ReturnsReferencedValue()
    {
        AssertExecution("""
        func readConst(ref val x: i32) -> i32 {
            return x + 1;
        }

        func readMut(ref mut x: i32) -> i32 {
            return x * 2;
        }

        func main() -> i32 {
            val a: i32 = 10;
            mut b: i32 = 7;
            printf("%d %d\n", readConst(ref a), readMut(ref b));
            return 0;
        }
        """, "11 14");
    }

    [Test]
    public void E2E_RefMut_ForwardedThroughHelper_MutatesOriginal()
    {
        AssertExecution("""
        func inner(ref mut x: i32) {
            x = 123;
        }

        func outer(ref mut y: i32) {
            inner(ref y);
        }

        func main() -> i32 {
            mut a: i32 = 1;
            outer(ref a);
            printf("%d\n", a);
            return 0;
        }
        """, "123");
    }

    [Test]
    public void E2E_RefMut_StructField_MutatesFieldInPlace()
    {
        AssertExecution("""
        struct Point {
            mut x: i32;
            mut y: i32;
        }

        func bump(ref mut v: i32) {
            v = v + 10;
        }

        func main() -> i32 {
            mut p: Point = new Point(x: 5, y: 8);
            bump(ref p.x);
            printf("%d %d\n", p.x, p.y);
            return 0;
        }
        """, "15 8");
    }
}
