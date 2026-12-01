using System.Collections.Generic;
using BifyLang.CodeGen.Core.Context;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core.Types.Data;
public class ArrayType(string name, LLVMTypeRef pointerType, LLVMTypeRef structType,  BifyType itemType) : ReferenceType(name, pointerType), ICompositeType
{
    public LLVMTypeRef StructType { get; set; } = structType;
    public BifyType ItemType { get; }= itemType;
    public LLVMTypeRef LlvmStructType => StructType;
    public Dictionary<string, ClassField> Fields { get; } = new();
    public Dictionary<string, ClassMethod> Methods { get; } = new();
    public string FullName { get; } = name;
    public string ModuleName { get; } = "";
    public VTable VTable = null;
    public TypeFlags Flags { get; }


    public static readonly uint DataIndex = 3;
    public static readonly uint LenIndex = 4;
    public static readonly uint CapIndex = 5;
    public static readonly uint ElementSizeIndex = 6;

    public LLVMValueRef GetDataSlot(CodeGenContext ctx, LLVMValueRef arrayPtr) =>
        ctx.Builder.BuildStructGEP2(LlvmStructType, arrayPtr, DataIndex, "data_slot");

    public LLVMValueRef GetLenSlot(CodeGenContext ctx, LLVMValueRef arrayPtr) =>
        ctx.Builder.BuildStructGEP2(LlvmStructType, arrayPtr, LenIndex, "len_slot");

    public LLVMValueRef GetCapSlot(CodeGenContext ctx, LLVMValueRef arrayPtr) =>
        ctx.Builder.BuildStructGEP2(LlvmStructType, arrayPtr, CapIndex, "cap_slot");

    public LLVMValueRef GetElementSizeSlot(CodeGenContext ctx, LLVMValueRef arrayPtr) =>
        ctx.Builder.BuildStructGEP2(LlvmStructType, arrayPtr, ElementSizeIndex, "element_size_slot");

    public LLVMValueRef LoadData(CodeGenContext ctx, LLVMValueRef arrayPtr) =>
        ctx.Builder.BuildLoad2(LLVMTypeRef.CreatePointer(ctx.Context.Int8Type, 0), GetDataSlot(ctx, arrayPtr), "loaded_data");

    public LLVMValueRef LoadLen(CodeGenContext ctx, LLVMValueRef arrayPtr) =>
        ctx.Builder.BuildLoad2(ctx.Context.Int32Type, GetLenSlot(ctx, arrayPtr), "loaded_len");

    public LLVMValueRef LoadCap(CodeGenContext ctx, LLVMValueRef arrayPtr) =>
        ctx.Builder.BuildLoad2(ctx.Context.Int32Type, GetCapSlot(ctx, arrayPtr), "loaded_cap");

    public LLVMValueRef LoadElementSize(CodeGenContext ctx, LLVMValueRef arrayPtr) =>
        ctx.Builder.BuildLoad2(ctx.Context.Int64Type, GetElementSizeSlot(ctx, arrayPtr), "loaded_element_size");


    public static LLVMTypeRef GenerateArrayStruct(CodeGenContext ctx, string name)
    {
        var pointerType = LLVMTypeRef.CreatePointer(ctx.Context.Int8Type, 0);

        var elementTypes = new List<LLVMTypeRef>
        {
            pointerType,
            ctx.Context.Int32Type,
            ctx.Context.Int32Type,
            pointerType,
            ctx.Context.Int32Type,
            ctx.Context.Int32Type,
            ctx.Context.Int64Type,
        };


        var structType = ctx.Context.CreateNamedStruct(name);
        structType.StructSetBody(elementTypes.ToArray(), false);
        return structType;
    }
}
