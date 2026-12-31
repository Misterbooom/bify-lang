using System;
using System.Collections.Generic;
using LLVMSharp.Interop;
using System.Linq;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.Exceptions;
using Type = LLVMSharp.Type;

namespace BifyLang.CodeGen.Core.Types.Data;

public class UnionType(string name, LLVMTypeRef type, BifyType[] innerTypes, ulong maxSize, ulong maxAlign)
    : BifyType(name, type)
{
    public readonly ulong MaxSize = maxSize;
    public readonly ulong MaxAlign = maxAlign;
    public readonly BifyType[] InnerTypes = innerTypes;
    public readonly int ArcCount = innerTypes.Count(i => i.IsReference);
    public bool HasArc => ArcCount > 0;
    public string ArcSignatureKey { get; } = BuildArcSignatureKey(innerTypes);

    private readonly Dictionary<string, int> _typeToTag = innerTypes
        .Select((t, index) => (t.Name, index))
        .ToDictionary(x => x.Name, x => x.index);

    private static string BuildArcSignatureKey(BifyType[] types) =>
        string.Join("_", types.Select(t => t switch
        {
            _ when t.IsReference => "arc",
            _ => t.Name
        }));

    public int TypeToTag(BifyType type)
    {
        return _typeToTag.GetValueOrDefault(type.Name, -1);
    }

    public void Init(CodeGenContext ctx, LLVMValueRef alloca, TypedValue val, AstNode? fallbackNode)
    {
        if (val.Type is UnionType unionType && unionType.Name == Name)
        {
            bool isTemp = ctx.HeapControl.ConsumeTemp(val.Value);
            ctx.Builder.BuildStore(val.Value, alloca);
            if (!isTemp)
                unionType.Retain(ctx, alloca);
            return;
        }

        var isError = val.Type is EnumType { IsError: true };
        var payload = val.Value;
        var tag = ResolveTag(ctx, val, fallbackNode);
        var tagSlot = ctx.Builder.BuildStructGEP2(Type, alloca, 0, "tagSlot");
        var payloadSlot = ctx.Builder.BuildStructGEP2(Type, alloca, 1, "payloadSlot");
        if (isError)
        {
            ctx.Builder.BuildStore(ctx.Builder.BuildNeg(val.Value, "neqTag"), tagSlot);
        }
        else
        {
            ctx.Builder.BuildStore(LLVMValueRef.CreateConstInt(ctx.Context.Int32Type, (ulong)tag, isError), tagSlot);
        }

        if (val.Type.IsReference)
        {
            ctx.HeapControl.BuildArcStoreInit(payloadSlot, val, false);
            return;
        }


        ctx.Builder.BuildStore(payload, payloadSlot);
    }

    public void Clone(CodeGenContext ctx, LLVMValueRef alloca, LLVMValueRef payload, LLVMValueRef tag)
    {
        var tagSlot = ctx.Builder.BuildStructGEP2(Type, alloca, 0, "tagSlot");
        var payloadSlot = ctx.Builder.BuildStructGEP2(Type, alloca, 1, "payloadSlot");
        ctx.Builder.BuildStore(tag, tagSlot);
        ctx.Builder.BuildStore(payload, payloadSlot);
    }

    public void Store(CodeGenContext ctx, LLVMValueRef alloca, TypedValue val, AstNode fallbackNode)
    {
        if (val.Type is UnionType unionType && unionType.Name == Name)
        {
            if (HasArc)
            {
                bool isTemp = ctx.HeapControl.ConsumeTemp(val.Value);
                if (!isTemp)
                {
                    var tmp = ctx.BuildEntryAlloca(Type, "union_assign_tmp");
                    ctx.Builder.BuildStore(val.Value, tmp);
                    unionType.Retain(ctx, tmp);
                }

                Release(ctx, alloca);
            }

            ctx.Builder.BuildStore(val.Value, alloca);
            return;
        }

        var isError = val.Type is EnumType { IsError: true };
        var tag = ResolveTag(ctx, val, fallbackNode);
        var tagSlot = ctx.Builder.BuildStructGEP2(Type, alloca, 0, "tagSlot");
        if (val.Type.IsReference)
        {
            ctx.HeapControl.BuildArcAssign(alloca, val, false, isUnion: true, unionType: this);
            ctx.Builder.BuildStore(LLVMValueRef.CreateConstInt(ctx.Context.Int32Type, (ulong)tag, false), tagSlot);
            return;
        }

        Release(ctx, alloca);
        if (isError)
        {
            ctx.Builder.BuildStore(ctx.Builder.BuildNeg(val.Value, "neqTag"), tagSlot);
        }
        else
        {
            ctx.Builder.BuildStore(LLVMValueRef.CreateConstInt(ctx.Context.Int32Type, (ulong)tag, isError), tagSlot);
        }
        var payloadSlot = ctx.Builder.BuildStructGEP2(Type, alloca, 1, "payloadSlot");
        ctx.Builder.BuildStore(val.Value, payloadSlot);
    }

    public void Release(CodeGenContext ctx, LLVMValueRef ptr)
    {
        if (!HasArc)
            return;

        EmitArcHelperCall(ctx, ptr, isRetain: false);
    }

    public void Retain(CodeGenContext ctx, LLVMValueRef ptr)
    {
        if (!HasArc)
            return;

        EmitArcHelperCall(ctx, ptr, isRetain: true);
    }

    private void EmitArcHelperCall(CodeGenContext ctx, LLVMValueRef ptr, bool isRetain)
    {
        var (funcType, func) = GetHelperFunction(ctx, isRetain);
        ctx.Builder.BuildCall2(funcType, func, [ptr, ctx.HeapControl.CurrentLineVal]);
    }

    public (LLVMTypeRef type, LLVMValueRef val) GetHelperFunction(CodeGenContext ctx, bool isRetain)
    {
        var voidPtrType = LLVMTypeRef.CreatePointer(ctx.Context.Int8Type, 0);
        var funcType = LLVMTypeRef.CreateFunction(ctx.Context.VoidType, [voidPtrType, ctx.Context.Int32Type]);
        string funcName = isRetain
            ? NameMangler.GenerateUnionRetainName(ArcSignatureKey)
            : NameMangler.GenerateUnionReleaseName(ArcSignatureKey);

        var func = ctx.Module.GetNamedFunction(funcName);
        if (func.Handle == IntPtr.Zero)
        {
            func = DefineArcHelperFunction(ctx, funcName, funcType, isRetain);
        }

        return (funcType, func);
    }

    private LLVMValueRef DefineArcHelperFunction(
        CodeGenContext ctx,
        string funcName,
        LLVMTypeRef funcType,
        bool isRetain)
    {
        var prevBlock = ctx.Builder.InsertBlock;
        var prevEntry = ctx.FunctionEntry;

        var func = ctx.Module.AddFunction(funcName, funcType);
        func.Linkage = LLVMLinkage.LLVMInternalLinkage;

        var entryBlock = func.AppendBasicBlock("entry");
        var opBlock = func.AppendBasicBlock(isRetain ? "union_retain" : "union_release");
        var mergeBlock = func.AppendBasicBlock(isRetain ? "union_retain_merge" : "union_release_merge");

        ctx.FunctionEntry = entryBlock;
        ctx.Builder.PositionAtEnd(entryBlock);

        var unionPtr = func.GetParam(0);
        var lineVal = func.GetParam(1);
        var zero = LLVMValueRef.CreateConstInt(ctx.Context.Int32Type, 0);
        var tagSlot = ctx.Builder.BuildStructGEP2(Type, unionPtr, 0, "tagSlot");
        var tag = ctx.Builder.BuildLoad2(ctx.Context.Int32Type, tagSlot, "tagLoaded");
        var arcCountVal = LLVMValueRef.CreateConstInt(ctx.Context.Int32Type, (ulong)ArcCount, false);
        var ult = ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntULT, tag, arcCountVal, "ultTag");
        var ugt = ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntUGE, tag, zero, "ugtTag");
        var isArc = ctx.Builder.BuildAnd(ult, ugt, "isArc");
        ctx.Builder.BuildCondBr(isArc, opBlock, mergeBlock);

        ctx.Builder.PositionAtEnd(opBlock);
        var payloadSlot = ctx.Builder.BuildStructGEP2(Type, unionPtr, 1, "payloadSlot");
        var oldVal = ctx.Builder.BuildLoad2(LLVMTypeRef.CreatePointer(ctx.Context.Int8Type, 0), payloadSlot, "old_val");
        if (isRetain)
            ctx.HeapControl.BuildRetainStrong(oldVal, lineVal);
        else
            ctx.HeapControl.BuildReleaseStrong(oldVal, lineVal);
        ctx.Builder.BuildBr(mergeBlock);

        ctx.Builder.PositionAtEnd(mergeBlock);
        ctx.Builder.BuildRetVoid();

        ctx.FunctionEntry = prevEntry;
        if (prevBlock.Handle != IntPtr.Zero)
            ctx.Builder.PositionAtEnd(prevBlock);

        return func;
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
