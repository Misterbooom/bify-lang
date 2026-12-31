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
    public TypedValue EmitTry(AstTry astTry)
    {
        var val = new ExpressionDispatcher(_ctx).EmitExpression(astTry.OperandNode);
        if (val.Type is not UnionType unionType || !unionType.InnerTypes.Any(i => i is EnumType { IsError: true }))
        {
            return Fail<TypedValue>($"'try' expects an error union, found '{val.Type.Name}'", DiagnosticKind.TYPE,
                astTry.OperandNode);
        }

        var sliced = unionType.InnerTypes.Where(i => i is not EnumType { IsError: true }).ToArray();

        if (sliced.Length == 0)
        {
            return Fail<TypedValue>($"'try' requires a non-error type in '{unionType.Name}'", DiagnosticKind.TYPE,
                astTry.OperandNode);
        }

        var alloc = _ctx.BuildEntryAlloca(val.Type.Type, "unionAlloca");
        _ctx.Builder.BuildStore(val.Value, alloc);

        val = new TypedValue(alloc, val.Type);
        var zero = LLVMValueRef.CreateConstInt(_ctx.Context.Int32Type, 0);
        var tag = _ctx.Builder.BuildLoad2(_ctx.Context.Int32Type, val.Value, "tag");
        var isError = _ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntSLT, tag, zero);
        var errorBlock = _ctx.FunctionEntry.Parent.AppendBasicBlock("onError");
        var successBlock = _ctx.FunctionEntry.Parent.AppendBasicBlock("onSuccess");

        _ctx.Builder.BuildCondBr(isError, errorBlock, successBlock);

        OnError(val, errorBlock);
        var successType = sliced[0];
        if (sliced.Length > 1)
        {
            var (_, type) = TypeResolver.CreateUnion(_ctx, sliced.ToList());
            val = new TypedValue(val.Value, type);
            successType = type;
        }


        return OnSuccess(val, successType, successBlock);
    }

    private void OnError(TypedValue val, LLVMBasicBlockRef errorBlock)
    {
        _ctx.Builder.PositionAtEnd(errorBlock);
        var scope = _ctx.CurrentScope;
        _ctx.ReleaseScopesUpTo(null);
        val = TypeCaster.ImplicitCast(_ctx, val, _ctx.FunctionReturnType);
        if (val.Type is UnionType unionType)
        {
            val = new TypedValue(_ctx.Builder.BuildLoad2(unionType.Type, val.Value, "unionLoad"), unionType);
        }
        _ctx.Builder.BuildRet(val.Value);
        _ctx.CurrentScope = scope;
    }

    private TypedValue OnSuccess(TypedValue val, BifyType successType, LLVMBasicBlockRef successBlock)
    {
        var unionType = (UnionType)val.Type;
        _ctx.Builder.PositionAtEnd(successBlock);

        var payloadSlot = _ctx.Builder.BuildStructGEP2(unionType.Type, val.Value, 1, "payloadSlot");
        var payload = _ctx.Builder.BuildLoad2(successType.Type, payloadSlot, "payload");
        val = TypeCaster.ImplicitCast(_ctx, new TypedValue(payload, successType), _ctx.FunctionReturnType);
        return val;
    }
}
