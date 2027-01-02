using System;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;

namespace BifyLang.CodeGen.Expressions;

public class CatchGen(CodeGenContext ctx):CodeGenBase(ctx)
{
    public TypedValue EmitCatch(AstCatch astCatch)
    {
        var val = new ExpressionDispatcher(_ctx).EmitExpression(astCatch.OperandNode);
        TryGen.ValidateErrorUnion(_ctx, val, astCatch, out var sliced);

        return AbortPoison<TypedValue>();
    }
}
