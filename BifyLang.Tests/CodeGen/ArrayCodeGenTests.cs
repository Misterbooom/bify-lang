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
            val arr: i32[] = [1, 2, 3];
        }
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();

        var arrType = (ArrayType)m.Context.TypeRegistry.GetBifyType("i32_arr");
        Assert.That(arrType.LlvmStructType.StructElementTypesCount, Is.EqualTo(7));
        Assert.That(ArrayType.ElementSizeIndex, Is.EqualTo(6));
        var elementSizeFieldType = arrType.LlvmStructType.StructGetTypeAtIndex(ArrayType.ElementSizeIndex);
        Assert.That(elementSizeFieldType.Kind, Is.EqualTo(LLVMTypeKind.LLVMIntegerTypeKind));
        Assert.That(elementSizeFieldType.IntWidth, Is.EqualTo(64));
    }

    [Test]
    [TestCase("val arr: i32[] = [1, 2];", 4ul)]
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
            val b: i32;
        }
        class Item {
            public val id: i32;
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
            val empty: i32[] = [];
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
            val arr: i32[] = [1, 2, 3];
        }
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();
        var ir = m.IR;

        Assert.That(ir, Does.Contain("i32_arr_destructor"));
        Assert.That(ir, Does.Contain("call void @__bify_raw_free("));
    }

    [Test]
    public void ArrayDestructor_ReferenceElements_ReleasesEachElementAndFreesBuffer()
    {
        string code = """
        class Item {
            public mut id: i32;
            public constructor(id: i32) {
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
        Assert.That(ir, Does.Contain("call void @__bify_gc_releaseStrong("));
        Assert.That(ir, Does.Contain("call void @__bify_raw_free("));
    }

    [Test]
    public void ArrayDestructor_ReferenceElements_RunsElementDestructorsAtRuntime()
    {
        string code = """
        class Item {
            public mut id: i32;
            public constructor(id: i32) {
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
            public mut id: i32;
            public constructor(id: i32) {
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
            mut arr: i32[] = [1, 2, 3];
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
            mut arr: i32[] = [1, 2];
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
            public mut id: i32;
            public constructor(id: i32) {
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
            mut x: i32 = 5;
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
            val arr: i32[] = [1, 2];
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
            val b: i32;
        }
        func main() {
            val structs: Padded[] = [new Padded(a: true, b: 1)];
        }
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();
    }

    [Test]
    public void ArrayLengthAndCapacity_ReadsValuesAtRuntime()
    {
        string code = """
        func main() {
            val arr: i32[] = [10, 20, 30];
            val empty: i32[] = [];
            printf("%d,%d,%d,%d\n", arr.length, arr.capacity, empty.length, empty.capacity);
        }
        """;

        AssertExecution(code, "3,6,0,2");
    }

    [Test]
    [TestCase("mut arr: i32[] = [1, 2]; arr.length = 5;")]
    [TestCase("mut arr: i32[] = [1, 2]; arr.capacity = 10;")]
    [TestCase("[1, 2].length = 5;")]
    public void ArrayLengthAndCapacity_AreConstFields(string body)
    {
        string code = $$"""
        func main() {
            {{body}}
        }
        """;

        AssertCompileError(code, DiagnosticKind.TYPE, "cannot assign to constant");
    }

    [Test]
    public void ArrayLength_OnNullArray_PanicsAtRuntime()
    {
        string code = """
        func main() {
            val arr: i32[] = null;
            val n = arr.length;
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(1));
        Assert.That(result.Stderr, Does.Contain("null pointer dereference"));
    }

    [Test]
    public void SizedIntegers_WideningCastingAndUnsignedComparison_RunsCorrectly()
    {
        string code = """
        func main() {
            val a: i8 = 10;
            val b: i16 = a;
            val c: i32 = b;
            val d: i64 = c + 5;
            val u: u8 = 250;
            val u2: u32 = u;
            val gt: bool = u2 > (u32)100;
            val narrowed: i8 = (i8)d;
            printf("%d,%u,%d,%d\n", (i32)d, u2, (i32)gt, (i32)narrowed);
        }
        """;

        AssertExecution(code, "15,250,1,15");
    }

    [Test]
    [TestCase("val a: i64 = 10; val b: i32 = a;")]
    [TestCase("val a: i32 = 10; val b: u32 = a;")]
    [TestCase("val a: i32 = 10; val b: u32 = 20; val c = a + b;")]
    public void SizedIntegers_InvalidImplicitConversions_ProduceTypeError(string body)
    {
        string code = $$"""
        func main() {
            {{body}}
        }
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }

    [Test]
    public void ArrayStructLayout_UsesI64ForLenCapAndElementSize()
    {
        string code = """
        func main() {
            val arr: i32[] = [1, 2, 3];
        }
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();
        var ir = m.IR;
        Assert.That(ir, Does.Contain("type { ptr, i32, i32, ptr, i64, i64, i64 }"));
    }

    [Test]
    public void ArrayMethods_EmitDirectCallsToRuntimeFunctions()
    {
        string code = """
        func main() {
            mut arr: i32[] = [1, 2];
            arr.add(3);
            arr.insert(1, 9);
            arr.remove(0);
            val sub = arr.slice(0, 2);
        }
        """;

        using var m = Bify.Compile(code);
        m.AssertValid();
        var ir = m.IR;
        Assert.That(ir, Does.Contain("call void @__bify_array_add("));
        Assert.That(ir, Does.Contain("call void @__bify_array_insert("));
        Assert.That(ir, Does.Contain("call void @__bify_array_remove("));
        Assert.That(ir, Does.Contain("call ptr @__bify_array_slice("));
    }

    [Test]
    public void ArrayAdd_PrimitivesAndGrowth_RunsCorrectly()
    {
        string code = """
        func main() {
            mut arr: i32[] = [];
            arr.add(10);
            arr.add(20);
            arr.add(30);
            arr.add(40);
            arr.add(50);
            printf("%d,%d,%d,%d,%d\n", arr[0], arr[1], arr[2], arr[3], arr[4]);
        }
        """;

        AssertExecution(code, "10,20,30,40,50");
    }

    [Test]
    public void ArrayAdd_ReferenceElements_RetainsAndDestroysOnScopeExit()
    {
        string code = """
        class Item {
            public mut id: i32;
            public constructor(id: i32) {
                this.id = id;
            }
            destructor() {
                printf("drop:%d\n", this.id);
            }
        }
        func main() {
            mut arr: Item[] = [];
            arr.add(new Item(1));
            arr.add(new Item(2));
            arr.add(new Item(3));
            printf("end:%d\n", arr[2].id);
        }
        """;

        AssertExecution(code, "end:3\ndrop:1\ndrop:2\ndrop:3");
    }

    [Test]
    public void ArrayInsert_StartMiddleEnd_ShiftsElementsCorrectly()
    {
        string code = """
        func main() {
            mut arr: i32[] = [20, 40];
            arr.insert(0, 10);
            arr.insert(2, 30);
            arr.insert(4, 50);
            printf("%d,%d,%d,%d,%d\n", arr[0], arr[1], arr[2], arr[3], arr[4]);
        }
        """;

        AssertExecution(code, "10,20,30,40,50");
    }

    [Test]
    public void ArrayRemove_PrimitiveAndReferenceElements_ShiftsAndDropsRemoved()
    {
        string code = """
        class Item {
            public mut id: i32;
            public constructor(id: i32) {
                this.id = id;
            }
            destructor() {
                printf("drop:%d\n", this.id);
            }
        }
        func main() {
            mut arr: Item[] = [new Item(1), new Item(2), new Item(3)];
            arr.remove(1);
            printf("rem:%d,%d\n", arr[0].id, arr[1].id);
        }
        """;

        AssertExecution(code, "drop:2\nrem:1,3\ndrop:1\ndrop:3");
    }

    [Test]
    public void ArraySlice_PrimitivesEmptySliceAndReferences_WorksAndPreservesArc()
    {
        string code = """
        class Item {
            public mut id: i32;
            public constructor(id: i32) {
                this.id = id;
            }
            destructor() {
                printf("drop:%d\n", this.id);
            }
        }
        func main() {
            mut nums: i32[] = [10, 20, 30, 40];
            val mid = nums.slice(1, 3);
            mut empty = nums.slice(2, 2);
            empty.add(99);
            printf("%d,%d,%d\n", mid[0], mid[1], empty[0]);

            val items: Item[] = [new Item(1), new Item(2), new Item(3)];
            val sub = items.slice(1, 3);
            printf("sub:%d,%d\n", sub[0].id, sub[1].id);
        }
        """;

        AssertExecution(code, "20,30,99\nsub:2,3\ndrop:1\ndrop:2\ndrop:3");
    }

    [Test]
    [TestCase("arr.insert(-1, 5);", "array index out of bounds")]
    [TestCase("arr.insert(3, 5);", "array index out of bounds")]
    [TestCase("arr.remove(-1);", "array index out of bounds")]
    [TestCase("arr.remove(2);", "array index out of bounds")]
    [TestCase("val s = arr.slice(-1, 1);", "array slice out of bounds")]
    [TestCase("val s = arr.slice(2, 1);", "array slice out of bounds")]
    [TestCase("val s = arr.slice(0, 3);", "array slice out of bounds")]
    public void ArrayMethods_InvalidBounds_PanicsAtCallSiteLine(string invalidCall, string expectedMessage)
    {
        string code = $$"""
        func main() {
            mut arr: i32[] = [1, 2];
            {{invalidCall}}
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(1));
        Assert.That(result.Stderr, Does.Contain("Panic at line 3:"));
        Assert.That(result.Stderr, Does.Contain(expectedMessage));
    }

    [Test]
    public void ArrayRemove_OnEmptyArray_PanicsAtCallSiteLine()
    {
        string code = """
        func main() {
            mut arr: i32[] = [];
            arr.remove(0);
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(1));
        Assert.That(result.Stderr, Does.Contain("Panic at line 3:"));
        Assert.That(result.Stderr, Does.Contain("array index out of bounds"));
    }

    [Test]
    public void ArrayMethod_OnNullArray_PanicsAtCallSiteLine()
    {
        string code = """
        func main() {
            mut arr: i32[] = null;
            arr.add(1);
        }
        """;

        var result = NativeRunner.Run(code);
        Assert.That(result.ExitCode, Is.EqualTo(1));
        Assert.That(result.Stderr, Does.Contain("Panic at line 3:"));
        Assert.That(result.Stderr, Does.Contain("null pointer array reference"));
    }

    [Test]
    [TestCase("arr.add();")]
    [TestCase("arr.add(\"bad\");")]
    [TestCase("arr.insert(0);")]
    [TestCase("arr.insert(\"bad\", 1);")]
    [TestCase("arr.remove(\"bad\");")]
    [TestCase("val s = arr.slice(0);")]
    [TestCase("val s = arr.slice(\"a\", 1);")]
    public void ArrayMethods_InvalidArguments_ProduceTypeError(string invalidCall)
    {
        string code = $$"""
        func main() {
            mut arr: i32[] = [1, 2];
            {{invalidCall}}
        }
        """;

        AssertCompileError(code, DiagnosticKind.TYPE);
    }
}
