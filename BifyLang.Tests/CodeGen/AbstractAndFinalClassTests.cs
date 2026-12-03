#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class AbstractAndFinalClassTests : BifyTestBase
{
    [Test]
    public void AbstractClass_DirectInstantiation_Rejected()
    {
        string code = """
        abstract class Shape {
            public abstract func area() -> i32;
        }
        func main() {
            val s = new Shape();
        }
        """;

        AssertCompileError(code, DiagnosticKind.CANNOT_INSTANTIATE_ABSTRACT_CLASS);
    }

    [Test]
    public void AbstractMethod_InNonAbstractClass_Rejected()
    {
        string code = """
        class Concrete {
            public abstract func foo() -> i32;
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void AbstractMethod_NotImplementedInConcreteSubclass_Rejected()
    {
        string code = """
        abstract class Animal {
            public abstract func speak() -> i32;
        }
        class Dog : Animal {
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.ABSTRACT_METHOD_NOT_IMPLEMENTED);
    }

    [Test]
    public void AbstractConstructor_Rejected()
    {
        string code = """
        abstract class Base {
            public abstract constructor() {}
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void AbstractClass_PolymorphicDispatchAndConcreteMembers_ExecutesCorrectly()
    {
        string code = """
        abstract class Shape {
            public mut scale: i32;
            public constructor(scale: i32) {
                this.scale = scale;
            }
            public abstract func baseArea() -> i32;
            public func scaledArea() -> i32 {
                return this.baseArea() * scale;
            }
        }
        class Square : Shape {
            public mut side: i32;
            public constructor(side: i32, scale: i32) {
                this.side = side;
                this.scale = scale;
            }
            public override func baseArea() -> i32 {
                return side * side;
            }
        }
        func main() -> i32 {
            val s: Shape = new Square(3, 4);
            return s.scaledArea();
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(36));
    }

    [Test]
    public void AbstractSubclass_OfAbstractBase_DefersImplementationToConcreteLeaf()
    {
        string code = """
        abstract class Base {
            public abstract func value() -> i32;
        }
        abstract class Mid : Base {
            public func doubled() -> i32 {
                return this.value() * 2;
            }
        }
        class Leaf : Mid {
            public override func value() -> i32 {
                return 21;
            }
        }
        func main() -> i32 {
            val obj: Mid = new Leaf();
            return obj.doubled();
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(42));
    }

    [Test]
    public void FinalClass_InstantiationAndInheritanceFromBase_ExecutesCorrectly()
    {
        string code = """
        abstract class Base {
            public abstract func getCode() -> i32;
        }
        final class SealedImpl : Base {
            public mut offset: i32;
            public constructor(offset: i32) {
                this.offset = offset;
            }
            public override func getCode() -> i32 {
                return 50 + offset;
            }
        }
        func main() -> i32 {
            val s = new SealedImpl(7);
            return s.getCode();
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(57));
    }

    [Test]
    public void FinalClass_Inheritance_Rejected()
    {
        string code = """
        final class Sealed {
            public mut x: i32;
        }
        class Sub : Sealed {
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void AbstractFinalClass_Rejected()
    {
        string code = """
        abstract final class Bad {
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.ATTRIBUTE);
    }

    [Test]
    public void FinalOverrideMethod_ExecutesViaBaseReference()
    {
        string code = """
        abstract class Base {
            public abstract func getVal() -> i32;
        }
        class Mid : Base {
            public override final func getVal() -> i32 {
                return 77;
            }
        }
        func main() -> i32 {
            val obj: Base = new Mid();
            return obj.getVal();
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(77));
    }

    [Test]
    public void FinalOverrideMethod_OverriddenInSubclass_Rejected()
    {
        string code = """
        abstract class Base {
            public abstract func getVal() -> i32;
        }
        class Mid : Base {
            public override final func getVal() -> i32 {
                return 1;
            }
        }
        class Leaf : Mid {
            public override func getVal() -> i32 {
                return 2;
            }
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void FinalMethod_WithoutOverride_Rejected()
    {
        string code = """
        class Foo {
            public final func bar() -> i32 {
                return 1;
            }
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.ATTRIBUTE);
    }
}
