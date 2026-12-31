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

        var zero = LLVMValueRef.CreateConstInt(_ctx.Context.Int32Type, 0);
        var tag = _ctx.Builder.BuildExtractValue(val.Value, 0, "tag");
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
        _ctx.Builder.BuildRet(val.Value);
        _ctx.CurrentScope = scope;
    }

    private TypedValue OnSuccess(TypedValue val, BifyType successType, LLVMBasicBlockRef successBlock)
    {
        _ctx.Builder.PositionAtEnd(successBlock);
        successBlock.MoveAfter(_ctx.FunctionEntry.Parent.LastBasicBlock);
        return val;
    }
}
