#nullable enable
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class UnionArcHelperTests : BifyTestBase
{
   public void UnionArcHelpers_RuntimeInitAssignAndSelfAssign_NoLeaks()
    {
        const string code = """
            class Box {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            class Foo {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            func main() -> i32 {
                mut a: Box | i32 = new Box(10);
                mut b: Box | i32 = a;
                b = b;
                b = new Box(25);
                a = b;

                mut c: Foo | i32 = new Foo(7);
                mut d: Foo | i32 = c;
                d = 3;

                mut sum: i32 = 0;
                switch (a) {
                    case Box as bx { sum += bx.v; }
                    case i32 as n { sum += n; }
                }
                switch (c) {
                    case Foo as fx { sum += fx.v; }
                    case i32 as n { sum += n; }
                }
                switch (d) {
                    case Foo as fx { sum += fx.v; }
                    case i32 as n { sum += n; }
                }
                return sum;
            }
            """;

        AssertExecution(code, "", expectedExitCode: 35);
    }

    [Test]
    public void UnionArcHelpers_RuntimeInitAssignReturnAndSelfAssign_NoLeaks()
    {
        const string code = """
            class Box {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            class Foo {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            func makeBox(v: i32) -> Box | i32 {
                mut local: Box | i32 = new Box(v);
                return local;
            }
            func main() -> i32 {
                mut a: Box | i32 = makeBox(10);
                mut b: Box | i32 = a;
                b = b;
                b = new Box(25);
                a = b;

                mut c: Foo | i32 = new Foo(7);
                mut d: Foo | i32 = c;
                d = 3;

                mut sum: i32 = 0;
                switch (a) {
                    case Box as bx { sum += bx.v; }
                    case i32 as n { sum += n; }
                }
                switch (c) {
                    case Foo as fx { sum += fx.v; }
                    case i32 as n { sum += n; }
                }
                switch (d) {
                    case Foo as fx { sum += fx.v; }
                    case i32 as n { sum += n; }
                }
                return sum;
            }
            """;

        AssertExecution(code, "", expectedExitCode: 35);
    }

    [Test]
    public void UnionArcHelpers_MultiArcUnion_ExecutesWithoutLeaks()
    {
        const string code = """
            class A {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            class B {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            func main() -> i32 {
                mut u: A | B | i32 = new A(11);
                mut sum: i32 = 0;
                switch (u) {
                    case A as a { sum += a.v; }
                    case B as b { sum += b.v; }
                    case i32 as n { sum += n; }
                }
                u = new B(22);
                switch (u) {
                    case A as a { sum += a.v; }
                    case B as b { sum += b.v; }
                    case i32 as n { sum += n; }
                }
                u = 9;
                switch (u) {
                    case A as a { sum += a.v; }
                    case B as b { sum += b.v; }
                    case i32 as n { sum += n; }
                }
                return sum;
            }
            """;

        AssertExecution(code, "", expectedExitCode: 42);
    }

    [Test]
    public void UnionArray_AddInsertRemoveSlice_ExecutesWithoutLeaks()
    {
        const string code = """
            class Box {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            func main() -> i32 {
                mut arr: (Box | i32)[] = [new Box(10), 5];
                arr.add(new Box(20));
                arr.insert(1, new Box(7));
                arr.remove(0);

                val sub: (Box | i32)[] = arr.slice(0, 3);
                mut sum: i32 = 0;
                mut i: i32 = 0;
                while (i < sub.len) {
                    switch (sub[i]) {
                        case Box as b { sum += b.v; }
                        case i32 as n { sum += n; }
                    }
                    i++;
                }
                return sum;
            }
            """;

        AssertExecution(code, "", expectedExitCode: 32);
    }
}
