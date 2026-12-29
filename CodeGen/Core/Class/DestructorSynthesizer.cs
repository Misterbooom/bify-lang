#nullable enable
using System;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core.Class;

public static class DestructorSynthesizer
{
    public const string DestructorName = "destructor";

    public static ClassMethod CreateDefault(CodeGenContext ctx, ClassType classType)
    {
        var returnType = BifyType.CreateVoid(ctx);
        var paramTypes = new[] { LLVMTypeRef.CreatePointer(ctx.Context.Int8Type, 0) };
        var funcType = LLVMTypeRef.CreateFunction(returnType.Type, paramTypes, false);
        var mangledName = NameMangler.GenerateMethodName(ctx.ModuleContext.Name, classType.Name,
            DestructorSynthesizer.DestructorName);
        var signature = new CallableType(DestructorSynthesizer.DestructorName, mangledName, [], returnType, funcType, isMethod: true);

        return new ClassMethod(
            name: DestructorName,
            signature: signature,
            ctx.Module.AddFunction(mangledName,funcType),
            accessLevel: AccessLevel.PUBLIC,
            vtableIndex: 0,
            declaringType: classType,
            body: null,
            flags: MethodFlags.VIRTUAL,
            parameters: []
        );
    }

    public static ClassMethod CreateArrayDestructor(CodeGenContext ctx, ArrayType arrayType)
    {
        var returnType = BifyType.CreateVoid(ctx);
        var paramTypes = new[] { LLVMTypeRef.CreatePointer(ctx.Context.Int8Type, 0) };
        var funcType = LLVMTypeRef.CreateFunction(returnType.Type, paramTypes, false);
        var mangledName = NameMangler.GenerateMethodName(ctx.ModuleContext.Name, arrayType.Name,
            DestructorName);
        var signature = new CallableType(DestructorName, mangledName, [], returnType, funcType);
        var function = ctx.Module.AddFunction(mangledName, funcType);
        var previousBlock = ctx.Builder.InsertBlock;

        var entryBlock = function.AppendBasicBlock("entry");
        ctx.Builder.PositionAtEnd(entryBlock);

        var arrayPtr = function.FirstParam;
        var dataPtr = arrayType.LoadData(ctx, arrayPtr);

        if (arrayType.ItemType.IsReference || arrayType.ItemType is UnionType { HasArc: true })
        {
            var lenVal = arrayType.LoadLen(ctx, arrayPtr);
            var indexPtr = ctx.Builder.BuildAlloca(ctx.Context.Int64Type, "idx");
            ctx.Builder.BuildStore(LLVMValueRef.CreateConstInt(ctx.Context.Int64Type, 0), indexPtr);

            var loopCond = function.AppendBasicBlock("loop_cond");
            var loopBody = function.AppendBasicBlock("loop_body");
            var loopExit = function.AppendBasicBlock("loop_exit");

            ctx.Builder.BuildBr(loopCond);

            ctx.Builder.PositionAtEnd(loopCond);
            var currentIdx = ctx.Builder.BuildLoad2(ctx.Context.Int64Type, indexPtr, "i");
            var cond = ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, currentIdx, lenVal, "cond");
            ctx.Builder.BuildCondBr(cond, loopBody, loopExit);

            ctx.Builder.PositionAtEnd(loopBody);
            var elemSlot = ctx.Builder.BuildInBoundsGEP2(arrayType.ItemType.Type, dataPtr, new[] { currentIdx }, "elem_slot");
            if (arrayType.ItemType is UnionType unionType)
            {
                unionType.Release(ctx, elemSlot);
            }
            else
            {
                var elemPtr = ctx.Builder.BuildLoad2(arrayType.ItemType.Type, elemSlot, "elem_ptr");
                ctx.HeapControl.BuildReleaseStrong(elemPtr);
            }
            var nextIdx = ctx.Builder.BuildAdd(currentIdx, LLVMValueRef.CreateConstInt(ctx.Context.Int64Type, 1), "next_i");
            ctx.Builder.BuildStore(nextIdx, indexPtr);
            ctx.Builder.BuildBr(loopCond);

            ctx.Builder.PositionAtEnd(loopExit);
        }

        ctx.HeapControl.BuildRawFree(dataPtr);
        ctx.Builder.BuildRetVoid();

        if (previousBlock.Handle != IntPtr.Zero)
        {
            ctx.Builder.PositionAtEnd(previousBlock);
        }

        return new ClassMethod(
            name: DestructorName,
            signature: signature,
            function,
            accessLevel: AccessLevel.PUBLIC,
            vtableIndex: 0,
            declaringType: null,
            body: null,
            flags: MethodFlags.VIRTUAL,
            parameters: []
        );
    }
}
