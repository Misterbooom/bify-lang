using System;
using System.Collections.Generic;
using LLVMSharp.Interop;
using System.Linq;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.Exceptions;

namespace BifyLang.CodeGen.Core.Types.Data;

public class UnionType(string name, LLVMTypeRef type, BifyType[] innerTypes, ulong maxSize, ulong maxAlign):BifyType(name, type)
{
    public readonly ulong MaxSize = maxSize;
    public readonly ulong MaxAlign = maxAlign;
    public readonly BifyType[] InnerTypes = innerTypes;
    public readonly int ArcCount = innerTypes.Count(i => i.IsReference);
    public bool HasArc => ArcCount > 0;
    private readonly Dictionary<string, int> _typeToTag = innerTypes
        .Select((t, index) => (t.Name, index))
        .ToDictionary(x => x.Name, x => x.index);

    public int TypeToTag(BifyType type)
    {
        if (_typeToTag.TryGetValue(type.Name, out int value))
        {
            return value;
        }

        return -1;
    }

    public void Init(CodeGenContext ctx, LLVMValueRef alloca, TypedValue val, AstNode? fallbackNode)
    {
        if (val.Type is UnionType unionType && unionType.Name == Name)
        {
            unionType.Retain(ctx, val.Value);
            ctx.Builder.BuildStore(val.Value, alloca);
            return;
        }
        var tag = ResolveTag(ctx, val, fallbackNode);
        var tagSlot = ctx.Builder.BuildStructGEP2(Type, alloca, 0, "tagSlot");
        var payloadSlot = ctx.Builder.BuildStructGEP2(Type, alloca, 1, "payloadSlot");
        ctx.Builder.BuildStore(LLVMValueRef.CreateConstInt(ctx.Context.Int32Type, (ulong)tag, false), tagSlot);
        if (val.Type.IsReference)
        {
            ctx.HeapControl.BuildArcStoreInit(payloadSlot, val, false);
            return;
        }
        ctx.Builder.BuildStore(val.Value, payloadSlot);
    }

    public void Store(CodeGenContext ctx, LLVMValueRef alloca, TypedValue val, AstNode fallbackNode)
    {
        if (val.Type is UnionType unionType && unionType.Name == Name)
        {
            Release(ctx, alloca);
            unionType.Retain(ctx, val.Value);
            ctx.Builder.BuildStore(val.Value, alloca);
            return;
        }
        var tag = ResolveTag(ctx, val, fallbackNode);
        var tagSlot = ctx.Builder.BuildStructGEP2(Type, alloca, 0, "tagSlot");
        if (val.Type.IsReference)
        {
            ctx.HeapControl.BuildArcAssign(alloca, val, false, isUnion: true, unionType: this);
            ctx.Builder.BuildStore(LLVMValueRef.CreateConstInt(ctx.Context.Int32Type, (ulong)tag, false), tagSlot);
            return;
        }

        Release(ctx, alloca);
        ctx.Builder.BuildStore(LLVMValueRef.CreateConstInt(ctx.Context.Int32Type, (ulong)tag, false), tagSlot);
        var payloadSlot = ctx.Builder.BuildStructGEP2(Type, alloca, 1, "payloadSlot");
        ctx.Builder.BuildStore(val.Value, payloadSlot);
    }

    public void Release(CodeGenContext ctx, LLVMValueRef ptr)
    {
        if (!HasArc)
            return;

        var tagSlot = ctx.Builder.BuildStructGEP2(Type, ptr, 0, "tagSlot");
        var tag = ctx.Builder.BuildLoad2(ctx.Context.Int32Type, tagSlot, "tagLoaded");
        var arcCountVal = LLVMValueRef.CreateConstInt(ctx.Context.Int32Type, (ulong)ArcCount, false);
        var isArc = ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, tag, arcCountVal, "isArc");

        var releaseBlock = ctx.FunctionEntry.Parent.AppendBasicBlock("union_release");
        var mergeBlock = ctx.FunctionEntry.Parent.AppendBasicBlock("union_release_merge");

        ctx.Builder.BuildCondBr(isArc, releaseBlock, mergeBlock);

        ctx.Builder.PositionAtEnd(releaseBlock);
        var payloadSlot = ctx.Builder.BuildStructGEP2(Type, ptr, 1, "payloadSlot");
        var oldVal = ctx.Builder.BuildLoad2(LLVMTypeRef.CreatePointer(ctx.Context.Int8Type, 0), payloadSlot, "old_val");
        ctx.HeapControl.BuildReleaseStrong(oldVal);
        ctx.Builder.BuildBr(mergeBlock);

        ctx.Builder.PositionAtEnd(mergeBlock);
    }
    public void Retain(CodeGenContext ctx, LLVMValueRef ptr)
    {
        if (!HasArc)
            return;

        var tagSlot = ctx.Builder.BuildStructGEP2(Type, ptr, 0, "tagSlot");
        var tag = ctx.Builder.BuildLoad2(ctx.Context.Int32Type, tagSlot, "tagLoaded");
        var arcCountVal = LLVMValueRef.CreateConstInt(ctx.Context.Int32Type, (ulong)ArcCount, false);
        var isArc = ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, tag, arcCountVal, "isArc");

        var releaseBlock = ctx.FunctionEntry.Parent.AppendBasicBlock("union_retain");
        var mergeBlock = ctx.FunctionEntry.Parent.AppendBasicBlock("union_retain_merge");

        ctx.Builder.BuildCondBr(isArc, releaseBlock, mergeBlock);

        ctx.Builder.PositionAtEnd(releaseBlock);
        var payloadSlot = ctx.Builder.BuildStructGEP2(Type, ptr, 1, "payloadSlot");
        var oldVal = ctx.Builder.BuildLoad2(LLVMTypeRef.CreatePointer(ctx.Context.Int8Type, 0), payloadSlot, "old_val");
        ctx.HeapControl.BuildRetainStrong(oldVal);
        ctx.Builder.BuildBr(mergeBlock);

        ctx.Builder.PositionAtEnd(mergeBlock);
    }

    private int ResolveTag(CodeGenContext ctx, TypedValue val, AstNode fallbackNode)
    {
        if (val.Type.Name == "null" && ArcCount > 1)
        {
            ctx.Fail("ambiguous null assignment", DiagnosticKind.TYPE, fallbackNode);
        }

        var tag = TypeToTag(val.Type);
        if (tag == -1)
        {
            throw new InvalidOperationException();
        }

        return tag;
    }

}
