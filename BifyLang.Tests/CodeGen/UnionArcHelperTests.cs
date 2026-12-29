#nullable enable
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class UnionArcHelperTests : BifyTestBase
{
    [Test]
    public void UnionArcHelpers_DeduplicateAcrossDifferentClasses()
    {
        const string code = """
            class Box {
                public mut v: i32;
                public constructor(v: i32) { this.v = v; }
            }
            class Foo {
                public mut x: i32;
                public constructor(x: i32) { this.x = x; }
            }
            func makeBox() -> Box | i32 {
                mut a: Box | i32 = new Box(10);
                return a;
            }
            func makeFoo() -> Foo | i32 {
                mut b: Foo | i32 = new Foo(20);
                return b;
            }
            func main() -> i32 {
                mut u1: Box | i32 = makeBox();
                mut u2: Foo | i32 = makeFoo();
                u1 = 1;
                u2 = 2;
                return 0;
            }
            """;

        using var m = Bify.Compile(code);
        m.AssertValid();

        Assert.That(m.IR, Does.Contain("define internal void @__bify_union_release_arc_i32("));
        Assert.That(m.IR, Does.Contain("define internal void @__bify_union_retain_arc_i32("));
        Assert.That(m.IR, Does.Not.Contain("Box_i32("));
        Assert.That(m.IR, Does.Not.Contain("Foo_i32("));

        int releaseDefs = m.IR.Split("define internal void @__bify_union_release_").Length - 1;
        int retainDefs = m.IR.Split("define internal void @__bify_union_retain_").Length - 1;
        Assert.That(releaseDefs, Is.EqualTo(1));
        Assert.That(retainDefs, Is.EqualTo(1));
    }

    [Test]
    public void UnionArcHelpers_SeparateFunctionsByArcCount()
    {
        const string code = """
            class A { public constructor() {} }
            class B { public constructor() {} }
            func main() -> i32 {
                mut u1: A | i32 = new A();
                mut u2: A | B | i32 = new B();
                return 0;
            }
            """;

        using var m = Bify.Compile(code);
        m.AssertValid();

        Assert.That(m.IR, Does.Contain("define internal void @__bify_union_release_arc_i32("));
        Assert.That(m.IR, Does.Contain("define internal void @__bify_union_release_arc_arc_i32("));
        Assert.That(m.IR, Does.Contain("icmp ult i32 %tagLoaded, 1"));
        Assert.That(m.IR, Does.Contain("icmp ult i32 %tagLoaded, 2"));
    }

    [Test]
    public void UnionArcHelpers_NotEmittedForNonArcUnion()
    {
        const string code = """
            func main() -> i32 {
                mut u: i32 | float = 42;
                u = 3.14;
                return 0;
            }
            """;

        using var m = Bify.Compile(code);
        m.AssertValid();

        Assert.That(m.IR, Does.Not.Contain("__bify_union_release_"));
        Assert.That(m.IR, Does.Not.Contain("__bify_union_retain_"));
    }

    [Test]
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
}
