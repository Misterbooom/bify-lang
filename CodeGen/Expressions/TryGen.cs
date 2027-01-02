using System.Linq;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.Exceptions;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Expressions;

public class TryGen(CodeGenContext ctx) : CodeGenBase(ctx)
{
    public TypedValue EmitTry(AstTry astTry, BifyType? expectedType = null)
    {
        var val = new ExpressionDispatcher(_ctx).EmitExpression(astTry.OperandNode);
        if (!ValidateErrorUnion(_ctx, val, astTry, out var sliced))
        {
            return AbortPoison<TypedValue>();
        }
        var zero = LLVMValueRef.CreateConstInt(_ctx.Context.Int32Type, 0);
        var tag = _ctx.Builder.BuildExtractValue(val.Value, 0, "tag");
        var isError = _ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntSLT, tag, zero);
        var errorBlock = _ctx.FunctionEntry.Parent.AppendBasicBlock("onError");
        var successBlock = _ctx.FunctionEntry.Parent.AppendBasicBlock("onSuccess");

        _ctx.Builder.BuildCondBr(isError, errorBlock, successBlock);
        OnError(val, tag, errorBlock);

        return OnSuccess(val, tag, sliced, successBlock);
    }

    public static bool ValidateErrorUnion(CodeGenContext ctx, TypedValue val, AstNode fallbackNode,
        out BifyType[] sliced)
    {
        sliced = [];
        if (val.Type is not UnionType unionType || !unionType.InnerTypes.Any(i => i is EnumType { IsError: true }))
        {
            return ctx.Fail<bool>($"'try' expects an error union, found '{val.Type.Name}'", DiagnosticKind.TYPE,
                fallbackNode);
        }

        sliced = unionType.InnerTypes.Where(i => i is not EnumType { IsError: true }).ToArray();

        if (sliced.Length == 0)
        {
            return ctx.Fail<bool>($"'try' requires a non-error type in '{unionType.Name}'", DiagnosticKind.TYPE,
                fallbackNode);
        }

        return true;
    }

    private void OnError(TypedValue val, LLVMValueRef tag, LLVMBasicBlockRef errorBlock)
    {
        var unionType = (UnionType)val.Type;
        var errors = unionType.InnerTypes.Where(i => i is EnumType { IsError: true }).ToList();
        var (_, errUnion) = TypeResolver.CreateUnion(_ctx, errors);

        _ctx.Builder.PositionAtEnd(errorBlock);
        var scope = _ctx.CurrentScope;
        _ctx.ReleaseScopesUpTo(null);

        TypedValue errVal;
        if (_ctx.FunctionReturnType is not UnionType && errors.Count == 1)
        {
            var rawErr = _ctx.Builder.BuildNeg(tag, "errVal");
            errVal = TypeCaster.ImplicitCast(_ctx, new TypedValue(rawErr, errors[0]), _ctx.FunctionReturnType);
        }
        else
        {
            var errAlloc = _ctx.BuildEntryAlloca(errUnion.Type, "errUnion");
            var errPayload = _ctx.Builder.BuildNeg(tag, "errPayload");
            errUnion.Clone(_ctx, errAlloc, errPayload, tag);
            var loadedErr = _ctx.Builder.BuildLoad2(errUnion.Type, errAlloc, "loadErrUnion");
            errVal = TypeCaster.ImplicitCast(_ctx, new TypedValue(loadedErr, errUnion), _ctx.FunctionReturnType);
        }

        _ctx.Builder.BuildRet(errVal.Value);
        _ctx.CurrentScope = scope;
    }

    private TypedValue OnSuccess(TypedValue val, LLVMValueRef tag, BifyType[] sliced, LLVMBasicBlockRef successBlock)
    {
        bool wasTemp = _ctx.HeapControl.ConsumeTemp(val.Value);

        _ctx.Builder.PositionAtEnd(successBlock);
        successBlock.MoveAfter(_ctx.FunctionEntry.Parent.LastBasicBlock);

        var rawPayload = _ctx.Builder.BuildExtractValue(val.Value, 1, "rawPayload");
        var payloadBuf = _ctx.BuildEntryAlloca(rawPayload.TypeOf, "tryPayload");
        _ctx.Builder.BuildStore(rawPayload, payloadBuf);

        if (sliced.Length == 1)
        {
            var successType = sliced[0];
            var loaded = _ctx.Builder.BuildLoad2(successType.Type, payloadBuf, "tryVal");
            var singleRes = new TypedValue(loaded, successType);
            if (wasTemp && successType.IsReference)
                _ctx.HeapControl.TrackTemp(singleRes);
            return singleRes;
        }

        var (_, dstUnion) = TypeResolver.CreateUnion(_ctx, sliced.ToList());
        var dstAlloc = _ctx.BuildEntryAlloca(dstUnion.Type, "tryUnion");
        var dstPayload = _ctx.Builder.BuildLoad2(dstUnion.Type.GetStructElementTypes()[1], payloadBuf, "slicedPayload");
        dstUnion.Clone(_ctx, dstAlloc, dstPayload, tag);
        var loadedUnion = _ctx.Builder.BuildLoad2(dstUnion.Type, dstAlloc, "loadTryUnion");
        var unionRes = new TypedValue(loadedUnion, dstUnion);
        if (wasTemp && dstUnion.HasArc)
            _ctx.HeapControl.TrackTemp(unionRes);
        return unionRes;
    }
}
