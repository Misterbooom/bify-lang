#nullable enable
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.Exceptions;
using BifyLang.Tests.Infrastructure;
using LLVMSharp.Interop;

namespace BifyLang.Tests.CodeGen;

[TestFixture]
public class ArrayCodeGenTests : BifyTestBase
{
    [Test]
    public void ArrayStruct_HasElementSizeFieldAtSlot6()
    {
        string code = """
        func main() {
            val arr: int[] = [1, 2, 3];
        }
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();

        var arrType = (ArrayType)m.Context.TypeRegistry.GetBifyType("int_arr");
        Assert.That(arrType.LlvmStructType.StructElementTypesCount, Is.EqualTo(7));
        Assert.That(ArrayType.ElementSizeIndex, Is.EqualTo(6));
        var elementSizeFieldType = arrType.LlvmStructType.StructGetTypeAtIndex(ArrayType.ElementSizeIndex);
        Assert.That(elementSizeFieldType.Kind, Is.EqualTo(LLVMTypeKind.LLVMIntegerTypeKind));
        Assert.That(elementSizeFieldType.IntWidth, Is.EqualTo(64));
    }

    [Test]
    [TestCase("val arr: int[] = [1, 2];", 4ul)]
    [TestCase("val arr: double[] = [1.0, 2.0];", 8ul)]
    public void ArrayElementSize_StoresAbiSizeForPrimitives(string decl, ulong expectedSize)
    {
        string code = $$"""
        func main() {
            {{decl}}
        }
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();
        var ir = m.IR;

        Assert.That(ir, Does.Contain($"store i64 {expectedSize}, ptr %element_size_slot"));
    }

    [Test]
    public void ArrayElementSize_StoresAbiSizeForClassReferenceAndPaddedStruct()
    {
        string code = """
        struct Padded {
            val a: bool;
            val b: int;
        }
        class Item {
            public val id: int;
        }
        func main() {
            val p = new Padded(a: true, b: 1);
            val structs: Padded[] = [p];
            val refs: Item[] = [new Item()];
        }
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();

        var paddedType = m.Context.TypeRegistry.GetBifyType("main.Padded");
        var itemType = m.Context.TypeRegistry.GetBifyType("main.Item");
        ulong paddedAbiSize = m.Context.GetAbiSize(paddedType.Type);
        ulong refAbiSize = m.Context.GetAbiSize(itemType.Type);

        Assert.That(paddedAbiSize, Is.EqualTo(8ul));
        Assert.That(refAbiSize, Is.EqualTo(8ul));
        Assert.That(m.IR, Does.Contain("store i64 8, ptr %element_size_slot"));
    }

    [Test]
    public void Array_EmptyTypedAndInferred_CompilesAndRuns()
    {
        string code = """
        func main() {
            val empty: int[] = [];
            val inferred = [10, 20, 30];
            printf("ok\n");
        }
        """;

        AssertExecution(code, "ok");
    }

    [Test]
    public void ArrayDestructor_PrimitiveElements_FreesBufferWithoutRelease()
    {
        string code = """
        func main() {
            val arr: int[] = [1, 2, 3];
        }
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();
        var ir = m.IR;

        Assert.That(ir, Does.Contain("int_arr_destructor"));
        Assert.That(ir, Does.Contain("call void @raw_free("));
    }

    [Test]
    public void ArrayDestructor_ReferenceElements_ReleasesEachElementAndFreesBuffer()
    {
        string code = """
        class Item {
            public mut id: int;
            public constructor(id: int) {
                this.id = id;
            }
        }
        func main() {
            val arr: Item[] = [new Item(1), new Item(2)];
        }
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();
        var ir = m.IR;

        Assert.That(ir, Does.Contain("main.Item_arr_destructor"));
        Assert.That(ir, Does.Contain("loop_cond:"));
        Assert.That(ir, Does.Contain("call void @gc_releaseStrong("));
        Assert.That(ir, Does.Contain("call void @raw_free("));
    }

    [Test]
    public void ArrayDestructor_ReferenceElements_RunsElementDestructorsAtRuntime()
    {
        string code = """
        class Item {
            public mut id: int;
            public constructor(id: int) {
                this.id = id;
            }
            destructor() {
                printf("drop:%d\n", this.id);
            }
        }
        func main() {
            val a: Item = new Item(1);
            val arr: Item[] = [a, new Item(2)];
            printf("end\n");
        }
        """;

        AssertExecution(code, "end\ndrop:2\ndrop:1");
    }

    [Test]
    public void ArrayElementAssignment_ReplacesReferenceAndDestroysOld()
    {
        string code = """
        class Item {
            public mut id: int;
            public constructor(id: int) {
                this.id = id;
            }
            destructor() {
                printf("drop:%d\n", this.id);
            }
        }
        func main() {
            mut arr: Item[] = [new Item(1), new Item(2)];
            arr[0] = new Item(3);
            printf("after\n");
        }
        """;

        AssertExecution(code, "drop:1\nafter\ndrop:3\ndrop:2");
    }

    [Test]
    public void ArrayElementAssignment_Primitive_CompilesAndRuns()
    {
        string code = """
        func main() {
            mut arr: int[] = [1, 2, 3];
            arr[1] = 42;
            printf("ok\n");
        }
        """;

        AssertExecution(code, "ok");
    }

    [Test]
    public void ArrayElementAssignment_OutOfBounds_PanicsAtRuntime()
    {
        string code = """
        func main() {
            mut arr: int[] = [1, 2];
            arr[5] = 10;
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(1));
        Assert.That(result.Stderr, Does.Contain("array index out of bounds."));
    }

    [Test]
    public void ArrayDestructor_NestedReferenceArrays_RunsAllDestructorsAtRuntime()
    {
        string code = """
        class Item {
            public mut id: int;
            public constructor(id: int) {
                this.id = id;
            }
            destructor() {
                printf("drop:%d\n", this.id);
            }
        }
        func main() {
            val nested: Item[][] = [[new Item(1), new Item(2)], [new Item(3)]];
            printf("end\n");
        }
        """;

        AssertExecution(code, "end\ndrop:1\ndrop:2\ndrop:3");
    }

    [Test]
    public void Array_MismatchedElementTypes_ProducesTypeError()
    {
        string code = """
        func main() {
            val arr = [1, "two"];
        }
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void Array_EmptyWithoutExpectedType_ProducesTypeError()
    {
        string code = """
        func main() {
            val arr = [];
        }
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void Array_IndexOnNonArray_ProducesTypeError()
    {
        string code = """
        func main() {
            mut x: int = 5;
            x[0] = 1;
        }
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void Array_MutateConstArrayElement_ProducesTypeError()
    {
        string code = """
        func main() {
            val arr: int[] = [1, 2];
            arr[0] = 9;
        }
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void ArrayLiteral_NamedArgumentStructConstruction_Compiles()
    {
        string code = """
        struct Padded {
            val a: bool;
            val b: int;
        }
        func main() {
            val structs: Padded[] = [new Padded(a: true, b: 1)];
        }
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();
    }
}
