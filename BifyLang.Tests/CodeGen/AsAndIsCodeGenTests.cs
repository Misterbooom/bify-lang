#nullable enable
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class AsAndIsCodeGenTests : BifyTestBase
{
    private const string CommonHierarchy = """
        class Leaf {
            public constructor() {}
        }

        abstract class Shape {
            public abstract func area() -> i32;
        }

        class Circle : Shape {
            public mut radius: i32 = 1;
            public constructor() {}
            public override func area() -> i32 {
                return radius * radius;
            }
        }

        final class Square : Shape {
            public mut side: i32 = 2;
            public constructor() {}
            public override func area() -> i32 {
                return side * side;
            }
        }

        class Base {
            public mut tag: i32 = 1;
            public constructor() {}
            public virtual func kind() -> i32 {
                return 0;
            }
        }

        class Derived : Base {
            public mut extra: i32 = 42;
            public constructor() {}
            public override func kind() -> i32 {
                return 1;
            }
        }

        class Sibling : Base {
            public constructor() {}
            public override func kind() -> i32 {
                return 2;
            }
        }

        static class StaticHelper {
            public static func ping() -> i32 {
                return 1;
            }
        }

        struct Vec2 {
            mut x: i32;
            mut y: i32;
        }

        struct Vec3 {
            mut x: i32;
            mut y: i32;
            mut z: i32;
        }
        """;

    // =========================================================================
    // Syntax & Legacy C-Style Cast Rejection
    // =========================================================================

    [TestCase("val x: i32 = (i32)3.14;", TestName = "LegacyCStyleCast_Primitive_Rejected")]
    [TestCase("val b: Base = new Derived(); val d: Derived = (Derived)b;", TestName = "LegacyCStyleCast_Class_Rejected")]
    [TestCase("val arr: i32[] = [1]; val p: ptr = (ptr)arr.raw;", TestName = "LegacyCStyleCast_Pointer_Rejected")]
    [TestCase("val b: Base = new Derived(); val d = b as ;", TestName = "As_MissingRhsType_Rejected")]
    [TestCase("val b: Base = new Derived(); val ok = b is ;", TestName = "Is_MissingRhsType_Rejected")]
    [TestCase("val d = as Base;", TestName = "As_MissingLhsExpression_Rejected")]
    [TestCase("val ok = is Base;", TestName = "Is_MissingLhsExpression_Rejected")]
    [TestCase("val b: Base = new Derived(); val d = b as 42;", TestName = "As_LiteralRhs_Rejected")]
    [TestCase("val b: Base = new Derived(); val ok = b is 42;", TestName = "Is_LiteralRhs_Rejected")]
    public void Syntax_InvalidCastAndOperatorForms_FailWithSyntaxError(string body)
    {
        string code = CommonHierarchy + $$"""
        func test() {
            {{body}}
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.SYNTAX);
    }

    // =========================================================================
    // 'is' Operator Failure Cases (Classes Only)
    // =========================================================================

    [TestCase("val ok: bool = 42 is Base;", TestName = "Is_IntLhs_Rejected")]
    [TestCase("val ok: bool = 3.14 is Base;", TestName = "Is_FloatLhs_Rejected")]
    [TestCase("val ok: bool = true is Base;", TestName = "Is_BoolLhs_Rejected")]
    [TestCase("val ok: bool = \"hello\" is Base;", TestName = "Is_StringLhs_Rejected")]
    [TestCase("val v: Vec2 = new Vec2(x: 1, y: 2); val ok: bool = v is Base;", TestName = "Is_StructLhs_Rejected")]
    [TestCase("val arr: i32[] = [1, 2]; val ok: bool = arr is Base;", TestName = "Is_ArrayLhs_Rejected")]
    [TestCase("val arr: i32[] = [1]; val p: i32* = arr.raw; val ok: bool = p is Base;", TestName = "Is_TypedPointerLhs_Rejected")]
    [TestCase("val p: ptr = null; val ok: bool = p is Base;", TestName = "Is_RawPointerLhs_Rejected")]
    public void Is_NonClassLhs_FailsWithTypeError(string body)
    {
        string code = CommonHierarchy + $$"""
        func test() {
            {{body}}
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [TestCase("val b: Base = new Derived(); val ok: bool = b is i32;", TestName = "Is_PrimitiveIntRhs_Rejected")]
    [TestCase("val ok: bool = 42 is i32;", TestName = "Is_PrimitiveBothSides_Rejected")]
    [TestCase("val b: Base = new Derived(); val ok: bool = b is float;", TestName = "Is_FloatRhs_Rejected")]
    [TestCase("val b: Base = new Derived(); val ok: bool = b is bool;", TestName = "Is_BoolRhs_Rejected")]
    [TestCase("val b: Base = new Derived(); val ok: bool = b is i8*;", TestName = "Is_StringPointerRhs_Rejected")]
    [TestCase("val b: Base = new Derived(); val ok: bool = b is Vec2;", TestName = "Is_StructRhs_Rejected")]
    [TestCase("val v: Vec2 = new Vec2(x: 1, y: 2); val ok: bool = v is Vec2;", TestName = "Is_StructBothSides_Rejected")]
    [TestCase("val b: Base = new Derived(); val ok: bool = b is i32[];", TestName = "Is_ArrayRhs_Rejected")]
    [TestCase("val arr: i32[] = [1]; val ok: bool = arr is i32[];", TestName = "Is_ArrayBothSides_Rejected")]
    [TestCase("val b: Base = new Derived(); val ok: bool = b is i32*;", TestName = "Is_TypedPointerRhs_Rejected")]
    [TestCase("val b: Base = new Derived(); val ok: bool = b is ptr;", TestName = "Is_RawPointerRhs_Rejected")]
    [TestCase("val b: Base = new Derived(); val ok: bool = b is StaticHelper;", TestName = "Is_StaticClassRhs_Rejected")]
    public void Is_NonClassOrStaticRhs_FailsWithTypeError(string body)
    {
        string code = CommonHierarchy + $$"""
        func test() {
            {{body}}
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void Is_UnknownRhsType_FailsWithNameError()
    {
        string code = CommonHierarchy + """
        func test() {
            val b: Base = new Derived();
            val ok: bool = b is NonExistentClass;
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.NAME);
    }

    [Test]
    public void Is_ResultAssignedToIncompatibleType_FailsWithTypeError()
    {
        string code = CommonHierarchy + """
        func test() {
            val b: Base = new Derived();
            val wrong: Base = b is Derived;
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    // =========================================================================
    // 'as' Operator Failure Cases
    // =========================================================================

    [TestCase("val x: float = \"1.5\" as float;", TestName = "As_StringToFloat_Rejected")]
    [TestCase("val x: double = \"1.5\" as double;", TestName = "As_StringToDouble_Rejected")]
    [TestCase("val b: Base = \"hi\" as Base;", TestName = "As_StringToClass_Rejected")]
    [TestCase("val b: Base = new Base(); val s: i8* = b as i8*;", TestName = "As_ClassToStringPointer_Rejected")]
    [TestCase("val v: Vec2 = new Vec2(x: 1, y: 2); val w: Vec3 = v as Vec3;", TestName = "As_StructToDifferentStruct_Rejected")]
    [TestCase("val v: Vec2 = new Vec2(x: 1, y: 2); val x: i32 = v as i32;", TestName = "As_StructToInt_Rejected")]
    [TestCase("val v: Vec2 = 10 as Vec2;", TestName = "As_IntToStruct_Rejected")]
    [TestCase("val v: Vec2 = new Vec2(x: 1, y: 2); val b: Base = v as Base;", TestName = "As_StructToClass_Rejected")]
    [TestCase("val b: Base = new Base(); val v: Vec2 = b as Vec2;", TestName = "As_ClassToStruct_Rejected")]
    [TestCase("val v: Vec2 = new Vec2(x: 1, y: 2); val p: ptr = v as ptr;", TestName = "As_StructToRawPointer_Rejected")]
    [TestCase("val b: Base = new Base(); val x: i32 = b as i32;", TestName = "As_ClassToInt_Rejected")]
    [TestCase("val b: Base = 42 as Base;", TestName = "As_IntToClass_Rejected")]
    [TestCase("val b: Base = new Base(); val ok: bool = b as bool;", TestName = "As_ClassToBool_Rejected")]
    [TestCase("val b: Base = new Base(); val arr: i32[] = b as i32[];", TestName = "As_ClassToArray_Rejected")]
    [TestCase("val arr: i32[] = [1]; val b: Base = arr as Base;", TestName = "As_ArrayToClass_Rejected")]
    [TestCase("val arr: i32[] = [1]; val x: i32 = arr as i32;", TestName = "As_ArrayToInt_Rejected")]
    [TestCase("val b: Base = new Base(); val p: ptr = b as ptr;", TestName = "As_ClassToRawPointer_Rejected")]
    [TestCase("val p: ptr = null; val b: Base = p as Base;", TestName = "As_RawPointerToClass_Rejected")]
    [TestCase("val b: Base = new Base(); val s = b as StaticHelper;", TestName = "As_ClassToStaticClass_Rejected")]
    [TestCase("val x = 10 as void;", TestName = "As_PrimitiveToVoid_Rejected")]
    public void As_IncompatibleTypes_FailWithCastError(string body)
    {
        string code = CommonHierarchy + $$"""
        func test() {
            {{body}}
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.CAST);
    }

    [Test]
    public void As_UnknownTargetType_FailsWithNameError()
    {
        string code = CommonHierarchy + """
        func test() {
            val b: Base = new Derived();
            val d = b as MissingType;
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.NAME);
    }

    [Test]
    public void As_UpcastResultAssignedToDerived_FailsWithTypeError()
    {
        string code = CommonHierarchy + """
        func test() {
            val d: Derived = new Derived();
            val wrong: Derived = d as Base;
        }
        func main() {}
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    // =========================================================================
    // Cross-Module Visibility Failure Cases
    // =========================================================================

    [TestCase("val d = obj as secret.HiddenClass;", TestName = "As_PrivateCrossModuleClass_Rejected")]
    [TestCase("val ok: bool = obj is secret.HiddenClass;", TestName = "Is_PrivateCrossModuleClass_Rejected")]
    public void AsAndIs_PrivateCrossModuleClass_FailsWithAttributeError(string stmt)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "secret.bify"), """
            public class PublicBase {
                public constructor() {}
            }
            private class HiddenClass : PublicBase {
                public constructor() {}
            }
            """);

            string mainFile = Path.Combine(tempDir, "main.bify");
            File.WriteAllText(mainFile, $$"""
            import "./secret.bify";
            func main() {
                val obj: secret.PublicBase = new secret.PublicBase();
                {{stmt}}
            }
            """);

            var diagnostics = new DiagnosticBag();
            try
            {
                using var compiled = Bify.Compile(File.ReadAllText(mainFile), diagnostics, mainFile);
            }
            catch (BifyCompilationException)
            {
            }

            Assert.That(
                diagnostics.Diagnostics.Any(d => d.Kind == DiagnosticKind.ATTRIBUTE),
                Is.True,
                $"Expected ATTRIBUTE diagnostic, got: [{string.Join("; ", diagnostics.Diagnostics.Select(d => $"{d.Kind}: {d.Message}"))}]");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    // =========================================================================
    // Valid Compilation & LLVM IR Verification
    // =========================================================================

    [TestCase("val x: i32 = 3.14 as i32;", TestName = "As_Valid_FloatToI32")]
    [TestCase("val x: float = 42 as float;", TestName = "As_Valid_I32ToFloat")]
    [TestCase("val c: i8 = 65 as i8; val i: i32 = c as i32;", TestName = "As_Valid_I8AndI32")]
    [TestCase("val d: double = 3.14; val f: float = d as float;", TestName = "As_Valid_DoubleToFloat")]
    [TestCase("val b: bool = 1.5 as bool; val f: float = b as float;", TestName = "As_Valid_FloatAndBool")]
    [TestCase("val arr: i32[] = [1, 2]; unsafe { val raw: ptr = arr.raw as ptr; val typed: i32* = raw as i32*; }", TestName = "As_Valid_PointerRoundTrip")]
    public void As_ValidPrimitivesAndPointers_CompileToValidIr(string body)
    {
        AssertValidFunction($"func test() {{ {body} }}");
    }

    [Test]
    public void As_ValidClassHierarchyMatrix_CompilesToValidIr()
    {
        string code = CommonHierarchy + """
        func test() -> i32 {
            val d: Derived = new Derived();
            val up: Base = d as Base;
            val down: Derived = up as Derived;
            val sib: Sibling = up as Sibling;
            val unrelated: Leaf = up as Leaf;
            val fromNull: Derived = null as Derived;
            val s: Shape = new Square();
            val sq: Square = s as Square;
            val circ: Circle = s as Circle;
            if (down != null && sib == null && unrelated == null && fromNull == null && sq != null && circ == null) {
                return down.extra + sq.area();
            }
            return 0;
        }
        func main() {}
        """;

        AssertValidFunction(code);
    }

    [Test]
    public void Is_ValidClassHierarchyMatrix_CompilesToValidIr()
    {
        string code = CommonHierarchy + """
        func test() -> bool {
            val b: Base = new Derived();
            val n: Base = null;
            val s: Shape = new Square();
            val a1: bool = b is Base;
            val a2: bool = b is Derived;
            val a3: bool = b is Sibling;
            val a4: bool = b is Leaf;
            val a5: bool = n is Base;
            val a6: bool = s is Shape;
            val a7: bool = s is Square;
            val a8: bool = s is Circle;
            return a1 && a2 && !a3 && !a4 && !a5 && a6 && a7 && !a8;
        }
        func main() {}
        """;

        AssertValidFunction(code);
    }

    [Test]
    public void As_TemporaryAndLocalClassCast_ProducesValidArcIr()
    {
        string code = CommonHierarchy + """
        func test() -> i32 {
            val d: Derived = (new Derived() as Base) as Derived;
            if (d != null) {
                return d.kind();
            }
            return -1;
        }
        func main() {}
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();
        Assert.That(m.IR, Does.Contain("@__bify_gc_alloc("));
        Assert.That(m.IR, Does.Contain("@__bify_gc_releaseStrong("));
    }
}
