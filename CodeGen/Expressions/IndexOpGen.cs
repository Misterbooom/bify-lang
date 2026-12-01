using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Emitters;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.Exceptions;

namespace BifyLang.CodeGen.Expressions;

public class IndexOpGen(CodeGenContext ctx): CodeGenBase(ctx)
{
    public TypedValue EmitIndexOp(AstIndexOperator indexOp)
    {
        LValueResolver resolver = new LValueResolver(_ctx);
        LValue lvalue = resolver.ResolveLValue(indexOp);
        BifyDebug.Log($"LValue: {lvalue}");
        var loaded = _ctx.Builder.BuildLoad2(lvalue.Type.Type, lvalue.Pointer);
        return new TypedValue(loaded, lvalue.Type);
    }
}
