#nullable enable
using System;
using System.Collections.Generic;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Class;
using BifyLang.CodeGen.Core.Context;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core.Types.Data;

public class ArrayType(string name, LLVMTypeRef pointerType, LLVMTypeRef structType, BifyType itemType)
    : ReferenceType(name, pointerType), ICompositeType
{
    public LLVMTypeRef StructType { get; set; } = structType;
    public BifyType ItemType { get; } = itemType;
    public LLVMTypeRef LlvmStructType => StructType;
    public Dictionary<string, ClassField> Fields { get; } = new();
    public Dictionary<string, ClassMethod> Methods { get; } = new();
    public string FullName { get; } = name;
    public string ModuleName { get; } = "";
    public VTable VTable = null!;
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
        ctx.Builder.BuildLoad2(LLVMTypeRef.CreatePointer(ctx.Context.Int8Type, 0), GetDataSlot(ctx, arrayPtr),
            "loaded_data");

    public LLVMValueRef LoadLen(CodeGenContext ctx, LLVMValueRef arrayPtr) =>
        ctx.Builder.BuildLoad2(ctx.Context.Int64Type, GetLenSlot(ctx, arrayPtr), "loaded_len");

    public LLVMValueRef LoadCap(CodeGenContext ctx, LLVMValueRef arrayPtr) =>
        ctx.Builder.BuildLoad2(ctx.Context.Int64Type, GetCapSlot(ctx, arrayPtr), "loaded_cap");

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
            ctx.Context.Int64Type,
            ctx.Context.Int64Type,
            ctx.Context.Int64Type,
        };


        var structType = ctx.Context.CreateNamedStruct(name);
        structType.StructSetBody(elementTypes.ToArray(), false);
        return structType;
    }
}

public static class ArrayHelper
{
    public const string RuntimeAddName = "__bify_array_add";
    public const string RuntimeInsertName = "__bify_array_insert";
    public const string RuntimeRemoveName = "__bify_array_remove";
    public const string RuntimeSliceName = "__bify_array_slice";

    public static ArrayType GetOrCreateArrayType(CodeGenContext ctx, BifyType itemType)
    {
        string elemName = itemType switch
        {
            ICompositeType comp => comp.FullName,
            EnumType enumType => enumType.FullName,
            _ => itemType.Name
        };
        string arrayName = $"{elemName}[]";

        if (ctx.TypeRegistry.TryGetType(arrayName, out var existing) && existing is ArrayType existingArr)
            return existingArr;

        var structType = ArrayType.GenerateArrayStruct(ctx, arrayName);
        var pointerType = LLVMTypeRef.CreatePointer(ctx.Context.Int64Type, 0);
        var arrayType = new ArrayType(arrayName, pointerType, structType, itemType);
        ctx.TypeRegistry.Register(arrayName, arrayType);

        VTable vTable = new VTable();
        VTableBuilder.ApplyDestructor(vTable, DestructorSynthesizer.CreateArrayDestructor(ctx, arrayType));
        var ptrType = LLVMTypeRef.CreatePointer(ctx.Context.Int8Type, 0);
        var nullPtr = LLVMValueRef.CreateConstPointerNull(ptrType);
        LLVMValueRef[] additionalMethods = itemType switch
        {
            UnionType { HasArc: true } unionType => [unionType.GetHelperFunction(ctx, true).val, unionType.GetHelperFunction(ctx, false).val],
            _ when itemType.IsReference => [ctx.HeapControl.GcRetainStrong, ctx.HeapControl.GcReleaseStrong],
            _ => [nullPtr, nullPtr]
        };

        VTableBuilder.Build(vTable, ctx, arrayType.Name, nullPtr,
            additionalMethods);
        arrayType.VTable = vTable;

        RegisterFields(ctx, arrayType);
        RegisterMethods(ctx, arrayType);
        return arrayType;
    }

    public static void RegisterFields(CodeGenContext ctx, ArrayType arrayType)
    {
        var lenCapType = BifyType.CreateI64(ctx);
        var rawType = BifyType.CreatePointer(arrayType.ItemType, ctx);
        arrayType.Fields["len"] = new ClassField(
            name: "len",
            type: lenCapType,
            value: null,
            accessLevel: AccessLevel.PUBLIC,
            index: (int)ArrayType.LenIndex,
            flags: FieldFlags.CONST,
            declaringType: arrayType);

        arrayType.Fields["cap"] = new ClassField(
            name: "cap",
            type: lenCapType,
            value: null,
            accessLevel: AccessLevel.PUBLIC,
            index: (int)ArrayType.CapIndex,
            flags: FieldFlags.CONST,
            declaringType: arrayType);
        arrayType.Fields["raw"] = new ClassField(
            name: "raw",
            type: rawType,
            value: null,
            accessLevel: AccessLevel.PUBLIC,
            index: (int)ArrayType.DataIndex,
            flags: FieldFlags.CONST,
            declaringType: arrayType
        );
    }

    public static void RegisterMethods(CodeGenContext ctx, ArrayType arrayType)
    {
        var ptrType = LLVMTypeRef.CreatePointer(ctx.Context.Int8Type, 0);
        var i32 = ctx.Context.Int32Type;
        var i64 = ctx.Context.Int64Type;
        var voidLlvm = ctx.Context.VoidType;
        var intType = BifyType.CreateI32(ctx);
        var voidType = BifyType.CreateVoid(ctx);

        RegisterRuntimeMethod(
            ctx,
            arrayType,
            methodName: "add",
            runtimeName: RuntimeAddName,
            runtimeFnType: LLVMTypeRef.CreateFunction(voidLlvm, [ptrType, ptrType, i32, i32]),
            bifyParams: [new ParameterInfo("item", arrayType.ItemType, false, null)],
            returnType: voidType);

        RegisterRuntimeMethod(
            ctx,
            arrayType,
            methodName: "insert",
            runtimeName: RuntimeInsertName,
            runtimeFnType: LLVMTypeRef.CreateFunction(voidLlvm, [ptrType, ptrType, i64, i32, i32]),
            bifyParams:
            [
                new ParameterInfo("index", intType, false, null),
                new ParameterInfo("item", arrayType.ItemType, false, null),
            ],
            returnType: voidType);

        RegisterRuntimeMethod(
            ctx,
            arrayType,
            methodName: "remove",
            runtimeName: RuntimeRemoveName,
            runtimeFnType: LLVMTypeRef.CreateFunction(voidLlvm, [ptrType, i64, i32, i32]),
            bifyParams: [new ParameterInfo("index", intType, false, null)],
            returnType: voidType);

        RegisterRuntimeMethod(
            ctx,
            arrayType,
            methodName: "slice",
            runtimeName: RuntimeSliceName,
            runtimeFnType: LLVMTypeRef.CreateFunction(ptrType, [ptrType, i64, i64, i32, i32]),
            bifyParams:
            [
                new ParameterInfo("start", intType, false, null),
                new ParameterInfo("end", intType, false, null),
            ],
            returnType: arrayType);
    }

    public static LLVMValueRef[] BuildRuntimeArgs(
        CodeGenContext ctx,
        ArrayType arrayType,
        string methodName,
        LLVMValueRef arrayPtr,
        ArgumentInfo[] args,
        AstNode callSite)
    {
        ulong elemKindVal = arrayType.ItemType switch
        {
            _ when arrayType.ItemType.IsReference => 1ul,
            UnionType { HasArc: true } => 2ul,
            _ => 0ul
        };
        var elemKind = LLVMValueRef.CreateConstInt(
            ctx.Context.Int32Type,
            elemKindVal,
            false);
        int lineNumber = callSite.LineNumber > 0 ? callSite.LineNumber : ctx.CurrentLine;
        var line = LLVMValueRef.CreateConstInt(
            ctx.Context.Int32Type,
            unchecked((uint)lineNumber),
            true);

        return methodName switch
        {
            "add" => [arrayPtr, SpillItem(ctx, arrayType.ItemType, args[0].Value.Value), elemKind, line],
            "insert" =>
            [
                arrayPtr, SpillItem(ctx, arrayType.ItemType, args[1].Value.Value),
                ExtendIndex(ctx, args[0].Value.Value), elemKind, line
            ],
            "remove" => [arrayPtr, ExtendIndex(ctx, args[0].Value.Value), elemKind, line],
            "slice" =>
            [
                arrayPtr, ExtendIndex(ctx, args[0].Value.Value), ExtendIndex(ctx, args[1].Value.Value), elemKind, line
            ],
            _ => throw new InvalidOperationException($"Unknown array runtime method '{methodName}'")
        };
    }

    private static void RegisterRuntimeMethod(
        CodeGenContext ctx,
        ArrayType arrayType,
        string methodName,
        string runtimeName,
        LLVMTypeRef runtimeFnType,
        List<ParameterInfo> bifyParams,
        BifyType returnType)
    {
        var fnValue = GetOrDeclareRuntimeFunction(ctx, runtimeName, runtimeFnType);
        var signature = new CallableType(methodName, runtimeName, bifyParams.ToArray(), returnType, runtimeFnType);
        arrayType.Methods[methodName] = new ClassMethod(
            name: methodName,
            signature: signature,
            functionValue: fnValue,
            accessLevel: AccessLevel.PUBLIC,
            vtableIndex: -1,
            declaringType: arrayType,
            body: null,
            flags: MethodFlags.NONE,
            parameters: bifyParams);
    }

    private static LLVMValueRef GetOrDeclareRuntimeFunction(
        CodeGenContext ctx,
        string name,
        LLVMTypeRef fnType)
    {
        var existing = ctx.Module.GetNamedFunction(name);
        if (existing.Handle != IntPtr.Zero)
            return existing;

        return ctx.Module.AddFunction(name, fnType);
    }

    private static LLVMValueRef SpillItem(CodeGenContext ctx, BifyType itemType, LLVMValueRef itemVal)
    {
        var slot = ctx.BuildEntryAlloca(itemType.Type, "arr_item_tmp");
        ctx.Builder.BuildStore(itemVal, slot);
        return slot;
    }

    private static LLVMValueRef ExtendIndex(CodeGenContext ctx, LLVMValueRef indexVal) =>
        ctx.Builder.BuildSExt(indexVal, ctx.Context.Int64Type, "idx64");
}
