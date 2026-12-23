#nullable enable
using System;
using System.ComponentModel;
using System.Linq;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.CodeGen.Expressions;
using BifyLang.Exceptions;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core.Class;

public class InstanceBuilder(CodeGenContext ctx) : CodeGenBase(ctx)
{
    public unsafe LLVMValueRef BuildInstance(ICompositeType compositeType) => compositeType switch
    {
        ClassType classType => BuildClassInstance(classType),
        StructType structType => BuildStructInstance(structType),
        _ => throw new NotSupportedException($"Unsupported composite type: {compositeType.GetType().Name}")
    };

    public unsafe LLVMValueRef BuildArrayInstance(ArrayType arrayType, TypedValue[] elements)
    {
        var sizeVal = LLVM.SizeOf(arrayType.LlvmStructType);
        var arcPtr = _ctx.HeapControl.BuildAlloc(sizeVal, arrayType.VTable.GlobalValue);
        var dataSlot = arrayType.GetDataSlot(_ctx, arcPtr);
        var elementSize = _ctx.GetAbiSize(arrayType.ItemType.Type);
        ulong length = (ulong)elements.LongLength;
        ulong capacity = length == 0 ? 2 : length * 2;
        var totalSize = LLVMValueRef.CreateConstInt(_ctx.Context.Int64Type, elementSize * capacity);

        var rawPtr = _ctx.HeapControl.BuildRawAlloc(totalSize);
        _ctx.Builder.BuildStore(rawPtr, dataSlot);
        InitMeta(arrayType, arcPtr, length, capacity, elementSize);
        InitArrayData(rawPtr, elements, arrayType.ItemType);
        return arcPtr;
    }

    private void InitMeta(ArrayType arrayType, LLVMValueRef arcPtr, ulong length, ulong capacity, ulong elementSize)
    {
        var lengthPointer = arrayType.GetLenSlot(_ctx, arcPtr);
        var capPointer = arrayType.GetCapSlot(_ctx, arcPtr);
        var elementSizePointer = arrayType.GetElementSizeSlot(_ctx, arcPtr);
        _ctx.Builder.BuildStore(LLVMValueRef.CreateConstInt(_ctx.Context.Int64Type, length), lengthPointer);
        _ctx.Builder.BuildStore(LLVMValueRef.CreateConstInt(_ctx.Context.Int64Type, capacity), capPointer);
        _ctx.Builder.BuildStore(LLVMValueRef.CreateConstInt(_ctx.Context.Int64Type, elementSize), elementSizePointer);
    }

    private void InitArrayData(LLVMValueRef dataPtr, TypedValue[] elements, BifyType itemType)
    {
        for (uint i = 0; i < elements.Length; i++)
        {
            var gep = _ctx.Builder.BuildInBoundsGEP2(itemType.Type, dataPtr,
                [LLVMValueRef.CreateConstInt(_ctx.Context.Int64Type, i)]);
            if (itemType.IsReference)
                _ctx.HeapControl.BuildArcStoreInit(gep, elements[i], isTargetWeak: false);
            else if (itemType is UnionType unionType)
               unionType.Init(_ctx, gep,  elements[i], null);
            else
                _ctx.Builder.BuildStore(elements[i].Value, gep);
        }
    }
    private unsafe LLVMValueRef BuildClassInstance(ClassType classType)
    {
        if (classType.VTableGlobal == null || classType.VTableGlobal.Handle == IntPtr.Zero)
        {
            throw new ArgumentException("Class vtable is not initialized");
        }
        var sizeVal = LLVM.SizeOf(classType.StructType);
        var rawPtr = _ctx.HeapControl.BuildAlloc(sizeVal, classType.VTableGlobal);
        return rawPtr;
    }

    private LLVMValueRef BuildStructInstance(StructType structType)
    {
        return _ctx.BuildEntryAlloca(structType.Type, $"{structType.Name}_inst");
    }

    public static void InitFields(CodeGenContext ctx, ICompositeType compositeType, LLVMValueRef instancePtr, bool onlyOwn = false)
    {
        foreach (var field in compositeType.Fields.Values.OrderBy(f => f.Index))
        {
            if (field.IsPoison || field.IsStatic)
                continue;
            if (onlyOwn && field.DeclaringType != null && field.DeclaringType.FullName != compositeType.FullName)
                continue;

            var fieldPtr = MemberResolver.ResolveFieldPtr(ctx, compositeType, instancePtr, field);

            if (field.ValueNode != null)
            {
                using (ctx.HeapControl.BeginTempScope())
                {
                    var initVal = new ExpressionDispatcher(ctx).EmitExpression(field.ValueNode, field.Type);

                    initVal = TypeCaster.ImplicitCast(ctx, initVal, field.Type);

                    if (field.Type.IsReference)
                        ctx.HeapControl.BuildArcStoreInit(fieldPtr, initVal, field.IsWeak);
                    else if (field.Type is UnionType unionType)
                        unionType.Init(ctx, fieldPtr,  initVal, null);
                    else
                        ctx.Builder.BuildStore(initVal.Value, fieldPtr);
                }
            }
            else
            {
                ctx.Builder.BuildStore(LLVMValueRef.CreateConstNull(field.Type.Type), fieldPtr);
            }
        }
    }
}
