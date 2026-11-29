#nullable enable
using System;
using System.Linq;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.CodeGen.Expressions;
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

    private unsafe LLVMValueRef BuildArrayInstance(ArrayType arrayType, LLVMValueRef[] valueRefs)
    {
        VTable vTable = new VTable();
        VTableBuilder.ApplyDestructor(vTable, DestructorSynthesizer.CreateArrayDestructor(_ctx, arrayType));
        var sizeVal = LLVM.SizeOf(arrayType.Type);
        var rawPtr = _ctx.HeapControl.BuildAlloc(sizeVal, vTable.GlobalValue);
        return rawPtr;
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

    public static void InitFields(CodeGenContext ctx, ICompositeType compositeType, LLVMValueRef instancePtr)
    {
        foreach (var field in compositeType.Fields.Values.OrderBy(f => f.Index))
        {
            if (field.IsPoison || field.IsStatic)
                continue;

            var fieldPtr = MemberResolver.ResolveFieldPtr(ctx, compositeType, instancePtr, field);

            if (field.ValueNode != null)
            {
                using (ctx.HeapControl.BeginTempScope())
                {
                    var initVal = new ExpressionDispatcher(ctx).EmitExpression(field.ValueNode);
                    initVal = TypeCaster.ImplicitCast(ctx, initVal, field.Type);

                    if (field.Type.IsReference)
                        ctx.HeapControl.BuildArcStoreInit(fieldPtr, initVal, field.IsWeak);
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
