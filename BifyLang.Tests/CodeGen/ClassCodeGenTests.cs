#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class ClassCodeGenTests : BifyTestBase
{
    [Test]
    public void Class_EmptyClassAndInstantiation()
    {
        string code = """
        class Dummy {
        }
        func test() {
            val d: Dummy = new Dummy();
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_AttributeDefaultValuesAndRead()
    {
        string code = """
        class Point {
            public val x: i32 = 10;
            public val y: i32 = 20;
        }
        func test() {
            val p: Point = new Point();
            val a: i32 = p.x;
            val b: i32 = p.y;
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_ConstructorInitializesAttributes()
    {
        string code = """
        class Point {
            public mut x: i32;
            public mut y: i32;
            public constructor(a: i32, b: i32) {
                this.x = a;
                this.y = b;
            }
        }
        func test() {
            val p: Point = new Point(5, 15);
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_MethodCallAndReturn()
    {
        string code = """
        class Calculator {
            public func add(a: i32, b: i32) -> i32 {
                return a + b;
            }
        }
        func test() {
            val c: Calculator = new Calculator();
            val res: i32 = c.add(3, 4);
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_MethodAccessAndMutateThis()
    {
        string code = """
        class Counter {
            public mut count: i32 = 0;
            public func increment() {
                this.count += 1;
            }
            public func getCount() -> i32 {
                return this.count;
            }
        }
        func test() {
            val c: Counter = new Counter();
            c.increment();
            val res: i32 = c.getCount();
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_AttributeAssignmentFromOutside()
    {
        string code = """
        class Box {
            public mut value: i32 = 0;
        }
        func test() {
            val b: Box = new Box();
            b.value = 42;
            b.value += 8;
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_AssignToValAttributeThrows()
    {
        string code = """
        class Box {
            public val value: i32 = 10;
        }
        func test() {
            val b: Box = new Box();
            b.value = 42;
        }
        """;
        BifyAssert.CompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void Class_PrivateAttributeThrowsOutside()
    {
        string code = """
        class Secret {
            private val value: i32 = 100;
        }
        func test() {
            val s: Secret = new Secret();
            val x: i32 = s.value;
        }
        """;
        BifyAssert.CompileError(code, DiagnosticKind.ATTRIBUTE);
    }

    [Test]
    public void Class_PrivateMethodThrowsOutside()
    {
        string code = """
        class Secret {
            private func get() -> i32 {
                return 100;
            }
        }
        func test() {
            val s: Secret = new Secret();
            val x: i32 = s.get();
        }
        """;
        BifyAssert.CompileError(code, DiagnosticKind.ATTRIBUTE);
    }

    [Test]
    public void Class_MethodCallingAnotherMethod()
    {
        string code = """
        class MathHelper {
            public func square(x: i32) -> i32 {
                return x * x;
            }
            public func sumOfSquares(a: i32, b: i32) -> i32 {
                return this.square(a) + this.square(b);
            }
        }
        func test() {
            val m: MathHelper = new MathHelper();
            val res: i32 = m.sumOfSquares(3, 4);
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_ImplicitThisInMethod()
    {
        string code = """
        class Storage {
            public mut value: i32;
            public constructor(v: i32) {
                value = v;
            }
            public func getValue() -> i32 {
                return value;
            }
        }
        func test() {
            val s: Storage = new Storage(99);
            val res: i32 = s.getValue();
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_Inheritance_InheritAttributes()
    {
        string code = """
        class Animal {
            public val legs: i32 = 4;
        }
        class Dog : Animal {
            public val barkCount: i32 = 0;
        }
        func test() {
            val d: Dog = new Dog();
            val l: i32 = d.legs;
            val b: i32 = d.barkCount;
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_Inheritance_InheritMethods()
    {
        string code = """
        class Animal {
            public func getLegs() -> i32 {
                return 4;
            }
        }
        class Dog : Animal {
        }
        func test() {
            val d: Dog = new Dog();
            val l: i32 = d.getLegs();
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_Inheritance_VirtualOverride()
    {
        string code = """
        class Base {
            public virtual func value() -> i32 {
                return 1;
            }
        }
        class Derived : Base {
            public override func value() -> i32 {
                return 2;
            }
        }
        func test() {
            val d: Derived = new Derived();
            val v: i32 = d.value();
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_Inheritance_PolymorphicDispatch()
    {
        string code = """
        class Base {
            public virtual func value() -> i32 {
                return 1;
            }
        }
        class Derived : Base {
            public override func value() -> i32 {
                return 2;
            }
        }
        func test() {
            val b: Base = new Derived();
            val v: i32 = b.value();
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_Inheritance_MultiLevel()
    {
        string code = """
        class A {
            public virtual func f() -> i32 {
                return 10;
            }
        }
        class B : A {
            public func g() -> i32 {
                return 20;
            }
        }
        class C : B {
            public override func f() -> i32 {
                return 30;
            }
        }
        func test() {
            val a: A = new C();
            val x: i32 = a.f();
            val b: B = new C();
            val y: i32 = b.g();
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_Inheritance_ProtectedAccessInSubclass()
    {
        string code = """
        class Parent {
            protected val secret: i32 = 42;
            protected func getSecret() -> i32 {
                return this.secret;
            }
        }
        class Child : Parent {
            public func testSecret() -> i32 {
                return this.getSecret();
            }
        }
        func test() {
            val c: Child = new Child();
            val s: i32 = c.testSecret();
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_Inheritance_ProtectedInaccessibleFromOutside()
    {
        string code = """
        class Parent {
            protected val secret: i32 = 42;
        }
        class Child : Parent {
        }
        func test() {
            val c: Child = new Child();
            val x: i32 = c.secret;
        }
        """;
        BifyAssert.CompileError(code, DiagnosticKind.ATTRIBUTE);
    }

    [Test]
    public void Class_Inheritance_InvalidBaseThrows()
    {
        string code = """
        class Child : NonExistent {
        }
        func test() {
        }
        """;
        BifyAssert.CompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void Class_Inheritance_AddDerivedMethod()
    {
        string code = """
        class Base {
            public func f() -> i32 {
                return 1;
            }
        }
        class Derived : Base {
            public func g() -> i32 {
                return 2;
            }
        }
        func test() {
            val d: Derived = new Derived();
            val a: i32 = d.f();
            val b: i32 = d.g();
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_ARC_VariableCopyAndReassign()
    {
        string code = """
        class Node {
            public val value: i32 = 42;
        }
        func test() {
            val a: Node = new Node();
            val b: Node = a;
            mut c: Node;
            c = b;
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_ARC_ScopeExitCleanup()
    {
        string code = """
        class Node {
            public val value: i32 = 1;
        }
        func test() {
            if (true) {
                val local: Node = new Node();
                val v: i32 = local.value;
            }
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_ARC_FunctionReturn()
    {
        string code = """
        class Node {
            public val value: i32 = 10;
        }
        func createNode() -> Node {
            val n: Node = new Node();
            return n;
        }
        func test() {
            val res: Node = createNode();
            val v: i32 = res.value;
        }
        """;
        AssertValidFunction(code);
    }

    [Test]
    public void Class_ARC_WeakReference()
    {
        string code = """
        class Node {
            public val value: i32 = 5;
        }
        func test() {
            val strongRef: Node = new Node();
            weak val weakRef: Node = strongRef;
            val recovered: Node = weakRef;
            val v: i32 = recovered.value;
        }
        """;
        AssertValidFunction(code);
    }
}
